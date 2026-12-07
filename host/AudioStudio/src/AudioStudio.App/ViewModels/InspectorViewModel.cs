// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using AudioStudio.Core.Audio;
using AudioStudio.Core.Inspect;
using AudioStudio.Core.Marks;
using AudioStudio.Core.Model;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AudioStudio.App.ViewModels;

/// <summary>One of the two places of the window inspector that show a window's features.</summary>
public sealed partial class InspectorSlot(string name) : ObservableObject
{
    public const string Empty = "empty: click a window in the probability trace, or a point on the map";

    public string Name { get; } = name;
    /// <summary>The slot keeps its window: a click fills the other slot.</summary>
    [ObservableProperty] private bool _keep;
    [ObservableProperty] private string _caption = Empty;

    /// <summary>The window shown; null when the slot is empty.</summary>
    public M4Window? Window { get; private set; }
    /// <summary>The window's log-mel values (98 x 40, frame-major).</summary>
    public float[]? LogMel { get; private set; }
    /// <summary>The same values normalised with seed 0's band means and deviations: what the network takes.</summary>
    public float[]? Normalized { get; private set; }

    public void Set(M4Window? window, float[]? logMel, float[]? normalized, string caption)
    {
        Window = window;
        LogMel = logMel;
        Normalized = normalized;
        Caption = caption;
    }

    public void Clear()
    {
        Set(null, null, null, Empty);
        Keep = false;
    }
}

/// <summary>
/// The window inspector of an opened file run by the M4 detector: the
/// features of two windows side by side (slots A and B), before or after the
/// normalisation, and a t-SNE map of the file's windows
/// (<see cref="WindowMap"/>), computed on request. Everything it shows is of
/// one run of the detector over the file: a new run (another file, model,
/// form or spike filter) clears it.
/// </summary>
public sealed partial class InspectorViewModel : ObservableObject
{
    private readonly Func<IReadOnlyList<Mark>> _marks;
    private readonly Action<long> _showInView;
    private M4Runner? _runner;
    private FileSource? _file;
    private CancellationTokenSource? _mapRun;
    /// <summary>Changes with every new source: work for an older one is dropped when it ends.</summary>
    private int _generation;
    private bool _isRecording;
    private List<M4Window> _mapWindows = [];

    /// <param name="marks">The marks of the file in view, sorted.</param>
    /// <param name="showInView">Moves the main views so that a source position is in the middle.</param>
    public InspectorViewModel(Func<IReadOnlyList<Mark>> marks, Action<long> showInView)
    {
        _marks = marks;
        _showInView = showInView;
        A.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(InspectorSlot.Keep)) { ShowNextSlot(); } };
        B.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(InspectorSlot.Keep)) { ShowNextSlot(); } };
        ShowSource();
    }

    public InspectorSlot A { get; } = new("A");
    public InspectorSlot B { get; } = new("B");

    /// <summary>The heat maps show the normalised values (what the network takes), otherwise the log-mel values.</summary>
    [ObservableProperty] private bool _showNormalized = true;
    /// <summary>The map is coloured by the model output, otherwise by the labels.</summary>
    [ObservableProperty] private bool _colourByOutput;
    [ObservableProperty] private string _sourceText = "";
    [ObservableProperty] private string _nextSlotText = "";
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanComputeMap))]
    [NotifyCanExecuteChangedFor(nameof(ComputeMapCommand))]
    private bool _isComputing;
    [ObservableProperty] private double _mapProgress;
    [ObservableProperty] private string _mapText = "";

    /// <summary>The choice of the values: 0 before the normalisation, 1 after it (<see cref="ShowNormalized"/>).</summary>
    public int ValuesIndex
    {
        get => ShowNormalized ? 1 : 0;
        set => ShowNormalized = value == 1;
    }

    /// <summary>The choice of the colouring: 0 the labels, 1 the model output (<see cref="ColourByOutput"/>).</summary>
    public int ColouringIndex
    {
        get => ColourByOutput ? 1 : 0;
        set => ColourByOutput = value == 1;
    }

    /// <summary>The map shown; null before one is computed.</summary>
    public WindowMapResult? Map { get; private set; }
    public M4Model? Model => _runner?.Model;

    /// <summary>The slots or the map changed: the views draw them again.</summary>
    public event Action? Changed;

    /// <summary>A map can be computed: the detector has run over the whole file, none is being computed, no recording runs.</summary>
    public bool CanComputeMap => _runner?.FileInput is not null && !IsComputing && !_isRecording;

    /// <summary>The windows in the slots, with their letters, for the views to mark.</summary>
    public IReadOnlyList<(M4Window Window, string Letter)> Highlights =>
        [.. new[] { A, B }.Where(s => s.Window is not null).Select(s => (s.Window!, s.Name))];

    /// <summary>
    /// The detector's run over the file in view (or none: the live view, no
    /// M4 model). Another run than before clears the slots and the map and
    /// stops a map being computed.
    /// </summary>
    public void SetSource(M4Runner? runner, FileSource? file)
    {
        if (ReferenceEquals(runner, _runner) && ReferenceEquals(file, _file))
        {
            return;
        }
        _generation++;
        _mapRun?.Cancel();
        _mapRun = null;
        IsComputing = false;
        MapProgress = 0;
        _runner = runner;
        _file = file;
        A.Clear();
        B.Clear();
        Map = null;
        _mapWindows = [];
        MapText = "";
        ShowSource();
        Changed?.Invoke();
    }

    /// <summary>The detector has run over the whole file (or stopped): the map can be asked for.</summary>
    public void SourceReady()
    {
        ShowSource();
        OnPropertyChanged(nameof(CanComputeMap));
        ComputeMapCommand.NotifyCanExecuteChanged();
        Changed?.Invoke();
    }

    /// <summary>A recording started or ended: no map is computed while one runs.</summary>
    public void SetRecording(bool recording)
    {
        _isRecording = recording;
        if (recording && IsComputing)
        {
            CancelMap();
            MapText = "Stopped: a recording started";
        }
        OnPropertyChanged(nameof(CanComputeMap));
        ComputeMapCommand.NotifyCanExecuteChanged();
        Changed?.Invoke();
    }

    /// <summary>The window whose drawn span holds <paramref name="position"/> fills the next slot; false when there is none.</summary>
    public bool InspectAt(long position)
    {
        if (_runner?.History.DrawnAt(position) is not M4Window window)
        {
            return false;
        }
        Fill(window);
        return true;
    }

    /// <summary>A click on the map: the window of point <paramref name="index"/> fills the next slot and is moved into view.</summary>
    public void SelectPoint(int index)
    {
        if (Map is not WindowMapResult map || index < 0 || index >= map.Points.Count)
        {
            return;
        }
        M4Window window = _mapWindows[map.Points[index].Window];
        _showInView(window.Start + M4Model.WindowSamples / 2);
        Fill(window);
    }

    /// <summary>The slot a click fills: A unless it is kept, else B unless it is kept.</summary>
    private InspectorSlot? NextSlot => !A.Keep ? A : !B.Keep ? B : null;

    private void ShowNextSlot() => NextSlotText = NextSlot is InspectorSlot s
        ? $"A click fills {s.Name}" + (A.Keep ? " (A is kept)" : B.Keep ? " (B is kept)" : "")
        : "A and B are kept: a click fills neither";

    /// <summary>Computes the window's features in the background and shows them in the next slot.</summary>
    private void Fill(M4Window window)
    {
        if (NextSlot is not InspectorSlot slot || _runner is not M4Runner runner)
        {
            return;
        }
        int generation = _generation;
        string caption = Caption(slot.Name, window, runner);
        if (!window.Step.Valid || runner.FileInput is not M4WindowInput input)
        {
            slot.Set(window, null, null, caption + (window.Step.Valid
                ? "\nthe detector is still running over the file: its input is not kept yet"
                : "\nnot valid: the detector did not run on this window"));
            Changed?.Invoke();
            return;
        }
        M4Model model = runner.Model;
        slot.Set(window, null, null, caption + "\ncomputing...");
        Changed?.Invoke();
        _ = Task.Run(() =>
        {
            float[] logMel = model.Mfe40(input.Read(window.Start));
            float[] normalized = model.Normalized(WindowMap.SeedIndex, logMel);
            Dispatcher.UIThread.Post(() =>
            {
                if (generation == _generation && ReferenceEquals(slot.Window, window))
                {
                    slot.Set(window, logMel, normalized, caption);
                    Changed?.Invoke();
                }
            });
        });
    }

    /// <summary>The slot's text: the window, the model output, the labels and indications inside it.</summary>
    private string Caption(string name, M4Window w, M4Runner runner)
    {
        CultureInfo c = CultureInfo.InvariantCulture;
        double start = w.Start / (double)M4Model.SampleRate;
        StringBuilder text = new();
        text.Append(c, $"{name}: window {w.Step.K} at {start:F2} s ({start:F2} to {start + 1:F2} s)\n");
        if (w.Step.Valid)
        {
            text.Append(c, $"prob {w.Step.Probability:F3}");
            if (runner.Form.MeanWindows > 1)
            {
                text.Append(c, $", mean of {runner.Form.MeanWindows} {w.Step.Mean:F3}");
            }
            text.Append(w.Step.Positive ? "; positive (swallow indication)" : "; not positive");
        }
        else
        {
            text.Append("not valid");
        }
        List<Mark> inside = WindowLabels.Inside(w.Start, _marks());
        text.Append('\n').Append(inside.Count == 0 ? "no labels or indications inside"
            : string.Join(", ", inside.Select(m => string.Create(c, $"{Letter(m.Kind)} {m.Seconds(M4Model.SampleRate):F2} s") +
                                                    (m.Probability is double p ? p.ToString(" (0.000)", c) : ""))));
        return text.ToString();
    }

    private static string Letter(MarkKind kind) => kind switch
    {
        MarkKind.Swallow => "S",
        MarkKind.False => "F",
        MarkKind.Other => "O",
        _ => "I",
    };

    private void ShowSource()
    {
        ShowNextSlot();
        if (_runner is not M4Runner runner || _file is null)
        {
            SourceText = "No file run by the M4 swallow detector: open a WAV file with an M4 model (.npz) loaded.";
            return;
        }
        string input = runner.SpikeFilterMainsHz is double hz
            ? string.Create(CultureInfo.InvariantCulture, $"spike filter output ({hz:0} Hz mains), as the detector ran on it")
            : "the file's samples";
        string state = runner.FileInput is null ? "; the detector is still running over the file" : "";
        SourceText = $"{Path.GetFileName(_file.Path)}, {Path.GetFileName(runner.Model.Path)} ({runner.Model.Arch}), form {runner.Form.Name}, input: {input}{state}";
    }

    partial void OnShowNormalizedChanged(bool value)
    {
        OnPropertyChanged(nameof(ValuesIndex));
        Changed?.Invoke();
    }

    partial void OnColourByOutputChanged(bool value)
    {
        OnPropertyChanged(nameof(ColouringIndex));
        Changed?.Invoke();
    }

    [RelayCommand(CanExecute = nameof(CanComputeMap))]
    private async Task ComputeMap()
    {
        if (_runner is not M4Runner runner || runner.FileInput is not M4WindowInput input)
        {
            return;
        }
        CancellationTokenSource cts = new();
        _mapRun = cts;
        int generation = _generation;
        List<M4Window> windows = runner.History.All();
        List<Mark> marks = [.. _marks()];
        IsComputing = true;
        MapProgress = 0;
        MapText = "Computing the map...";
        Progress<double> progress = new(p =>
        {
            if (generation == _generation && _mapRun == cts)
            {
                MapProgress = p * 100;
            }
        });
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            WindowMapResult map = await Task.Run(() => WindowMap.Compute(runner.Model, input, windows, marks, progress, cts.Token));
            if (generation != _generation)
            {
                return;
            }
            Map = map;
            _mapWindows = windows;
            double seconds = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalSeconds;
            MapText = string.Create(CultureInfo.InvariantCulture,
                $"{map.Points.Count} windows, perplexity {map.Tsne.Perplexity:0.#}, {map.Tsne.Iterations} steps, KL {map.Tsne.KlDivergence:F3}, {seconds:F1} s");
            Changed?.Invoke();
        }
        catch (OperationCanceledException)
        {
            if (generation == _generation && MapText.StartsWith("Computing", StringComparison.Ordinal))
            {
                MapText = "Cancelled";
            }
        }
        finally
        {
            if (_mapRun == cts)
            {
                _mapRun = null;
                IsComputing = false;
            }
            cts.Dispose();
        }
    }

    [RelayCommand]
    private void CancelMap() => _mapRun?.Cancel();

    /// <summary>The map's point of a window in a slot; null when it is not on the map.</summary>
    public int? PointOf(M4Window? window)
    {
        if (window is null || Map is not WindowMapResult map)
        {
            return null;
        }
        for (int i = 0; i < map.Points.Count; i++)
        {
            if (map.Points[i].Start == window.Start)
            {
                return i;
            }
        }
        return null;
    }
}
