using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 光照页：八格统计 + 30 秒预算利用率 + 最近 1 Hz 逐灯快照。
///
/// 【数据边界】逐灯快照只来自 perf_log 的 lights 可选数组；本页不展开列表。
/// 【刷新】Append 只收样本，Refresh 每轮轮询只刷新一次 UI。
/// </summary>
public sealed class LightingTabViewModel : ObservableObject
{
    public const int WindowSeconds = 30;
    private const int HistorySeconds = 120;

    private readonly Queue<PerfSample> _history = new();
    private PerfSample? _latest;
    private long _latestT;
    private bool _chartDirty;
    private LightChartFrame _chartFrame = LightChartFrame.Empty();
    private IReadOnlyList<LightEntry> _snapshotLights = Array.Empty<LightEntry>();
    private bool _hasSnapshot;
    private int? _lastLightCount;
    private bool _lastLightsTruncated;
    private string _statusText = "（无 perf 数据）";
    private string _lightsText = "—";
    private string _occludersText = "—";
    private string _commitsText = "—";
    private string _budgetText = "—";
    private string _exposureText = "—";
    private string _bandsText = "—";
    private string _lightDataText = "—";
    private string _fillText = "—";
    private bool _isOverBudget;

    public event EventHandler? ChartChanged;

    public LightChartFrame ChartFrame => _chartFrame;
    public IReadOnlyList<LightEntry> SnapshotLights => _snapshotLights;
    public bool HasSnapshot => _hasSnapshot;

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string LightsText { get => _lightsText; private set => Set(ref _lightsText, value); }
    public string OccludersText { get => _occludersText; private set => Set(ref _occludersText, value); }
    public string CommitsText { get => _commitsText; private set => Set(ref _commitsText, value); }
    public string BudgetText { get => _budgetText; private set => Set(ref _budgetText, value); }
    public string ExposureText { get => _exposureText; private set => Set(ref _exposureText, value); }
    public string BandsText { get => _bandsText; private set => Set(ref _bandsText, value); }
    public string LightDataText { get => _lightDataText; private set => Set(ref _lightDataText, value); }
    public string FillText { get => _fillText; private set => Set(ref _fillText, value); }
    public bool IsOverBudget { get => _isOverBudget; private set => Set(ref _isOverBudget, value); }

    /// <summary>MainViewModel 每读到一条当前会话的 perf 就调用；不做 UI 通知。</summary>
    public void Append(PerfSample sample)
    {
        if (sample.T <= 0)
        {
            return;
        }

        _latest = sample;
        _latestT = sample.T;
        _history.Enqueue(sample);

        long cutoff = _latestT - HistorySeconds * 1000L;
        while (_history.Count > 0 && _history.Peek().T < cutoff)
        {
            _history.Dequeue();
        }

        if (sample.Lights is { } lights)
        {
            _snapshotLights = lights;
            _hasSnapshot = true;
            _lastLightCount = lights.Count;
            _lastLightsTruncated = sample.LightsTruncated;
        }

        _chartDirty = true;
    }

    /// <summary>每轮轮询结束时调用一次。</summary>
    public void Refresh()
    {
        if (_latest is not { } sample)
        {
            ClearValues("（无 perf 数据）");
            RebuildChartIfDirty();
            return;
        }

        if (!sample.HasLightData)
        {
            ClearValues("当前引擎未导出光照字段。");
            RebuildChartIfDirty();
            return;
        }

        int lights = sample.LightLights!.Value;
        int occluders = sample.LightOccluders!.Value;
        int commits = sample.LightCommits!.Value;
        double fill = sample.LightFillRatio!.Value;

        StatusText = "perf_log 最近一帧";
        LightsText = lights.ToString(CultureInfo.InvariantCulture);
        OccludersText = occluders.ToString(CultureInfo.InvariantCulture);
        CommitsText = commits.ToString(CultureInfo.InvariantCulture);
        ExposureText = sample.LightExposure is { } exposure
            ? exposure.ToString("F2", CultureInfo.InvariantCulture)
            : "—";
        BandsText = sample.LightBands is { } bands
            ? bands.ToString(CultureInfo.InvariantCulture)
            : "—";
        LightDataText = _lastLightCount is { } count
            ? count.ToString(CultureInfo.InvariantCulture) + (_lastLightsTruncated ? "+ 条" : " 条")
            : "—";
        FillText = fill.ToString("F2", CultureInfo.InvariantCulture) + "×";

        int over = 0;
        if (lights > 256) over++;
        if (commits > 8) over++;
        if (fill > 32.0) over++;

        IsOverBudget = over > 0;
        BudgetText = over == 0 ? "正常" : $"超 {over} 项";

        RebuildChartIfDirty();
    }

    /// <summary>供图表悬停：按时间找最近 raw 样本。</summary>
    public PerfSample? FindNearest(long t)
    {
        PerfSample? best = null;
        long bestDelta = long.MaxValue;
        foreach (PerfSample sample in _history)
        {
            long delta = Math.Abs(sample.T - t);
            if (delta < bestDelta)
            {
                bestDelta = delta;
                best = sample;
            }
        }
        return best;
    }

    public void Clear()
    {
        _history.Clear();
        _latest = null;
        _latestT = 0;
        _snapshotLights = Array.Empty<LightEntry>();
        _hasSnapshot = false;
        _lastLightCount = null;
        _lastLightsTruncated = false;
        _chartDirty = false;
        _chartFrame = LightChartFrame.Empty();
        ClearValues("（无 perf 数据）");
        ChartChanged?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildChartIfDirty()
    {
        if (!_chartDirty)
        {
            return;
        }

        _chartDirty = false;
        long cutoff = _latestT - WindowSeconds * 1000L;
        List<PerfSample> window = _history
            .Where(sample => sample.T >= cutoff && sample.HasLightData)
            .ToList();

        if (window.Count == 0)
        {
            _chartFrame = LightChartFrame.Empty();
        }
        else
        {
            var t = new long[window.Count];
            var lightUse = new double[window.Count];
            var commitUse = new double[window.Count];
            var fillUse = new double[window.Count];
            for (int i = 0; i < window.Count; i++)
            {
                PerfSample sample = window[i];
                t[i] = sample.T;
                lightUse[i] = sample.LightLights!.Value / 256.0;
                commitUse[i] = sample.LightCommits!.Value / 8.0;
                fillUse[i] = sample.LightFillRatio!.Value / 32.0;
            }
            _chartFrame = new LightChartFrame(
                t, lightUse, commitUse, fillUse, WindowSeconds, _latestT, window.Count);
        }

        ChartChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ClearValues(string status)
    {
        StatusText = status;
        LightsText = "—";
        OccludersText = "—";
        CommitsText = "—";
        BudgetText = "—";
        ExposureText = "—";
        BandsText = "—";
        LightDataText = "—";
        FillText = "—";
        IsOverBudget = false;
    }
}
