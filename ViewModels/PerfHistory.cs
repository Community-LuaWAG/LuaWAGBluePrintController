using System;
using System.Collections.Generic;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 性能样本的显示缓冲（V3 §6.3.1）。
///
/// 【为什么按时间裁、不按条数裁】目标帧率可变；固定条数会让“120 秒”变成
///   “120 秒 × 当前帧率”的隐式语义。这里只保留最长 120 秒的原始样本，
///   显示时再按设置页选中的 15 / 30 / 60 / 120 秒截取。
/// 【为什么保留原始样本】min/max 抽稀、将来的尖峰加密都必须在原始样本上做；
///   如果先抽稀再存，尖峰会被永久丢掉。
/// </summary>
internal sealed class PerfHistory
{
    private readonly Queue<PerfSample> _samples = new();
    private long _latestT;

    public int Count => _samples.Count;

    public long LatestT => _latestT;

    public void Append(PerfSample sample)
    {
        if (sample.T <= 0)
        {
            return;
        }

        _samples.Enqueue(sample);
        _latestT = sample.T;

        long cutoff = _latestT - PerfWindow.HistorySeconds * 1000L;
        while (_samples.Count > 0 && _samples.Peek().T < cutoff)
        {
            _samples.Dequeue();
        }
    }

    /// <summary>返回当前窗口内的原始样本，按文件追加顺序。</summary>
    public PerfSample[] Snapshot(int windowSeconds)
    {
        int seconds = PerfWindow.Normalize(windowSeconds);
        if (_samples.Count == 0)
        {
            return Array.Empty<PerfSample>();
        }

        long cutoff = _latestT - seconds * 1000L;
        var result = new List<PerfSample>(_samples.Count);
        foreach (PerfSample sample in _samples)
        {
            if (sample.T >= cutoff)
            {
                result.Add(sample);
            }
        }
        return result.ToArray();
    }

    public void Clear()
    {
        _samples.Clear();
        _latestT = 0;
    }
}
