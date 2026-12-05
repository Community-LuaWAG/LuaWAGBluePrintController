using System;

using LuaWAGBluePrintController.ViewModels;

using Xunit;

namespace LuaWAGBluePrintController.Tests;

public sealed class PerformanceTabViewModelTests
{
    [Fact]
    public void DrawerSavesWindowAndAxis()
    {
        int savedWindow = 0;
        PerfYAxis savedAxis = PerfYAxis.Linear;
        var vm = new PerformanceTabViewModel();
        vm.ConfigureDisplay(30, PerfYAxis.Linear, (window, axis) =>
        {
            savedWindow = window;
            savedAxis = axis;
            return true;
        });

        vm.OpenSettingsCommand.Execute(null);
        Assert.True(vm.IsSettingsOpen);

        vm.Is60 = true;
        vm.IsSqrt = true;
        vm.SaveSettingsCommand.Execute(null);

        Assert.Equal(60, savedWindow);
        Assert.Equal(PerfYAxis.Sqrt, savedAxis);
        Assert.Equal(60, vm.WindowSeconds);
        Assert.Equal(PerfYAxis.Sqrt, vm.AxisScale);
        Assert.False(vm.IsSettingsOpen);
        Assert.Contains("√", vm.AxisTitle);
    }

    [Fact]
    public void DrawerCanSelectLogAxis()
    {
        PerfYAxis savedAxis = PerfYAxis.Linear;
        var vm = new PerformanceTabViewModel();
        vm.ConfigureDisplay(30, PerfYAxis.Linear, (_, axis) =>
        {
            savedAxis = axis;
            return true;
        });

        vm.OpenSettingsCommand.Execute(null);
        vm.IsLog = true;
        vm.SaveSettingsCommand.Execute(null);

        Assert.Equal(PerfYAxis.Log, savedAxis);
        Assert.Equal(PerfYAxis.Log, vm.AxisScale);
        Assert.Contains("对数", vm.AxisTitle);
    }

    [Fact]
    public void ExitedEngineClearsCards()
    {
        var vm = new PerformanceTabViewModel();
        vm.ConfigureDisplay(30, PerfYAxis.Linear, (_, _) => true);
        vm.Append(new Protocol.PerfSample(
            1, 1, 1000, 10, 60.0, 2, 3, 1.5));
        vm.SetEngineState(LivenessKind.Exited);
        vm.Refresh();

        Assert.Equal("—", vm.FrameMsText);
        Assert.Contains("已退出", vm.StatusText);
        Assert.False(vm.ChartFrame.HasData);
    }

    [Fact]
    public void DrawerCancelDiscardsPending()
    {
        var vm = new PerformanceTabViewModel();
        vm.ConfigureDisplay(30, PerfYAxis.Linear, (_, _) => true);

        vm.OpenSettingsCommand.Execute(null);
        vm.Is120 = true;
        vm.IsSqrt = true;
        vm.CancelSettingsCommand.Execute(null);

        Assert.False(vm.IsSettingsOpen);
        Assert.Equal(30, vm.WindowSeconds);
        Assert.Equal(PerfYAxis.Linear, vm.AxisScale);
    }

    [Fact]
    public void DrawerSaveFailureKeepsPanelOpen()
    {
        var vm = new PerformanceTabViewModel();
        vm.ConfigureDisplay(30, PerfYAxis.Linear, (_, _) => false);

        vm.OpenSettingsCommand.Execute(null);
        vm.Is60 = true;
        vm.SaveSettingsCommand.Execute(null);

        Assert.True(vm.IsSettingsOpen);
        Assert.Equal(30, vm.WindowSeconds);
        Assert.NotEmpty(vm.SettingsErrorText);
    }
}
