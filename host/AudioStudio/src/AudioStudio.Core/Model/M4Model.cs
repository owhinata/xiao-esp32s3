// SPDX-License-Identifier: MIT
using System.Globalization;

namespace AudioStudio.Core.Model;

/// <summary>
/// The M4 swallow detector of zaitaku-mealpace (<c>analysis/m4_infer.py</c>,
/// <c>analysis/features_np.py</c>): a weights file (<c>.npz</c>) of one to
/// three seeds of a small CNN over 40 log-mel bands, and the mel matrix of
/// its configuration's feature set beside it (<see cref="MelFileNameOf"/>).
/// The CNN is the M4 network (<see cref="BaseArch"/>) or, for a file whose
/// configuration ends in <c>arch=t4mm</c>, the experimental network of
/// <c>analysis/m4_arch.py</c> (<see cref="T4mmArch"/>). The arithmetic follows the Python
/// code: float64 up to the log-mel values, which are rounded to float32;
/// normalised in float64 and rounded to float32; the CNN in float32 (sums
/// accumulated in float64 and rounded once); the sigmoid in float64; the
/// seeds' probabilities averaged in float64. Thread-safe: every call has its
/// own buffers.
/// </summary>
public sealed class M4Model
{
    public const int SampleRate = 16000;
    /// <summary>One window: 1.0 s. The hop between windows is the form's (<see cref="M4Form"/>).</summary>
    public const int WindowSamples = 16000;
    public const int WindowMs = 1000;
    public const int FrameLength = 400;
    public const int FrameHop = 160;
    public const int Frames = 1 + (WindowSamples - FrameLength) / FrameHop;
    public const int FftSize = 512;
    public const int Bins = FftSize / 2 + 1;
    public const int Mels = 40;
    public const double Preemphasis = 0.97;
    public const double LogFloor = 1e-10;
    public const int Format = 1;
    /// <summary>The mel matrix of the set mfe40 (40 x 257, float64, 0 to 4000 Hz), looked up in the directory of the weights file.</summary>
    public const string MelFileName = "mel40_htk_0_4000.npy";

    /// <summary>The file name of a CNN set's mel matrix: <c>mel40_htk_&lt;low&gt;_4000.npy</c> (features_np.cnn_mel_path).</summary>
    public static string MelFileNameOf(string set) =>
        string.Create(CultureInfo.InvariantCulture, $"mel40_htk_{M4Config.CnnSets[set]}_4000.npy");

    private static readonly (string Name, int[] Shape)[] s_cnnShapes =
    [
        ("conv1.weight", [8, 1, 3, 3]), ("conv1.bias", [8]),
        ("conv2.weight", [16, 8, 3, 3]), ("conv2.bias", [16]),
        ("conv3.weight", [32, 16, 3, 3]), ("conv3.bias", [32]),
        ("fc.weight", [1, 32]), ("fc.bias", [1]),
    ];
    /// <summary>conv1..conv3 as base, then max-pool 2 and conv4 (32 -> 32, 3x3, ReLU); the head takes [mean, max] over time (m4_arch.shapes).</summary>
    private static readonly (string Name, int[] Shape)[] s_t4mmShapes =
    [
        ("conv1.weight", [8, 1, 3, 3]), ("conv1.bias", [8]),
        ("conv2.weight", [16, 8, 3, 3]), ("conv2.bias", [16]),
        ("conv3.weight", [32, 16, 3, 3]), ("conv3.bias", [32]),
        ("conv4.weight", [32, 32, 3, 3]), ("conv4.bias", [32]),
        ("fc.weight", [1, 64]), ("fc.bias", [1]),
    ];
    /// <summary>The M4 network: conv1..conv3, mean over time and frequency, linear.</summary>
    public const string BaseArch = "base";
    /// <summary>The experimental network of m4_arch: base's convolutions, max-pool 2, conv4, mean over frequency, [mean, max] over time, linear.</summary>
    public const string T4mmArch = "t4mm";
    /// <summary>The architectures that m4_arch names (m4_arch.ARCHS); of them this class runs base and t4mm.</summary>
    private static readonly string[] s_archs = [BaseArch, "mm", T4mmArch, "tcmm"];
    private const string ArchTag = "arch=";
    private static readonly double[] s_hamming = Hamming(FrameLength);

    private readonly double[] _mel;
    private readonly Seed[] _seeds;

    private sealed record Seed(int Id, float[][] Conv, float[][] Bias, float[] Fc, float FcBias, double[] Mean, double[] Std);

    public string Path { get; }
    public string MelPath { get; }
    /// <summary>The configuration without its <c>arch=</c> tag.</summary>
    public M4Config Config { get; }
    /// <summary>The network: <see cref="BaseArch"/> or <see cref="T4mmArch"/>.</summary>
    public string Arch { get; }
    /// <summary>The file's configuration string as it is, with the <c>arch=</c> tag when it has one.</summary>
    public string ConfigText { get; }

    private M4Model(string path, string melPath, M4Config config, string arch, string configText, double[] mel, Seed[] seeds)
    {
        Path = path;
        MelPath = melPath;
        Config = config;
        Arch = arch;
        ConfigText = configText;
        _mel = mel;
        _seeds = seeds;
    }

    /// <summary>
    /// The configuration without the architecture, and the architecture, as
    /// m4_arch.split_config: a trailing <c>" arch=NAME"</c> names a non-base
    /// architecture (base, or a name m4_arch does not know, is refused); no
    /// tag is base. Of the other architectures only t4mm is run here.
    /// </summary>
    private static (string Config, string Arch) SplitArch(string name, string text)
    {
        int space = text.LastIndexOf(' ');
        if (space < 0 || !text.AsSpan(space + 1).StartsWith(ArchTag, StringComparison.Ordinal))
        {
            return (text, BaseArch);
        }
        string arch = text[(space + 1 + ArchTag.Length)..];
        if (!s_archs.Contains(arch) || arch == BaseArch)
        {
            throw new ModelContractException($"{name}: unknown architecture in the configuration: \"{text}\"");
        }
        if (arch != T4mmArch)
        {
            throw new ModelContractException(
                $"{name}: the architecture {arch} is not supported; only {BaseArch} (no arch= tag) and {T4mmArch} are.");
        }
        return (text[..space], arch);
    }

    /// <summary>
    /// Reads the weights file and the mel matrix beside it, with the checks
    /// of <c>_check_arrays</c>: a configuration of a CNN (mfe40 or one of its
    /// variants, <see cref="M4Config.CnnSets"/>), exactly
    /// the keys it needs, each with its shape and dtype, and format 1. A
    /// configuration ending in <c>arch=t4mm</c> needs t4mm's arrays
    /// (m4_arch.check_arrays).
    /// </summary>
    public static M4Model Load(string path)
    {
        string name = System.IO.Path.GetFileName(path);
        Dictionary<string, NpyArray> a;
        try
        {
            a = Npy.ReadNpz(path);
        }
        catch (NpyFormatException e)
        {
            throw new ModelContractException(e.Message);
        }
        if (!a.TryGetValue("config", out NpyArray? configArray) || configArray.Kind != 'U' || configArray.Count != 1)
        {
            throw new ModelContractException($"{name} has no configuration string (\"config\").");
        }
        string configText = configArray.ToStrings()[0];
        (string baseText, string arch) = SplitArch(name, configText);
        M4Config config;
        try
        {
            config = M4Config.Parse(baseText);
        }
        catch (FormatException e)
        {
            throw new ModelContractException($"{name}: {e.Message}");
        }
        if (config.Kind != "cnn" || !M4Config.CnnSets.ContainsKey(config.Set))
        {
            throw new ModelContractException(
                $"{name}: only the configurations of the CNN ({string.Join(", ", M4Config.CnnSets.Keys)}) are supported, not {config.Set} / {config.Kind}.");
        }

        Dictionary<string, (int[] Shape, string Dtype)> want = new()
        {
            ["config"] = ([], "U"),
            ["format"] = ([], "i"),
        };
        foreach (int s in config.Seeds)
        {
            foreach ((string key, int[] shape) in arch == T4mmArch ? s_t4mmShapes : s_cnnShapes)
            {
                want[$"s{s}/{key}"] = (shape, "<f4");
            }
            want[$"s{s}/mean"] = ([Mels], "<f8");
            want[$"s{s}/std"] = ([Mels], "<f8");
        }
        string[] missing = want.Keys.Except(a.Keys).Order(StringComparer.Ordinal).ToArray();
        string[] extra = a.Keys.Except(want.Keys).Order(StringComparer.Ordinal).ToArray();
        if (missing.Length > 0 || extra.Length > 0)
        {
            throw new ModelContractException(
                $"{name}: the keys differ (missing: {string.Join(", ", missing)}; extra: {string.Join(", ", extra)}).");
        }
        foreach ((string key, (int[] shape, string dtype)) in want)
        {
            NpyArray v = a[key];
            if (!v.HasShape(shape))
            {
                throw new ModelContractException(
                    $"{name}: {key} has the shape ({string.Join(", ", v.Shape)}); it needs ({string.Join(", ", shape)}).");
            }
            bool ok = dtype switch
            {
                "U" => v.Kind == 'U',
                "i" => v.Kind == 'i' && v.ToInt64()[0] == Format,
                _ => v.Descr == dtype,
            };
            if (!ok)
            {
                throw new ModelContractException($"{name}: {key} is of {v.Descr}" +
                    (dtype == "i" && v.Kind == 'i' ? $" with the value {v.ToInt64()[0]}; it needs format {Format}." : $"; it needs {dtype}."));
            }
        }

        string melName = MelFileNameOf(config.Set);
        string melPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!, melName);
        double[] mel;
        try
        {
            NpyArray m = Npy.ReadFile(melPath);
            if (!m.HasShape(Mels, Bins) || m.Descr != "<f8")
            {
                throw new ModelContractException(
                    $"{melName} is of {m.Descr} ({string.Join(", ", m.Shape)}); it needs <f8 ({Mels}, {Bins}).");
            }
            mel = m.ToFloat64();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new ModelContractException($"The mel matrix {melName} beside {name} cannot be read: {e.Message}");
        }
        catch (NpyFormatException e)
        {
            throw new ModelContractException(e.Message);
        }

        int convs = arch == T4mmArch ? 4 : 3;
        Seed[] seeds = config.Seeds.Select(s => new Seed(
            s,
            Enumerable.Range(1, convs).Select(k => a[$"s{s}/conv{k}.weight"].ToFloat32()).ToArray(),
            Enumerable.Range(1, convs).Select(k => a[$"s{s}/conv{k}.bias"].ToFloat32()).ToArray(),
            a[$"s{s}/fc.weight"].ToFloat32(),
            a[$"s{s}/fc.bias"].ToFloat32()[0],
            a[$"s{s}/mean"].ToFloat64(),
            a[$"s{s}/std"].ToFloat64())).ToArray();
        return new M4Model(path, melPath, config, arch, configText, mel, seeds);
    }

    /// <summary>The frequency of the FFT bin where the mel band's weight is largest (its peak), in Hz.</summary>
    public double BandPeakHz(int band)
    {
        int best = 0;
        for (int k = 1; k < Bins; k++)
        {
            if (_mel[band * Bins + k] > _mel[band * Bins + best])
            {
                best = k;
            }
        }
        return best * (double)SampleRate / FftSize;
    }

    /// <summary>The seeds of the ensemble, in the configuration's order.</summary>
    public IReadOnlyList<int> Seeds => Config.Seeds;

    // ---- features (features_np.mfe40, features_np.mfe for the variants) ----

    /// <summary>numpy's symmetric Hamming window: 0.54 + 0.46 cos(pi n / (M - 1)), n = 1 - M, 3 - M, ..., M - 1.</summary>
    private static double[] Hamming(int m)
    {
        double[] w = new double[m];
        for (int i = 0; i < m; i++)
        {
            double n = 1 - m + 2 * i;
            w[i] = 0.54 + 0.46 * Math.Cos(Math.PI * n / (m - 1));
        }
        return w;
    }

    /// <summary>The 98 x 40 log-mel values of one window of 16-bit samples (each divided by 32768).</summary>
    public float[] Mfe40(ReadOnlySpan<short> samples)
    {
        double[] x = new double[Math.Min(samples.Length, WindowSamples)];
        for (int i = 0; i < x.Length; i++)
        {
            x[i] = samples[i] / 32768.0;
        }
        return Mfe40(x);
    }

    /// <summary>The 98 x 40 log-mel values of one window of float32 samples (widened to float64, as numpy does).</summary>
    public float[] Mfe40(ReadOnlySpan<float> samples)
    {
        double[] x = new double[Math.Min(samples.Length, WindowSamples)];
        for (int i = 0; i < x.Length; i++)
        {
            x[i] = samples[i];
        }
        return Mfe40(x);
    }

    /// <summary>
    /// The 98 x 40 log-mel values (frame-major) of one window: pre-emphasis
    /// 0.97 over the whole window, frames of 400 every 160 samples, the
    /// symmetric Hamming window, |rfft(512)|^2 / 512, the mel matrix,
    /// log(x + 1e-10), rounded to float32. All zeros for fewer than 16000
    /// samples, as features_np.mfe40. The mel matrix is the one of the
    /// configuration's set (features_np.mfe), so a variant's bands start at
    /// its lower edge.
    /// </summary>
    public float[] Mfe40(ReadOnlySpan<double> samples)
    {
        float[] result = new float[Frames * Mels];
        if (samples.Length < WindowSamples)
        {
            return result;
        }
        double[] y = new double[WindowSamples];
        y[0] = samples[0];
        for (int i = 1; i < WindowSamples; i++)
        {
            y[i] = samples[i] - Preemphasis * samples[i - 1];
        }
        double[] re = new double[FftSize], im = new double[FftSize], power = new double[Bins];
        for (int f = 0; f < Frames; f++)
        {
            Array.Clear(re);
            Array.Clear(im);
            int start = f * FrameHop;
            for (int i = 0; i < FrameLength; i++)
            {
                re[i] = y[start + i] * s_hamming[i];
            }
            Fft512.Transform(re, im);
            for (int k = 0; k < Bins; k++)
            {
                power[k] = (re[k] * re[k] + im[k] * im[k]) / FftSize;
            }
            for (int m = 0; m < Mels; m++)
            {
                double sum = 0;
                int row = m * Bins;
                for (int k = 0; k < Bins; k++)
                {
                    sum += power[k] * _mel[row + k];
                }
                result[f * Mels + m] = (float)Math.Log(sum + LogFloor);
            }
        }
        return result;
    }

    // ---- the CNN (features_np.cnn_forward, m4_arch.forward) and the ensemble (m4_infer.model_prob) -----

    /// <summary>The ensemble's probability for one window's log-mel values: the mean of the seeds' probabilities.</summary>
    public double Probability(float[] mfe)
    {
        if (_seeds.Length == 1)
        {
            return SeedProbability(0, mfe);
        }
        double sum = 0;
        for (int i = 0; i < _seeds.Length; i++)
        {
            sum += SeedProbability(i, mfe);
        }
        return sum / _seeds.Length;
    }

    /// <summary>The probability of one seed (by its index in <see cref="Seeds"/>).</summary>
    public double SeedProbability(int index, float[] mfe) => HeadProbability(index, SeedEmbedding(index, mfe));

    /// <summary>The per-band mean of the normalisation of one seed (by its index in <see cref="Seeds"/>), 40 values.</summary>
    public IReadOnlyList<double> SeedMean(int index) => _seeds[index].Mean;

    /// <summary>The per-band standard deviation of the normalisation of one seed, 40 values.</summary>
    public IReadOnlyList<double> SeedStd(int index) => _seeds[index].Std;

    /// <summary>
    /// The 98 x 40 values (frame-major) the network of one seed receives:
    /// each log-mel value less the seed's band mean, divided by its band
    /// standard deviation, in float64 and rounded to float32.
    /// </summary>
    public float[] Normalized(int index, float[] mfe)
    {
        if (mfe.Length != Frames * Mels)
        {
            throw new ArgumentException($"{mfe.Length} log-mel values; the model takes {Frames} x {Mels}.");
        }
        Seed s = _seeds[index];
        float[] x = new float[Frames * Mels];
        for (int f = 0; f < Frames; f++)
        {
            for (int m = 0; m < Mels; m++)
            {
                x[f * Mels + m] = (float)((mfe[f * Mels + m] - s.Mean[m]) / s.Std[m]);
            }
        }
        return x;
    }

    /// <summary>The length of <see cref="SeedEmbedding"/>: 32 for base, 64 for t4mm.</summary>
    public int EmbeddingLength => _seeds[0].Fc.Length;

    /// <summary>
    /// The values one seed's final linear layer takes for a window's log-mel
    /// values (float32, all at least 0: they come after a ReLU). base: the
    /// 32 channel means of conv3 over time and frequency. t4mm: per channel
    /// of conv4 the mean over frequency, then the mean over time (the first
    /// 32 values) and the maximum over time (the next 32), as m4_arch's
    /// <c>g</c>. <see cref="HeadProbability"/> of it is <see cref="SeedProbability"/>.
    /// </summary>
    public float[] SeedEmbedding(int index, float[] mfe)
    {
        Seed s = _seeds[index];
        float[] x = Normalized(index, mfe);
        int h = Frames, w = Mels, c = 1;
        int[] channels = [8, 16, 32];
        for (int layer = 0; layer < 3; layer++)
        {
            x = Conv3x3Relu(x, c, h, w, s.Conv[layer], s.Bias[layer], channels[layer]);
            c = channels[layer];
            if (layer < 2)
            {
                x = MaxPool2(x, c, h, w);
                h /= 2;
                w /= 2;
            }
        }
        if (s.Conv.Length == 4)
        {
            return T4mmEmbedding(s, x, c, h, w);
        }
        float[] g = new float[c];
        for (int ch = 0; ch < c; ch++)
        {
            double sum = 0;
            int plane = ch * h * w;
            for (int i = 0; i < h * w; i++)
            {
                sum += x[plane + i];
            }
            g[ch] = (float)sum / (h * w);
        }
        return g;
    }

    /// <summary>
    /// The final linear layer and the sigmoid of one seed on the values of
    /// <see cref="SeedEmbedding"/>: the products summed in float64 (for t4mm
    /// a channel's mean and maximum together), rounded to float32 with the
    /// bias, the sigmoid in float64.
    /// </summary>
    public double HeadProbability(int index, float[] embedding)
    {
        Seed s = _seeds[index];
        if (embedding.Length != s.Fc.Length)
        {
            throw new ArgumentException($"{embedding.Length} values; the final layer takes {s.Fc.Length}.");
        }
        double dot = 0;
        if (s.Conv.Length == 4)
        {
            int c = s.Fc.Length / 2;
            for (int ch = 0; ch < c; ch++)
            {
                dot += (double)embedding[ch] * s.Fc[ch] + (double)embedding[c + ch] * s.Fc[c + ch];
            }
        }
        else
        {
            for (int ch = 0; ch < s.Fc.Length; ch++)
            {
                dot += (double)embedding[ch] * s.Fc[ch];
            }
        }
        float z = (float)dot + s.FcBias;
        return 1.0 / (1.0 + Math.Exp(-(double)z));
    }

    /// <summary>
    /// t4mm after conv3 (m4_arch.forward): max-pool 2, conv4 with ReLU, the
    /// mean over frequency (float32), then per channel the mean and the max
    /// over time: [means, maxima]. Sums in float64, each mean rounded to
    /// float32 as the base head's.
    /// </summary>
    private static float[] T4mmEmbedding(Seed s, float[] x, int c, int h, int w)
    {
        x = MaxPool2(x, c, h, w);
        h /= 2;
        w /= 2;
        x = Conv3x3Relu(x, c, h, w, s.Conv[3], s.Bias[3], c);
        float[] g = new float[2 * c];
        for (int ch = 0; ch < c; ch++)
        {
            double sumT = 0;
            float max = float.NegativeInfinity;
            for (int r = 0; r < h; r++)
            {
                double sum = 0;
                int row = (ch * h + r) * w;
                for (int col = 0; col < w; col++)
                {
                    sum += x[row + col];
                }
                float meanF = (float)sum / w;
                sumT += meanF;
                max = Math.Max(max, meanF);
            }
            g[ch] = (float)sumT / h;
            g[c + ch] = max;
        }
        return g;
    }

    /// <summary>
    /// 3 x 3 cross-correlation with a padding of 1, bias, ReLU. x and the
    /// result are [channel][row][column]. Each output sums its products in
    /// the order of the weights (input channel, row, column) in float64 and
    /// is rounded to float32 once before the bias is added.
    /// </summary>
    private static float[] Conv3x3Relu(float[] x, int ci, int h, int w, float[] weight, float[] bias, int co)
    {
        int pw = w + 2, plane = (h + 2) * pw;
        double[] padded = new double[ci * plane];
        for (int i = 0; i < ci; i++)
        {
            for (int r = 0; r < h; r++)
            {
                for (int col = 0; col < w; col++)
                {
                    padded[i * plane + (r + 1) * pw + col + 1] = x[(i * h + r) * w + col];
                }
            }
        }
        float[] y = new float[co * h * w];
        double[] acc = new double[h * w];
        for (int o = 0; o < co; o++)
        {
            Array.Clear(acc);
            for (int i = 0; i < ci; i++)
            {
                for (int dr = 0; dr < 3; dr++)
                {
                    for (int dc = 0; dc < 3; dc++)
                    {
                        double k = weight[((o * ci + i) * 3 + dr) * 3 + dc];
                        int origin = i * plane + dr * pw + dc;
                        for (int r = 0; r < h; r++)
                        {
                            ReadOnlySpan<double> src = padded.AsSpan(origin + r * pw, w);
                            Span<double> dst = acc.AsSpan(r * w, w);
                            for (int col = 0; col < dst.Length; col++)
                            {
                                dst[col] += k * src[col];
                            }
                        }
                    }
                }
            }
            for (int n = 0; n < acc.Length; n++)
            {
                float v = (float)acc[n] + bias[o];
                y[o * acc.Length + n] = v > 0 ? v : 0f;
            }
        }
        return y;
    }

    /// <summary>2 x 2 max pooling; an odd last row or column is dropped.</summary>
    private static float[] MaxPool2(float[] x, int c, int h, int w)
    {
        int h2 = h / 2, w2 = w / 2;
        float[] y = new float[c * h2 * w2];
        for (int ch = 0; ch < c; ch++)
        {
            for (int r = 0; r < h2; r++)
            {
                for (int col = 0; col < w2; col++)
                {
                    int i = (ch * h + 2 * r) * w + 2 * col;
                    y[(ch * h2 + r) * w2 + col] = Math.Max(Math.Max(x[i], x[i + 1]), Math.Max(x[i + w], x[i + w + 1]));
                }
            }
        }
        return y;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{System.IO.Path.GetFileName(Path)}: {ConfigText}");

    /// <summary>A radix-2 complex FFT of 512 points in float64, with exact-as-possible twiddles.</summary>
    private static class Fft512
    {
        private static readonly int[] s_reversed = Reversed();
        private static readonly double[] s_cos = new double[FftSize / 2], s_sin = new double[FftSize / 2];

        static Fft512()
        {
            for (int i = 0; i < FftSize / 2; i++)
            {
                double angle = -2 * Math.PI * i / FftSize;
                s_cos[i] = Math.Cos(angle);
                s_sin[i] = Math.Sin(angle);
            }
        }

        private static int[] Reversed()
        {
            int bits = int.TrailingZeroCount(FftSize);
            int[] r = new int[FftSize];
            for (int i = 0; i < FftSize; i++)
            {
                int v = 0;
                for (int b = 0; b < bits; b++)
                {
                    v |= (i >> b & 1) << (bits - 1 - b);
                }
                r[i] = v;
            }
            return r;
        }

        public static void Transform(double[] re, double[] im)
        {
            for (int i = 0; i < FftSize; i++)
            {
                int j = s_reversed[i];
                if (j > i)
                {
                    (re[i], re[j]) = (re[j], re[i]);
                    (im[i], im[j]) = (im[j], im[i]);
                }
            }
            for (int half = 1; half < FftSize; half <<= 1)
            {
                int step = FftSize / (half * 2);
                for (int start = 0; start < FftSize; start += half * 2)
                {
                    for (int k = 0; k < half; k++)
                    {
                        double c = s_cos[k * step], s = s_sin[k * step];
                        int a = start + k, b = a + half;
                        double tr = re[b] * c - im[b] * s;
                        double ti = re[b] * s + im[b] * c;
                        re[b] = re[a] - tr;
                        im[b] = im[a] - ti;
                        re[a] += tr;
                        im[a] += ti;
                    }
                }
            }
        }
    }
}

/// <summary>The result of one window of the M4 detector.</summary>
/// <param name="K">The window's number: it starts <c>K</c> hops of its form after the start of its stretch.</param>
/// <param name="Probability">The ensemble's probability of this window; NaN for a window that was not valid (not computed).</param>
/// <param name="Mean">
/// What the thresholds saw: the causal mean of the form's last windows
/// (<see cref="CausalMean"/>), the window's own probability when the form
/// takes one window; NaN for a window that was not valid.
/// </param>
/// <param name="Valid">False when samples of the window were lost.</param>
/// <param name="Positive">The post-processing's output: a window of a swallow indication.</param>
/// <param name="Led">The device's LED for this window: 1 yellow (running), 2 green (swallow indication).</param>
public readonly record struct M4Step(long K, double Probability, double Mean, bool Valid, bool Positive, int Led);

/// <summary>
/// The M4 detector one window at a time, as <c>Detector.step</c> of
/// zaitaku-mealpace's <c>analysis/m4_infer.py</c> with the form's
/// <c>hop_s</c>, <c>mean_n</c> and <c>led_hold_ms</c>: window k starts at
/// k hops; its probability goes through <see cref="CausalMean"/> (the
/// form's windows) and the mean through <see cref="PostStepper"/> (with the
/// configuration's enter, exit, cap and refractory period, at t = k x the
/// hop in seconds; or the threshold when the configuration has no
/// post-processing) and <see cref="LedStepper"/> (at k x the hop in ms,
/// with the form's green hold). A window that is not valid is not computed
/// and is negative.
/// <para>
/// The device steps every window; here a window can be not valid (lost
/// samples). Such a window has no probability to add to the mean, and the
/// windows before it are not the last ones before the next valid window, so
/// the mean starts afresh after it, as at the start of a stretch. A form
/// that takes one window has no mean to start, so its results are those of
/// the window's own probability.
/// </para>
/// </summary>
public sealed class M4Detector
{
    private readonly M4Model _model;
    private readonly M4Form _form;
    private readonly PostStepper? _post;
    private readonly CausalMean? _mean;
    private readonly LedStepper _led;

    /// <param name="form">The hop, mean and hold; null: <see cref="M4Form.H250"/>.</param>
    /// <param name="firstWindow">The number of the first window stepped (the windows before it are not seen).</param>
    public M4Detector(M4Model model, M4Form? form = null, long firstWindow = 0)
    {
        _model = model;
        _form = form ?? M4Form.H250;
        M4Config c = model.Config;
        _post = c.Post == "none" ? null : new PostStepper(c.Enter!.Value, c.Exit!.Value, c.CapSeconds, c.RefractorySeconds, _form.HopSeconds);
        _mean = _form.MeanWindows > 1 ? new CausalMean(_form.MeanWindows) : null;
        _led = new LedStepper(_form.GreenHoldMs);
        Next = firstWindow;
    }

    /// <summary>The number of the next window.</summary>
    public long Next { get; private set; }

    /// <summary>Steps one window of 16000 samples in -1..1 (16-bit samples divided by 32768).</summary>
    public M4Step Step(ReadOnlySpan<float> window, bool valid = true)
    {
        if (window.Length != M4Model.WindowSamples)
        {
            throw new ArgumentException($"A window of {window.Length} samples; the model takes {M4Model.WindowSamples}.");
        }
        return Advance(valid ? _model.Probability(_model.Mfe40(window)) : double.NaN, valid);
    }

    /// <summary>Steps a window that is not valid, without its samples.</summary>
    public M4Step StepInvalid() => Advance(double.NaN, false);

    /// <summary>Steps a window whose probability was computed elsewhere (NaN when not valid).</summary>
    internal M4Step Advance(double p, bool valid)
    {
        long k = Next;
        double mean = p;
        if (_mean is not null)
        {
            if (valid)
            {
                mean = _mean.Step(p);
            }
            else
            {
                _mean.Reset();
            }
        }
        bool positive = _post is null
            ? valid && mean >= _model.Config.Threshold!.Value
            : _post.Step(mean, valid, k * _form.HopSeconds);
        int led = _led.Step(k * _form.HopMs, positive);
        Next = k + 1;
        return new M4Step(k, p, mean, valid, positive, led);
    }
}
