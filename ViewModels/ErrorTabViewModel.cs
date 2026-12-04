using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>界面上的一条错误（L2/L3/L4）。</summary>
public sealed class ErrorRowView
{
    public ErrorRowView(ErrorRow row)
    {
        Level = row.Level;
        LevelCode = row.Level switch
        {
            "warn" => "L2",
            "raise" => "L3",
            "terminate" => "L4",
            _ => row.Level,
        };
        Sentence = row.Sentence;
        Where = row.Where;
        IsTerminate = row.IsTerminate;
        Location = row.File is { Length: > 0 }
            ? (row.Line is { } n ? $"{row.File}:{n}" : row.File)
            : string.Empty;
    }

    public string Level { get; }
    public string LevelCode { get; }
    public string Sentence { get; }
    public string Where { get; }
    public string Location { get; }
    public bool IsTerminate { get; }
}

/// <summary>
/// 错误页：实时 L2/L3/L4 列表、级别过滤、L4 遗言。
///
/// 【数据从哪来】MainViewModel 的 errors.jsonl tail 解析后调用 <see cref="Accept"/>。
/// 【为什么自己留 recent】遗言要带 terminate 前 10 条；这是错误页自己的展示状态。
/// </summary>
public sealed class ErrorTabViewModel : ObservableObject
{
    public const int MaxErrors = 500;
    private const int LastWordsContext = 10;

    private readonly List<ErrorRow> _recent = new();
    private string _levelFilter = "全部";
    private string _crashNote = string.Empty;
    private string _lastWordsText = string.Empty;
    private int _version;

    public ErrorTabViewModel()
    {
        Filtered = CollectionViewSource.GetDefaultView(Items);
        Filtered.Filter = FilterItem;
    }

    public ObservableCollection<ErrorRowView> Items { get; } = new();
    public ICollectionView Filtered { get; }

    public string[] FilterOptions { get; } = { "全部", "L2", "L3", "L4" };

    public string LevelFilter
    {
        get => _levelFilter;
        set
        {
            if (Set(ref _levelFilter, value))
            {
                Filtered.Refresh();
            }
        }
    }

    public string CrashNote
    {
        get => _crashNote;
        set => Set(ref _crashNote, value);
    }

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

    public int Version => _version;

    public bool HadTerminate { get; private set; }
    public long LastTerminateAt { get; private set; }
    public string LastTerminateSentence { get; private set; } = string.Empty;

    public void Accept(ErrorRow row)
    {
        _recent.Add(row);
        if (_recent.Count > LastWordsContext + 1)
        {
            _recent.RemoveAt(0);
        }

        ErrorRowView view = new(row);
        Items.Add(view);
        if (Items.Count > MaxErrors)
        {
            Items.RemoveAt(0);
        }

        if (row.IsTerminate)
        {
            // L4 置顶；列表本身最多 500 条。
            Items.Remove(view);
            Items.Insert(0, view);

            HadTerminate = true;
            LastTerminateAt = row.T;
            LastTerminateSentence = row.Sentence;

            LastWordsText = string.Join(
                "\n",
                _recent.ConvertAll(r =>
                    $"[{r.Level}] {r.Sentence}"
                    + (r.Where.Length > 0 ? $"　（{r.Where}）" : string.Empty)));
        }

        _version++;
        OnPropertyChanged(nameof(Version));
    }

    /// <summary>切换会话时清空列表与遗言；不动 CrashNote（由 shell 决定）。</summary>
    public void Clear()
    {
        Items.Clear();
        _recent.Clear();
        LastWordsText = string.Empty;
        HadTerminate = false;
        LastTerminateAt = 0;
        LastTerminateSentence = string.Empty;
        _version++;
        OnPropertyChanged(nameof(Version));
    }

    private bool FilterItem(object item)
    {
        if (_levelFilter == "全部")
        {
            return true;
        }
        return item is ErrorRowView row && row.LevelCode == _levelFilter;
    }
}
