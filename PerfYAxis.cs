namespace LuaWAGBluePrintController;

/// <summary>
/// 性能页纵轴刻度。
///
/// Linear：0–133.3 ms，等距毫秒。
/// Sqrt：0–144 ms，按 sqrt(ms) 映射，放大低耗时。
/// </summary>
public enum PerfYAxis
{
    Linear,
    Sqrt,
}
