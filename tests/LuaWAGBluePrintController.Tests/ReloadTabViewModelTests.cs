using System;
using System.IO;
using System.Linq;

using LuaWAGBluePrintController.ViewModels;

using Xunit;

namespace LuaWAGBluePrintController.Tests;

public sealed class ReloadTabViewModelTests
{
    [Fact]
    public void PollReadsP0Fields()
    {
        string dir = TempDir();
        try
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            File.WriteAllText(Path.Combine(dir, "reload_status.json"), $$"""
            {
              "reload_id": 12,
              "scope": "scripts",
              "phase": "preflight",
              "t": {{now}},
              "message": "检查中",
              "errors": [{"path":"Luminosa/Project/main.lua","message":"unexpected symbol"}],
              "total_errors": 3,
              "truncated": true,
              "old_state_usable": true,
              "session": "123",
              "progress": {"checked":37,"total":120}
            }
            """);

            var vm = new ReloadTabViewModel();
            vm.Attach(dir, dir);
            vm.SetExpectedSession(123);
            vm.Poll();

            Assert.Equal("preflight", vm.PhaseText);
            Assert.Equal("预检中", vm.StatusText);
            Assert.Contains("reload_id 12", vm.ReloadMetaText);
            Assert.Contains("已检查 37 / 120", vm.ProgressText);
            Assert.True(vm.HasProgress);
            Assert.Equal("共 3 条错误（仅显示前 1 条）", vm.ErrorSummaryText);
            Assert.Contains("main.lua", vm.ErrorsText);
            Assert.Single(vm.VisibleErrors);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ErrorsDefaultToTwentyAndExpandToAll()
    {
        string dir = TempDir();
        try
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string errorJson = string.Join(",",
                Enumerable.Range(0, 25).Select(i =>
                    $"{{\"path\":\"p{i}.lua\",\"message\":\"e{i}\"}}"));
            string status =
                "{\"reload_id\":21,\"scope\":\"scripts\",\"phase\":\"rejected\","
                + "\"t\":" + now + ",\"message\":\"\",\"errors\":[" + errorJson + "],"
                + "\"total_errors\":25,\"truncated\":false,"
                + "\"old_state_usable\":true,\"session\":\"123\"}";
            File.WriteAllText(Path.Combine(dir, "reload_status.json"), status);

            var vm = new ReloadTabViewModel();
            vm.Attach(dir, dir);
            vm.SetExpectedSession(123);
            vm.Poll();

            Assert.Equal(20, vm.VisibleErrors.Count);
            Assert.True(vm.CanExpandErrors);
            Assert.Equal("显示全部", vm.ErrorToggleText);

            vm.ToggleErrorsCommand.Execute(null);
            Assert.Equal(25, vm.VisibleErrors.Count);
            Assert.Equal("收起", vm.ErrorToggleText);

            vm.ToggleErrorsCommand.Execute(null);
            Assert.Equal(20, vm.VisibleErrors.Count);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void StatusMessageEqualPhaseTextIsNotShownTwice()
    {
        string dir = TempDir();
        try
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            File.WriteAllText(Path.Combine(dir, "reload_status.json"), $$"""
            {"reload_id":14,"scope":"scripts","phase":"committed","t":{{now}},"message":"已提交；运行时错误见错误面板","errors":[],"total_errors":0,"truncated":false,"old_state_usable":false,"session":"123"}
            """);

            var vm = new ReloadTabViewModel();
            vm.Attach(dir, dir);
            vm.SetExpectedSession(123);
            vm.Poll();

            Assert.Equal("已提交；运行时错误见错误面板", vm.StatusText);
            Assert.Equal(string.Empty, vm.MessageText);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void StaleStatusIsIgnoredAfterCommand()
    {
        string dir = TempDir();
        try
        {
            long before = DateTimeOffset.UtcNow.AddSeconds(-5).ToUnixTimeMilliseconds();
            string oldStatus = $$"""
            {"reload_id":12,"scope":"scripts","phase":"committed","t":{{before}},"message":"旧状态","errors":[],"total_errors":0,"truncated":false,"old_state_usable":false,"session":"123"}
            """;
            File.WriteAllText(Path.Combine(dir, "reload_status.json"), oldStatus);

            var vm = new ReloadTabViewModel();
            vm.Attach(dir, dir);
            vm.SetExpectedSession(123);
            vm.SetEngineState(LivenessKind.Running);
            vm.Poll();
            Assert.Equal("committed", vm.PhaseText);

            vm.ReloadCommand.Execute(null);
            File.WriteAllText(Path.Combine(dir, "reload_status.json"), oldStatus);
            vm.Poll();
            Assert.Equal("请求中", vm.PhaseText);

            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string newStatus =
                "{\"reload_id\":13,\"scope\":\"scripts\",\"phase\":\"preflight\","
                + "\"t\":" + now + ",\"message\":\"\",\"errors\":[],"
                + "\"total_errors\":0,\"truncated\":false,"
                + "\"old_state_usable\":true,\"session\":\"123\","
                + "\"progress\":{\"checked\":1,\"total\":10}}";
            File.WriteAllText(Path.Combine(dir, "reload_status.json"), newStatus);
            vm.Poll();
            Assert.Equal("preflight", vm.PhaseText);
            Assert.True(vm.HasProgress);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void SessionMismatchIsIgnored()
    {
        string dir = TempDir();
        try
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            File.WriteAllText(Path.Combine(dir, "reload_status.json"), $$"""
            {"reload_id":1,"scope":"scripts","phase":"rejected","t":{{now}},"message":"","errors":[],"total_errors":0,"truncated":false,"old_state_usable":true,"session":"999"}
            """);

            var vm = new ReloadTabViewModel();
            vm.Attach(dir, dir);
            vm.SetExpectedSession(123);
            vm.Poll();

            Assert.Equal("idle", vm.PhaseText);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ExitedEngineDisablesReloadAndShowsAlert()
    {
        string dir = TempDir();
        try
        {
            var vm = new ReloadTabViewModel();
            vm.Attach(dir, dir);
            vm.SetEngineState(LivenessKind.Exited);

            Assert.False(vm.CanReload);
            Assert.Contains("已退出/失联", vm.AlertText);

            vm.SetEngineState(LivenessKind.Running);
            Assert.True(vm.CanReload);
            Assert.Equal(string.Empty, vm.AlertText);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void CommittingWithoutFreshStatusShowsStuckWarning()
    {
        string dir = TempDir();
        try
        {
            long old = DateTimeOffset.UtcNow.AddSeconds(-6).ToUnixTimeMilliseconds();
            File.WriteAllText(Path.Combine(dir, "reload_status.json"), $$"""
            {"reload_id":30,"scope":"scripts","phase":"committing","t":{{old}},"message":"","errors":[],"total_errors":0,"truncated":false,"old_state_usable":false,"session":"123"}
            """);

            var vm = new ReloadTabViewModel();
            vm.Attach(dir, dir);
            vm.SetExpectedSession(123);
            vm.SetEngineState(LivenessKind.Running);
            vm.Poll();

            Assert.Equal("committing", vm.PhaseText);
            Assert.Contains("可能卡住", vm.AlertText);
            Assert.False(vm.CanReload);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void StuckEngineStillAllowsReloadWithWarning()
    {
        string dir = TempDir();
        try
        {
            var vm = new ReloadTabViewModel();
            vm.Attach(dir, dir);
            vm.SetEngineState(LivenessKind.Stuck);

            Assert.True(vm.CanReload);
            Assert.Contains("仍可尝试重载", vm.AlertText);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "luaWagReloadTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}

