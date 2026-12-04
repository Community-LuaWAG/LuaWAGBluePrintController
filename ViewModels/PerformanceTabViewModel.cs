using System;
using System.Globalization;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 性能页：最近一帧卡片 + 120 秒原始样本缓冲 + 当前窗口的 min/max 快照。
///
/// 【批量纪律】Append 只入历史，不逐条触发属性通知；MainViewModel 每 125 ms
///   调一次 Refresh，卡片和图表每轮只刷新一次（V3 §6.2）。
/// </summary>
public sealed class PerformanceTabViewModel : ObservableObject
{
    private readonly PerfHistory _history = new();
    private PerfSample? _latest;
    private int _windowSeconds = PerfWindow.DefaultSeconds;
    private int _chartColumns = 800;
    private bool _chartDirty = true;
    private PerfChartFrame _chartFrame = PerfChartFrame.Empty(PerfWindow.DefaultSeconds);

    private string _frameMsText = "—";
    private string _containersText = "—";
    private string _drawCallsText = "—";
    private string _targetFpsText = "—";
    private string _statusText = "（无 perf 数据）";

    public event EventHandler? ChartChanged;

    public PerfChartFrame ChartFrame => _chartFrame;
    public int WindowSeconds => _windowSeconds;
    public int ChartColumns => _chartColumns;

    public string FrameMsText { get => _frameMsText; private set => Set(ref _frameMsText, value); }
    public string ContainersText { get => _containersText; private set => Set(ref _containersText, value); }
    public string DrawCallsText { get => _drawCallsText; private set => Set(ref _drawCallsText, value); }
    public string TargetFpsText { get => _targetFpsText; private set => Set(ref _targetFpsText, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    /// <summary>MainViewModel 每读到一条当前会话的 perf 就调用；不做 UI 通知。</summary>
    public void Append(PerfSample sample)
    {
        if (sample.T <= 0)
        {
            return;
        }

        _history.Append(sample);
        _latest = sample;
        _chartDirty = true;
    }

    /// <summary>每轮轮询结束时调用一次；卡片与图表都只在这里刷新。</summary>
    public void Refresh()
    {
        UpdateTexts();
        if (_chartDirty)
        {
            RebuildChart();
            _chartDirty = false;
        }
    }

    /// <summary>悬停 Tooltip 查询：按时间找最近原始样本，不读文件。</summary>
    public PerfSample? FindNearest(long t) => _history.FindNearest(t);

    public void SetWindowSeconds(int seconds)
    {
        int normalized = PerfWindow.Normalize(seconds);
        if (_windowSeconds == normalized)
        {
            return;
        }

        _windowSeconds = normalized;
        RebuildChart();
    }

    /// <summary>由图宽驱动；View 在 SizeChanged 时传入实际绘图区像素列数。</summary>
    public void SetChartColumns(int columns)
    {
        if (columns < 1 || _chartColumns == columns)
        {
            return;
        }

        _chartColumns = columns;
        RebuildChart();
    }

    public void Clear()
    {
        _history.Clear();
        _latest = null;
        UpdateTexts();
        RebuildChart();
        _chartDirty = false;
    }

    private void UpdateTexts()
    {
        if (_latest is not { } sample)
        {
            FrameMsText = "—";
            ContainersText = "—";
            DrawCallsText = "—";
            TargetFpsText = "—";
            StatusText = "（无 perf 数据）";
            return;
        }

        FrameMsText = sample.FrameMs.ToString("F3", CultureInfo.InvariantCulture) + " ms";
        ContainersText = sample.Containers.ToString(CultureInfo.InvariantCulture);
        DrawCallsText = sample.DrawCalls.ToString(CultureInfo.InvariantCulture);
        TargetFpsText = sample.TargetFps.ToString("F1", CultureInfo.InvariantCulture) + " fps";
        StatusText = "最近一帧";
    }

    private void RebuildChart()
    {
        PerfSample[] window = _history.Snapshot(_windowSeconds);
        (long[] t, double[] y) = MinMaxDecimator.Decimate(window, _chartColumns);
        _chartFrame = new PerfChartFrame(
            t, y, _windowSeconds, _history.LatestT, window.Length);

        OnPropertyChanged(nameof(ChartFrame));
        ChartChanged?.Invoke(this, EventArgs.Empty);
    }
}
