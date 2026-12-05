using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Data;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 错误页：实时 L2/L3/L4 列表、级别过滤、去重、L4 遗言。
///
/// 【L1】record 不进 errors.jsonl，也不进本页；只接收 warn/raise/terminate。
/// 【去重】键严格为 (level, where, sentence)；同键合并为 ×N，保留首次/末次时间。
/// 【上限】最多 500 条去重显示行；淘汰最久未出现的一行，重现按新行处理。
/// 【遗言】terminate 前 10 条使用原始行，不使用去重后的显示行。
/// </summary>
public sealed class ErrorTabViewModel : ObservableObject
{
    public const int MaxErrors = 500;
    private const int LastWordsContext = 10;

    private readonly record struct ErrorKey(string Level, string Where, string Sentence);

    private readonly List<ErrorRow> _recentRaw = new();
    private readonly Dictionary<ErrorKey, ErrorRowViewModel> _byKey = new();

    private string _levelFilter = "全部";
    private string _crashNote = string.Empty;
    private string _lastWordsText = string.Empty;
    private string _summaryText = "L2 0 · L3 0 · L4 0";
    private string _trimText = string.Empty;
    private string _emptyText = "本会话没有错误记录。";
    private string _lastEventText = "最后一条：—";
    private ErrorRowViewModel? _selected;
    private int _version;
    private int _evictedCount;
    private long _lastTerminateSession;
    private long _lastTerminateAt;

    public ErrorTabViewModel()
    {
        Filtered = CollectionViewSource.GetDefaultView(Items);
        Filtered.Filter = FilterItem;
    }

    public ObservableCollection<ErrorRowViewModel> Items { get; } = new();
    public ICollectionView Filtered { get; }

    /// <summary>只保留 L2/L3/L4；L1（record）不在错误页出现。</summary>
    public string[] FilterOptions { get; } = { "全部", "L2", "L3", "L4" };

    public string LevelFilter
    {
        get => _levelFilter;
        set
        {
            if (Set(ref _levelFilter, value))
            {
                Filtered.Refresh();
                EnsureSelection();
            }
        }
    }

    public ErrorRowViewModel? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                OnPropertyChanged(nameof(HasSelection));
                OnPropertyChanged(nameof(NoSelection));
            }
        }
    }

    public bool HasSelection => Selected is not null;
    public bool NoSelection => Selected is null;

    public string CrashNote
    {
        get => _crashNote;
        set
        {
            if (Set(ref _crashNote, value))
            {
                OnPropertyChanged(nameof(HasCrashNote));
            }
        }
    }

    public bool HasCrashNote => CrashNote.Length > 0;

    public string LastWordsText
    {
        get => _lastWordsText;
        private set
        {
            if (Set(ref _lastWordsText, value))
            {
                OnPropertyChanged(nameof(HasLastWords));
            }
        }
    }

    public bool HasLastWords => LastWordsText.Length > 0;

    public string SummaryText
    {
        get => _summaryText;
        private set => Set(ref _summaryText, value);
    }

    public string TrimText
    {
        get => _trimText;
        private set
        {
            if (Set(ref _trimText, value))
            {
                OnPropertyChanged(nameof(HasTrimText));
            }
        }
    }

    public bool HasTrimText => TrimText.Length > 0;

    public string EmptyText
    {
        get => _emptyText;
        private set => Set(ref _emptyText, value);
    }

    public string LastEventText
    {
        get => _lastEventText;
        private set => Set(ref _lastEventText, value);
    }

    public bool IsEmpty => Items.Count == 0;

    public int Version => _version;

    public bool HadTerminate { get; private set; }
    public long LastTerminateAt { get; private set; }
    public string LastTerminateSentence { get; private set; } = string.Empty;

    /// <summary>MainViewModel 每收到一条当前会话错误时调用；L1 在这里被丢弃。</summary>
    public void Accept(ErrorRow row)
    {
        if (!IsPanelLevel(row.Level))
        {
            return;
        }

        _recentRaw.Add(row);
        if (_recentRaw.Count > LastWordsContext + 1)
        {
            _recentRaw.RemoveAt(0);
        }

        var key = new ErrorKey(row.Level, row.Where, row.Sentence);
        if (_byKey.TryGetValue(key, out ErrorRowViewModel? existing))
        {
            existing.Update(row);
        }
        else
        {
            var view = new ErrorRowViewModel(row);
            _byKey[key] = view;
            Items.Add(view);
            if (Items.Count > MaxErrors)
            {
                EvictOldest();
            }
        }

        if (row.IsTerminate)
        {
            ErrorRowViewModel terminateRow = _byKey.TryGetValue(key, out ErrorRowViewModel? v)
                ? v
                : Items[0];

            bool newTerminate = row.Session != _lastTerminateSession || row.T != _lastTerminateAt;
            MoveToTop(terminateRow);

            if (newTerminate)
            {
                _lastTerminateSession = row.Session;
                _lastTerminateAt = row.T;
                HadTerminate = true;
                LastTerminateAt = row.T;
                LastTerminateSentence = row.Sentence;
                LastWordsText = BuildLastWords();
                OnPropertyChanged(nameof(HadTerminate));
            }
        }

        RefreshSummary();
        Filtered.Refresh();
        EnsureSelection();
        _version++;
        OnPropertyChanged(nameof(Version));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void EnsureSelection()
    {
        if (Selected is not null && Filtered.Contains(Selected))
        {
            return;
        }

        Selected = Filtered.Cast<ErrorRowViewModel>().FirstOrDefault();
    }

    /// <summary>空状态：errors.jsonl 不存在/为空是正常，不是加载失败。</summary>
    public void Refresh(bool errorsFileExists)
    {
        EmptyText = errorsFileExists
            ? "本会话没有错误记录。"
            : "本会话没有错误记录。errors.jsonl 不存在是正常的（没有错误就不建文件）。";
        OnPropertyChanged(nameof(IsEmpty));
    }

    /// <summary>
    /// 控制台启动时扫描历史 errors.jsonl，找到最后一条 terminate；
    /// 这样控制台重启后仍能看到“上一次会话以 terminate 结束”。
    /// </summary>
    public void LoadHistoricalTerminate(string errorsPath)
    {
        try
        {
            ErrorRow? last = null;
            foreach (string line in File.ReadLines(errorsPath))
            {
                if (RowParser.TryError(line, out ErrorRow row) && row.IsTerminate)
                {
                    last = row;
                }
            }

            if (last is not null)
            {
                CrashNote = "上一次会话以 terminate 结束："
                    + ErrorRowViewModel.FormatTime(last.T)
                    + "  " + last.Sentence;
            }
        }
        catch (IOException)
        {
            // 文件不存在/不可读时保持空横幅；这不是错误页错误。
        }
        catch (UnauthorizedAccessException)
        {
            // 同上。
        }
    }

    /// <summary>切换会话时清空列表与遗言；CrashNote 由 shell/历史扫描决定。</summary>
    public void Clear()
    {
        Items.Clear();
        _byKey.Clear();
        _recentRaw.Clear();
        LastWordsText = string.Empty;
        HadTerminate = false;
        LastTerminateAt = 0;
        LastTerminateSentence = string.Empty;
        _lastTerminateSession = 0;
        _lastTerminateAt = 0;
        _evictedCount = 0;
        Selected = null;
        RefreshSummary();
        Filtered.Refresh();
        _version++;
        OnPropertyChanged(nameof(Version));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private static bool IsPanelLevel(string level) =>
        level is "warn" or "raise" or "terminate";

    private void EvictOldest()
    {
        ErrorRowViewModel? victim = Items
            .OrderBy(row => row.LastT)
            .ThenBy(row => row.FirstT)
            .FirstOrDefault();

        if (victim is null)
        {
            return;
        }

        var key = new ErrorKey(victim.Level, victim.Where, victim.Sentence);
        _byKey.Remove(key);
        Items.Remove(victim);
        _evictedCount++;
        if (ReferenceEquals(Selected, victim))
        {
            Selected = null;
        }
    }

    private void MoveToTop(ErrorRowViewModel row)
    {
        int index = Items.IndexOf(row);
        if (index > 0)
        {
            Items.RemoveAt(index);
            Items.Insert(0, row);
        }
    }

    private string BuildLastWords()
    {
        return string.Join(
            "\n",
            _recentRaw.Select(row =>
                $"[{LevelCode(row.Level)}] {row.Sentence}"
                + (row.Where.Length > 0 ? $"　（{row.Where}）" : string.Empty)));
    }

    private static string LevelCode(string level) => level switch
    {
        "warn" => "L2",
        "raise" => "L3",
        "terminate" => "L4",
        _ => level,
    };

    private void RefreshSummary()
    {
        int l2 = Items.Count(row => row.IsL2);
        int l3 = Items.Count(row => row.IsL3);
        int l4 = Items.Count(row => row.IsL4);

        SummaryText = string.Format(
            CultureInfo.InvariantCulture,
            "L2 {0} · L3 {1} · L4 {2} · 去重 {3} 条",
            l2, l3, l4, Items.Count);

        long lastT = Items.Count == 0 ? 0 : Items.Max(row => row.LastT);
        LastEventText = lastT > 0
            ? "最后一条：" + ErrorRowViewModel.FormatTime(lastT)
            : "最后一条：—";

        TrimText = _evictedCount > 0
            ? $"仅显示最近 {MaxErrors} 条（去重后），已淘汰 {_evictedCount} 种"
            : string.Empty;

        OnPropertyChanged(nameof(IsEmpty));
    }

    private bool FilterItem(object item) =>
        _levelFilter == "全部" ||
        (item is ErrorRowViewModel row && row.LevelCode == _levelFilter);
}
