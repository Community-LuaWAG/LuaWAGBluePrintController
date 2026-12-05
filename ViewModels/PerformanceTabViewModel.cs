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
    private int _savedWindowSeconds = PerfWindow.DefaultSeconds;
    private int _pendingWindowSeconds = PerfWindow.DefaultSeconds;
    private PerfYAxis _axisScale = PerfYAxis.Linear;
    private PerfYAxis _savedAxis = PerfYAxis.Linear;
    private PerfYAxis _pendingAxis = PerfYAxis.Linear;
    private Func<int, PerfYAxis, bool>? _saveSettings;
    private bool _settingsOpen;
    private string _settingsErrorText = string.Empty;
    private int _chartColumns = 800;
    private bool _chartDirty = true;
    private PerfChartFrame _chartFrame = PerfChartFrame.Empty(PerfWindow.DefaultSeconds);

    private LivenessKind _engineLiveness = LivenessKind.Unknown;
    private string _frameMsText = "—";
    private string _containersText = "—";
    private string _drawCallsText = "—";
    private string _targetFpsText = "—";
    private string _statusText = "（无 perf 数据）";

    public PerformanceTabViewModel()
    {
        OpenSettingsCommand = new RelayCommand(OpenSettings);
        SaveSettingsCommand = new RelayCommand(SaveSettings);
        CancelSettingsCommand = new RelayCommand(CancelSettings);
    }

    public event EventHandler? ChartChanged;

    public PerfChartFrame ChartFrame => _chartFrame;
    public int WindowSeconds => _windowSeconds;
    public int ChartColumns => _chartColumns;
    public PerfYAxis AxisScale => _axisScale;
    public string AxisTitle => _axisScale switch
    {
        PerfYAxis.Sqrt => "耗时（√ 轴，放大低值）",
        PerfYAxis.Log => "耗时（对数轴，≤0.01 ms 压平）",
        _ => "耗时（线性轴）",
    };
    public RelayCommand OpenSettingsCommand { get; }
    public RelayCommand SaveSettingsCommand { get; }
    public RelayCommand CancelSettingsCommand { get; }
    public bool IsSettingsOpen { get => _settingsOpen; private set => Set(ref _settingsOpen, value); }
    public string SettingsErrorText { get => _settingsErrorText; private set => Set(ref _settingsErrorText, value); }

    public string FrameMsText { get => _frameMsText; private set => Set(ref _frameMsText, value); }
    public string ContainersText { get => _containersText; private set => Set(ref _containersText, value); }
    public string DrawCallsText { get => _drawCallsText; private set => Set(ref _drawCallsText, value); }
    public string TargetFpsText { get => _targetFpsText; private set => Set(ref _targetFpsText, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    public void SetEngineState(LivenessKind liveness)
    {
        _engineLiveness = liveness;
    }

    public bool Is15
    {
        get => _pendingWindowSeconds == 15;
        set { if (value) SelectPendingWindow(15); }
    }

    public bool Is30
    {
        get => _pendingWindowSeconds == 30;
        set { if (value) SelectPendingWindow(30); }
    }

    public bool Is60
    {
        get => _pendingWindowSeconds == 60;
        set { if (value) SelectPendingWindow(60); }
    }

    public bool Is120
    {
        get => _pendingWindowSeconds == 120;
        set { if (value) SelectPendingWindow(120); }
    }

    public bool IsLinear
    {
        get => _pendingAxis == PerfYAxis.Linear;
        set { if (value) SelectPendingAxis(PerfYAxis.Linear); }
    }

    public bool IsSqrt
    {
        get => _pendingAxis == PerfYAxis.Sqrt;
        set { if (value) SelectPendingAxis(PerfYAxis.Sqrt); }
    }

    public bool IsLog
    {
        get => _pendingAxis == PerfYAxis.Log;
        set { if (value) SelectPendingAxis(PerfYAxis.Log); }
    }

    /// <summary>由 MainViewModel 注入保存回调；面板内是唯一 pending。</summary>
    public void ConfigureDisplay(int windowSeconds, PerfYAxis axis,
                                 Func<int, PerfYAxis, bool>? saveSettings)
    {
        _saveSettings = saveSettings;
        _savedWindowSeconds = PerfWindow.Normalize(windowSeconds);
        _pendingWindowSeconds = _savedWindowSeconds;
        _savedAxis = axis;
        _pendingAxis = axis;
        _windowSeconds = _savedWindowSeconds;
        _axisScale = axis;
        RebuildChart();
        OnPropertyChanged(nameof(WindowSeconds));
        OnPropertyChanged(nameof(AxisScale));
        OnPropertyChanged(nameof(AxisTitle));
        NotifyPending();
    }

    public void SetAxisScale(PerfYAxis axis)
    {
        if (_axisScale == axis)
        {
            return;
        }

        _axisScale = axis;
        _savedAxis = axis;
        _pendingAxis = axis;
        OnPropertyChanged(nameof(AxisScale));
        OnPropertyChanged(nameof(AxisTitle));
        NotifyPending();
        ChartChanged?.Invoke(this, EventArgs.Empty);
    }

    private void SelectPendingWindow(int seconds)
    {
        if (!PerfWindow.IsValid(seconds) || _pendingWindowSeconds == seconds)
        {
            return;
        }
        _pendingWindowSeconds = seconds;
        NotifyPending();
    }

    private void SelectPendingAxis(PerfYAxis axis)
    {
        if (_pendingAxis == axis)
        {
            return;
        }
        _pendingAxis = axis;
        NotifyPending();
    }

    private void NotifyPending()
    {
        OnPropertyChanged(nameof(Is15));
        OnPropertyChanged(nameof(Is30));
        OnPropertyChanged(nameof(Is60));
        OnPropertyChanged(nameof(Is120));
        OnPropertyChanged(nameof(IsLinear));
        OnPropertyChanged(nameof(IsSqrt));
        OnPropertyChanged(nameof(IsLog));
    }

    private void OpenSettings()
    {
        _pendingWindowSeconds = _savedWindowSeconds;
        _pendingAxis = _savedAxis;
        SettingsErrorText = string.Empty;
        NotifyPending();
        IsSettingsOpen = true;
    }

    private void CancelSettings()
    {
        _pendingWindowSeconds = _savedWindowSeconds;
        _pendingAxis = _savedAxis;
        SettingsErrorText = string.Empty;
        NotifyPending();
        IsSettingsOpen = false;
    }

    private void SaveSettings()
    {
        bool saved = _saveSettings?.Invoke(_pendingWindowSeconds, _pendingAxis) ?? true;
        if (!saved)
        {
            SettingsErrorText = "保存失败：控制台目录不可写，或 settings.json 损坏。";
            return;
        }

        _savedWindowSeconds = _pendingWindowSeconds;
        _savedAxis = _pendingAxis;
        _windowSeconds = _savedWindowSeconds;
        _axisScale = _savedAxis;
        SettingsErrorText = string.Empty;
        RebuildChart();
        OnPropertyChanged(nameof(WindowSeconds));
        OnPropertyChanged(nameof(AxisScale));
        OnPropertyChanged(nameof(AxisTitle));
        NotifyPending();
        IsSettingsOpen = false;
        ChartChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>MainViewModel 每读到一条当前会话的 perf 就调用；不做 UI 通知。</summary>
    public void Append(PerfSample sample)
    {
        if (sample.T <= 0)
        {
            return;
        }

        _engineLiveness = LivenessKind.Running;
        _history.Append(sample);
        _latest = sample;
        _chartDirty = true;
    }

    /// <summary>每轮轮询结束时调用一次；卡片与图表都只在这里刷新。</summary>
    public void Refresh()
    {
        if (_engineLiveness is LivenessKind.Unknown or LivenessKind.Exited)
        {
            if (_latest is not null || _chartFrame.HasData ||
                _frameMsText != "—" || _chartsHaveVisibleData())
            {
                Clear();
            }
            StatusText = _engineLiveness == LivenessKind.Exited
                ? "（引擎已退出/失联）"
                : "（引擎未连接）";
            return;
        }

        UpdateTexts();
        if (_chartDirty)
        {
            RebuildChart();
            _chartDirty = false;
        }
    }

    private bool _chartsHaveVisibleData()
        => _chartFrame.T.Length > 0;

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
        _savedWindowSeconds = normalized;
        _pendingWindowSeconds = normalized;
        RebuildChart();
        OnPropertyChanged(nameof(WindowSeconds));
        NotifyPending();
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
