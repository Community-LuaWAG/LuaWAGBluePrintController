using System;
using System.IO;

namespace LuaWAGBluePrintController.Tests;

public class PerfArchiveTests
{
    [Fact]
    public void AttachNoticesPreviousPerfLog()
    {
        string root = Path.Combine(Path.GetTempPath(),
            "bpc-archive-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "debug"));
        File.WriteAllText(Path.Combine(root, "debug", "perf_log.previous.jsonl"), "{}\n");
        File.WriteAllText(Path.Combine(root, "debug", "pool_log.previous.jsonl"), "{}\n");
        File.WriteAllText(Path.Combine(root, "debug", "errors.previous.jsonl"), "{}\n");
        try
        {
            var vm = new ViewModels.MainViewModel(new AppSettings());
            vm.Attach(Path.Combine(root, "LuaWAG.exe"));

            Assert.Contains("归档", vm.StatusText, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
