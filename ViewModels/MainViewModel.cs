using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>存活状态（§7.4）。</summary>
public enum LivenessKind
{
    Unknown,
    Running,
    Stuck,
    Exited,
}

/// <summary>
/// 控制台 shell：挂接引擎、轮询、会话/存活，把数据分发给各标签 VM。
///
/// 【为什么不再把错误/池/校验列表放在这里】
///   每个标签有自己的 ViewModel；shell 只做“读文件 → 分发”。
///   这样标签切换不重建数据，也不把六个页面的状态揉成一个类。
/// </summary>
internal sealed class MainViewModel : ObservableObject
{
    public const int PollIntervalMs = 125;
    private const double StuckThresholdSeconds = 1.0;

    private string _debugDirectory = string.Empty;
    private LiveTail? _perfTail;
    private LiveTail? _poolTail;
    private LiveTail? _errorTail;

    private readonly AppSettings _settings;
    private SessionInfo? _session;
    private long _expectedSession;
    private PerfSample? _lastPerf;
    private DateTime _lastPerfUtc = DateTime.UtcNow;
    private long _skippedLines;
    private string _transientStatus = string.Empty;
    private DateTime _transientUntil;
    private bool _fallbackAttempted;
    private bool _sawExpectedSession;
    private bool _isDegraded;
    private string _degradedNote = string.Empty;
    private bool _archiveNoticeShown;
    private DateTime _nextFallbackScanUtc = DateTime.MinValue;

    public MainViewModel(AppSettings settings, Func<AppTheme, bool>? applyTheme = null)
    {
        _settings = settings;
        PerformanceTab.ConfigureDisplay(
            settings.PerfWindowSeconds, settings.PerfYAxisMode, TrySavePerformance);
        OptionsTab = new OptionsTabViewModel(settings.Theme, applyTheme ?? (_ => true));
    }

    public ErrorTabViewModel ErrorTab { get; } = new();
    public ValidationTabViewModel ValidationTab { get; } = new();
    public ContainerTabViewModel ContainerTab { get; } = new();
    public PerformanceTabViewModel PerformanceTab { get; } = new();
    public LightingTabViewModel LightingTab { get; } = new();
    public ReloadTabViewModel ReloadTab { get; } = new();
    public NodeTabViewModel NodeTab { get; } = new();
    public OptionsTabViewModel OptionsTab { get; }

    public string EnginePath { get; private set; } = string.Empty;
    public string DebugDirectory => _debugDirectory;
    public string VersionText { get; private set; } = "（未知）";
    public string SessionText { get; private set; } = "（未选择引擎）";
    public string PerfText { get; private set; } = "（无 perf 数据）";
    public string LivenessText { get; private set; } = "未知";
    public LivenessKind Liveness { get; private set; } = LivenessKind.Unknown;
    public string StatusText { get; private set; } = "选一个引擎 exe。";
    public string SkipText { get; private set; } = string.Empty;
    public string VersionNote { get; private set; } = string.Empty;

    /// <summary>
    /// 首次从文件头读取时，某个 tail 仍未追平；状态栏据此显示“正在读取历史数据…”。
    /// 这不是“卡住”，而是 LiveTail 每次最多 2 MB 的追赶过程（V3 §5.5.2）。
    /// </summary>
    public bool IsCatchingUp =>
        _perfTail?.HasBacklog == true ||
        _poolTail?.HasBacklog == true ||
        _errorTail?.HasBacklog == true;

    // 兼容旧壳的只读转发；新 UI 直接绑定子 VM。
    public string CrashNote => ErrorTab.CrashNote;
    public string LastWordsText => ErrorTab.LastWordsText;
    public bool HasLastWords => ErrorTab.HasLastWords;
    public IEnumerable<ErrorRowViewModel> Errors => ErrorTab.Items;
    public int ErrorsVersion => ErrorTab.Version;
    public IEnumerable<PoolRowViewModel> Pools => ContainerTab.Pools;
    public int PoolsVersion => ContainerTab.Version;
    public IEnumerable<IssueRowViewModel> Issues => ValidationTab.Issues;

    // =========================================================================
    //  挂接 / 轮询
    // =========================================================================

    /// <summary>给壳层一个显式提示入口（选路径失败、设置保存成功等）。</summary>
    public void SetStatus(string text)
    {
        _transientStatus = text;
        _transientUntil = DateTime.UtcNow.AddSeconds(4);
        StatusText = text;
        OnPropertyChanged(nameof(StatusText));
    }

    /// <summary>
    /// 性能抽屉保存回调：只有写盘成功才应用窗口与纵轴。
    /// </summary>
    private bool TrySavePerformance(int seconds, PerfYAxis axis)
    {
        if (!_settings.TrySavePerformance(seconds, axis))
        {
            return false;
        }

        SetStatus("性能设置已保存");
        return true;
    }

    public void Attach(string enginePath)
    {        EnginePath = enginePath;
        string directory = Path.GetDirectoryName(enginePath) ?? string.Empty;
        _debugDirectory = Path.Combine(directory, "debug");

        _perfTail = new LiveTail(Path.Combine(_debugDirectory, "perf_log.jsonl"));
        _poolTail = new LiveTail(Path.Combine(_debugDirectory, "pool_log.jsonl"));
        _errorTail = new LiveTail(Path.Combine(_debugDirectory, "errors.jsonl"));

        _session = null;
        _expectedSession = 0;
        _lastPerf = null;
        _lastPerfUtc = DateTime.UtcNow;
        _skippedLines = 0;
        _fallbackAttempted = false;
        _sawExpectedSession = false;
        _isDegraded = false;
        _degradedNote = string.Empty;
        _nextFallbackScanUtc = DateTime.MinValue;
        _archiveNoticeShown = false;

        ErrorTab.CrashNote = string.Empty;
        ErrorTab.Clear();
        ErrorTab.LoadHistoricalTerminate(Path.Combine(_debugDirectory, "errors.jsonl"));
        ContainerTab.Clear();
        PerformanceTab.Clear();
        LightingTab.Clear();
        ValidationTab.DebugDirectory = _debugDirectory;
        NodeTab.SetDebugDirectory(_debugDirectory);
        ReloadTab.Attach(_debugDirectory);

        VersionNote = string.Empty;
        VersionText = ReadVersionText(enginePath);

        Poll();
        NoticeArchives();
        NotifyAll();
    }

    /// <summary>
    /// 只检查固定归档名，不扫目录；每个附接周期最多提示一次。
    /// 不读归档、不合并、不删除，各页面仍只读当前文件。
    /// </summary>
    private void NoticeArchives()
    {
        if (_archiveNoticeShown) return;

        string[] archives =
        {
            Path.Combine(_debugDirectory, "perf_log.previous.jsonl"),
            Path.Combine(_debugDirectory, "pool_log.previous.jsonl"),
            Path.Combine(_debugDirectory, "errors.previous.jsonl"),
        };
        int found = 0;
        foreach (string archive in archives)
        {
            if (File.Exists(archive)) found++;
        }
        if (found == 0) return;

        _archiveNoticeShown = true;
        SetStatus($"发现 {found} 个归档诊断日志；各页面只显示当前文件，不合并归档。");
    }

    /// <summary>读一次新数据并刷新所有显示文本。</summary>
    public void Poll()
    {
        if (_perfTail == null)
        {
            return;
        }

        if (TryReadSession(out SessionInfo? session))
        {
            if (session!.StartedAt != _expectedSession)
            {
                BeginSession(session);
            }
            else if (_isDegraded && _session is null)
            {
                // 降级期间 session.json 恢复了，且指向同一会话：
                // 采纳它，但不清空已经读到的数据。
                AdoptSession(session);
            }
        }
        else if (_expectedSession == 0 && CanTryFallback())
        {
            // 主路径完全不可用：扫文件取最新的 session。
            TryFallbackSession("session.json 不可用，按扫描结果筛选");
        }

        long expected = _expectedSession;

        _perfTail.Pump(line =>
        {
            if (!RowParser.TryPerf(line, out PerfSample sample))
            {
                _skippedLines++;
                return;
            }
            if (sample.Session != expected)
            {
                return;
            }
            _sawExpectedSession = true;
            _lastPerf = sample;
            _lastPerfUtc = DateTime.UtcNow;
            PerformanceTab.Append(sample);
            LightingTab.Append(sample);
        });

        _poolTail!.Pump(line =>
        {
            if (!RowParser.TryPool(line, out PoolSample sample))
            {
                _skippedLines++;
                return;
            }
            if (sample.Session != expected)
            {
                return;
            }
            _sawExpectedSession = true;
            ContainerTab.Update(sample);
        });

        _errorTail!.Pump(line =>
        {
            if (!RowParser.TryError(line, out ErrorRow row))
            {
                _skippedLines++;
                return;
            }
            if (row.Session != expected)
            {
                return;
            }
            _sawExpectedSession = true;
            ErrorTab.Accept(row);
        });

        if (_perfTail.WasReset || _poolTail.WasReset || _errorTail.WasReset)
        {
            NoticeArchives();
        }

        // session.json 存在，但三条 jsonl 里一条匹配都没有：
        // 等首读追平后再降级，避免把“还没读完”误判成“没有匹配”。
        if (!_sawExpectedSession &&
            _expectedSession > 0 &&
            !IsCatchingUp &&
            CanTryFallback())
        {
            TryFallbackSession("session.json 与文件不匹配，按扫描结果筛选");
        }

        RefreshLiveness();
        ApplyLivenessToTabs();

        ContainerTab.Refresh(File.Exists(Path.Combine(_debugDirectory, "pool_log.jsonl")));
        ErrorTab.Refresh(File.Exists(Path.Combine(_debugDirectory, "errors.jsonl")));
        PerformanceTab.Refresh();
        LightingTab.Refresh();
        NodeTab.RefreshCurrentNode();
        ReloadTab.Poll();
        RefreshTexts();
        NotifyAll();
    }

    /// <summary>
    /// 降级扫描有重试间隔：session.json 可能稍后才出现，不能扫一次失败就永久放弃。
    /// </summary>
    private bool CanTryFallback()
    {
        if (_isDegraded)
        {
            return false;
        }

        return !_fallbackAttempted || DateTime.UtcNow >= _nextFallbackScanUtc;
    }

    private bool TryFallbackSession(string note)
    {
        if (!CanTryFallback())
        {
            return false;
        }

        _fallbackAttempted = true;
        _nextFallbackScanUtc = DateTime.UtcNow.AddSeconds(2);

        long latest = SessionScanner.FindLatestSession(_debugDirectory);
        if (latest <= 0 || latest == _expectedSession)
        {
            return false;
        }

        BeginDegradedSession(latest, note);
        return true;
    }

    /// <summary>
    /// 主路径不可用时的乙路径（§5.5.1）：清空视图，改用扫描出的 session，
    /// 并把三个 tail 归零，从头读这一会话。降级必须可见。
    /// </summary>
    private void BeginDegradedSession(long startedAt, string note)
    {
        _session = null;
        _expectedSession = startedAt;
        _isDegraded = true;
        _degradedNote = note;
        _sawExpectedSession = false;
        _fallbackAttempted = true;

        ErrorTab.Clear();
        ContainerTab.Clear();
        PerformanceTab.Clear();
        LightingTab.Clear();
        _lastPerf = null;
        _lastPerfUtc = DateTime.UtcNow;

        _perfTail?.Reset();
        _poolTail?.Reset();
        _errorTail?.Reset();
    }

    /// <summary>降级后 session.json 恢复且指向同一会话：采纳它，保留已读数据。</summary>
    private void AdoptSession(SessionInfo session)
    {
        _session = session;
        _isDegraded = false;
        _degradedNote = string.Empty;
        ApplyVersionNote(session);
    }

    private void BeginSession(SessionInfo session)
    {
        // 新会话开始：当前会话内的 terminate 优先；
        // 否则保留启动时从历史文件扫出的“上一次 terminate”横幅。
        if (ErrorTab.HadTerminate)
        {
            ErrorTab.CrashNote =
                $"上一次会话以 terminate 结束：{FormatTime(ErrorTab.LastTerminateAt)}  "
                + ErrorTab.LastTerminateSentence;
        }

        _session = session;
        _expectedSession = session.StartedAt;
        _isDegraded = false;
        _degradedNote = string.Empty;
        _fallbackAttempted = false;
        _sawExpectedSession = false;

        ErrorTab.Clear();
        ContainerTab.Clear();
        PerformanceTab.Clear();
        LightingTab.Clear();
        _lastPerf = null;
        _lastPerfUtc = DateTime.UtcNow;

        ApplyVersionNote(session);
    }

    /// <summary>exe 版本与 session.engine 的交叉校验（§3.2.3.2）。</summary>
    private void ApplyVersionNote(SessionInfo session)
    {
        string exeVersion = VersionText;
        if (exeVersion.Length > 0 && exeVersion != "（未知）" &&
            session.Engine.Length > 0 && exeVersion != session.Engine)
        {
            VersionNote = $"exe 版本 {exeVersion} ≠ 运行中的引擎 {session.Engine}"
                          + "（可能重编过但没重启）";
        }
        else
        {
            VersionNote = string.Empty;
        }
    }

    private void RefreshTexts()
    {
        if (_session is { } session)
        {
            string started = FormatTime(session.StartedAt);
            SessionText = $"工程 {session.Project}　引擎 {session.Engine}　"
                          + $"pid {session.Pid}　启动 {started}";
        }
        else if (_expectedSession > 0)
        {
            SessionText = $"（session.json 不可用，已降级读取 {FormatTime(_expectedSession)}）";
        }
        else
        {
            SessionText = "（session.json 缺失或不可解析）";
        }

        PerfText = _lastPerf is { } perf
            ? string.Format(
                CultureInfo.InvariantCulture,
                "最近一帧：{0:F3} ms　容器 {1}　绘制调用 {2}　声明目标 {3:F1} fps",
                perf.FrameMs, perf.Containers, perf.DrawCalls, perf.TargetFps)
            : "（无 perf 数据）";

        LightingTab.SetEnginePid(_session?.Pid ?? 0);
        ReloadTab.SetExpectedSession(_expectedSession);
        RefreshLiveness();
        ReloadTab.SetEngineState(Liveness);
        NodeTab.SetEngineState(Liveness);

        SkipText = _skippedLines > 0 ? $"跳过 {_skippedLines} 行" : string.Empty;
        string baseStatus = $"错误 {ErrorTab.Items.Count} 条"
                            + (_session is null && _expectedSession == 0
                                ? "　（等待引擎写出 session.json）"
                                : string.Empty);

        // 降级不能静默：状态栏必须留下“为什么不是主路径”。
        if (_degradedNote.Length > 0)
        {
            baseStatus += "　" + _degradedNote;
        }

        // 首读大文件时曲线会边读边刷新；明确告诉用户“还在追历史”，
        // 避免把中间状态误认为实时数据。
        if (IsCatchingUp)
        {
            baseStatus = "正在读取历史数据…　" + baseStatus;
        }

        StatusText = DateTime.UtcNow < _transientUntil ? _transientStatus : baseStatus;
    }

    private void ApplyLivenessToTabs()
    {
        ContainerTab.SetEngineState(Liveness);
        PerformanceTab.SetEngineState(Liveness);
        LightingTab.SetEngineState(Liveness);
        NodeTab.SetEngineState(Liveness);
        ReloadTab.SetEngineState(Liveness);
        ValidationTab.SetRunEnvironment(Liveness, _expectedSession);
    }

    private void RefreshLiveness()
    {
        LivenessKind kind = LivenessKind.Unknown;

        if (_session is { } session)
        {
            if (!IsSameProcess(session.Pid, session.StartedAt))
            {
                kind = LivenessKind.Exited;
            }
            else if ((DateTime.UtcNow - _lastPerfUtc).TotalSeconds > StuckThresholdSeconds)
            {
                kind = LivenessKind.Stuck;
            }
            else
            {
                kind = LivenessKind.Running;
            }
        }

        Liveness = kind;
        LivenessText = kind switch
        {
            LivenessKind.Running => "运行中",
            LivenessKind.Stuck => "无响应（超过 1 秒没有新行）",
            LivenessKind.Exited => "已终止",
            _ => "未知",
        };
    }

    // =========================================================================
    //  完整校验
    // =========================================================================

    public string RunFullCheck()
    {
        _ = ValidationTab.RunCheckAsync();
        return "校验已启动";
    }

    // =========================================================================
    //  小工具
    // =========================================================================

    private bool TryReadSession(out SessionInfo? session)
    {
        session = null;
        string path = Path.Combine(_debugDirectory, "session.json");
        try
        {
            if (!File.Exists(path))
            {
                return false;
            }
            string text = File.ReadAllText(path);
            return RowParser.TrySession(text, out session!);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsSameProcess(int pid, long startedAtMs)
    {
        try
        {
            using Process process = Process.GetProcessById(pid);
            if (process.HasExited)
            {
                return false;
            }

            DateTime startedAt =
                DateTimeOffset.FromUnixTimeMilliseconds(startedAtMs).UtcDateTime;
            double delta = Math.Abs((process.StartTime.ToUniversalTime() - startedAt).TotalSeconds);
            return delta <= 5.0;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private static string ReadVersionText(string enginePath)
    {
        try
        {
            FileVersionInfo info = FileVersionInfo.GetVersionInfo(enginePath);
            string version = info.FileVersion ?? string.Empty;
            string name = info.ProductName ?? string.Empty;
            if (version.Length == 0 && name.Length == 0)
            {
                return "（未知）";
            }
            return version.Length > 0 ? version : name;
        }
        catch (Exception)
        {
            return "（未知）";
        }
    }

    private static string FormatTime(long unixMs) =>
        unixMs <= 0
            ? "—"
            : DateTimeOffset.FromUnixTimeMilliseconds(unixMs)
                .ToLocalTime()
                .ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
