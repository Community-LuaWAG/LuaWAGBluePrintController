using System;
using System.IO;
using System.Linq;
using System.Threading;

using LuaWAGBluePrintController.ViewModels;

using Xunit;

namespace LuaWAGBluePrintController.Tests;

public sealed class NodeTabViewModelTests
{
    [Fact]
    public void LoadsFormatOneAndRejectsUnknownFormat()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"), "");
            File.WriteAllText(Path.Combine(dir, "scan.json"), ScanJson(1, "a", "b"));

            var vm = new NodeTabViewModel();
            vm.SetInspector(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"));
            Assert.Equal(2, vm.Nodes.Count);
            Assert.Contains("a", vm.Nodes.Select(n => n.Id));

            File.WriteAllText(Path.Combine(dir, "scan.json"), ScanJson(2, "c"));
            vm.LoadScan();
            Assert.Equal(2, vm.Nodes.Count);
            Assert.Contains("format", vm.StatusText);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void CurrentNodeIsHighlighted()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"), "");
            File.WriteAllText(Path.Combine(dir, "scan.json"), ScanJson(1, "a", "b"));
            File.WriteAllText(Path.Combine(dir, "state.json"), "{\"node\":\"a\"}");

            var vm = new NodeTabViewModel();
            vm.SetInspector(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"));
            vm.SetDebugDirectory(dir);
            vm.SetEngineState(LivenessKind.Running);
            vm.RefreshCurrentNode();

            NodeRowView a = vm.Nodes.Single(n => n.Id == "a");
            NodeRowView b = vm.Nodes.Single(n => n.Id == "b");
            Assert.True(a.IsCurrent);
            Assert.False(b.IsCurrent);
            Assert.Contains("当前：a", vm.CurrentNodeText);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void SearchCountAndReloadSelectionArePreserved()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"), "");
            File.WriteAllText(Path.Combine(dir, "scan.json"), ScanJson(1, "a", "b"));

            var vm = new NodeTabViewModel();
            vm.SetInspector(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"));
            Assert.Equal("2 / 2", vm.VisibleCountText);

            vm.SearchText = "b";
            Assert.Equal("1 / 2", vm.VisibleCountText);
            vm.SearchText = string.Empty;
            Assert.Equal("2 / 2", vm.VisibleCountText);

            vm.SelectedNode = vm.Nodes.Single(n => n.Id == "a");
            vm.LoadScan();
            Assert.Equal("a", vm.SelectedNode?.Id);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void CurrentNodeShowsAgeAndMissingFromList()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"), "");
            File.WriteAllText(Path.Combine(dir, "scan.json"), ScanJson(1, "a"));
            File.WriteAllText(Path.Combine(dir, "state.json"), "{\"node\":\"b\"}");

            var vm = new NodeTabViewModel();
            vm.SetInspector(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"));
            vm.SetDebugDirectory(dir);
            vm.SetEngineState(LivenessKind.Running);
            vm.RefreshCurrentNode();

            Assert.Contains("当前：b", vm.CurrentNodeText);
            Assert.Contains("秒前", vm.CurrentNodeText);
            Assert.Contains("不在 scan.json 清单里", vm.CurrentNodeText);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void ExitedEngineClearsCurrentNode()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"), "");
            File.WriteAllText(Path.Combine(dir, "scan.json"), ScanJson(1, "a"));
            File.WriteAllText(Path.Combine(dir, "state.json"), "{\"node\":\"a\"}");

            var vm = new NodeTabViewModel();
            vm.SetInspector(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"));
            vm.SetDebugDirectory(dir);
            vm.SetEngineState(LivenessKind.Running);
            vm.RefreshCurrentNode();
            Assert.True(vm.Nodes.Single().IsCurrent);

            vm.SetEngineState(LivenessKind.Exited);
            vm.RefreshCurrentNode();
            Assert.Contains("当前：—", vm.CurrentNodeText);
            Assert.False(vm.Nodes.Single().IsCurrent);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void JumpRequiresReachableEngine()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"), "");
            File.WriteAllText(Path.Combine(dir, "scan.json"), ScanJson(1, "a"));
            var vm = new NodeTabViewModel();
            vm.SetInspector(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"));
            vm.SetDebugDirectory(dir);
            vm.SetControlDirectory(dir);
            vm.ManualId = "a";

            vm.SetEngineState(LivenessKind.Exited);
            Assert.False(vm.JumpCommand.CanExecute(null));

            vm.SetEngineState(LivenessKind.Running);
            Assert.True(vm.JumpCommand.CanExecute(null));

            vm.SetEngineState(LivenessKind.Stuck);
            Assert.True(vm.JumpCommand.CanExecute(null));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void JumpIsVerifiedAgainstStateFile()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"), "");
            File.WriteAllText(Path.Combine(dir, "scan.json"), ScanJson(1, "a", "b"));
            File.WriteAllText(Path.Combine(dir, "state.json"), "{\"node\":\"a\"}");

            var vm = new NodeTabViewModel();
            vm.SetInspector(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"));
            vm.SetDebugDirectory(dir);
            vm.SetControlDirectory(dir);
            vm.SetEngineState(LivenessKind.Running);
            vm.ManualId = "b";
            vm.JumpCommand.Execute(null);

            Assert.True(File.Exists(Path.Combine(dir, "command.txt")));
            Assert.Contains("等待引擎读取", vm.StatusText);

            File.WriteAllText(Path.Combine(dir, "state.json"), "{\"node\":\"b\"}");
            vm.RefreshCurrentNode();
            Assert.Contains("已到达 b", vm.StatusText);
            Assert.True(vm.Nodes.Single(n => n.Id == "b").IsCurrent);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void JumpTimesOutWhenStateDoesNotChange()
    {
        string dir = TempDir();
        try
        {
            File.WriteAllText(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"), "");
            File.WriteAllText(Path.Combine(dir, "scan.json"), ScanJson(1, "a", "b"));
            File.WriteAllText(Path.Combine(dir, "state.json"), "{\"node\":\"a\"}");

            var vm = new NodeTabViewModel();
            vm.SetInspector(Path.Combine(dir, "LuminosaGraphNodeInspector.exe"));
            vm.SetDebugDirectory(dir);
            vm.SetControlDirectory(dir);
            vm.SetEngineState(LivenessKind.Running);
            vm.ManualId = "b";
            vm.JumpCommand.Execute(null);

            Thread.Sleep(1100);
            vm.RefreshCurrentNode();
            Assert.Contains("未到达 b", vm.StatusText);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private static string ScanJson(int format, params string[] ids)
    {
        string nodes = string.Join(",",
            ids.Select(id =>
                $"{{\"id\":\"{id}\",\"kind\":\"stage\",\"cluster\":\"c\",\"entry\":false,\"terminal\":false}}"));
        return "{\"format\":" + format + ",\"summary\":{\"nodes\":" + ids.Length +
               ",\"edges\":0,\"dynamic\":0},\"nodes\":[" + nodes + "]}";
    }

    private static string TempDir()
    {
        string dir = Path.Combine(Path.GetTempPath(), "luaWagNodeTest_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        return dir;
    }
}
