using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows.Threading;

using LuaWAGBluePrintController.ViewModels;

namespace LuaWAGBluePrintController.Tests;

public sealed class ValidationTabViewModelTests
{
    [Fact]
    public void PassedCheckShowsFourFilesAndNoIssues()
    {
        OnStaDispatcher(async () =>
        {
            string dir = NewDir();
            try
            {
                WriteSession(dir);
                WritePerf(dir);
                WritePool(dir);

                var vm = new ValidationTabViewModel { DebugDirectory = dir };
                await vm.RunCheckAsync();

                Assert.Equal(ValidationStatus.Passed, vm.Status);
                Assert.Equal("0", vm.ErrorCountText);
                Assert.Equal("0", vm.WarningCountText);
                Assert.Equal(4, vm.Files.Count);
                Assert.Empty(vm.Issues);
                Assert.Contains("没有发现 error", vm.EmptyText);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    [Fact]
    public void FailedCheckExposesStructuredIssuesAndFileRows()
    {
        OnStaDispatcher(async () =>
        {
            string dir = NewDir();
            try
            {
                WriteSession(dir);
                WritePerf(dir, frame: -1);
                WritePool(dir);

                var vm = new ValidationTabViewModel { DebugDirectory = dir };
                await vm.RunCheckAsync();

                Assert.Equal(ValidationStatus.Failed, vm.Status);
                Assert.Equal("1", vm.ErrorCountText);
                Assert.Single(vm.Issues);
                Assert.Equal("perf_log.jsonl", vm.Issues[0].File);
                Assert.Contains("frame 必须", vm.Issues[0].Message);
                Assert.Equal("error", vm.Issues[0].SeverityText);
                Assert.Equal("正常（无错误）", vm.Files.Single(f => f.Name == "errors.jsonl").StatusText);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    [Fact]
    public void CapTextReportsTrueCountWhenIssuesAreCapped()
    {
        OnStaDispatcher(async () =>
        {
            string dir = NewDir();
            try
            {
                WriteSession(dir);
                File.WriteAllText(Path.Combine(dir, "perf_log.jsonl"),
                    string.Concat(Enumerable.Range(0, 21).Select(i =>
                        "{\"version\":1,\"session\":1000,\"t\":1001,\"frame\":-1,"
                        + "\"target_fps\":60.0,\"containers\":0,\"draw_calls\":0,\"frame_ms\":0.1}\n")));
                WritePool(dir);

                var vm = new ValidationTabViewModel { DebugDirectory = dir };
                await vm.RunCheckAsync();

                Assert.Equal(21, int.Parse(vm.ErrorCountText));
                Assert.True(vm.HasCapText);
                Assert.Contains("每个文件最多显示", vm.CapText);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    [Fact]
    public void ValidationContextDistinguishesLastRunFromLiveEngine()
    {
        OnStaDispatcher(async () =>
        {
            string dir = NewDir();
            try
            {
                WriteSession(dir);
                WritePerf(dir);
                WritePool(dir);

                var offline = new ValidationTabViewModel { DebugDirectory = dir };
                offline.SetRunEnvironment(LivenessKind.Exited, 1000);
                await offline.RunCheckAsync();
                Assert.Contains("上一次运行", offline.RunContextText);
                Assert.Contains("已退出", offline.LastRunText);

                var live = new ValidationTabViewModel { DebugDirectory = dir };
                live.SetRunEnvironment(LivenessKind.Running, 1000);
                await live.RunCheckAsync();
                Assert.Contains("引擎运行中", live.RunContextText);
                Assert.Contains("运行中", live.LastRunText);

                var unknown = new ValidationTabViewModel { DebugDirectory = dir };
                unknown.SetRunEnvironment(LivenessKind.Unknown, 0);
                await unknown.RunCheckAsync();
                Assert.Contains("未连接引擎", unknown.RunContextText);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    [Fact]
    public void MissingDirectoryIsFatal()
    {
        OnStaDispatcher(async () =>
        {
            string dir = Path.Combine(Path.GetTempPath(), "bpc-missing-" + Guid.NewGuid().ToString("N"));
            var vm = new ValidationTabViewModel { DebugDirectory = dir };
            await vm.RunCheckAsync();

            Assert.Equal(ValidationStatus.Fatal, vm.Status);
            Assert.Empty(vm.Issues);
        });
    }

    [Fact]
    public void DirectoryChangeClearsOldResults()
    {
        OnStaDispatcher(async () =>
        {
            string dir = NewDir();
            try
            {
                WriteSession(dir);
                WritePerf(dir);
                WritePool(dir);

                var vm = new ValidationTabViewModel { DebugDirectory = dir };
                await vm.RunCheckAsync();
                Assert.Equal(ValidationStatus.Passed, vm.Status);

                vm.DebugDirectory = dir + "-other";

                Assert.Equal(ValidationStatus.NotRun, vm.Status);
                Assert.Empty(vm.Issues);
                Assert.Empty(vm.Files);
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        });
    }

    private static string NewDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "bpc-validation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }

    private static void WriteSession(string dir) =>
        File.WriteAllText(Path.Combine(dir, "session.json"),
            "{\"version\":1,\"pid\":1,\"started_at\":1000,"
            + "\"project\":\"Luminosa\",\"engine\":\"0.2.0\"}\n");

    private static void WritePerf(string dir, long frame = 0) =>
        File.WriteAllText(Path.Combine(dir, "perf_log.jsonl"),
            "{\"version\":1,\"session\":1000,\"t\":1001,\"frame\":" + frame
            + ",\"target_fps\":60.0,\"containers\":0,\"draw_calls\":0,\"frame_ms\":0.1}\n");

    private static void WritePool(string dir) =>
        File.WriteAllText(Path.Combine(dir, "pool_log.jsonl"),
            "{\"version\":1,\"session\":1000,\"t\":1001,\"frame\":0,"
            + "\"pools\":[{\"name\":\"p\",\"capacity\":10,\"active\":1}]}\n");

    private static void OnStaDispatcher(Func<Task> action)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(
                new DispatcherSynchronizationContext(dispatcher));

            dispatcher.BeginInvoke(new Action(async () =>
            {
                try
                {
                    await action();
                }
                catch (Exception ex)
                {
                    error = ex;
                }
                finally
                {
                    dispatcher.BeginInvokeShutdown(DispatcherPriority.Background);
                }
            }));

            Dispatcher.Run();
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
