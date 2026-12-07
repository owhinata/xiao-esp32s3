// SPDX-License-Identifier: MIT
namespace AudioStudio.Core.Model;

/// <summary>
/// The form the M4 detector runs in: the hop from window start to window
/// start, how many window probabilities the thresholds see the causal mean
/// of (<see cref="CausalMean"/>), and how long the LED stays green after a
/// positive window. The window is 1.0 s in every form.
/// <list type="bullet">
/// <item><see cref="H250"/>: a hop of 250 ms, the window's own probability, a
/// hold of 1750 ms. The recordings and the numbers of M4 were made with it.</item>
/// <item><see cref="H100m3"/>: the form <c>h100m3</c> of zaitaku-mealpace's
/// device (<c>device/unoq/detector.py --variant h100m3</c>): a hop of 100 ms,
/// the mean of the last 3 windows, a hold of 2000 ms less one hop.</item>
/// </list>
/// </summary>
public sealed class M4Form
{
    public static readonly M4Form H250 = new("h250", "250 ms", 4000, 1, 1750);
    public static readonly M4Form H100m3 = new("h100m3", "h100m3 (100 ms, mean of 3)", 1600, 3, 1900);

    /// <summary>The forms to choose from.</summary>
    public static IReadOnlyList<M4Form> All { get; } = [H250, H100m3];

    private M4Form(string name, string title, int hopSamples, int meanWindows, int greenHoldMs)
    {
        Name = name;
        Title = title;
        HopSamples = hopSamples;
        MeanWindows = meanWindows;
        GreenHoldMs = greenHoldMs;
    }

    /// <summary>The name in settings and in setup rows: <c>h250</c> or <c>h100m3</c>.</summary>
    public string Name { get; }
    /// <summary>The name shown to choose it.</summary>
    public string Title { get; }
    /// <summary>Window start to window start, in samples at 16 kHz.</summary>
    public int HopSamples { get; }
    /// <summary>The windows whose probabilities the thresholds see the mean of; 1: the window's own.</summary>
    public int MeanWindows { get; }
    /// <summary>The LED stays green while a window starts at most this long after the last positive window.</summary>
    public int GreenHoldMs { get; }

    public int HopMs => HopSamples * 1000 / M4Model.SampleRate;
    /// <summary>The hop in seconds (exactly 0.25, and the double nearest 0.1, as the Python code's hop_s).</summary>
    public double HopSeconds => HopSamples / (double)M4Model.SampleRate;

    /// <summary>The form of that name; null for none.</summary>
    public static M4Form? ByName(string? name) => All.FirstOrDefault(f => f.Name == name);

    public override string ToString() => Title;
}
