using System.Linq;

using LuaWAGBluePrintController.Protocol;
using LuaWAGBluePrintController.ViewModels;

namespace LuaWAGBluePrintController.Tests;

public sealed class LightingTabViewModelTests
{
    private static PerfSample Sample(
        int lights = 12, int occluders = 8, int commits = 3, double fill = 0.42,
        double exposure = 1.0, int bands = 2, int lightEntries = 4, long t = 1000,
        double cpu = 0.42, double mask = 0.03, double composite = 0.02) =>
        new(1, 1, t, 10, 60.0, 2, 3, 1.5,
            lights, occluders, commits, fill, exposure, bands,
            Enumerable.Range(0, lightEntries)
                .Select(i => new LightEntry(
                    "point", i, 0, 220, 0, 0xFFFFFFFF, 1.2, 0, "below", 0,
                    0, 0, 2, 1))
                .ToList(),
            false, cpu, mask, composite);

    [Fact]
    public void EmptyStateDoesNotFakeZeros()
    {
        var vm = new LightingTabViewModel();
        vm.SetEngineState(LivenessKind.Running);
        vm.Refresh();

        Assert.Equal("（无 perf 数据）", vm.StatusText);
        Assert.Equal("—", vm.LightsText);
        Assert.Equal("—", vm.BudgetText);
        Assert.Equal("—", vm.LightDataText);
        Assert.False(vm.IsOverBudget);
    }

    [Fact]
    public void EightValuesAndNormalBudgetAreShown()
    {
        var vm = new LightingTabViewModel();
        vm.Append(Sample());
        vm.Refresh();

        Assert.Equal("perf_log 最近一帧", vm.StatusText);
        Assert.Equal("12", vm.LightsText);
        Assert.Equal("8", vm.OccludersText);
        Assert.Equal("3", vm.CommitsText);
        Assert.Equal("1.00", vm.ExposureText);
        Assert.Equal("2", vm.BandsText);
        Assert.Equal("4 条", vm.LightDataText);
        Assert.Equal("0.42×", vm.FillText);
        Assert.Equal("0.420 ms", vm.CpuText);
        Assert.Equal("0.030 ms", vm.MaskText);
        Assert.Equal("0.020 ms", vm.CompositeText);
        Assert.Equal("0.420 ms", vm.CpuAvgText);
        Assert.Equal("0.420 ms", vm.CpuPeakText);
        Assert.Equal("正常", vm.BudgetText);
        Assert.False(vm.IsOverBudget);
        Assert.True(vm.ChartFrame.HasData);
        Assert.Equal(1, vm.ChartFrame.SourceCount);
        Assert.Equal(4, vm.SnapshotRows.Count);
        Assert.Same(vm.SnapshotRows[0], vm.SelectedLightRow);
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
        Assert.Equal("—", vm.ExposureText);
    }

    [Fact]
    public void SnapshotCanBeTruncated()
    {
        var vm = new LightingTabViewModel();
        PerfSample sample = Sample(lightEntries: 64) with { LightsTruncated = true };
        vm.Append(sample);
        vm.Refresh();

        Assert.Equal("64+ 条", vm.LightDataText);
    }

    [Fact]
    public void OverBudgetIntervalBecomesOneEvent()
    {
        var vm = new LightingTabViewModel();
        vm.Append(Sample(lights: 300, t: 1000));
        vm.Append(Sample(lights: 400, t: 1500));
        vm.Append(Sample(lights: 2, t: 2000));
        vm.Refresh();

        LightEventViewModel item = Assert.Single(vm.Events);
        Assert.Equal("光源超预算", item.Type);
        Assert.Equal("1.0 s", item.DurationText);
        Assert.Contains("400", item.PeakText);
    }

    [Fact]
    public void TimingAverageAndPeakUseWindowSamples()
    {
        var vm = new LightingTabViewModel();
        vm.Append(Sample(t: 1000, cpu: 0.10, mask: 0.01, composite: 0.02));
        vm.Append(Sample(t: 2000, cpu: 0.30, mask: 0.03, composite: 0.04));
        vm.Refresh();

        Assert.Equal("0.200 ms", vm.CpuAvgText);
        Assert.Equal("0.300 ms", vm.CpuPeakText);
        Assert.Equal("0.020 ms", vm.MaskAvgText);
        Assert.Equal("0.030 ms", vm.MaskPeakText);
        Assert.Equal("0.030 ms", vm.CompositeAvgText);
        Assert.Equal("0.040 ms", vm.CompositePeakText);
    }

    [Fact]
    public void ActiveEventIsVisibleBeforeRecovery()
    {
        var vm = new LightingTabViewModel();
        vm.Append(Sample(lights: 300, t: 1000));
        vm.Refresh();

        Assert.True(vm.HasActiveEvents);
        LightEventViewModel active = Assert.Single(vm.FilteredActiveEvents);
        Assert.Equal("光源超预算", active.Type);
        Assert.Empty(vm.FilteredEvents);
    }

    [Fact]
    public void EventTypeFilterAppliesToCompletedEvents()
    {
        var vm = new LightingTabViewModel();
        vm.Append(Sample(lights: 300, commits: 1, t: 1000));
        vm.Append(Sample(lights: 2, commits: 1, t: 2000));
        vm.Append(Sample(lights: 2, commits: 9, t: 3000));
        vm.Append(Sample(lights: 2, commits: 1, t: 4000));
        vm.Refresh();

        Assert.Equal(2, vm.FilteredEvents.Count);
        vm.EventFilter = "光源";
        Assert.Single(vm.FilteredEvents);
        Assert.Equal("光源超预算", vm.FilteredEvents[0].Type);
        vm.EventFilter = "合成";
        Assert.Single(vm.FilteredEvents);
        Assert.Equal("合成超预算", vm.FilteredEvents[0].Type);
    }

    [Fact]
    public void FrozenSnapshotKeepsRowsAndAge()
    {
        var vm = new LightingTabViewModel();
        vm.Append(Sample(t: 1000, lightEntries: 4));
        vm.Refresh();
        vm.IsSnapshotFrozen = true;

        vm.Append(Sample(t: 3000, lightEntries: 5));
        vm.Refresh();

        Assert.Equal(4, vm.SnapshotRows.Count);
        Assert.Contains("s 前", vm.SnapshotAgeText);

        vm.IsSnapshotFrozen = false;
        Assert.Equal(5, vm.SnapshotRows.Count);
    }

    [Fact]
    public void ExitedEngineShowsDashesInsteadOfZero()
    {
        var vm = new LightingTabViewModel();
        vm.Append(Sample(lights: 0, occluders: 0, commits: 0, fill: 0.0));
        vm.SetEngineState(LivenessKind.Exited);
        vm.Refresh();

        Assert.Equal("—", vm.LightsText);
        Assert.Equal("—", vm.FillText);
        Assert.Equal("—", vm.CpuText);
        Assert.False(vm.ChartFrame.HasData);
        Assert.Contains("已退出", vm.StatusText);
    }

    [Fact]
    public void ClearReturnsToEmptyState()
    {
        var vm = new LightingTabViewModel();
        vm.Append(Sample());
        vm.Refresh();
        vm.Clear();

        Assert.Equal("—", vm.LightsText);
        Assert.Equal("—", vm.LightDataText);
        Assert.Equal("（无 perf 数据）", vm.StatusText);
    }
}
