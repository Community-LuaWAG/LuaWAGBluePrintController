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

    public string Location => _file is { Length: > 0 }
        ? (_line is { } n ? $"{_file}:{n}" : _file)
        : string.Empty;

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
        OnPropertyChanged(nameof(Location));
    }

    public static string FormatTime(long unixMs) =>
        DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime
            .ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);
}
