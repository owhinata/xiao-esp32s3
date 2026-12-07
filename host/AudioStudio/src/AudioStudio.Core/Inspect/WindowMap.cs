// SPDX-License-Identifier: MIT
using AudioStudio.Core.Marks;
using AudioStudio.Core.Model;

namespace AudioStudio.Core.Inspect;

/// <summary>The colour group of a window on the map, by what the recording's labels say of the time inside it.</summary>
public enum LabelGroup
{
    /// <summary>Nothing labelled inside the window.</summary>
    None,
    /// <summary>A swallow: a <c>swallow</c> label (S), or an indication the user did not label false.</summary>
    Swallow,
    /// <summary>A false indication: an indication the user labelled false (F), or a <c>false</c> label that refers to none.</summary>
    False,
    /// <summary>One or more <c>other</c> labels (O).</summary>
    Other,
}

/// <summary>The labels of a recording against the windows of the detector.</summary>
public static class WindowLabels
{
    /// <summary>
    /// The group of each window that starts at <paramref name="starts"/>, by
    /// the labelled times that lie in the window (start &lt;= sample &lt;
    /// start + 16000). The labels are read as <see cref="MarkReview"/> reads
    /// them: a swallow is at every <c>swallow</c> label and at every
    /// indication the user did not label false; a false indication is at the
    /// indication a <c>false</c> label refers to (the label itself comes
    /// after the sound), or at the label when it refers to none; an
    /// <c>other</c> label is at its own time. <see cref="LabelGroup.None"/>
    /// for a window that holds none of these, null for one that holds times
    /// of more than one group (left out of the map). Setup rows are not read.
    /// </summary>
    public static LabelGroup?[] Groups(IReadOnlyList<long> starts, IReadOnlyList<Mark> marks)
    {
        long[] samples = Labelled(marks, out LabelGroup[] kinds);
        LabelGroup?[] groups = new LabelGroup?[starts.Count];
        for (int w = 0; w < starts.Count; w++)
        {
            LabelGroup? group = LabelGroup.None;
            long start = starts[w], end = start + M4Model.WindowSamples;
            for (int i = FirstAtOrAfter(samples, start); i < samples.Length && samples[i] < end; i++)
            {
                if (group == LabelGroup.None)
                {
                    group = kinds[i];
                }
                else if (group != kinds[i])
                {
                    group = null;
                    break;
                }
            }
            groups[w] = group;
        }
        return groups;
    }

    /// <summary>The labels and indications whose sample lies in the window that starts at <paramref name="start"/>, sorted.</summary>
    public static List<Mark> Inside(long start, IReadOnlyList<Mark> marks) =>
        marks.Where(m => m.Kind != MarkKind.Setup && m.Sample >= start && m.Sample < start + M4Model.WindowSamples)
             .OrderBy(m => m.Sample).ToList();

    /// <summary>The labelled times in order, each with its group.</summary>
    private static long[] Labelled(IReadOnlyList<Mark> marks, out LabelGroup[] kinds)
    {
        MarkReviewResult review = MarkReview.Review(marks, M4Model.SampleRate);
        List<(long Sample, LabelGroup Group)> times = [];
        times.AddRange(marks.Where(m => m.Kind == MarkKind.Swallow).Select(m => (m.Sample, LabelGroup.Swallow)));
        times.AddRange(marks.Where(m => m.Kind == MarkKind.Other).Select(m => (m.Sample, LabelGroup.Other)));
        times.AddRange(review.Indications.Select(i => (i.Indication.Sample, i.IsHit ? LabelGroup.Swallow : LabelGroup.False)));
        times.AddRange(review.UnattachedFalse.Select(m => (m.Sample, LabelGroup.False)));
        times.Sort((x, y) => x.Sample.CompareTo(y.Sample));
        kinds = times.Select(t => t.Group).ToArray();
        return times.Select(t => t.Sample).ToArray();
    }

    private static int FirstAtOrAfter(long[] sorted, long value)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (sorted[mid] < value)
            {
                lo = mid + 1;
            }
            else
            {
                hi = mid;
            }
        }
        return lo;
    }
}

/// <summary>Taking a limited number of items spread evenly over a list.</summary>
public static class EvenSpacing
{
    /// <summary>
    /// At most <paramref name="cap"/> of the items, in their order: all of
    /// them when there are no more; otherwise the items at round(k (n - 1) /
    /// (cap - 1)) for k = 0 .. cap - 1 (halves rounded up), so the first and
    /// the last are taken (with a cap of 1, the first).
    /// </summary>
    public static List<T> Take<T>(IReadOnlyList<T> items, int cap)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cap);
        int n = items.Count;
        if (n <= cap)
        {
            return [.. items];
        }
        if (cap <= 1)
        {
            return cap == 0 ? [] : [items[0]];
        }
        List<T> taken = new(cap);
        for (long k = 0; k < cap; k++)
        {
            long i = (2 * k * (n - 1) + (cap - 1)) / (2L * (cap - 1));
            taken.Add(items[(int)i]);
        }
        return taken;
    }
}

/// <summary>One window on the map.</summary>
/// <param name="Window">The window's index in the list the map was computed from.</param>
/// <param name="Output">What the thresholds saw for the window (<see cref="M4Step.Mean"/>).</param>
/// <param name="AtOrAboveLevel">The output is at least the configuration's enter level (or its threshold).</param>
public sealed record MapPoint(int Window, long Start, LabelGroup Group, double Output, bool AtOrAboveLevel, double X, double Y);

/// <summary>A t-SNE map of the windows of a recording.</summary>
/// <param name="Points">The windows on the map, in the order of their positions.</param>
/// <param name="Groups">The windows of each group in the recording (before the cap) and on the map.</param>
/// <param name="Mixed">Windows left out because they hold labels of more than one kind.</param>
/// <param name="NotValid">Windows left out because the detector did not run on them (lost samples).</param>
/// <param name="Level">The output level the second colouring divides at.</param>
public sealed record WindowMapResult(IReadOnlyList<MapPoint> Points, IReadOnlyDictionary<LabelGroup, (int InRecording, int OnMap)> Groups,
                                     int Mixed, int NotValid, double Level, TsneResult Tsne);

/// <summary>
/// The t-SNE map of the windows of a recording, as the figure of
/// zaitaku-mealpace (issue #5) was made: per window the values the final
/// linear layer of the model's first seed takes
/// (<see cref="M4Model.SeedEmbedding"/>) from the window's log-mel values
/// (of the samples the detector ran on, <see cref="M4WindowInput"/>);
/// log(1 + v) of each; each dimension standardised to mean 0 and standard
/// deviation 1 over the windows on the map; exact t-SNE
/// (<see cref="Tsne"/>). At most <see cref="MaxPerGroup"/> windows of each
/// label group are on the map, spread evenly over the recording.
/// </summary>
public static class WindowMap
{
    /// <summary>The most windows of one label group on a map.</summary>
    public const int MaxPerGroup = 1500;
    /// <summary>The seed whose values place the windows: the first of the model.</summary>
    public const int SeedIndex = 0;
    private const int Batch = 256;
    /// <summary>The share of the progress the features take; t-SNE the rest.</summary>
    private const double FeatureShare = 0.2;

    /// <summary>
    /// The windows of the map: of <paramref name="windows"/> those that are
    /// valid and in a group (<paramref name="groups"/>, one per window; null
    /// is left out), at most <paramref name="cap"/> of each group taken with
    /// <see cref="EvenSpacing"/>; indices into <paramref name="windows"/>, ascending.
    /// </summary>
    public static List<int> Select(IReadOnlyList<M4Window> windows, IReadOnlyList<LabelGroup?> groups, int cap = MaxPerGroup)
    {
        List<int> chosen = [];
        foreach (LabelGroup g in Enum.GetValues<LabelGroup>())
        {
            List<int> members = Enumerable.Range(0, windows.Count)
                .Where(i => windows[i].Step.Valid && groups[i] == g).ToList();
            chosen.AddRange(EvenSpacing.Take(members, cap));
        }
        chosen.Sort();
        return chosen;
    }

    /// <summary>
    /// log(1 + v) of every value, then each dimension less its mean over
    /// the rows, divided by its standard deviation over the rows (the
    /// population's, as scikit-learn's StandardScaler); a dimension with no
    /// spread becomes 0. Values below -1 are taken as -1 (log(0) would be
    /// -infinity; the model's values are never negative).
    /// </summary>
    public static double[][] Standardize(IReadOnlyList<float[]> rows)
    {
        int n = rows.Count;
        if (n == 0)
        {
            return [];
        }
        int d = rows[0].Length;
        double[][] z = new double[n][];
        for (int i = 0; i < n; i++)
        {
            if (rows[i].Length != d)
            {
                throw new ArgumentException("The rows differ in length.", nameof(rows));
            }
            z[i] = new double[d];
            for (int k = 0; k < d; k++)
            {
                z[i][k] = double.LogP1(Math.Max(-1.0, rows[i][k]));
            }
        }
        for (int k = 0; k < d; k++)
        {
            double mean = 0;
            for (int i = 0; i < n; i++)
            {
                mean += z[i][k];
            }
            mean /= n;
            double var = 0;
            for (int i = 0; i < n; i++)
            {
                double t = z[i][k] - mean;
                var += t * t;
            }
            double std = Math.Sqrt(var / n);
            for (int i = 0; i < n; i++)
            {
                z[i][k] = std > 0 ? (z[i][k] - mean) / std : 0;
            }
        }
        return z;
    }

    /// <summary>The level the second colouring divides at: the configuration's enter level, else its threshold.</summary>
    public static double Level(M4Model model) => model.Config.Enter ?? model.Config.Threshold ?? double.NaN;

    /// <summary>
    /// Computes the map of <paramref name="windows"/> (a file's windows, in
    /// order, from the runner that read <paramref name="input"/>) with the
    /// user's labels in <paramref name="marks"/>. <paramref name="progress"/>
    /// gets the fraction done; <paramref name="ct"/> stops it.
    /// </summary>
    public static WindowMapResult Compute(M4Model model, M4WindowInput input, IReadOnlyList<M4Window> windows,
                                          IReadOnlyList<Mark> marks, IProgress<double>? progress, CancellationToken ct)
    {
        LabelGroup?[] groups = WindowLabels.Groups(windows.Select(w => w.Start).ToList(), marks);
        List<int> chosen = Select(windows, groups);
        Dictionary<LabelGroup, (int, int)> counts = Enum.GetValues<LabelGroup>().ToDictionary(
            g => g,
            g => (Enumerable.Range(0, windows.Count).Count(i => windows[i].Step.Valid && groups[i] == g),
                  chosen.Count(i => groups[i] == g)));
        int mixed = Enumerable.Range(0, windows.Count).Count(i => windows[i].Step.Valid && groups[i] is null);
        int notValid = windows.Count(w => !w.Step.Valid);

        float[][] embeddings = Embeddings(model, input, chosen.Select(i => windows[i].Start).ToList(),
            new Scaled(progress, 0, FeatureShare), ct);
        double[][] z = Standardize(embeddings);
        TsneResult tsne = Tsne.Run(z, new Scaled(progress, FeatureShare, 1 - FeatureShare), ct);
        double level = Level(model);
        List<MapPoint> points = new(chosen.Count);
        for (int k = 0; k < chosen.Count; k++)
        {
            M4Window w = windows[chosen[k]];
            points.Add(new MapPoint(chosen[k], w.Start, groups[chosen[k]]!.Value, w.Step.Mean, w.Step.Mean >= level,
                                    tsne.X[k], tsne.Y[k]));
        }
        return new WindowMapResult(points, counts, mixed, notValid, level, tsne);
    }

    /// <summary>
    /// <see cref="M4Model.SeedEmbedding"/> of the first seed for the windows
    /// that start at <paramref name="starts"/> (ascending): the samples read
    /// in order, the network run on batches of them in parallel.
    /// </summary>
    public static float[][] Embeddings(M4Model model, M4WindowInput input, IReadOnlyList<long> starts,
                                       IProgress<double>? progress, CancellationToken ct)
    {
        float[][] result = new float[starts.Count][];
        float[][] buffer = new float[Batch][];
        int filled = 0, first = 0;
        input.ReadMany(starts, (i, samples) =>
        {
            buffer[filled] ??= new float[M4Model.WindowSamples];
            samples.CopyTo(buffer[filled], 0);
            filled++;
            if (filled == Batch || i == starts.Count - 1)
            {
                int offset = first;
                Parallel.For(0, filled, new ParallelOptions { CancellationToken = ct },
                    k => result[offset + k] = model.SeedEmbedding(SeedIndex, model.Mfe40(buffer[k])));
                first += filled;
                filled = 0;
                progress?.Report(first / (double)starts.Count);
            }
        }, ct);
        return result;
    }

    /// <summary>A part of the progress, reported at once on the caller's thread.</summary>
    private sealed class Scaled(IProgress<double>? progress, double offset, double share) : IProgress<double>
    {
        public void Report(double value) => progress?.Report(offset + value * share);
    }
}
