using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Data;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

public enum ValidationStatus
{
    NotRun,
    Running,
    Passed,
    Warnings,
    Failed,
    Fatal,
}

/// <summary>
/// 校验页：一次、整文件、严格校验。
///
/// 【与错误页的分工】错误页是实时 tail；这里是按钮触发的一次性 Checker（V3 §5.6）。
/// 【执行】Checker.Run 放后台线程；UI 只在完成后接收结果（§15.4）。
/// </summary>
public sealed class ValidationTabViewModel : ObservableObject
{
    private const string AllFiles = "全部文件";

    private string _debugDirectory = string.Empty;
    private ValidationStatus _status = ValidationStatus.NotRun;
    private bool _isRunning;
    private string _summary = "尚未运行完整校验。";
    private string _statusText = "尚未运行";
    private string _errorCountText = "0";
    private string _warningCountText = "0";
    private string _fileCountText = "0";
    private string _totalLinesText = "0";
    private string _directoryText = "—";
    private string _lastRunText = "尚未运行";
    private string _capText = string.Empty;
    private string _severityFilter = "全部";
    private string _fileFilter = AllFiles;
    private int _errorCount;
    private int _warningCount;
    private int _shownCount;
    private LivenessKind _currentLiveness = LivenessKind.Unknown;
    private long _currentSession;
    private LivenessKind _runLiveness = LivenessKind.Unknown;
    private long _runSession;
    private string _runContextText = string.Empty;

    public ValidationTabViewModel()
    {
        Filtered = CollectionViewSource.GetDefaultView(Issues);
        Filtered.Filter = FilterIssue;
        RunCommand = new RelayCommand(
            () => _ = RunCheckAsync(),
            () => !IsRunning && _debugDirectory.Length > 0);
    }

    public ObservableCollection<IssueRowViewModel> Issues { get; } = new();
    public ObservableCollection<FileRowViewModel> Files { get; } = new();
    public ObservableCollection<string> FileFilterOptions { get; } = new() { AllFiles };
    public ICollectionView Filtered { get; }

    public RelayCommand RunCommand { get; }

    public bool IsRunning => _isRunning;

    public bool CanRun => !IsRunning && _debugDirectory.Length > 0;

    public bool HasIssues => Issues.Count > 0;
    public bool IsEmpty => !HasIssues;

    public ValidationStatus Status
    {
        get => _status;
        private set
        {
            if (Set(ref _status, value))
            {
                OnPropertyChanged(nameof(EmptyText));
            }
        }
    }

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string Summary { get => _summary; private set => Set(ref _summary, value); }
    public string ErrorCountText { get => _errorCountText; private set => Set(ref _errorCountText, value); }
    public string WarningCountText { get => _warningCountText; private set => Set(ref _warningCountText, value); }
    public string FileCountText { get => _fileCountText; private set => Set(ref _fileCountText, value); }
    public string TotalLinesText { get => _totalLinesText; private set => Set(ref _totalLinesText, value); }
    public string DirectoryText { get => _directoryText; private set => Set(ref _directoryText, value); }
    public string LastRunText { get => _lastRunText; private set => Set(ref _lastRunText, value); }
    public string RunContextText { get => _runContextText; private set => Set(ref _runContextText, value); }
    public bool HasRunContext => RunContextText.Length > 0;

    /// <summary>MainViewModel 每轮把当前 liveness/session 注入；RunCheckAsync 开始时快照。</summary>
    public void SetRunEnvironment(LivenessKind liveness, long session)
    {
        _currentLiveness = liveness;
        _currentSession = session;
    }

    public string CapText
    {
        get => _capText;
        private set
        {
            if (Set(ref _capText, value))
            {
                OnPropertyChanged(nameof(HasCapText));
            }
        }
    }

    public bool HasCapText => CapText.Length > 0;

    public string[] SeverityFilterOptions { get; } = { "全部", "error", "warning" };

    public string SeverityFilter
    {
        get => _severityFilter;
        set
        {
            if (Set(ref _severityFilter, value))
            {
                Filtered.Refresh();
            }
        }
    }

    public string FileFilter
    {
        get => _fileFilter;
        set
        {
            if (Set(ref _fileFilter, value))
            {
                Filtered.Refresh();
            }
        }
    }

    public string EmptyText => Status switch
    {
        ValidationStatus.NotRun => "尚未运行完整校验。\n点击“运行完整校验”对当前 debug 目录做一次整文件检查。",
        ValidationStatus.Running => "正在校验…",
        ValidationStatus.Passed => "校验通过：没有发现 error 或 warning。",
        ValidationStatus.Warnings => "没有 error；warning 不是失败。",
        ValidationStatus.Failed => "校验发现 error；当前过滤条件下可能没有显示。",
        ValidationStatus.Fatal => "工具自身用错，详见上方汇总。",
        _ => string.Empty,
    };

    public string DebugDirectory
    {
        get => _debugDirectory;
        set
        {
            if (Set(ref _debugDirectory, value))
            {
                DirectoryText = value.Length > 0 ? value : "—";
                ResetResults();
                RunCommand.RaiseCanExecuteChanged();
                OnPropertyChanged(nameof(CanRun));
            }
        }
    }

    public async Task RunCheckAsync()
    {
        if (IsRunning)
        {
            return;
        }

        _runLiveness = _currentLiveness;
        _runSession = _currentSession;
        UpdateRunContext();

        if (_debugDirectory.Length == 0 || !Directory.Exists(_debugDirectory))
        {
            Issues.Clear();
            Files.Clear();
            CapText = string.Empty;
            Status = ValidationStatus.Fatal;
            StatusText = "工具自身用错";
            Summary = "目录不存在：" + _debugDirectory;
            LastRunText = BuildLastRunText();
            OnPropertyChanged(nameof(HasIssues));
            OnPropertyChanged(nameof(IsEmpty));
            OnPropertyChanged(nameof(EmptyText));
            return;
        }

        SetRunning(true);
        Issues.Clear();
        Files.Clear();
        CapText = string.Empty;
        StatusText = "正在校验";
        Summary = "正在校验…";
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(IsEmpty));

        try
        {
            // Checker 是一次整文件扫描；放到后台，避免 64 MB 文件冻结 UI。
            CheckResult result = await Task.Run(() => Checker.Run(_debugDirectory));
            Apply(result);
        }
        catch (Exception ex)
        {
            Status = ValidationStatus.Fatal;
            StatusText = "工具自身用错";
            Summary = "校验失败：" + ex.Message;
            LastRunText = BuildLastRunText();
        }
        finally
        {
            SetRunning(false);
        }
    }

    private void SetRunning(bool running)
    {
        if (_isRunning == running)
        {
            return;
        }

        _isRunning = running;
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(CanRun));
        RunCommand.RaiseCanExecuteChanged();
    }

    private void Apply(CheckResult result)
    {
        Issues.Clear();
        FileFilterOptions.Clear();
        FileFilterOptions.Add(AllFiles);
        FileFilter = AllFiles;

        foreach (Issue issue in result.Issues)
        {
            Issues.Add(new IssueRowViewModel(issue));
        }

        // 文件行数：session.json 没有进 LineCounts，单独补一行。
        Files.Clear();
        Files.Add(new FileRowViewModel(
            "session.json",
            result.Session is null ? 0 : 1,
            File.Exists(Path.Combine(_debugDirectory, "session.json"))));

        foreach (string name in new[] { "perf_log.jsonl", "pool_log.jsonl", "errors.jsonl" })
        {
            result.LineCounts.TryGetValue(name, out int lines);
            Files.Add(new FileRowViewModel(
                name,
                lines,
                File.Exists(Path.Combine(_debugDirectory, name)),
                emptyIsNormal: name == "errors.jsonl"));
        }

        foreach (FileRowViewModel file in Files)
        {
            FileFilterOptions.Add(file.Name);
        }

        _errorCount = result.ErrorCount;
        _warningCount = result.WarningCount;
        _shownCount = result.Issues.Count;
        ErrorCountText = _errorCount.ToString(CultureInfo.InvariantCulture);
        WarningCountText = _warningCount.ToString(CultureInfo.InvariantCulture);
        FileCountText = Files.Count.ToString(CultureInfo.InvariantCulture);
        TotalLinesText = Files.Sum(file => file.Lines).ToString(CultureInfo.InvariantCulture);

        if (result.Fatal != null)
        {
            Status = ValidationStatus.Fatal;
            StatusText = "工具自身用错";
            Summary = result.Fatal;
        }
        else if (_errorCount > 0)
        {
            Status = ValidationStatus.Failed;
            StatusText = "校验失败";
            Summary = $"CHECK FAILED —— {_errorCount} error，{_warningCount} warning";
        }
        else if (_warningCount > 0)
        {
            Status = ValidationStatus.Warnings;
            StatusText = "有警告";
            Summary = $"CHECK OK —— 0 error，{_warningCount} warning";
        }
        else
        {
            Status = ValidationStatus.Passed;
            StatusText = "校验通过";
            Summary = "CHECK OK —— 0 error，0 warning";
        }

        int total = _errorCount + _warningCount;
        CapText = total > _shownCount
            ? $"每个文件最多显示 {Checker.MaxIssuesPerFile} 条；实际 {total} 条，显示 {_shownCount} 条"
            : string.Empty;

        LastRunText = BuildLastRunText();
        Filtered.Refresh();
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(IsEmpty));
    }

    private void UpdateRunContext()
    {
        string state = _runLiveness switch
        {
            LivenessKind.Running or LivenessKind.Stuck =>
                "校验时引擎运行中；结果是一次性文件快照，不会随帧更新。",
            LivenessKind.Exited =>
                "当前引擎已退出；本次校验读取的是上一次运行留下的 debug 文件，可能包含历史会话行。",
            _ =>
                "当前未连接引擎；本次校验读取的是 debug 目录中的残留文件。",
        };
        string session = _runSession > 0
            ? $"会话：{_runSession}。"
            : "没有可识别的 session.json。";
        RunContextText = state + session;
        OnPropertyChanged(nameof(HasRunContext));
    }

    private string BuildLastRunText()
    {
        string engine = _runLiveness switch
        {
            LivenessKind.Running => "运行中",
            LivenessKind.Stuck => "无新样本",
            LivenessKind.Exited => "已退出",
            _ => "未连接",
        };
        string session = _runSession > 0 ? _runSession.ToString(CultureInfo.InvariantCulture) : "—";
        return "运行时间：" + DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture)
               + "　校验时引擎：" + engine
               + "　会话：" + session
               + "　对象：文件快照";
    }

    private void ResetResults()
    {
        Issues.Clear();
        Files.Clear();
        FileFilterOptions.Clear();
        FileFilterOptions.Add(AllFiles);
        _fileFilter = AllFiles;
        _severityFilter = "全部";
        _errorCount = 0;
        _warningCount = 0;
        _shownCount = 0;
        ErrorCountText = "0";
        WarningCountText = "0";
        FileCountText = "0";
        TotalLinesText = "0";
        Status = ValidationStatus.NotRun;
        StatusText = "尚未运行";
        Summary = "尚未运行完整校验。";
        LastRunText = "尚未运行";
        _runLiveness = LivenessKind.Unknown;
        _runSession = 0;
        RunContextText = string.Empty;
        OnPropertyChanged(nameof(HasRunContext));
        CapText = string.Empty;
        Filtered.Refresh();
        OnPropertyChanged(nameof(EmptyText));
        OnPropertyChanged(nameof(HasIssues));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(FileFilter));
        OnPropertyChanged(nameof(SeverityFilter));
    }

    private bool FilterIssue(object item)
    {
        if (item is not IssueRowViewModel row)
        {
            return false;
        }
        if (_severityFilter != "全部" && row.SeverityText != _severityFilter)
        {
            return false;
        }
        if (_fileFilter != AllFiles && row.File != _fileFilter)
        {
            return false;
        }
        return true;
    }
}
