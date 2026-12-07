// SPDX-License-Identifier: MIT
namespace AudioStudio.Core.Inspect;

/// <summary>The points of a t-SNE map and how the optimisation went.</summary>
/// <param name="X">The first coordinate of each point, in the order of the input.</param>
/// <param name="Y">The second coordinate.</param>
/// <param name="Perplexity">The perplexity used (<see cref="Tsne.PerplexityFor"/>).</param>
/// <param name="Iterations">Gradient steps taken (fewer than <see cref="Tsne.MaxIterations"/> when it stopped early).</param>
/// <param name="InitialKlDivergence">KL(P || Q) at the PCA initialisation.</param>
/// <param name="KlDivergence">KL(P || Q) at the last step, as scikit-learn's <c>kl_divergence_</c>.</param>
public sealed record TsneResult(double[] X, double[] Y, double Perplexity, int Iterations,
                                double InitialKlDivergence, double KlDivergence);

/// <summary>
/// Exact t-SNE into two dimensions, as scikit-learn's
/// <c>TSNE(method="exact", init="pca")</c> with its defaults otherwise
/// (<c>sklearn/manifold/_t_sne.py</c>, <c>_utils.pyx</c>):
/// <list type="bullet">
/// <item>P: squared Euclidean distances; per point a binary search of the
/// Gaussian's precision so that the entropy of its row is ln(perplexity)
/// (tolerance 1e-5, at most 100 steps); P = (P + P^T) / sum, each entry at
/// least the double's machine epsilon.</item>
/// <item>Q: a Student t of one degree of freedom, each entry at least the
/// machine epsilon.</item>
/// <item>Initialisation: the first two principal components of the centred
/// points, scaled so that the first has a standard deviation of 1e-4. The
/// sign of each component is fixed as scikit-learn's <c>svd_flip</c> with
/// <c>u_based_decision=False</c> does: its entry of the largest magnitude is
/// positive (the first such entry on a tie).</item>
/// <item>Gradient descent: 1000 steps in all; the first 250 with P x 12
/// (early exaggeration) and momentum 0.5, the rest with momentum 0.8; the
/// learning rate max(N / 12 / 4, 50); per coordinate a gain that grows by
/// 0.2 while the step keeps its direction and shrinks x 0.8 otherwise (at
/// least 0.01); every 50 steps the error is checked, and a stage stops
/// when its error has not improved for 250 (first stage) or 300 steps, or
/// when the gradient's norm is at most 1e-7. Momentum and gains start
/// afresh with the second stage.</item>
/// </list>
/// The computation is in double precision except P, which is kept as float
/// (an N x N matrix; 144 MB for 6000 points). It needs no random numbers and
/// is deterministic: the rows are computed in parallel, each writing only
/// its own outputs, and every sum over rows is taken in row order, so two
/// runs give the same bits. Cost O(N^2) per step.
/// </summary>
public static class Tsne
{
    public const double DefaultPerplexity = 40;
    public const double EarlyExaggeration = 12;
    public const int ExplorationIterations = 250;
    public const int MaxIterations = 1000;
    public const int CheckEvery = 50;
    public const int IterationsWithoutProgress = 300;
    public const double MinGradNorm = 1e-7;
    public const double MinGain = 0.01;
    public const double InitialStd = 1e-4;
    /// <summary>numpy's <c>np.finfo(np.double).eps</c>, scikit-learn's MACHINE_EPSILON.</summary>
    private const double MachineEpsilon = 2.220446049250313e-16;
    private const double EntropyTolerance = 1e-5;
    private const int SearchSteps = 100;
    /// <summary>The sum of a row of P when every exp underflows (_utils.EPSILON_DBL).</summary>
    private const double RowSumFloor = 1e-8;

    /// <summary>
    /// The perplexity for <paramref name="n"/> points: <paramref name="wanted"/>
    /// (40), but at most (n - 1) / 3, so that each point has at least three
    /// times as many neighbours as the perplexity asks for (the rule of
    /// van der Maaten's reference implementation; it also keeps it below n,
    /// as scikit-learn requires).
    /// </summary>
    public static double PerplexityFor(int n, double wanted = DefaultPerplexity) => Math.Min(wanted, (n - 1) / 3.0);

    /// <summary>The learning rate "auto": max(N / early exaggeration / 4, 50).</summary>
    public static double LearningRate(int n) => Math.Max(n / EarlyExaggeration / 4, 50);

    /// <summary>
    /// The map of <paramref name="points"/> (each of the same length). For
    /// fewer than three points there is nothing to optimise: the result is
    /// the PCA initialisation (one point at the origin; two on the first
    /// axis at -1e-4 and +1e-4), with no steps and a divergence of 0.
    /// <paramref name="progress"/> gets the fraction of the steps done;
    /// <paramref name="ct"/> is checked at every step.
    /// </summary>
    public static TsneResult Run(IReadOnlyList<double[]> points, IProgress<double>? progress = null,
                                 CancellationToken ct = default, double perplexity = DefaultPerplexity)
    {
        int n = points.Count;
        int d = n == 0 ? 0 : points[0].Length;
        if (points.Any(p => p.Length != d))
        {
            throw new ArgumentException("The points differ in length.", nameof(points));
        }
        (double[] x, double[] y) = PcaInit(points, ct);
        double used = PerplexityFor(n, perplexity);
        if (n < 3)
        {
            progress?.Report(1);
            return new TsneResult(x, y, used, 0, 0, 0);
        }
        float[] p = JointProbabilities(points, used, ct);
        double initial = Evaluate(p, 1, x, y, null, null, true, ct);
        ParallelOptions options = new() { CancellationToken = ct };
        double[] gx = new double[n], gy = new double[n];
        double learningRate = LearningRate(n);
        int done = 0;
        double kl = 0;
        for (int stage = 0; stage < 2; stage++)
        {
            double exaggeration = stage == 0 ? EarlyExaggeration : 1;
            double momentum = stage == 0 ? 0.5 : 0.8;
            int from = stage == 0 ? 0 : done, to = stage == 0 ? ExplorationIterations : MaxIterations;
            int withoutProgress = stage == 0 ? ExplorationIterations : IterationsWithoutProgress;
            double[] ux = new double[n], uy = new double[n];
            double[] kx = Enumerable.Repeat(1.0, n).ToArray(), ky = Enumerable.Repeat(1.0, n).ToArray();
            double best = double.MaxValue;
            int bestIteration = from;
            for (int i = from; i < to; i++)
            {
                ct.ThrowIfCancellationRequested();
                bool check = (i + 1) % CheckEvery == 0;
                double error = Evaluate(p, exaggeration, x, y, gx, gy, check || i == to - 1, ct);
                Parallel.For(0, n, options, k =>
                {
                    gx[k] = Step(ref ux[k], ref kx[k], gx[k], learningRate, momentum);
                    gy[k] = Step(ref uy[k], ref ky[k], gy[k], learningRate, momentum);
                    x[k] += ux[k];
                    y[k] += uy[k];
                });
                done = i + 1;
                progress?.Report(done / (double)MaxIterations);
                if (check || i == to - 1)
                {
                    kl = error;
                }
                if (check)
                {
                    // gx and gy hold the gradient times the gains, as scikit-learn checks it.
                    double norm2 = 0;
                    for (int k = 0; k < n; k++)
                    {
                        norm2 += gx[k] * gx[k] + gy[k] * gy[k];
                    }
                    if (error < best)
                    {
                        best = error;
                        bestIteration = i;
                    }
                    else if (i - bestIteration > withoutProgress)
                    {
                        break;
                    }
                    if (Math.Sqrt(norm2) <= MinGradNorm)
                    {
                        break;
                    }
                }
            }
        }
        progress?.Report(1);
        return new TsneResult(x, y, used, done, initial, kl);
    }

    /// <summary>One coordinate's gain and update (scikit-learn's _gradient_descent); returns the gradient times the gain.</summary>
    private static double Step(ref double update, ref double gain, double gradient, double learningRate, double momentum)
    {
        gain = update * gradient < 0.0 ? gain + 0.2 : gain * 0.8;
        if (gain < MinGain)
        {
            gain = MinGain;
        }
        double g = gradient * gain;
        update = momentum * update - learningRate * g;
        return g;
    }

    /// <summary>
    /// The gradient of KL(P x exaggeration || Q) at (x, y) into gx, gy (when
    /// given; scaled by the gains in <see cref="Run"/> after this), and the
    /// divergence when <paramref name="error"/> asks for it (otherwise NaN).
    /// </summary>
    private static double Evaluate(float[] p, double exaggeration, double[] x, double[] y, double[]? gx, double[]? gy,
                                   bool error, CancellationToken ct)
    {
        int n = x.Length;
        ParallelOptions options = new() { CancellationToken = ct };
        double[] rowSum = new double[n];
        Parallel.For(0, n, options, i =>
        {
            double xi = x[i], yi = y[i], sum = 0;
            for (int j = 0; j < n; j++)
            {
                if (j != i)
                {
                    double dx = xi - x[j], dy = yi - y[j];
                    sum += 1.0 / (1.0 + dx * dx + dy * dy);
                }
            }
            rowSum[i] = sum;
        });
        double z = 0;
        for (int i = 0; i < n; i++)
        {
            z += rowSum[i];
        }
        double[] rowKl = new double[n];
        Parallel.For(0, n, options, i =>
        {
            double xi = x[i], yi = y[i], sx = 0, sy = 0, kl = 0;
            int row = i * n;
            for (int j = 0; j < n; j++)
            {
                if (j == i)
                {
                    continue;
                }
                double dx = xi - x[j], dy = yi - y[j];
                double w = 1.0 / (1.0 + dx * dx + dy * dy);
                double q = Math.Max(w / z, MachineEpsilon);
                double pij = p[row + j] * exaggeration;
                double c = (pij - q) * w;
                sx += c * dx;
                sy += c * dy;
                if (error)
                {
                    kl += pij * Math.Log(Math.Max(pij, MachineEpsilon) / q);
                }
            }
            if (gx is not null)
            {
                gx[i] = 4 * sx;
                gy![i] = 4 * sy;
            }
            rowKl[i] = kl;
        });
        if (!error)
        {
            return double.NaN;
        }
        double total = 0;
        for (int i = 0; i < n; i++)
        {
            total += rowKl[i];
        }
        return total;
    }

    /// <summary>
    /// The joint probabilities P (N x N, zero diagonal): per row the
    /// conditional probabilities at the perplexity, then (P + P^T) / sum,
    /// each off-diagonal entry at least the machine epsilon.
    /// </summary>
    internal static float[] JointProbabilities(IReadOnlyList<double[]> points, double perplexity, CancellationToken ct)
    {
        int n = points.Count, d = points[0].Length;
        float[] p = new float[(long)n * n];
        double[] rowSum = new double[n];
        double desired = Math.Log(perplexity);
        ParallelOptions options = new() { CancellationToken = ct };
        Parallel.For(0, n, options, () => (new double[n], new double[n]), (i, _, buffers) =>
        {
            (double[] dist, double[] row) = buffers;
            double[] xi = points[i];
            for (int j = 0; j < n; j++)
            {
                double[] xj = points[j];
                double s = 0;
                for (int k = 0; k < d; k++)
                {
                    double t = xi[k] - xj[k];
                    s += t * t;
                }
                dist[j] = s;
            }
            ConditionalRow(dist, i, desired, row);
            double sum = 0;
            int offset = i * n;
            for (int j = 0; j < n; j++)
            {
                p[offset + j] = (float)row[j];
                sum += p[offset + j];
            }
            rowSum[i] = sum;
            return buffers;
        }, _ => { });
        double total = 0;
        for (int i = 0; i < n; i++)
        {
            total += rowSum[i];
        }
        double scale = 1.0 / Math.Max(2 * total, MachineEpsilon);
        // Row i writes the pairs (i, j > i) and their mirrors: each entry is written once.
        Parallel.For(0, n, options, i =>
        {
            for (int j = i + 1; j < n; j++)
            {
                double v = Math.Max((p[i * n + j] + (double)p[j * n + i]) * scale, MachineEpsilon);
                p[i * n + j] = p[j * n + i] = (float)v;
            }
        });
        return p;
    }

    /// <summary>
    /// One row of conditional probabilities (_utils._binary_search_perplexity):
    /// exp(-d beta), normalised, with beta found by bisection so that the entropy
    /// is <paramref name="desiredEntropy"/>; the diagonal is 0.
    /// </summary>
    private static void ConditionalRow(double[] dist, int self, double desiredEntropy, double[] row)
    {
        int n = dist.Length;
        double beta = 1, betaMin = double.NegativeInfinity, betaMax = double.PositiveInfinity;
        for (int step = 0; step < SearchSteps; step++)
        {
            double sum = 0;
            for (int j = 0; j < n; j++)
            {
                row[j] = j == self ? 0 : Math.Exp(-dist[j] * beta);
                sum += row[j];
            }
            if (sum == 0)
            {
                sum = RowSumFloor;
            }
            double sumDist = 0;
            for (int j = 0; j < n; j++)
            {
                row[j] /= sum;
                sumDist += dist[j] * row[j];
            }
            double entropy = Math.Log(sum) + beta * sumDist;
            double diff = entropy - desiredEntropy;
            if (Math.Abs(diff) <= EntropyTolerance)
            {
                break;
            }
            if (diff > 0)
            {
                betaMin = beta;
                beta = double.IsPositiveInfinity(betaMax) ? beta * 2 : (beta + betaMax) / 2;
            }
            else
            {
                betaMax = beta;
                beta = double.IsNegativeInfinity(betaMin) ? beta / 2 : (beta + betaMin) / 2;
            }
        }
    }

    /// <summary>
    /// The first two principal components of the centred points, each
    /// component's sign as svd_flip(u_based_decision=False) fixes it, scaled
    /// so that the first has a standard deviation of <see cref="InitialStd"/>
    /// (no scaling when it has none: all points are the same).
    /// </summary>
    public static (double[] X, double[] Y) PcaInit(IReadOnlyList<double[]> points, CancellationToken ct)
    {
        int n = points.Count;
        double[] x = new double[n], y = new double[n];
        if (n == 0)
        {
            return (x, y);
        }
        int d = points[0].Length;
        double[] mean = new double[d];
        foreach (double[] pt in points)
        {
            for (int k = 0; k < d; k++)
            {
                mean[k] += pt[k];
            }
        }
        for (int k = 0; k < d; k++)
        {
            mean[k] /= n;
        }
        double[] cov = new double[d * d];
        Parallel.For(0, d, new ParallelOptions { CancellationToken = ct }, a =>
        {
            for (int b = a; b < d; b++)
            {
                double s = 0;
                foreach (double[] pt in points)
                {
                    s += (pt[a] - mean[a]) * (pt[b] - mean[b]);
                }
                cov[a * d + b] = cov[b * d + a] = s;
            }
        });
        (double[] values, double[] vectors) = Jacobi.Eigen(cov, d);
        int[] order = Enumerable.Range(0, d).OrderByDescending(k => values[k]).ThenBy(k => k).ToArray();
        double[][] components = new double[2][];
        for (int c = 0; c < 2; c++)
        {
            double[] v = new double[d];
            if (c < d)
            {
                for (int k = 0; k < d; k++)
                {
                    v[k] = vectors[k * d + order[c]];
                }
                int largest = 0;
                for (int k = 1; k < d; k++)
                {
                    if (Math.Abs(v[k]) > Math.Abs(v[largest]))
                    {
                        largest = k;
                    }
                }
                if (v[largest] < 0)
                {
                    for (int k = 0; k < d; k++)
                    {
                        v[k] = -v[k];
                    }
                }
            }
            components[c] = v;
        }
        for (int i = 0; i < n; i++)
        {
            double sx = 0, sy = 0;
            for (int k = 0; k < d; k++)
            {
                double t = points[i][k] - mean[k];
                sx += t * components[0][k];
                sy += t * components[1][k];
            }
            x[i] = sx;
            y[i] = sy;
        }
        double m = x.Average(), var = 0;
        foreach (double v in x)
        {
            var += (v - m) * (v - m);
        }
        double std = Math.Sqrt(var / n);
        if (std > 0)
        {
            double scale = InitialStd / std;
            for (int i = 0; i < n; i++)
            {
                x[i] *= scale;
                y[i] *= scale;
            }
        }
        return (x, y);
    }

    /// <summary>The eigenvalues and eigenvectors of a small symmetric matrix by cyclic Jacobi rotations.</summary>
    private static class Jacobi
    {
        /// <returns>The eigenvalues, and the eigenvectors as the columns of a d x d row-major matrix.</returns>
        public static (double[] Values, double[] Vectors) Eigen(double[] matrix, int d)
        {
            double[] a = (double[])matrix.Clone();
            double[] v = new double[d * d];
            for (int k = 0; k < d; k++)
            {
                v[k * d + k] = 1;
            }
            for (int sweep = 0; sweep < 100; sweep++)
            {
                double off = 0, diag = 0;
                for (int i = 0; i < d; i++)
                {
                    diag += a[i * d + i] * a[i * d + i];
                    for (int j = i + 1; j < d; j++)
                    {
                        off += a[i * d + j] * a[i * d + j];
                    }
                }
                if (off <= 1e-30 * diag || off == 0)
                {
                    break;
                }
                for (int pI = 0; pI < d; pI++)
                {
                    for (int q = pI + 1; q < d; q++)
                    {
                        double apq = a[pI * d + q];
                        if (apq == 0)
                        {
                            continue;
                        }
                        double app = a[pI * d + pI], aqq = a[q * d + q];
                        double theta = (aqq - app) / (2 * apq);
                        double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        if (theta == 0)
                        {
                            t = 1;
                        }
                        double c = 1 / Math.Sqrt(t * t + 1), s = t * c;
                        for (int k = 0; k < d; k++)
                        {
                            double akp = a[k * d + pI], akq = a[k * d + q];
                            a[k * d + pI] = c * akp - s * akq;
                            a[k * d + q] = s * akp + c * akq;
                        }
                        for (int k = 0; k < d; k++)
                        {
                            double apk = a[pI * d + k], aqk = a[q * d + k];
                            a[pI * d + k] = c * apk - s * aqk;
                            a[q * d + k] = s * apk + c * aqk;
                        }
                        for (int k = 0; k < d; k++)
                        {
                            double vkp = v[k * d + pI], vkq = v[k * d + q];
                            v[k * d + pI] = c * vkp - s * vkq;
                            v[k * d + q] = s * vkp + c * vkq;
                        }
                    }
                }
            }
            double[] values = new double[d];
            for (int k = 0; k < d; k++)
            {
                values[k] = a[k * d + k];
            }
            return (values, v);
        }
    }
}
