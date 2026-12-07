// SPDX-License-Identifier: MIT
using AudioStudio.App.ViewModels;
using AudioStudio.Core.Inspect;
using AudioStudio.Core.Model;
using Avalonia.Controls;

namespace AudioStudio.App.Views;

/// <summary>The window inspector: draws what its view model holds whenever that changes.</summary>
public partial class InspectorWindow : Window
{
    /// <summary>The unit of the normalised values.</summary>
    private const string NormalizedUnit = "std of band (seed 0)";
    /// <summary>The unit of the log-mel values: the natural log of the band's power.</summary>
    private const string LogMelUnit = "ln(power)";

    private readonly InspectorViewModel? _viewModel;

    public InspectorWindow()
    {
        InitializeComponent();
    }

    public InspectorWindow(InspectorViewModel viewModel) : this()
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        viewModel.Changed += Draw;
        Map.PointClicked += viewModel.SelectPoint;
        Closed += (_, _) => viewModel.Changed -= Draw;
        Draw();
    }

    private void Draw()
    {
        if (_viewModel is not InspectorViewModel vm)
        {
            return;
        }
        DrawSlot(HeatA, vm.A, vm);
        DrawSlot(HeatB, vm.B, vm);
        if (vm.Map is WindowMapResult map)
        {
            List<(int, string)> highlights = [];
            foreach (InspectorSlot slot in new[] { vm.A, vm.B })
            {
                if (vm.PointOf(slot.Window) is int point)
                {
                    highlights.Add((point, slot.Name));
                }
            }
            Map.Show(map, vm.ColourByOutput, highlights);
        }
        else
        {
            Map.Clear(vm.CanComputeMap || vm.IsComputing
                ? "No map yet: Compute map places the file's windows"
                : "No map: it needs an opened file that the M4 detector has run over, and no recording");
        }
    }

    private static void DrawSlot(Controls.MfeHeatMapControl control, InspectorSlot slot, InspectorViewModel vm)
    {
        float[]? values = vm.ShowNormalized ? slot.Normalized : slot.LogMel;
        if (values is null || vm.Model is not M4Model model)
        {
            control.Clear(slot.Window is null ? "empty" : slot.Window.Step.Valid ? "computing..." : "not valid");
            return;
        }
        (double min, double max) = vm.ShowNormalized ? HeatScale.Normalized : HeatScale.LogMel(model);
        control.Show(values, min, max, vm.ShowNormalized ? NormalizedUnit : LogMelUnit, model);
    }
}
