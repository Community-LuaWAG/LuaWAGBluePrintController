using System;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>光照预算利用率时间轴的一帧（固定 30 秒窗口）。</summary>
public sealed record LightChartFrame(
    long[] T,
    double[] LightUse,
    double[] CommitUse,
    double[] FillUse,
    int WindowSeconds,
    long LatestT,
    int SourceCount)
{
    public bool HasData => T.Length > 0;

    public static LightChartFrame Empty(int windowSeconds = 30)
        => new(Array.Empty<long>(), Array.Empty<double>(), Array.Empty<double>(),
               Array.Empty<double>(), windowSeconds, 0, 0);
}
