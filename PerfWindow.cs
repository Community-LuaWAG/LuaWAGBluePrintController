namespace LuaWAGBluePrintController;

/// <summary>
/// 性能曲线的显示窗口档位（V3 §6.3 / §13.7）。
///
/// 【只有一个来源】默认值、合法档位、缓冲上限都从这里取；
///   AppSettings、SettingsTabViewModel、PerformanceTabViewModel 不得各写一套。
/// </summary>
internal static class PerfWindow
{
    public const int DefaultSeconds = 30;

    /// <summary>缓冲最长保留时间；与当前选中的显示窗口解耦。</summary>
    public const int HistorySeconds = 120;

    public static readonly int[] Options = { 15, 30, 60, 120 };

    public static bool IsValid(int seconds) => seconds is 15 or 30 or 60 or 120;

    public static int Normalize(int seconds) => IsValid(seconds) ? seconds : DefaultSeconds;
}
