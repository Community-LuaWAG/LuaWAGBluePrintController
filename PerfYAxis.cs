namespace LuaWAGBluePrintController;

/// <summary>
/// 性能页纵轴刻度。
///
/// Linear：0–133.3 ms，等距毫秒。
/// Sqrt：0–144 ms，按 sqrt(ms) 映射，放大低耗时。
/// Log：0.01–1000 ms，每个数量级等高；≤0.01 压平。
/// </summary>
public enum PerfYAxis
{
    Linear,
    Sqrt,
    Log,
}
