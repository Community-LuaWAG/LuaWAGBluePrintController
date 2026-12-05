namespace LuaWAGBluePrintController.ViewModels;

/// <summary>reload_status.errors 的一行；引擎当前只提供 path / message。</summary>
public sealed record ReloadErrorViewModel(string Path, string Message);
