using System;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 一帧性能图的数据快照：只含普通数组，不引用 LiveCharts。
/// View 负责把 (T, FrameMs) 映射成图表库的点。
/// </summary>
public sealed record PerfChartFrame(
    long[] T,
    double[] FrameMs,
    int WindowSeconds,
    long LatestT,
    int SourceCount)
{
    public bool HasData => T.Length > 0;

    public static PerfChartFrame Empty(int windowSeconds)
        => new(Array.Empty<long>(), Array.Empty<double>(), windowSeconds, 0, 0);
}
