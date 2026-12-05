using System.Runtime.ExceptionServices;

using LuaWAGBluePrintController.Protocol;
using LuaWAGBluePrintController.ViewModels;

namespace LuaWAGBluePrintController.Tests;

public sealed class ContainerTabViewModelTests
{
    [Fact]
    public void UpdateKeepsStableRowsAndOrder()
    {
        OnSta(() =>
        {
            var vm = new ContainerTabViewModel();
            vm.Update(Sample(1,
                new PoolSnapshot("b", 32767, 10),
                new PoolSnapshot("a", 32767, 20)));

            PoolRowViewModel b = vm.Pools[0];
            PoolRowViewModel a = vm.Pools[1];

            vm.Update(Sample(2,
                new PoolSnapshot("a", 32767, 30),
                new PoolSnapshot("b", 32767, 40)));

            Assert.Same(b, vm.Pools[0]);
            Assert.Same(a, vm.Pools[1]);
            Assert.Equal(40, b.Active);
            Assert.Equal(30, a.Active);
        });
    }

    [Fact]
    public void SummaryCountsWarningAndFullPools()
    {
        OnSta(() =>
        {
            var vm = new ContainerTabViewModel();
            vm.Update(Sample(1,
                new PoolSnapshot("a", 32767, 0),
                new PoolSnapshot("w", 32767, 26214),
                new PoolSnapshot("f", 32767, 32767)));

            Assert.Equal("池 3 个", vm.PoolCountText);
            Assert.Contains("占槽 58981 / 98301", vm.TotalsText);
            Assert.Contains("预警 1", vm.AlertText);
            Assert.Contains("满 1", vm.AlertText);
            Assert.StartsWith("最高：f 100.0%", vm.MaxText);
        });
    }

    [Fact]
    public void DisappearedPoolIsRemovedAndClearResets()
    {
        OnSta(() =>
        {
            var vm = new ContainerTabViewModel();
            vm.Update(Sample(1,
                new PoolSnapshot("a", 32767, 1),
                new PoolSnapshot("b", 32767, 2)));

            vm.Update(Sample(2, new PoolSnapshot("a", 32767, 3)));

            Assert.Single(vm.Pools);
            Assert.Equal("a", vm.Pools[0].Name);

            vm.Clear();

            Assert.Empty(vm.Pools);
            Assert.Equal("池 0 个", vm.PoolCountText);
            Assert.Equal("占槽 0 / 0（0.0%）", vm.TotalsText);
            Assert.Equal("等待池数据…", vm.StatusText);
        });
    }

    [Fact]
    public void ExitedEngineShowsDashesInsteadOfZeroPools()
    {
        OnSta(() =>
        {
            var vm = new ContainerTabViewModel();
            vm.Update(Sample(1, new PoolSnapshot("a", 32767, 1)));
            vm.SetEngineState(LivenessKind.Exited);
            vm.Refresh(true);

            Assert.Empty(vm.Pools);
            Assert.Equal("池 — 个", vm.PoolCountText);
            Assert.Equal("占槽 — / —", vm.TotalsText);
            Assert.Contains("已退出", vm.StatusText);
        });
    }

    [Fact]
    public void SearchHideEmptyAndSortAffectOnlyTheView()
    {
        OnSta(() =>
        {
            var vm = new ContainerTabViewModel();
            vm.Update(Sample(1,
                new PoolSnapshot("b", 32767, 0),
                new PoolSnapshot("a", 32767, 1),
                new PoolSnapshot("c", 32767, 2)));

            vm.SearchText = "B";
            Assert.Single(vm.Filtered.Cast<PoolRowViewModel>());

            vm.SearchText = string.Empty;
            vm.HideEmpty = true;
            Assert.DoesNotContain(
                vm.Filtered.Cast<PoolRowViewModel>(),
                row => row.Name == "b");

            vm.HideEmpty = false;
            vm.SortMode = 1;
            Assert.Equal(
                new[] { "a", "b", "c" },
                vm.Filtered.Cast<PoolRowViewModel>().Select(row => row.Name));

            Assert.Equal(3, vm.Pools.Count);
        });
    }

    [Fact]
    public void EmptyStateDistinguishesMissingFileFromNoPools()
    {
        OnSta(() =>
        {
            var vm = new ContainerTabViewModel();
            vm.SetEngineState(LivenessKind.Running);

            vm.Refresh(false);
            Assert.Equal("本会话没有池数据", vm.StatusText);

            vm.Refresh(true);
            Assert.Equal("本会话没有创建池", vm.StatusText);

            vm.Update(Sample(1, new PoolSnapshot("a", 32767, 1)));
            vm.Refresh(true);
            Assert.StartsWith("池数据正常", vm.StatusText);
        });
    }

    private static PoolSample Sample(long t, params PoolSnapshot[] pools) =>
        new(1, t, t, new List<PoolSnapshot>(pools));

    private static void OnSta(Action action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (error is not null)
        {
            ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}
