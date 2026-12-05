using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows.Data;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 容器页：当前会话的池占用（pool_log，1 Hz）。
///
/// 【语义】pool_log.active = live + 已标 dead、等待帧末回收的槽；
///   页面统一叫“占槽”，不叫“存活”（R21.2 / R28）。
/// 【告警】80% 黄色（R22 L1）、100% 红色（R21 L3）。
/// 【稳定】按池名维护行对象，原地更新 active，不每次 Clear/Add。
/// </summary>
public sealed class ContainerTabViewModel : ObservableObject
{
    private const double StaleSeconds = 3.0;

    private readonly Dictionary<string, PoolRowViewModel> _byName =
        new(StringComparer.Ordinal);

    private int _version;
    private bool _hasData;
    private LivenessKind _engineLiveness = LivenessKind.Unknown;
    private DateTime _lastUpdateUtc;
    private string _searchText = string.Empty;
    private bool _hideEmpty;
    private int _sortMode;
    private string _statusText = "等待池数据…";

    private string _poolCountText = "池 0 个";
    private string _totalsText = "占槽 0 / 0（0.0%）";
    private string _maxText = "最高：—";
    private string _alertText = "预警 0 / 满 0";
    private string _lastUpdateText = "最后更新：—";

    public ContainerTabViewModel()
    {
        Filtered = CollectionViewSource.GetDefaultView(Pools);
        Filtered.Filter = FilterPool;
    }

    public ObservableCollection<PoolRowViewModel> Pools { get; } = new();
    public ICollectionView Filtered { get; }
    public int Version => _version;

    public string SearchText
    {
        get => _searchText;
        set
        {
            if (Set(ref _searchText, value))
            {
                Filtered.Refresh();
            }
        }
    }

    public bool HideEmpty
    {
        get => _hideEmpty;
        set
        {
            if (Set(ref _hideEmpty, value))
            {
                Filtered.Refresh();
            }
        }
    }

    /// <summary>0=引擎顺序，1=池名，2=占槽率降序。默认 0 保持稳定。</summary>
    public int SortMode
    {
        get => _sortMode;
        set
        {
            if (Set(ref _sortMode, value))
            {
                ApplySort();
            }
        }
    }

    public string PoolCountText { get => _poolCountText; private set => Set(ref _poolCountText, value); }
    public string TotalsText { get => _totalsText; private set => Set(ref _totalsText, value); }
    public string MaxText { get => _maxText; private set => Set(ref _maxText, value); }
    public string AlertText { get => _alertText; private set => Set(ref _alertText, value); }
    public string LastUpdateText { get => _lastUpdateText; private set => Set(ref _lastUpdateText, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    public void SetEngineState(LivenessKind liveness)
    {
        _engineLiveness = liveness;
    }

    /// <summary>MainViewModel 每收到一条当前会话 pool_log 调用一次。</summary>
    public void Update(PoolSample sample)
    {
        _engineLiveness = LivenessKind.Running;
        _hasData = true;
        _lastUpdateUtc = DateTime.UtcNow;

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (PoolSnapshot snapshot in sample.Pools)
        {
            if (string.IsNullOrEmpty(snapshot.Name))
            {
                continue;
            }

            seen.Add(snapshot.Name);
            if (_byName.TryGetValue(snapshot.Name, out PoolRowViewModel? row))
            {
                row.Update(snapshot);
            }
            else
            {
                row = new PoolRowViewModel(snapshot);
                _byName[snapshot.Name] = row;
                Pools.Add(row);
            }
        }

        // 池消失：从字典和列表一起移除；不重建整个集合。
        foreach (string name in _byName.Keys.Where(name => !seen.Contains(name)).ToList())
        {
            PoolRowViewModel row = _byName[name];
            _byName.Remove(name);
            Pools.Remove(row);
        }

        RecalculateSummary();
        Filtered.Refresh();
        _version++;
        OnPropertyChanged(nameof(Version));
    }

    /// <summary>
    /// 每次轮询都调用：只更新“过期/空”状态，不重算表格。
    /// poolLogExists 由 MainViewModel 从 debug 目录判断。
    /// </summary>
    public void Refresh(bool poolLogExists)
    {
        if (_engineLiveness is LivenessKind.Unknown or LivenessKind.Exited)
        {
            bool exited = _engineLiveness == LivenessKind.Exited;
            if (_hasData || Pools.Count > 0)
            {
                Clear();
            }
            StatusText = exited
                ? "引擎已退出/失联；没有池数据。"
                : "引擎未连接；没有池数据。";
            SetUnavailableSummary();
            return;
        }

        if (_hasData)
        {
            double age = (DateTime.UtcNow - _lastUpdateUtc).TotalSeconds;
            StatusText = age > StaleSeconds
                ? $"池数据已过期（最后更新 {_lastUpdateUtc.ToLocalTime():HH:mm:ss}）"
                : $"池数据正常（最后更新 {_lastUpdateUtc.ToLocalTime():HH:mm:ss}）";
            return;
        }

        if (poolLogExists)
        {
            StatusText = "本会话没有创建池";
        }
        else
        {
            StatusText = "本会话没有池数据";
            SetUnavailableSummary();
        }
    }

    private void SetUnavailableSummary()
    {
        PoolCountText = "池 — 个";
        TotalsText = "占槽 — / —";
        MaxText = "最高：—";
        AlertText = "预警 — / 满 —";
        LastUpdateText = "最后更新：—";
    }

    public void Clear()
    {
        _byName.Clear();
        Pools.Clear();
        _hasData = false;
        _engineLiveness = LivenessKind.Unknown;
        _lastUpdateUtc = default;
        _version++;
        StatusText = "等待池数据…";
        LastUpdateText = "最后更新：—";
        RecalculateSummary();
        Filtered.Refresh();
        OnPropertyChanged(nameof(Version));
    }

    private void RecalculateSummary()
    {
        int totalActive = 0;
        int totalCapacity = 0;
        int warnings = 0;
        int full = 0;
        PoolRowViewModel? max = null;

        foreach (PoolRowViewModel row in Pools)
        {
            totalActive += row.Active;
            totalCapacity += row.Capacity;
            if (row.IsWarning)
            {
                warnings++;
            }
            if (row.IsFull)
            {
                full++;
            }
            if (max is null || row.Usage > max.Usage)
            {
                max = row;
            }
        }

        PoolCountText = $"池 {Pools.Count} 个";
        double overall = totalCapacity > 0 ? totalActive / (double)totalCapacity : 0.0;
        TotalsText = string.Format(
            CultureInfo.InvariantCulture,
            "占槽 {0} / {1}（{2:F1}%）",
            totalActive,
            totalCapacity,
            overall * 100.0);
        MaxText = max is null ? "最高：—" : $"最高：{max.Name} {max.UsageText}";
        AlertText = $"预警 {warnings} / 满 {full}";
        LastUpdateText = _hasData
            ? $"最后更新：{_lastUpdateUtc.ToLocalTime():HH:mm:ss}"
            : "最后更新：—";
    }

    private void ApplySort()
    {
        Filtered.SortDescriptions.Clear();
        if (_sortMode == 1)
        {
            Filtered.SortDescriptions.Add(
                new SortDescription(nameof(PoolRowViewModel.Name), ListSortDirection.Ascending));
        }
        else if (_sortMode == 2)
        {
            Filtered.SortDescriptions.Add(
                new SortDescription(nameof(PoolRowViewModel.Usage), ListSortDirection.Descending));
        }

        Filtered.Refresh();
    }

    private bool FilterPool(object item)
    {
        if (item is not PoolRowViewModel row)
        {
            return false;
        }
        if (_hideEmpty && row.IsEmpty)
        {
            return false;
        }
        if (_searchText.Length == 0)
        {
            return true;
        }

        return row.Name.Contains(_searchText.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
