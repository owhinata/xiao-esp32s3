// SPDX-License-Identifier: MIT
using AudioStudio.Core.Model;

namespace AudioStudio.Core.Inspect;

/// <summary>
/// The fixed colour scales of the heat maps of a window's features, the
/// same for every window of a model so that two windows compare by eye.
/// </summary>
public static class HeatScale
{
    /// <summary>After the normalisation: -3 to +3 standard deviations of the band; values beyond are clipped.</summary>
    public const double NormalizedLimit = 3;

    /// <summary>How many standard deviations around the band means the scale before the normalisation spans.</summary>
    public const double LogMelSpread = 3;

    /// <summary>The range after the normalisation: -3 to +3.</summary>
    public static (double Min, double Max) Normalized => (-NormalizedLimit, NormalizedLimit);

    /// <summary>
    /// The range before the normalisation, fixed by the model: from the
    /// smallest (mean - 3 std) to the largest (mean + 3 std) over the bands
    /// of the normalisation of the seed <paramref name="seedIndex"/> (the first).
    /// The values are ln of the band power (see <see cref="M4Model.Mfe40(ReadOnlySpan{double})"/>).
    /// </summary>
    public static (double Min, double Max) LogMel(M4Model model, int seedIndex = WindowMap.SeedIndex)
    {
        IReadOnlyList<double> mean = model.SeedMean(seedIndex), std = model.SeedStd(seedIndex);
        double min = double.PositiveInfinity, max = double.NegativeInfinity;
        for (int b = 0; b < mean.Count; b++)
        {
            min = Math.Min(min, mean[b] - LogMelSpread * std[b]);
            max = Math.Max(max, mean[b] + LogMelSpread * std[b]);
        }
        return (min, max);
    }

    /// <summary>Where <paramref name="value"/> lies in min..max, clipped to 0..1 (NaN gives 0).</summary>
    public static double Fraction(double value, double min, double max)
    {
        double t = (value - min) / (max - min);
        return double.IsNaN(t) ? 0 : Math.Clamp(t, 0, 1);
    }
}

/// <summary>
/// A perceptually ordered colour map: matplotlib's viridis at 11 evenly
/// spaced points (dark purple, blue, green, yellow), interpolated linearly
/// in RGB between them.
/// </summary>
public static class Viridis
{
    private static readonly (byte R, byte G, byte B)[] s_stops =
    [
        (0x44, 0x01, 0x54), (0x48, 0x24, 0x75), (0x41, 0x44, 0x87), (0x35, 0x5F, 0x8D), (0x2A, 0x78, 0x8E),
        (0x21, 0x91, 0x8C), (0x22, 0xA8, 0x84), (0x44, 0xBF, 0x70), (0x7A, 0xD1, 0x51), (0xBD, 0xDF, 0x26),
        (0xFD, 0xE7, 0x25),
    ];

    /// <summary>The colour at <paramref name="t"/> (0 to 1, clipped).</summary>
    public static (byte R, byte G, byte B) At(double t)
    {
        t = double.IsNaN(t) ? 0 : Math.Clamp(t, 0, 1);
        double x = t * (s_stops.Length - 1);
        int i = Math.Min((int)x, s_stops.Length - 2);
        double f = x - i;
        (byte R, byte G, byte B) a = s_stops[i], b = s_stops[i + 1];
        return ((byte)Math.Round(a.R + f * (b.R - a.R)), (byte)Math.Round(a.G + f * (b.G - a.G)),
                (byte)Math.Round(a.B + f * (b.B - a.B)));
    }

    /// <summary>The map as <paramref name="size"/> opaque BGRA pixels (0xAARRGGBB), from 0 to 1.</summary>
    public static uint[] Table(int size = 256)
    {
        uint[] table = new uint[size];
        for (int i = 0; i < size; i++)
        {
            (byte r, byte g, byte b) = At(size == 1 ? 0 : i / (double)(size - 1));
            table[i] = 0xFF000000u | (uint)r << 16 | (uint)g << 8 | b;
        }
        return table;
    }
}
