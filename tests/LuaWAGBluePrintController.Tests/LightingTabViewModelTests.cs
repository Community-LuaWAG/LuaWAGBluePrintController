using LuaWAGBluePrintController.Protocol;
using LuaWAGBluePrintController.ViewModels;

namespace LuaWAGBluePrintController.Tests;

public sealed class LightingTabViewModelTests
{
    private static PerfSample Sample(
        int lights = 12, int occluders = 8, int commits = 3, double fill = 0.42) =>
        new(1, 1, 1000, 10, 60.0, 2, 3, 1.5,
            lights, occluders, commits, fill);

    [Fact]
    public void EmptyStateDoesNotFakeZeros()
    {
        var vm = new LightingTabViewModel();
        vm.Refresh();

        Assert.Equal("（无 perf 数据）", vm.StatusText);
        Assert.Equal("—", vm.LightsText);
        Assert.Equal("—", vm.BudgetText);
        Assert.False(vm.IsOverBudget);
    }

    [Fact]
    public void FourValuesAndNormalBudgetAreShown()
    {
        var vm = new LightingTabViewModel();
        vm.Append(Sample());
        vm.Refresh();

        Assert.Equal("perf_log 最近一帧", vm.StatusText);
        Assert.Equal("12", vm.LightsText);
        Assert.Equal("8", vm.OccludersText);
        Assert.Equal("3", vm.CommitsText);
        Assert.Equal("正常", vm.BudgetText);
        Assert.False(vm.IsOverBudget);
        Assert.Contains("0.42×", vm.FootnoteText);
        Assert.DoesNotContain("曝光", vm.LightsText);
    }

    [Fact]
    public void BudgetCountsOverruns()
    {
        var vm = new LightingTabViewModel();
        vm.Append(Sample(lights: 300, commits: 9, fill: 40.0));
        vm.Refresh();

        Assert.True(vm.IsOverBudget);
        Assert.Equal("超 3 项", vm.BudgetText);
    }

    [Fact]
    public void OldEngineWithoutLightFieldsIsExplicit()
    {
        var vm = new LightingTabViewModel();
        vm.Append(new PerfSample(1, 1, 1000, 10, 60.0, 2, 3, 1.5));
        vm.Refresh();

        Assert.Equal("当前引擎未导出光照字段。", vm.StatusText);
        Assert.Equal("—", vm.LightsText);
        Assert.Contains("尚未导出", vm.FootnoteText);
    }

    [Fact]
    public void ClearReturnsToEmptyState()
    {
        var vm = new LightingTabViewModel();
        vm.Append(Sample());
        vm.Refresh();
        vm.Clear();

        Assert.Equal("—", vm.LightsText);
        Assert.Equal("（无 perf 数据）", vm.StatusText);
    }
}
