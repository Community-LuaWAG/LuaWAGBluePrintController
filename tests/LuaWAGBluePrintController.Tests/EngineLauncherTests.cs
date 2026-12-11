using System;
using System.IO;
using System.Linq;

namespace LuaWAGBluePrintController.Tests;

public class EngineLauncherTests
{
    [Fact]
    public void StartInfoInjectsDiagnosticsControlAndNoFocusPause()
    {
        var engineDir = Path.Combine(Path.GetTempPath(), "LuaWAG Engine with spaces");
        var engine = Path.Combine(engineDir, "LuaWAG.exe");
        var control = Path.Combine(Path.GetTempPath(), "BPC Control with spaces");

        var info = EngineLauncher.CreateStartInfo(engine, control);

        Assert.Equal(Path.GetFullPath(engine), info.FileName);
        Assert.Equal(engineDir, info.WorkingDirectory);
        Assert.Equal(new[]
        {
            "--diagnostics",
            "--control=" + Path.TrimEndingDirectorySeparator(Path.GetFullPath(control)),
            "--no-focus-pause",
        }, info.ArgumentList.ToArray());
    }

    [Fact]
    public void StartInfoUsesArgumentListNotOneCommandString()
    {
        var info = EngineLauncher.CreateStartInfo(
            Path.Combine(Path.GetTempPath(), "dir with spaces", "LuaWAG.exe"),
            Path.Combine(Path.GetTempPath(), "bpc dir"));

        Assert.Empty(info.Arguments);
        Assert.Equal(3, info.ArgumentList.Count);
        Assert.Contains(info.ArgumentList, a => a.Contains("--control=", StringComparison.Ordinal));
    }
}
