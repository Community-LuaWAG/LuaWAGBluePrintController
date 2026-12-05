using System;
using System.Globalization;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 错误页的一行；同一 (level, where, sentence) 的多次出现合并到这一行。
/// L1 不进入错误页，本类不接收 record。
/// </summary>
public sealed class ErrorRowViewModel : ObservableObject
{
    private int _count;
    private long _lastT;
    private string _cls;
    private string _got;
    private string _want;
    private string? _file;
    private int? _line;
    private long _frame;
    private string _code = string.Empty;
    private string _hook = string.Empty;
    private string _phase = string.Empty;
    private string _sourceLine = string.Empty;
    private string _userFile = string.Empty;
    private int? _userLine;
    private string _userSourceLine = string.Empty;
    private IReadOnlyList<StackFrameViewModel> _stack = Array.Empty<StackFrameViewModel>();
    private bool _stackTruncated;

    public ErrorRowViewModel(ErrorRow row)
    {
        Level = row.Level;
        LevelCode = row.Level switch
        {
            "warn" => "L2",
            "raise" => "L3",
            "terminate" => "L4",
            _ => row.Level,
        };
        Where = row.Where;
        Sentence = row.Sentence;
        FirstT = row.T;
        _lastT = row.T;
        _cls = row.Cls;
        _got = row.Got;
        _want = row.Want;
        _file = row.File;
        _line = row.Line;
        _frame = row.Frame;
        _code = row.Code;
        _hook = row.Hook;
        _phase = row.Phase;
        _sourceLine = row.SourceLine;
        _userFile = row.UserFile;
        _userLine = row.UserLine;
        _userSourceLine = row.UserSourceLine;
        _stack = (row.Stack ?? new List<ErrorStackFrame>())
            .Select((frame, index) => new StackFrameViewModel(frame, index))
            .ToList();
        _stackTruncated = row.StackTruncated;
        _count = 1;
    }

    public string Level { get; }
    public string LevelCode { get; }
    public string Where { get; }
    public string Sentence { get; }

    public int Count => _count;
    public string CountText => "×" + _count.ToString(CultureInfo.InvariantCulture);

    public long FirstT { get; }
    public long LastT => _lastT;
    public string FirstTimeText => FormatTime(FirstT);
    public string LastTimeText => FormatTime(_lastT);
    public string TimeText => LastTimeText;

    public string Cls => _cls;
    public string Got => _got;
    public string Want => _want;
    public string? File => _file;
    public int? Line => _line;
    public long Frame => _frame;

    public string Code => _code;
    public string Hook => _hook;
    public string Phase => _phase;
    public string SourceLine => _sourceLine;
    public string UserFile => _userFile;
    public int? UserLine => _userLine;
    public string UserSourceLine => _userSourceLine;
    public IReadOnlyList<StackFrameViewModel> Stack => _stack;
    public bool HasStack => _stack.Count > 0;
    public bool StackTruncated => _stackTruncated;

    public bool HasUserFrame => _userFile.Length > 0;
    public string UserLocation => _userFile.Length > 0
        ? (_userLine is { } n ? $"{_userFile}:{n}" : _userFile)
        : string.Empty;

    public string ActualLocation => _file is { Length: > 0 }
        ? (_line is { } n ? $"{_file}:{n}" : _file)
        : string.Empty;

    public string Location => HasUserFrame ? UserLocation : ActualLocation;

    public bool IsL2 => LevelCode == "L2";
    public bool IsL3 => LevelCode == "L3";
    public bool IsL4 => LevelCode == "L4";
    public bool IsTerminate => IsL4;

    public void Update(ErrorRow row)
    {
        _count++;
        _lastT = row.T;
        _cls = row.Cls;
        _got = row.Got;
        _want = row.Want;
        _file = row.File;
        _line = row.Line;
        _frame = row.Frame;
        _code = row.Code;
        _hook = row.Hook;
        _phase = row.Phase;
        _sourceLine = row.SourceLine;
        _userFile = row.UserFile;
        _userLine = row.UserLine;
        _userSourceLine = row.UserSourceLine;
        _stack = (row.Stack ?? new List<ErrorStackFrame>())
            .Select((frame, index) => new StackFrameViewModel(frame, index))
            .ToList();
        _stackTruncated = row.StackTruncated;

        OnPropertyChanged(nameof(Count));
        OnPropertyChanged(nameof(CountText));
        OnPropertyChanged(nameof(LastT));
        OnPropertyChanged(nameof(LastTimeText));
        OnPropertyChanged(nameof(TimeText));
        OnPropertyChanged(nameof(Cls));
        OnPropertyChanged(nameof(Got));
        OnPropertyChanged(nameof(Want));
        OnPropertyChanged(nameof(File));
        OnPropertyChanged(nameof(Line));
        OnPropertyChanged(nameof(Frame));
        OnPropertyChanged(nameof(Code));
        OnPropertyChanged(nameof(Hook));
        OnPropertyChanged(nameof(Phase));
        OnPropertyChanged(nameof(SourceLine));
        OnPropertyChanged(nameof(UserFile));
        OnPropertyChanged(nameof(UserLine));
        OnPropertyChanged(nameof(UserSourceLine));
        OnPropertyChanged(nameof(Stack));
        OnPropertyChanged(nameof(HasStack));
        OnPropertyChanged(nameof(StackTruncated));
        OnPropertyChanged(nameof(HasUserFrame));
        OnPropertyChanged(nameof(UserLocation));
        OnPropertyChanged(nameof(ActualLocation));
        OnPropertyChanged(nameof(Location));
    }

    public static string FormatTime(long unixMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime
            .ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
}
