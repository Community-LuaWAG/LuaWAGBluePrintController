using System.IO;
using System.Runtime.ExceptionServices;

using LuaWAGBluePrintController.Protocol;
using LuaWAGBluePrintController.ViewModels;

namespace LuaWAGBluePrintController.Tests;

public sealed class ErrorTabViewModelTests
{
    [Fact]
    public void L1IsIgnoredAndDedupeCountsOccurrences()
    {
        OnSta(() =>
        {
            var vm = new ErrorTabViewModel();

            vm.Accept(Error(1, "record", "ignored", "noise", 1));
            Assert.Empty(vm.Items);

            ErrorRow row = Error(1, "warn", "w1", "same sentence", 100);
            vm.Accept(row);
            vm.Accept(Error(1, "warn", "w1", "same sentence", 200));

            ErrorRowViewModel item = Assert.Single(vm.Items);
            Assert.Equal("L2", item.LevelCode);
            Assert.Equal(2, item.Count);
            Assert.Equal("×2", item.CountText);
            Assert.Equal("w1", item.Where);
            Assert.Equal(100, item.FirstT);
            Assert.Equal(200, item.LastT);
            Assert.Contains("L2 1", vm.SummaryText);
            Assert.StartsWith("最后一条：", vm.LastEventText);
        });
    }

    [Fact]
    public void L4UsesRawContextAndStaysOnTop()
    {
        OnSta(() =>
        {
            var vm = new ErrorTabViewModel();
            vm.Accept(Error(1, "warn", "w", "repeat", 100));
            vm.Accept(Error(1, "warn", "w", "repeat", 110));
            vm.Accept(Error(1, "raise", "r", "cause", 120));
            vm.Accept(Error(1, "terminate", "t", "boom", 130));

            Assert.True(vm.Items[0].IsL4);
            Assert.Equal(3, vm.Items.Count);
            Assert.Contains("[L2] repeat", vm.LastWordsText);
            Assert.Equal(2, vm.LastWordsText.Split("[L2] repeat").Length - 1);
            Assert.Contains("[L3] cause", vm.LastWordsText);
            Assert.Contains("[L4] boom", vm.LastWordsText);
        });
    }

    [Fact]
    public void FiveHundredRowsEvictAndReappearanceIsNew()
    {
        OnSta(() =>
        {
            var vm = new ErrorTabViewModel();
            for (int i = 0; i < 501; i++)
            {
                vm.Accept(Error(1, "warn", "w", "s" + i.ToString(), i + 1));
            }

            Assert.Equal(ErrorTabViewModel.MaxErrors, vm.Items.Count);
            Assert.Contains("已淘汰 1 种", vm.TrimText);

            vm.Accept(Error(1, "warn", "w", "s0", 9999));
            Assert.Equal(ErrorTabViewModel.MaxErrors, vm.Items.Count);
            Assert.Equal("×1", vm.Items.First(row => row.Sentence == "s0").CountText);
        });
    }

    [Fact]
    public void FirstVisibleErrorIsSelectedAutomatically()
    {
        OnSta(() =>
        {
            var vm = new ErrorTabViewModel();
            vm.Accept(Error(1, "warn", "w1", "first", 100));
            vm.Accept(Error(1, "raise", "r1", "second", 200));

            Assert.NotNull(vm.Selected);
            Assert.Same(vm.Items[0], vm.Selected);

            vm.LevelFilter = "L3";
            Assert.NotNull(vm.Selected);
            Assert.Equal("L3", vm.Selected.LevelCode);
        });
    }

    [Fact]
    public void ClearKeepsCrashNoteButResetsErrorState()
    {
        OnSta(() =>
        {
            var vm = new ErrorTabViewModel
            {
                CrashNote = "上一次会话以 terminate 结束：x",
            };
            vm.Accept(Error(1, "terminate", "t", "boom", 100));

            vm.Clear();

            Assert.Empty(vm.Items);
            Assert.Equal("上一次会话以 terminate 结束：x", vm.CrashNote);
            Assert.False(vm.HadTerminate);
            Assert.Equal("L2 0 · L3 0 · L4 0 · 去重 0 条", vm.SummaryText);
        });
    }

    [Fact]
    public void EmptyStateExplainsMissingFile()
    {
        OnSta(() =>
        {
            var vm = new ErrorTabViewModel();

            vm.Refresh(false);
            Assert.True(vm.IsEmpty);
            Assert.Contains("errors.jsonl 不存在是正常的", vm.EmptyText);

            vm.Refresh(true);
            Assert.Equal("本会话没有错误记录。", vm.EmptyText);
        });
    }

    [Fact]
    public void HistoricalTerminateCanBeLoadedAtStartup()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path,
                "{\"version\":1,\"session\":1,\"t\":1000,\"frame\":10,\"level\":\"terminate\","
                + "\"cls\":\"c\",\"where\":\"w\",\"got\":\"g\",\"want\":\"x\","
                + "\"file\":\"a.lua\",\"line\":1,\"sentence\":\"boom\"}\n");

            var vm = new ErrorTabViewModel();
            vm.LoadHistoricalTerminate(path);

            Assert.Contains("boom", vm.CrashNote);
            Assert.True(vm.HasCrashNote);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static ErrorRow Error(long t, string level, string where, string sentence, long at) =>
        new(1, level, "cls", where, "got", "want", "file.lua", 7, sentence, at, t);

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
