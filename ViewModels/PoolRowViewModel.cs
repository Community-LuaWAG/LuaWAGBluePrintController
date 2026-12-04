using System;
using System.Globalization;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 容器页的一行“池占用”。
///
/// 【口径】pool_log.active = live + 已标 dead、等待帧末回收的槽；
///   所以界面叫“占槽”，不叫“存活”（见容器与实体设计文档 R21.2 / R28）。
/// 【告警】80% 是引擎 R22 的唯一预警线；100% 是容量上限。
/// </summary>
public sealed class PoolRowViewModel : ObservableObject
{
    private int _active;
    private int _peakActive;

    public PoolRowViewModel(PoolSnapshot snapshot)
    {
        Name = snapshot.Name;
        Capacity = snapshot.Capacity;
        WarningAt = Capacity > 0
            ? (int)(((long)Capacity * 8L + 9L) / 10L)
            : int.MaxValue;

        _active = snapshot.Active;
        _peakActive = snapshot.Active;
    }

    public string Name { get; }
    public int Capacity { get; }

    /// <summary>与引擎同一公式：ceil(capacity × 80%)；32767 时为 26214。</summary>
    public int WarningAt { get; }

    public int Active
    {
        get => _active;
        private set
        {
            if (_active == value)
            {
                return;
            }

            _active = value;
            if (value > _peakActive)
            {
                _peakActive = value;
            }

            OnPropertyChanged(nameof(Active));
            OnPropertyChanged(nameof(ActiveCapacityText));
            OnPropertyChanged(nameof(Usage));
            OnPropertyChanged(nameof(UsageText));
            OnPropertyChanged(nameof(PeakText));
            OnPropertyChanged(nameof(IsWarning));
            OnPropertyChanged(nameof(IsFull));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(StatusText));
        }
    }

    public int PeakActive => _peakActive;

    public int Remaining => Math.Max(0, Capacity - Active);

    public double Usage => Capacity > 0 ? Active / (double)Capacity : 0.0;

    public string ActiveCapacityText =>
        Active.ToString(CultureInfo.InvariantCulture) + " / "
        + Capacity.ToString(CultureInfo.InvariantCulture);

    public string UsageText =>
        (Usage * 100.0).ToString("F1", CultureInfo.InvariantCulture) + "%";

    /// <summary>控制台按 1 Hz 样本记录的峰值；不是引擎内部 peak_alive。</summary>
    public string PeakText =>
        (Capacity > 0 ? _peakActive / (double)Capacity * 100.0 : 0.0)
            .ToString("F1", CultureInfo.InvariantCulture) + "%";

    public bool IsFull => Capacity > 0 && Active >= Capacity;

    public bool IsWarning => Capacity > 0 && !IsFull && Active >= WarningAt;

    public bool IsEmpty => Active == 0;

    public string StatusText => IsFull ? "满" : IsWarning ? "预警" : "正常";

    public void Update(PoolSnapshot snapshot)
    {
        // Capacity/Name 是池的稳定身份；只更新 active，保留峰值。
        Active = snapshot.Active;
    }
}
