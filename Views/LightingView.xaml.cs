using System;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

using LuaWAGBluePrintController.ViewModels;

namespace LuaWAGBluePrintController.Views;

public partial class LightingView : UserControl
{
    private LightingTabViewModel? _vm;

    public LightingView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => UpdateViews();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_vm is not null)
        {
            _vm.ChartChanged -= OnChartChanged;
            _vm.PropertyChanged -= OnVmPropertyChanged;
        }

        _vm = DataContext as LightingTabViewModel;
        if (_vm is not null)
        {
            _vm.ChartChanged += OnChartChanged;
            _vm.PropertyChanged += OnVmPropertyChanged;
            LightingChart.NearestSampleProvider = _vm.FindNearest;
        }
        else
        {
            LightingChart.NearestSampleProvider = null;
        }

        UpdateViews();
    }

    private void OnChartChanged(object? sender, EventArgs e) => UpdateViews();

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(LightingTabViewModel.SelectedLightRow) or
            nameof(LightingTabViewModel.SnapshotRows))
        {
            UpdateViews();
        }
    }

    private void UpdateViews()
    {
        if (_vm is null)
        {
            LightingChart.Frame = LightChartFrame.Empty();
            LightSnapshot.Lights = Array.Empty<Protocol.LightEntry>();
            PerLightSnapshot.Lights = Array.Empty<Protocol.LightEntry>();
            return;
        }

        LightingChart.Frame = _vm.ChartFrame;
        LightSnapshot.Lights = _vm.SnapshotLights;
        PerLightSnapshot.Lights = _vm.SnapshotLights;
        PerLightSnapshot.SelectedLight = _vm.SelectedLightRow?.Entry;
        LightSnapshot.SelectedLight = _vm.SelectedLightRow?.Entry;
    }
}
