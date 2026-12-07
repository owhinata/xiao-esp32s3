// SPDX-License-Identifier: MIT
using System.Globalization;
using AudioStudio.Core.Inspect;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace AudioStudio.App.Controls;

/// <summary>
/// The t-SNE map of a recording's windows (<see cref="WindowMapResult"/>):
/// one dot per window, coloured by its label group (the colours of the
/// marks: S magenta, F red, O white; no label dim) or by the model output
/// (at or above the level green, below dim); the windows without a label,
/// or below the level, are drawn first so that the others lie on top. The
/// windows in the inspector's slots are ringed and lettered. A click on or
/// near a dot raises <see cref="PointClicked"/>. A legend at the top left
/// gives each colour with its windows on the map (and in the recording when
/// the cap left some out). The axes of t-SNE have no unit and are not drawn.
/// </summary>
public sealed class WindowMapControl : Control
{
    /// <summary>How near to a dot, in pixels, a click picks it.</summary>
    public const double HitTolerance = 6;
    private const double PlotMargin = 10;
    private const double Radius = 2.5;

    public static readonly IBrush SwallowBrush = new SolidColorBrush(Color.FromRgb(0xE0, 0x70, 0xF0));
    public static readonly IBrush FalseBrush = new SolidColorBrush(Color.FromRgb(0xFF, 0x6B, 0x5B));
    public static readonly IBrush OtherBrush = new SolidColorBrush(Color.FromRgb(0xE8, 0xE8, 0xE8));
    public static readonly IBrush NoneBrush = new SolidColorBrush(Color.FromArgb(0x70, 0x80, 0x88, 0x98));
    public static readonly IBrush AboveBrush = new SolidColorBrush(Color.FromRgb(0x3F, 0xB9, 0x50));
    public static readonly IBrush BelowBrush = NoneBrush;

    private static readonly IBrush s_background = new SolidColorBrush(Color.FromRgb(0x12, 0x12, 0x16));
    private static readonly IBrush s_text = new SolidColorBrush(Color.FromArgb(0xD0, 0xE0, 0xE0, 0xE0));
    private static readonly IPen s_ring = new Pen(new SolidColorBrush(Color.FromRgb(0xF0, 0xD0, 0x40)), 2);
    private static readonly IBrush s_letterBox = new SolidColorBrush(Color.FromArgb(0xC0, 0x30, 0x30, 0x38));
    private static readonly Typeface s_typeface = new("monospace");

    private WindowMapResult? _map;
    private bool _byOutput;
    private (int Point, string Letter)[] _highlights = [];
    private string _note = "";
    private double _minX, _maxX, _minY, _maxY;

    /// <summary>A dot was clicked: its index in the map's points.</summary>
    public event Action<int>? PointClicked;

    public WindowMapControl()
    {
        ClipToBounds = true;
    }

    /// <param name="byOutput">Colour by the model output instead of the labels.</param>
    /// <param name="highlights">The points of the slots' windows, with their letters.</param>
    public void Show(WindowMapResult map, bool byOutput, IEnumerable<(int Point, string Letter)> highlights)
    {
        _map = map;
        _byOutput = byOutput;
        _highlights = [.. highlights];
        _note = "";
        _minX = _minY = double.PositiveInfinity;
        _maxX = _maxY = double.NegativeInfinity;
        foreach (MapPoint p in map.Points)
        {
            _minX = Math.Min(_minX, p.X);
            _maxX = Math.Max(_maxX, p.X);
            _minY = Math.Min(_minY, p.Y);
            _maxY = Math.Max(_maxY, p.Y);
        }
        InvalidateVisual();
    }

    /// <summary>No map; <paramref name="note"/> says why.</summary>
    public void Clear(string note)
    {
        _map = null;
        _note = note;
        InvalidateVisual();
    }

    public static IBrush BrushOf(MapPoint p, bool byOutput) => byOutput
        ? (p.AtOrAboveLevel ? AboveBrush : BelowBrush)
        : p.Group switch
        {
            LabelGroup.Swallow => SwallowBrush,
            LabelGroup.False => FalseBrush,
            LabelGroup.Other => OtherBrush,
            _ => NoneBrush,
        };

    /// <summary>Drawn first (underneath): the windows without a label, or below the level.</summary>
    private bool IsBackground(MapPoint p) => _byOutput ? !p.AtOrAboveLevel : p.Group == LabelGroup.None;

    private Rect Plot => new Rect(Bounds.Size).Deflate(PlotMargin);

    /// <summary>The square scale: the map's points fill the plot without stretching one axis.</summary>
    private Point PlaceOf(MapPoint p, Rect plot)
    {
        double spanX = Math.Max(_maxX - _minX, 1e-12), spanY = Math.Max(_maxY - _minY, 1e-12);
        double scale = Math.Min(plot.Width / spanX, plot.Height / spanY);
        double ox = plot.X + (plot.Width - spanX * scale) / 2, oy = plot.Y + (plot.Height - spanY * scale) / 2;
        return new Point(ox + (p.X - _minX) * scale, oy + (_maxY - p.Y) * scale);
    }

    public override void Render(DrawingContext context)
    {
        Rect bounds = new(Bounds.Size);
        context.FillRectangle(s_background, bounds);
        if (_map is not WindowMapResult map)
        {
            context.DrawText(Text(_note), new Point(PlotMargin, bounds.Height / 2 - 7));
            return;
        }
        Rect plot = Plot;
        foreach (bool background in new[] { true, false })
        {
            foreach (MapPoint p in map.Points)
            {
                if (IsBackground(p) == background)
                {
                    context.DrawEllipse(BrushOf(p, _byOutput), null, PlaceOf(p, plot), Radius, Radius);
                }
            }
        }
        Legend(context, map);
        foreach ((int index, string letter) in _highlights)
        {
            Point at = PlaceOf(map.Points[index], plot);
            context.DrawEllipse(null, s_ring, at, 7, 7);
            FormattedText t = Text(letter);
            Rect box = new(at.X + 7, at.Y - 7 - t.Height, t.Width + 4, t.Height);
            context.FillRectangle(s_letterBox, box);
            context.DrawText(t, new Point(box.X + 2, box.Y));
        }
    }

    /// <summary>The colours and their counts, in a box at the top left.</summary>
    private void Legend(DrawingContext context, WindowMapResult map)
    {
        CultureInfo c = CultureInfo.InvariantCulture;
        List<(IBrush Brush, string Text)> rows = [];
        if (_byOutput)
        {
            int above = map.Points.Count(p => p.AtOrAboveLevel);
            rows.Add((AboveBrush, string.Create(c, $"output >= {map.Level:0.00}: {above}")));
            rows.Add((BelowBrush, string.Create(c, $"output < {map.Level:0.00}: {map.Points.Count - above}")));
        }
        else
        {
            foreach ((LabelGroup g, string name) in new[] { (LabelGroup.Swallow, "swallow (S, indication)"), (LabelGroup.False, "false indication (F)"),
                                                           (LabelGroup.Other, "other (O)"), (LabelGroup.None, "no label") })
            {
                (int inRecording, int onMap) = map.Groups[g];
                rows.Add((BrushOf(new MapPoint(0, 0, g, 0, false, 0, 0), false),
                          string.Create(c, $"{name}: {onMap}") + (onMap < inRecording ? string.Create(c, $" of {inRecording}") : "")));
            }
            if (map.Mixed > 0)
            {
                rows.Add((Brushes.Transparent, string.Create(c, $"left out: {map.Mixed} (labels of two kinds)")));
            }
        }
        FormattedText[] texts = [.. rows.Select(r => Text(r.Text))];
        double width = texts.Max(t => t.Width) + 22, line = texts[0].Height + 1;
        context.FillRectangle(s_letterBox, new Rect(4, 4, width, line * rows.Count + 4));
        for (int i = 0; i < rows.Count; i++)
        {
            double y = 6 + i * line;
            context.DrawEllipse(rows[i].Brush, null, new Point(13, y + line / 2), 4, 4);
            context.DrawText(texts[i], new Point(22, y));
        }
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (_map is not WindowMapResult map || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }
        Point click = e.GetPosition(this);
        Rect plot = Plot;
        int? best = null;
        double nearest = HitTolerance * HitTolerance;
        // The dots on top win a tie: the order they are drawn in, backwards.
        for (int pass = 0; pass < 2; pass++)
        {
            for (int i = 0; i < map.Points.Count; i++)
            {
                if (IsBackground(map.Points[i]) != (pass == 1))
                {
                    continue;
                }
                Point at = PlaceOf(map.Points[i], plot);
                double d = (at.X - click.X) * (at.X - click.X) + (at.Y - click.Y) * (at.Y - click.Y);
                if (d < nearest)
                {
                    nearest = d;
                    best = i;
                }
            }
        }
        if (best is int hit)
        {
            PointClicked?.Invoke(hit);
            e.Handled = true;
        }
    }

    private static FormattedText Text(string text) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, s_typeface, 11, s_text);
}
