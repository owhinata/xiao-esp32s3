// SPDX-License-Identifier: MIT
using System.Globalization;
using AudioStudio.Core.Inspect;
using AudioStudio.Core.Model;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace AudioStudio.App.Controls;

/// <summary>
/// One window's features as a heat map: time to the right (98 frames, 0 to
/// 1.0 s), mel band upwards (band 0 at the bottom; the axis names the
/// frequency of a few bands' peaks and the set's edges), the colour the
/// value on a fixed scale (<see cref="Viridis"/>), values beyond it clipped.
/// A colour bar on the right gives the scale with its unit.
/// </summary>
public sealed class MfeHeatMapControl : Control
{
    private const double AxisWidth = 56;
    private const double BarWidth = 14;
    private const double BarLabelWidth = 52;
    private const double BottomHeight = 18;
    private const double TopHeight = 16;

    private static readonly IBrush[] s_colours = [.. Viridis.Table().Select(c => (IBrush)new SolidColorBrush(c))];
    private static readonly IBrush s_background = new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x16));
    private static readonly IBrush s_text = new SolidColorBrush(Color.FromArgb(0xD0, 0xE0, 0xE0, 0xE0));
    private static readonly IPen s_tick = new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0xFF, 0xFF, 0xFF)), 1);
    private static readonly Typeface s_typeface = new("monospace");

    private float[]? _values;
    private double _min, _max;
    private string _unit = "", _note = "";
    private (double Band, string Label)[] _bands = [];

    public MfeHeatMapControl()
    {
        ClipToBounds = true;
    }

    /// <param name="values">98 x 40 values, frame-major.</param>
    /// <param name="min">The value of the darkest colour.</param>
    /// <param name="max">The value of the brightest colour.</param>
    /// <param name="unit">The unit, written above the colour bar.</param>
    /// <param name="model">The model, for the frequencies of its mel bands.</param>
    public void Show(float[] values, double min, double max, string unit, M4Model model)
    {
        _values = values;
        _min = min;
        _max = max;
        _unit = unit;
        _note = "";
        CultureInfo c = CultureInfo.InvariantCulture;
        _bands =
        [
            (-0.5, string.Create(c, $"{model.Config.MelLowHz} Hz")),
            (10, string.Create(c, $"{model.BandPeakHz(10):0}")),
            (20, string.Create(c, $"{model.BandPeakHz(20):0}")),
            (30, string.Create(c, $"{model.BandPeakHz(30):0}")),
            (M4Model.Mels - 0.5, string.Create(c, $"{M4Config.MelHighHz} Hz")),
        ];
        InvalidateVisual();
    }

    /// <summary>Nothing to show; <paramref name="note"/> says why.</summary>
    public void Clear(string note)
    {
        _values = null;
        _note = note;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context)
    {
        Rect bounds = new(Bounds.Size);
        context.FillRectangle(s_background, bounds);
        Rect plot = new(AxisWidth, TopHeight, Math.Max(1, bounds.Width - AxisWidth - BarWidth - BarLabelWidth - 10),
                        Math.Max(1, bounds.Height - TopHeight - BottomHeight));
        if (_values is not float[] values)
        {
            context.DrawText(Text(_note), new Point(plot.X + 6, plot.Y + plot.Height / 2 - 7));
            return;
        }
        double cw = plot.Width / M4Model.Frames, ch = plot.Height / M4Model.Mels;
        for (int f = 0; f < M4Model.Frames; f++)
        {
            for (int m = 0; m < M4Model.Mels; m++)
            {
                double t = HeatScale.Fraction(values[f * M4Model.Mels + m], _min, _max);
                // Band 0 at the bottom; the cells overlap by a little so that no seams show.
                context.FillRectangle(s_colours[(int)Math.Round(t * (s_colours.Length - 1))],
                    new Rect(plot.X + f * cw, plot.Bottom - (m + 1) * ch, cw + 0.6, ch + 0.6));
            }
        }

        // Time: 0, 0.25, ..., 1.0 s (a frame starts every 10 ms; 98 frames span 0.985 s).
        CultureInfo c = CultureInfo.InvariantCulture;
        double secondsAcross = M4Model.Frames * (double)M4Model.FrameHop / M4Model.SampleRate;
        foreach (double s in new[] { 0, 0.25, 0.5, 0.75, 1.0 })
        {
            double x = plot.X + Math.Min(1, s / secondsAcross) * plot.Width;
            context.DrawLine(s_tick, new Point(x, plot.Bottom), new Point(x, plot.Bottom + 3));
            FormattedText label = Text(s.ToString("0.##", c) + (s == 1.0 ? " s" : ""));
            context.DrawText(label, new Point(Math.Clamp(x - label.Width / 2, plot.X - 4, bounds.Width - label.Width), plot.Bottom + 3));
        }
        foreach ((double band, string text) in _bands)
        {
            double y = plot.Bottom - (band + 0.5) * ch;
            context.DrawLine(s_tick, new Point(plot.X - 3, y), new Point(plot.X, y));
            FormattedText label = Text(text);
            context.DrawText(label, new Point(plot.X - 5 - label.Width, Math.Clamp(y - label.Height / 2, 0, bounds.Height - label.Height)));
        }
        context.DrawText(Text("mel band"), new Point(2, 1));

        // The colour bar, brightest at the top.
        Rect bar = new(plot.Right + 8, plot.Y, BarWidth, plot.Height);
        int steps = s_colours.Length;
        for (int i = 0; i < steps; i++)
        {
            double y0 = bar.Bottom - (i + 1) * bar.Height / steps;
            context.FillRectangle(s_colours[i], new Rect(bar.X, y0, bar.Width, bar.Height / steps + 0.6));
        }
        foreach (double t in new[] { 0, 0.5, 1.0 })
        {
            double v = _min + t * (_max - _min);
            double y = bar.Bottom - t * bar.Height;
            FormattedText label = Text(v.ToString(Math.Abs(_max - _min) >= 10 ? "0.0" : "0.##", c));
            context.DrawText(label, new Point(bar.Right + 3, Math.Clamp(y - label.Height / 2, 0, bounds.Height - label.Height)));
        }
        FormattedText unit = Text(_unit);
        context.DrawText(unit, new Point(Math.Max(plot.Right - unit.Width, bar.Right + BarLabelWidth - unit.Width), 1));
    }

    private static FormattedText Text(string text) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, s_typeface, 11, s_text);
}
