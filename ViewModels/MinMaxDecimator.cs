using System;
using System.Collections.Generic;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 按像素列做 min/max 抽稀（V3 §6.5）。
///
/// 【不照抄 §6.5 的示例循环】示例是 O(columns × samples)，且单点列会把
///   同一个点加两次。这里一遍扫完，每列只留 min/max，单点列只输出一次。
/// 【顺序】按列从左到右；列内按时间先后输出上下包络。View 不再排序。
/// </summary>
internal static class MinMaxDecimator
{
    public static (long[] T, double[] FrameMs) Decimate(
        ReadOnlySpan<PerfSample> samples, int columns)
    {
        if (samples.Length == 0)
        {
            return (Array.Empty<long>(), Array.Empty<double>());
        }

        if (columns < 1 || samples.Length <= columns * 2)
        {
            return CopyAll(samples);
        }

        long t0 = samples[0].T;
        long t1 = samples[^1].T;
        long span = t1 - t0;
        if (span <= 0)
        {
            return CopyAll(samples);
        }

        int[] minIndex = new int[columns];
        int[] maxIndex = new int[columns];
        Array.Fill(minIndex, -1);
        Array.Fill(maxIndex, -1);

        for (int i = 0; i < samples.Length; i++)
        {
            long offset = samples[i].T - t0;
            int column = offset <= 0
                ? 0
                : offset >= span
                    ? columns - 1
                    : (int)(offset * columns / span);

            if (minIndex[column] < 0 ||
                samples[i].FrameMs < samples[minIndex[column]].FrameMs)
            {
                minIndex[column] = i;
            }
            if (maxIndex[column] < 0 ||
                samples[i].FrameMs > samples[maxIndex[column]].FrameMs)
            {
                maxIndex[column] = i;
            }
        }

        var t = new List<long>(columns * 2);
        var y = new List<double>(columns * 2);
        for (int column = 0; column < columns; column++)
        {
            int min = minIndex[column];
            int max = maxIndex[column];
            if (min < 0 && max < 0)
            {
                continue;
            }
            if (min == max)
            {
                Add(samples, min, t, y);
            }
            else if (samples[min].T <= samples[max].T)
            {
                Add(samples, min, t, y);
                Add(samples, max, t, y);
            }
            else
            {
                Add(samples, max, t, y);
                Add(samples, min, t, y);
            }
        }

        return (t.ToArray(), y.ToArray());
    }

    private static (long[] T, double[] FrameMs) CopyAll(ReadOnlySpan<PerfSample> samples)
    {
        var t = new long[samples.Length];
        var y = new double[samples.Length];
        for (int i = 0; i < samples.Length; i++)
        {
            t[i] = samples[i].T;
            y[i] = samples[i].FrameMs;
        }
        return (t, y);
    }

    private static void Add(
        ReadOnlySpan<PerfSample> samples, int index, List<long> t, List<double> y)
    {
        if (index < 0)
        {
            return;
        }
        t.Add(samples[index].T);
        y.Add(samples[index].FrameMs);
    }
}
