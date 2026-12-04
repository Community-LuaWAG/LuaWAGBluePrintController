namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 光照页：先搭 UI 框架。
///
/// 【为什么是空页】控制台是纯文件读取；引擎目前没有 light_log 导出，
///   只有 Lua 侧 wag.light.stats()，控制台拿不到。
/// 【下一轮】引擎补 1 Hz 光照统计导出后，这个 VM 再接数据。
/// </summary>
public sealed class LightingTabViewModel : ObservableObject
{
    private string _statusText = "数据层待接入：等待引擎写出光照统计文件。";

    public string StatusText
    {
        get => _statusText;
        set => Set(ref _statusText, value);
    }
}
