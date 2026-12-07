// SPDX-License-Identifier: MIT
using System.Globalization;
using AudioStudio.Core.Audio;
using AudioStudio.Core.Inspect;
using AudioStudio.Core.Marks;
using AudioStudio.Core.Model;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace AudioStudio.Core.Tests;

/// <summary>
/// The window inspector's computations: the values before the model's final
/// layer against its Python code (Fixtures/m4_embedding.npz), the detector's
/// input of a file's windows, the label groups, the choice of windows, the
/// standardisation, t-SNE and the colour scales. All signals are synthetic.
/// </summary>
public sealed class InspectTests(ITestOutputHelper output)
{
    private const double ProbabilityTolerance = 1e-5;

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "Fixtures", name);
    private static string ModelFile(string name) => Path.Combine(AppContext.BaseDirectory, "models", name);

    private static readonly Lazy<M4Model> s_base = new(() => M4Model.Load(ModelFile("m4-0038.npz")));
    private static readonly Lazy<M4Model> s_t4mm = new(() => M4Model.Load(ModelFile("m4-t4mm-4.npz")));

    private void Report(string what, double value) =>
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{what}: {value:E3}"));

    // ---- the values before the final layer --------------------------------

    [Theory]
    [InlineData("base")]
    [InlineData("t4mm")]
    public void The_embedding_of_seed_0_gives_the_values_of_the_Python_code(string arch)
    {
        M4Model model = arch == "base" ? s_base.Value : s_t4mm.Value;
        Dictionary<string, NpyArray> f = Npy.ReadNpz(Fixture("m4_embedding.npz"));
        Dictionary<string, NpyArray> w = Npy.ReadNpz(Fixture("m4_windows.npz"));
        float[] mfe = w["mfe40"].ToFloat32();
        float[] normalized = (f.TryGetValue($"{arch}_normalized", out NpyArray? z) ? z : f["normalized"]).ToFloat32();
        float[] embedding = f[$"{arch}_embedding"].ToFloat32();
        double[] prob = f[$"{arch}_prob"].ToFloat64();
        int n = prob.Length, size = M4Model.Frames * M4Model.Mels, d = model.EmbeddingLength;
        d.Should().Be(arch == "base" ? 32 : 64);
        double worstZ = 0, worstG = 0, worstP = 0;
        for (int k = 0; k < n; k++)
        {
            float[] m = mfe.AsSpan(k * size, size).ToArray();
            float[] zc = model.Normalized(0, m);
            for (int i = 0; i < size; i++)
            {
                worstZ = Math.Max(worstZ, Math.Abs(zc[i] - normalized[k * size + i]));
            }
            float[] g = model.SeedEmbedding(0, m);
            g.Should().HaveCount(d);
            g.Should().OnlyContain(v => v >= 0, "the values come after a ReLU");
            for (int i = 0; i < d; i++)
            {
                double py = embedding[k * d + i];
                worstG = Math.Max(worstG, Math.Abs(g[i] - py) / Math.Max(1, Math.Abs(py)));
            }
            double p = model.HeadProbability(0, g);
            p.Should().Be(model.SeedProbability(0, m), "the final layer of the embedding is the seed's probability");
            worstP = Math.Max(worstP, Math.Abs(p - prob[k]));
        }
        Report($"{arch} normalised values, largest difference", worstZ);
        Report($"{arch} embedding, largest difference relative to max(1, |value|)", worstG);
        Report($"{arch} probability of seed 0, largest difference", worstP);
        worstZ.Should().Be(0, "the normalisation is the same arithmetic");
        worstG.Should().BeLessThanOrEqualTo(ProbabilityTolerance);
        worstP.Should().BeLessThanOrEqualTo(ProbabilityTolerance);
    }

    // ---- the detector's input of a file's windows ---------------------------

    public static TheoryData<string, bool> Forms() => new()
    {
        { "h250", true }, { "h100m3", true }, { "h250", false },
    };

    [Theory]
    [MemberData(nameof(Forms))]
    public async Task The_input_of_a_window_is_what_the_detector_ran_on(string formName, bool spike)
    {
        M4Form form = M4Form.ByName(formName)!;
        short[] signal = Npy.ReadNpz(Fixture("m4_mains_spike.npz"))["signal"].ToInt16();
        FileSource file = new("spike.wav", 16000, signal);
        M4Runner runner = new(s_base.Value, spike ? 50.0 : null, form);
        runner.FileInput.Should().BeNull("the file has not been run yet");
        await runner.AnalyzeAsync(file, null, CancellationToken.None);
        M4WindowInput input = runner.FileInput!;
        input.SpikeFilterMainsHz.Should().Be(spike ? 50.0 : null);
        List<M4Window> windows = runner.History.All();
        windows.Should().HaveCount((signal.Length - M4Model.WindowSamples) / form.HopSamples + 1);

        // One at a time, from the windows' own checkpoints.
        foreach (M4Window w in windows.Where((_, i) => i % 23 == 0 || i == windows.Count - 1))
        {
            Probability(input.Read(w.Start)).Should().Be(w.Step.Probability, $"window {w.Step.K}");
        }
        // Many in one run, and a sparse choice that skips checkpoints.
        foreach (List<M4Window> chosen in new[] { windows, windows.Where((_, i) => i % 37 == 3).ToList() })
        {
            double[] p = new double[chosen.Count];
            input.ReadMany(chosen.Select(w => w.Start).ToList(), (i, samples) => p[i] = Probability(samples));
            p.Should().Equal(chosen.Select(w => w.Step.Probability), "every window's input is the one the runner read");
        }
        if (!spike)
        {
            float[] raw = new float[M4Model.WindowSamples];
            file.Read(windows[3].Start, raw);
            input.Read(windows[3].Start).Should().Equal(raw);
        }
        Action backwards = () => input.ReadMany([windows[2].Start, windows[1].Start], (_, _) => { });
        if (spike)
        {
            backwards.Should().Throw<ArgumentException>();
        }

        double Probability(float[] samples) => s_base.Value.Probability(s_base.Value.Mfe40(samples));
    }

    [Fact]
    public void The_window_drawn_at_a_time_is_found()
    {
        M4History history = new();
        foreach (M4Form form in new[] { M4Form.H250 })
        {
            for (int k = 0; k < 5; k++)
            {
                history.Add(new M4Window(k * form.HopSamples, new M4Step(k, 0.5, 0.5, true, false, 1), false, false, form));
            }
        }
        // Window k is drawn over start + 6000 .. start + 10000.
        history.DrawnAt(5999).Should().BeNull();
        history.DrawnAt(6000)!.Step.K.Should().Be(0);
        history.DrawnAt(9999)!.Step.K.Should().Be(0);
        history.DrawnAt(10000)!.Step.K.Should().Be(1);
        history.DrawnAt(4 * 4000 + 9999)!.Step.K.Should().Be(4);
        history.DrawnAt(4 * 4000 + 10000).Should().BeNull();
        history.All().Should().HaveCount(5);

        M4History h100 = new();
        for (int k = 0; k < 3; k++)
        {
            h100.Add(new M4Window(k * 1600, new M4Step(k, 0.5, 0.5, true, false, 1), false, false, M4Form.H100m3));
        }
        // Drawn over start + 7200 .. start + 8800.
        h100.DrawnAt(7199).Should().BeNull();
        h100.DrawnAt(7200 + 1600)!.Step.K.Should().Be(1);
    }

    // ---- labels and the choice of windows -----------------------------------

    [Fact]
    public void A_window_takes_the_group_of_the_labels_inside_it()
    {
        List<Mark> marks =
        [
            new(0, MarkKind.Setup, Text: "model=m4.npz spike_filter=off mains=50 form=h250"),
            new(20000, MarkKind.Swallow),
            new(21000, MarkKind.Swallow),
            new(40000, MarkKind.Indication, 0.9),
            new(100000, MarkKind.Indication, 0.9),
            new(110000, MarkKind.False),
            new(140000, MarkKind.Other, Text: "talk"),
            new(150000, MarkKind.Swallow),
        ];
        long[] starts = [0, 4000, 5000, 20000, 20001, 40000, 90000, 100001, 124001, 134001, 140001];
        LabelGroup?[] groups = WindowLabels.Groups(starts, marks);
        groups.Should().Equal(
            LabelGroup.None,      // 0..16000: the setup row is not a label
            LabelGroup.None,      // 4000..20000: the end is not in the window
            LabelGroup.Swallow,   // 5000..21000 holds 20000
            LabelGroup.Swallow,   // the start is in the window
            LabelGroup.Swallow,   // 21000 is
            LabelGroup.Swallow,   // an indication not labelled false is a swallow
            LabelGroup.False,     // the indication at 100000 is labelled false
            LabelGroup.None,      // the false label itself (110000) is not a time of its own
            LabelGroup.Other,     // 124001..140001 holds 140000
            null,                 // 140000 (O) and 150000 (S): left out
            LabelGroup.Swallow);
        WindowLabels.Inside(40000, marks).Select(m => m.Kind).Should().Equal(MarkKind.Indication);
        WindowLabels.Inside(100001, marks).Select(m => m.Sample).Should().Equal(110000);
    }

    [Fact]
    public void Even_spacing_takes_the_first_and_the_last_and_keeps_the_cap()
    {
        int[] ten = Enumerable.Range(0, 10).ToArray();
        EvenSpacing.Take(ten, 4).Should().Equal(0, 3, 6, 9);
        EvenSpacing.Take(ten, 10).Should().Equal(ten);
        EvenSpacing.Take(ten, 50).Should().Equal(ten);
        EvenSpacing.Take(ten, 1).Should().Equal(0);
        EvenSpacing.Take(ten, 0).Should().BeEmpty();
        List<int> many = EvenSpacing.Take(Enumerable.Range(0, 4801).ToList(), WindowMap.MaxPerGroup);
        many.Should().HaveCount(WindowMap.MaxPerGroup).And.BeInAscendingOrder().And.OnlyHaveUniqueItems();
        many[0].Should().Be(0);
        many[^1].Should().Be(4800);
        int[] gaps = many.Zip(many.Skip(1), (a, b) => b - a).Distinct().ToArray();
        gaps.Should().OnlyContain(g => g == 3 || g == 4, "the spacing is even to within one item");
    }

    [Fact]
    public void The_map_takes_at_most_the_cap_of_each_group_and_leaves_out_mixed_and_invalid_windows()
    {
        List<M4Window> windows = [];
        List<LabelGroup?> groups = [];
        for (int k = 0; k < 40; k++)
        {
            bool valid = k != 7;
            windows.Add(new M4Window(k * 4000, new M4Step(k, 0.5, 0.5, valid, false, 1), false, false, M4Form.H250));
            groups.Add(k switch { < 20 => LabelGroup.None, < 25 => LabelGroup.Swallow, 25 => null, < 30 => LabelGroup.Other, _ => LabelGroup.False });
        }
        List<int> chosen = WindowMap.Select(windows, groups, cap: 4);
        chosen.Should().BeInAscendingOrder();
        chosen.Should().NotContain(7).And.NotContain(25);
        chosen.Count(i => groups[i] == LabelGroup.None).Should().Be(4);
        chosen.Count(i => groups[i] == LabelGroup.Swallow).Should().Be(4);
        chosen.Count(i => groups[i] == LabelGroup.Other).Should().Be(4);
        chosen.Count(i => groups[i] == LabelGroup.False).Should().Be(4);
        WindowMap.Select(windows, groups).Should().HaveCount(38, "all valid windows that are in one group");
    }

    [Fact]
    public void Standardisation_takes_log1p_and_scales_each_dimension()
    {
        float[][] rows = [[0f, 1f, 5f], [(float)(Math.E - 1), 1f, 5f], [(float)(Math.E * Math.E - 1), 1f, 7f]];
        double[][] z = WindowMap.Standardize(rows);
        // Column 0: log1p gives 0, 1, 2: mean 1, population std sqrt(2/3).
        double s = Math.Sqrt(2.0 / 3);
        z.Select(r => r[0]).Should().Equal(new[] { -1 / s, 0, 1 / s }, (a, b) => Math.Abs(a - b) < 1e-6);
        z.Select(r => r[1]).Should().Equal(0, 0, 0);
        for (int k = 0; k < 3; k++)
        {
            double mean = z.Average(r => r[k]);
            mean.Should().BeApproximately(0, 1e-12);
            if (k != 1)
            {
                Math.Sqrt(z.Average(r => (r[k] - mean) * (r[k] - mean))).Should().BeApproximately(1, 1e-12);
            }
        }
        WindowMap.Standardize([]).Should().BeEmpty();
    }

    // ---- the colour scales ----------------------------------------------------

    [Fact]
    public void The_colour_scales_are_fixed_by_the_model()
    {
        M4Model model = s_base.Value;
        HeatScale.Normalized.Should().Be((-3.0, 3.0));
        (double min, double max) = HeatScale.LogMel(model);
        IReadOnlyList<double> mean = model.SeedMean(0), std = model.SeedStd(0);
        min.Should().Be(Enumerable.Range(0, M4Model.Mels).Min(b => mean[b] - 3 * std[b]));
        max.Should().Be(Enumerable.Range(0, M4Model.Mels).Max(b => mean[b] + 3 * std[b]));
        min.Should().BeLessThan(max);
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"m4-0038 log-mel scale: {min:F2} to {max:F2}"));
        HeatScale.Fraction(-5, -3, 3).Should().Be(0);
        HeatScale.Fraction(0, -3, 3).Should().Be(0.5);
        HeatScale.Fraction(9, -3, 3).Should().Be(1);
        HeatScale.Fraction(double.NaN, -3, 3).Should().Be(0);

        Viridis.At(0).Should().Be(((byte)0x44, (byte)0x01, (byte)0x54));
        Viridis.At(1).Should().Be(((byte)0xFD, (byte)0xE7, (byte)0x25));
        Viridis.At(0.5).Should().Be(((byte)0x21, (byte)0x91, (byte)0x8C));
        Viridis.At(2).Should().Be(Viridis.At(1));
        uint[] table = Viridis.Table();
        table.Should().HaveCount(256);
        table[0].Should().Be(0xFF440154u);
        table[255].Should().Be(0xFFFDE725u);
        // Perceptually ordered: the luminance grows along the map.
        double[] luma = table.Select(c => 0.2126 * (c >> 16 & 0xFF) + 0.7152 * (c >> 8 & 0xFF) + 0.0722 * (c & 0xFF)).ToArray();
        luma.Zip(luma.Skip(1), (a, b) => b - a).Should().OnlyContain(dl => dl > -1);
    }

    [Fact]
    public async Task The_map_of_a_file_places_its_windows_with_their_groups_and_outputs()
    {
        short[] signal = Npy.ReadNpz(Fixture("m4_stream.npz"))["signal"].ToInt16();
        FileSource file = new("stream.wav", 16000, signal);
        M4Runner runner = new(s_t4mm.Value, 50.0, M4Form.H100m3);
        await runner.AnalyzeAsync(file, null, CancellationToken.None);
        List<M4Window> windows = runner.History.All();
        List<Mark> marks =
        [
            new(0, MarkKind.Setup, Text: "model=m4-t4mm-4.npz spike_filter=on mains=50 form=h100m3"),
            new(2 * 16000 + 8000, MarkKind.Swallow),
            new(9 * 16000 + 8000, MarkKind.Indication, 0.9),
            new(14 * 16000 + 4000, MarkKind.Indication, 0.9),
            new(14 * 16000 + 8000, MarkKind.Other),
            new(14 * 16000 + 12000, MarkKind.False),
            new(24 * 16000 + 8000, MarkKind.False),
        ];
        double last = 0;
        WindowMapResult map = WindowMap.Compute(runner.Model, runner.FileInput!, windows, marks, new Progress(p => last = p), CancellationToken.None);
        last.Should().Be(1);
        LabelGroup?[] groups = WindowLabels.Groups(windows.Select(w => w.Start).ToList(), marks);
        map.Points.Should().HaveCount(windows.Count - groups.Count(g => g is null));
        map.Mixed.Should().Be(groups.Count(g => g is null)).And.BeGreaterThan(0);
        map.NotValid.Should().Be(0);
        map.Level.Should().Be(runner.Model.Config.Enter);
        map.Groups[LabelGroup.Swallow].Should().Be((10, 10), "a window of 1.0 s every 0.1 s holds a label ten times");
        map.Groups[LabelGroup.False].OnMap.Should().BeGreaterThan(0);
        foreach (MapPoint p in map.Points)
        {
            M4Window w = windows[p.Window];
            p.Start.Should().Be(w.Start);
            p.Group.Should().Be(groups[p.Window]!.Value);
            p.Output.Should().Be(w.Step.Mean);
            p.AtOrAboveLevel.Should().Be(w.Step.Mean >= map.Level);
            double.IsFinite(p.X).Should().BeTrue();
        }
        WindowMapResult again = WindowMap.Compute(runner.Model, runner.FileInput!, windows, marks, null, CancellationToken.None);
        again.Points.Should().Equal(map.Points, "the map is deterministic");
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"{map.Points.Count} windows on the map, KL {map.Tsne.InitialKlDivergence:F3} -> {map.Tsne.KlDivergence:F3}"));
    }

    // ---- t-SNE ------------------------------------------------------------------

    /// <summary>Points in <paramref name="dims"/> dimensions around <paramref name="clusters"/> centres 10 apart, unit noise; a fixed seed.</summary>
    private static (List<double[]> Points, int[] Labels) Clusters(int clusters, int perCluster, int dims, int seed)
    {
        Random rng = new(seed);
        double Normal() => Math.Sqrt(-2 * Math.Log(1 - rng.NextDouble())) * Math.Cos(2 * Math.PI * rng.NextDouble());
        List<double[]> points = [];
        List<int> labels = [];
        for (int c = 0; c < clusters; c++)
        {
            double[] centre = Enumerable.Range(0, dims).Select(_ => 10 * Normal()).ToArray();
            for (int i = 0; i < perCluster; i++)
            {
                points.Add(centre.Select(v => v + Normal()).ToArray());
                labels.Add(c);
            }
        }
        return (points, labels.ToArray());
    }

    [Fact]
    public void Tsne_keeps_separate_clusters_apart_and_lowers_the_divergence()
    {
        (List<double[]> points, int[] labels) = Clusters(3, 50, 10, 5);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        TsneResult r = Tsne.Run(points);
        double seconds = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalSeconds;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"150 points: perplexity {r.Perplexity:F2}, {r.Iterations} steps, KL {r.InitialKlDivergence:F4} -> {r.KlDivergence:F4}, {seconds:F2} s"));
        r.Perplexity.Should().Be(40);
        r.X.Should().HaveCount(150).And.OnlyContain(v => double.IsFinite(v));
        r.Y.Should().OnlyContain(v => double.IsFinite(v));
        r.KlDivergence.Should().BeLessThan(r.InitialKlDivergence);
        r.Iterations.Should().BeGreaterThan(Tsne.ExplorationIterations);
        int agree = 0;
        for (int i = 0; i < points.Count; i++)
        {
            int nearest = -1;
            double best = double.MaxValue;
            for (int j = 0; j < points.Count; j++)
            {
                double d = (r.X[i] - r.X[j]) * (r.X[i] - r.X[j]) + (r.Y[i] - r.Y[j]) * (r.Y[i] - r.Y[j]);
                if (j != i && d < best)
                {
                    best = d;
                    nearest = j;
                }
            }
            agree += labels[nearest] == labels[i] ? 1 : 0;
        }
        agree.Should().Be(points.Count, "every point's nearest neighbour on the map is of its own cluster");
    }

    [Fact]
    public void Tsne_is_deterministic()
    {
        (List<double[]> points, _) = Clusters(4, 40, 64, 11);
        TsneResult a = Tsne.Run(points), b = Tsne.Run(points);
        a.X.Should().Equal(b.X);
        a.Y.Should().Equal(b.Y);
        a.KlDivergence.Should().Be(b.KlDivergence);
    }

    [Fact]
    public void Tsne_stops_when_cancelled()
    {
        (List<double[]> points, _) = Clusters(2, 100, 8, 3);
        using CancellationTokenSource cts = new();
        double last = 0;
        Progress progress = new(f =>
        {
            last = f;
            if (f >= 0.1)
            {
                cts.Cancel();
            }
        });
        Action run = () => Tsne.Run(points, progress, cts.Token);
        run.Should().Throw<OperationCanceledException>();
        last.Should().BeLessThan(0.2);
    }

    [Fact]
    public void Tsne_lowers_the_perplexity_for_few_points_and_handles_one_or_two()
    {
        Tsne.PerplexityFor(121).Should().Be(40);
        Tsne.PerplexityFor(100).Should().Be(33);
        Tsne.PerplexityFor(10).Should().Be(3);
        Tsne.LearningRate(4500).Should().Be(93.75);
        Tsne.LearningRate(1000).Should().Be(50);

        (List<double[]> points, _) = Clusters(2, 5, 3, 9);
        TsneResult small = Tsne.Run(points);
        small.Perplexity.Should().Be(3);
        small.X.Concat(small.Y).Should().OnlyContain(v => double.IsFinite(v));

        TsneResult four = Tsne.Run(points.Take(4).ToList());
        four.Perplexity.Should().Be(1);
        four.X.Concat(four.Y).Should().OnlyContain(v => double.IsFinite(v));

        Tsne.Run([]).X.Should().BeEmpty();
        TsneResult one = Tsne.Run([[1.0, 2.0]]);
        one.X.Should().Equal(0.0);
        one.Y.Should().Equal(0.0);
        one.Iterations.Should().Be(0);
        TsneResult two = Tsne.Run([[0.0, 0.0], [3.0, 4.0]]);
        two.Iterations.Should().Be(0);
        two.X[0].Should().BeApproximately(-1e-4, 1e-12);
        two.X[1].Should().BeApproximately(1e-4, 1e-12);
        two.Y.Should().OnlyContain(v => Math.Abs(v) < 1e-12);

        // The same point many times: no spread, nothing to place.
        TsneResult same = Tsne.Run(Enumerable.Range(0, 5).Select(_ => new[] { 1.0, 1.0 }).ToList());
        same.X.Concat(same.Y).Should().OnlyContain(v => v == 0);
    }

    [Fact]
    public void The_pca_initialisation_has_a_fixed_sign_and_scale()
    {
        // Points along (1, 2, 0) with a little spread along (0, 0, 1).
        List<double[]> points = Enumerable.Range(0, 20)
            .Select(i => new[] { i - 10.0, 2 * (i - 10.0), 0.1 * (i % 3) }).ToList();
        (double[] x, double[] y) = Tsne.PcaInit(points, CancellationToken.None);
        double mean = x.Average();
        Math.Sqrt(x.Average(v => (v - mean) * (v - mean))).Should().BeApproximately(Tsne.InitialStd, 1e-12);
        x[^1].Should().BeGreaterThan(0, "the component's largest entry (along y) is positive, so the last point is on the positive side");
        (double[] x2, _) = Tsne.PcaInit(points.Select(p => p.Select(v => -v).ToArray()).ToList(), CancellationToken.None);
        x2[^1].Should().BeApproximately(-x[^1], 1e-15, "mirrored points give a mirrored map: the sign follows the component, not the data");
        y.Should().OnlyContain(v => double.IsFinite(v));
    }

    /// <summary>A progress that reports at once on the caller's thread.</summary>
    private sealed class Progress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
