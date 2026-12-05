using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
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
    private readonly GpuProcessUsage _gpuUsage = new();
    private readonly ObservableCollection<LightEventViewModel> _events = new();
    private IReadOnlyList<LightEventViewModel> _filteredEvents = Array.Empty<LightEventViewModel>();
    private IReadOnlyList<LightEventViewModel> _activeEvents = Array.Empty<LightEventViewModel>();
    private IReadOnlyList<LightEventViewModel> _filteredActiveEvents = Array.Empty<LightEventViewModel>();
    private string _eventFilter = "全部";
    private ActiveEvent? _activeLights;
    private ActiveEvent? _activeCommits;
    private ActiveEvent? _activeFill;
    private PerfSample? _latest;
    private long _latestT;
    private bool _chartDirty;
    private LightChartFrame _chartFrame = LightChartFrame.Empty();
    private IReadOnlyList<LightEntry> _snapshotLights = Array.Empty<LightEntry>();
    private IReadOnlyList<LightRowViewModel> _snapshotRows = Array.Empty<LightRowViewModel>();
    private IReadOnlyList<LightEntry> _latestSnapshotLights = Array.Empty<LightEntry>();
    private LightRowViewModel? _selectedLightRow;
    private bool _hasSnapshot;
    private bool _snapshotFrozen;
    private long _latestSnapshotT;
    private long _displaySnapshotT;
    private string _snapshotTimeText = "—";
    private string _snapshotAgeText = "—";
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
    private string _cpuText = "—";
    private string _maskText = "—";
    private string _compositeText = "—";
    private string _cpuAvgText = "—";
    private string _cpuPeakText = "—";
    private string _maskAvgText = "—";
    private string _maskPeakText = "—";
    private string _compositeAvgText = "—";
    private string _compositePeakText = "—";
    private string _gpuText = "—";
    private int _enginePid;
    private LivenessKind _engineLiveness = LivenessKind.Unknown;
    private bool _isOverBudget;

    public event EventHandler? ChartChanged;

    public ObservableCollection<LightEventViewModel> Events => _events;
    public IReadOnlyList<LightEventViewModel> FilteredEvents => _filteredEvents;
    public IReadOnlyList<LightEventViewModel> ActiveEvents => _activeEvents;
    public IReadOnlyList<LightEventViewModel> FilteredActiveEvents => _filteredActiveEvents;
    public string[] EventFilterOptions { get; } = { "全部", "光源", "合成", "填充" };
    public bool HasEvents => _filteredEvents.Count > 0;
    public bool HasActiveEvents => _filteredActiveEvents.Count > 0;

    public string EventFilter
    {
        get => _eventFilter;
        set
        {
            if (Set(ref _eventFilter, value))
            {
                ApplyEventFilter();
            }
        }
    }

    public LightChartFrame ChartFrame => _chartFrame;
    public IReadOnlyList<LightEntry> SnapshotLights => _snapshotLights;
    public IReadOnlyList<LightRowViewModel> SnapshotRows => _snapshotRows;
    public bool HasSnapshot => _hasSnapshot;
    public string SnapshotTimeText => _snapshotTimeText;
    public string SnapshotAgeText => _snapshotAgeText;

    public bool IsSnapshotFrozen
    {
        get => _snapshotFrozen;
        set
        {
            if (Set(ref _snapshotFrozen, value) && !value &&
                _latestSnapshotLights.Count > 0)
            {
                ApplySnapshot(_latestSnapshotLights, _latestSnapshotT);
            }
        }
    }

    public LightRowViewModel? SelectedLightRow
    {
        get => _selectedLightRow;
        set => Set(ref _selectedLightRow, value);
    }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string LightsText { get => _lightsText; private set => Set(ref _lightsText, value); }
    public string OccludersText { get => _occludersText; private set => Set(ref _occludersText, value); }
    public string CommitsText { get => _commitsText; private set => Set(ref _commitsText, value); }
    public string BudgetText { get => _budgetText; private set => Set(ref _budgetText, value); }
    public string ExposureText { get => _exposureText; private set => Set(ref _exposureText, value); }
    public string BandsText { get => _bandsText; private set => Set(ref _bandsText, value); }
    public string LightDataText { get => _lightDataText; private set => Set(ref _lightDataText, value); }
    public string FillText { get => _fillText; private set => Set(ref _fillText, value); }
    public string CpuText { get => _cpuText; private set => Set(ref _cpuText, value); }
    public string MaskText { get => _maskText; private set => Set(ref _maskText, value); }
    public string CompositeText { get => _compositeText; private set => Set(ref _compositeText, value); }
    public string CpuAvgText { get => _cpuAvgText; private set => Set(ref _cpuAvgText, value); }
    public string CpuPeakText { get => _cpuPeakText; private set => Set(ref _cpuPeakText, value); }
    public string MaskAvgText { get => _maskAvgText; private set => Set(ref _maskAvgText, value); }
    public string MaskPeakText { get => _maskPeakText; private set => Set(ref _maskPeakText, value); }
    public string CompositeAvgText { get => _compositeAvgText; private set => Set(ref _compositeAvgText, value); }
    public string CompositePeakText { get => _compositePeakText; private set => Set(ref _compositePeakText, value); }
    public string GpuText { get => _gpuText; private set => Set(ref _gpuText, value); }
    public bool IsOverBudget { get => _isOverBudget; private set => Set(ref _isOverBudget, value); }

    /// <summary>引擎进程 pid；从 session.json 来，读不到时传 0。</summary>
    public void SetEnginePid(int pid)
    {
        _enginePid = pid;
    }

    /// <summary>引擎退出/未连接时不显示 0，而是显示无数据。</summary>
    public void SetEngineState(LivenessKind liveness)
    {
        _engineLiveness = liveness;
    }

    /// <summary>MainViewModel 每读到一条当前会话的 perf 就调用；不做 UI 通知。</summary>
    public void Append(PerfSample sample)
    {
        if (sample.T <= 0)
        {
            return;
        }

        _engineLiveness = LivenessKind.Running;
        _latest = sample;
        _latestT = sample.T;
        _history.Enqueue(sample);

        long cutoff = _latestT - HistorySeconds * 1000L;
        while (_history.Count > 0 && _history.Peek().T < cutoff)
        {
            _history.Dequeue();
        }

        ProcessEvents(sample);

        if (sample.Lights is { } lights)
        {
            _latestSnapshotLights = lights;
            _latestSnapshotT = sample.T;
            _hasSnapshot = true;
            _lastLightsTruncated = sample.LightsTruncated;
            if (!_snapshotFrozen)
            {
                ApplySnapshot(lights, sample.T);
            }
        }

        _chartDirty = true;
    }

    /// <summary>每轮轮询结束时调用一次。</summary>
    public void Refresh()
    {
        GpuText = _pidValue();
        UpdateSnapshotAge();

        if (_engineLiveness is LivenessKind.Unknown or LivenessKind.Exited)
        {
            GpuText = "—";
            ClearLiveData(_engineLiveness == LivenessKind.Exited
                ? "（引擎已退出/失联）"
                : "（引擎未连接）");
            ApplyEventFilter();
            return;
        }

        if (_latest is not { } sample)
        {
            ClearLiveData("（无 perf 数据）");
            ApplyEventFilter();
            return;
        }

        if (!sample.HasLightData)
        {
            ClearLiveData("当前引擎未导出光照字段。");
            ApplyEventFilter();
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
        CpuText = sample.LightCpuMs is { } cpu
            ? cpu.ToString("F3", CultureInfo.InvariantCulture) + " ms"
            : "—";
        MaskText = sample.LightMaskMs is { } mask
            ? mask.ToString("F3", CultureInfo.InvariantCulture) + " ms"
            : "—";
        CompositeText = sample.LightCompositeMs is { } composite
            ? composite.ToString("F3", CultureInfo.InvariantCulture) + " ms"
            : "—";

        int over = 0;
        if (lights > 256) over++;
        if (commits > 8) over++;
        if (fill > 32.0) over++;

        IsOverBudget = over > 0;
        BudgetText = over == 0 ? "正常" : $"超 {over} 项";

        RebuildChartIfDirty();
        ApplyEventFilter();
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
        _events.Clear();
        _activeLights = null;
        _activeCommits = null;
        _activeFill = null;
        _latest = null;
        _latestT = 0;
        _enginePid = 0;
        _engineLiveness = LivenessKind.Unknown;
        GpuText = "—";
        _snapshotLights = Array.Empty<LightEntry>();
        _snapshotRows = Array.Empty<LightRowViewModel>();
        _latestSnapshotLights = Array.Empty<LightEntry>();
        SelectedLightRow = null;
        _hasSnapshot = false;
        _snapshotFrozen = false;
        _latestSnapshotT = 0;
        _displaySnapshotT = 0;
        _snapshotTimeText = "—";
        _snapshotAgeText = "—";
        _lastLightCount = null;
        _lastLightsTruncated = false;
        _chartDirty = false;
        _chartFrame = LightChartFrame.Empty();
        ClearValues("（无 perf 数据）");
        OnPropertyChanged(nameof(Events));
        OnPropertyChanged(nameof(HasEvents));
        OnPropertyChanged(nameof(SnapshotTimeText));
        OnPropertyChanged(nameof(SnapshotAgeText));
        OnPropertyChanged(nameof(IsSnapshotFrozen));
        ApplyEventFilter();
        ChartChanged?.Invoke(this, EventArgs.Empty);
    }

    private void ApplyEventFilter()
    {
        _activeEvents = BuildActiveEvents();
        _filteredEvents = Filter(_events);
        _filteredActiveEvents = Filter(_activeEvents);
        OnPropertyChanged(nameof(FilteredEvents));
        OnPropertyChanged(nameof(FilteredActiveEvents));
        OnPropertyChanged(nameof(HasEvents));
        OnPropertyChanged(nameof(HasActiveEvents));
    }

    private IReadOnlyList<LightEventViewModel> BuildActiveEvents()
    {
        var active = new List<LightEventViewModel>();
        AddActive(active, _activeLights, "光源超预算", "盏");
        AddActive(active, _activeCommits, "合成超预算", "次");
        AddActive(active, _activeFill, "填充超预算", "×");
        return active;
    }

    private void AddActive(List<LightEventViewModel> list, ActiveEvent? active,
                           string type, string unit)
    {
        if (active is null || _latestT < active.StartT)
        {
            return;
        }

        double duration = (_latestT - active.StartT) / 1000.0;
        list.Add(new LightEventViewModel(
            DateTimeOffset.FromUnixTimeMilliseconds(active.StartT).LocalDateTime
                .ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            type,
            duration.ToString("F1", CultureInfo.InvariantCulture) + " s",
            active.Peak.ToString(unit == "×" ? "F1" : "F0", CultureInfo.InvariantCulture)
                + " " + unit));
    }

    private IReadOnlyList<LightEventViewModel> Filter(
        IEnumerable<LightEventViewModel> source)
    {
        if (_eventFilter == "全部")
        {
            return source.ToList();
        }
        return source.Where(e => e.Type.StartsWith(_eventFilter, StringComparison.Ordinal))
            .ToList();
    }

    private void ApplySnapshot(IReadOnlyList<LightEntry> lights, long snapshotT)
    {
        int selectedIndex = _selectedLightRow?.Index ?? -1;
        _snapshotLights = lights;
        _snapshotRows = lights
            .Select((entry, index) => new LightRowViewModel(entry, index))
            .ToList();
        _displaySnapshotT = snapshotT;
        _lastLightCount = lights.Count;
        _snapshotTimeText = DateTimeOffset.FromUnixTimeMilliseconds(snapshotT)
            .LocalDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        SelectedLightRow = selectedIndex >= 0 && selectedIndex < _snapshotRows.Count
            ? _snapshotRows[selectedIndex]
            : _snapshotRows.FirstOrDefault();
        OnPropertyChanged(nameof(SnapshotRows));
        OnPropertyChanged(nameof(SnapshotTimeText));
        OnPropertyChanged(nameof(SelectedLightRow));
    }

    private string _pidValue() => _gpuUsage.Read(_enginePid);

    private void UpdateSnapshotAge()
    {
        if (_displaySnapshotT <= 0 || _latestT < _displaySnapshotT)
        {
            _snapshotAgeText = "—";
        }
        else
        {
            double seconds = (_latestT - _displaySnapshotT) / 1000.0;
            _snapshotAgeText = seconds.ToString("F1", CultureInfo.InvariantCulture) + " s 前";
        }
        OnPropertyChanged(nameof(SnapshotAgeText));
    }

    private void ProcessEvents(PerfSample sample)
    {
        if (!sample.HasLightData)
        {
            return;
        }

        ProcessMetric(ref _activeLights, sample, sample.LightLights!.Value, 256.0,
            "光源超预算", "盏");
        ProcessMetric(ref _activeCommits, sample, sample.LightCommits!.Value, 8.0,
            "合成超预算", "次");
        ProcessMetric(ref _activeFill, sample, sample.LightFillRatio!.Value, 32.0,
            "填充超预算", "×");
    }

    private void ProcessMetric(ref ActiveEvent? active, PerfSample sample,
                               double value, double limit, string type, string unit)
    {
        bool over = value > limit;
        if (over)
        {
            if (active is null)
            {
                active = new ActiveEvent(sample.T, value);
            }
            else if (value > active.Peak)
            {
                active = active with { Peak = value };
            }
            return;
        }

        if (active is null)
        {
            return;
        }

        long durationMs = Math.Max(0, sample.T - active.StartT);
        _events.Add(new LightEventViewModel(
            DateTimeOffset.FromUnixTimeMilliseconds(active.StartT).LocalDateTime
                .ToString("HH:mm:ss", CultureInfo.InvariantCulture),
            type,
            (durationMs / 1000.0).ToString("F1", CultureInfo.InvariantCulture) + " s",
            active.Peak.ToString(unit == "×" ? "F1" : "F0", CultureInfo.InvariantCulture)
                + " " + unit));
        if (_events.Count > 100)
        {
            _events.RemoveAt(0);
        }
        active = null;
        OnPropertyChanged(nameof(Events));
        OnPropertyChanged(nameof(HasEvents));
    }

    private sealed record ActiveEvent(long StartT, double Peak);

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

        UpdateTimingStats(window);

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

    private void UpdateTimingStats(IReadOnlyList<PerfSample> window)
    {
        (CpuAvgText, CpuPeakText) = TimingTexts(window.Select(s => s.LightCpuMs));
        (MaskAvgText, MaskPeakText) = TimingTexts(window.Select(s => s.LightMaskMs));
        (CompositeAvgText, CompositePeakText) =
            TimingTexts(window.Select(s => s.LightCompositeMs));
    }

    private static (string Avg, string Peak) TimingTexts(IEnumerable<double?> values)
    {
        List<double> present = values
            .Where(v => v.HasValue)
            .Select(v => v!.Value)
            .ToList();
        if (present.Count == 0)
        {
            return ("—", "—");
        }

        double avg = present.Average();
        double peak = present.Max();
        return (avg.ToString("F3", CultureInfo.InvariantCulture) + " ms",
                peak.ToString("F3", CultureInfo.InvariantCulture) + " ms");
    }

    private void ClearLiveData(string status)
    {
        _history.Clear();
        _latest = null;
        _latestT = 0;
        _snapshotLights = Array.Empty<LightEntry>();
        _snapshotRows = Array.Empty<LightRowViewModel>();
        _latestSnapshotLights = Array.Empty<LightEntry>();
        SelectedLightRow = null;
        _hasSnapshot = false;
        _snapshotFrozen = false;
        _latestSnapshotT = 0;
        _displaySnapshotT = 0;
        _snapshotTimeText = "—";
        _snapshotAgeText = "—";
        _lastLightCount = null;
        _lastLightsTruncated = false;
        _activeLights = null;
        _activeCommits = null;
        _activeFill = null;

        ClearValues(status);
        _chartFrame = LightChartFrame.Empty();
        OnPropertyChanged(nameof(SnapshotRows));
        OnPropertyChanged(nameof(SelectedLightRow));
        OnPropertyChanged(nameof(HasSnapshot));
        OnPropertyChanged(nameof(SnapshotTimeText));
        OnPropertyChanged(nameof(SnapshotAgeText));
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
        CpuText = "—";
        MaskText = "—";
        CompositeText = "—";
        CpuAvgText = "—";
        CpuPeakText = "—";
        MaskAvgText = "—";
        MaskPeakText = "—";
        CompositeAvgText = "—";
        CompositePeakText = "—";
        IsOverBudget = false;
    }
}
