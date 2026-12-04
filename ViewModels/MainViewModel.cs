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

    public MainViewModel(AppSettings settings)
    {
        _settings = settings;
        SettingsTab = new SettingsTabViewModel(settings.PerfWindowSeconds, TrySavePerfWindow);
        PerformanceTab.SetWindowSeconds(settings.PerfWindowSeconds);
    }

    public ErrorTabViewModel ErrorTab { get; } = new();
    public ValidationTabViewModel ValidationTab { get; } = new();
    public ContainerTabViewModel ContainerTab { get; } = new();
    public PerformanceTabViewModel PerformanceTab { get; } = new();
    public LightingTabViewModel LightingTab { get; } = new();
    public ReloadTabViewModel ReloadTab { get; } = new();
    public NodeTabViewModel NodeTab { get; } = new();
    public SettingsTabViewModel SettingsTab { get; }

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
    public IEnumerable<ErrorRowView> Errors => ErrorTab.Items;
    public int ErrorsVersion => ErrorTab.Version;
    public IEnumerable<PoolRowView> Pools => ContainerTab.Pools;
    public int PoolsVersion => ContainerTab.Version;
    public IEnumerable<string> Issues => ValidationTab.Issues;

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
    /// 设置页保存回调：只有写盘成功才应用新窗口（§13.7.2）。
    /// </summary>
    private bool TrySavePerfWindow(int seconds)
    {
        if (!_settings.TrySavePerfWindow(seconds))
        {
            return false;
        }

        PerformanceTab.SetWindowSeconds(seconds);
        SetStatus("设置已保存");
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

        ErrorTab.CrashNote = string.Empty;
        ErrorTab.Clear();
        ContainerTab.Clear();
        PerformanceTab.Clear();
        ValidationTab.DebugDirectory = _debugDirectory;
        NodeTab.SetDebugDirectory(_debugDirectory);
        ReloadTab.Attach(_debugDirectory);

        VersionNote = string.Empty;
        VersionText = ReadVersionText(enginePath);

        Poll();
        NotifyAll();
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
            _lastPerf = sample;
            _lastPerfUtc = DateTime.UtcNow;
            PerformanceTab.Append(sample);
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
            ErrorTab.Accept(row);
        });

        PerformanceTab.Refresh();
        NodeTab.RefreshCurrentNode();
        ReloadTab.Poll();
        RefreshTexts();
        NotifyAll();
    }

    private void BeginSession(SessionInfo session)
    {
        // 新会话开始：上一次的遗言留一句在错误页。
        if (ErrorTab.HadTerminate)
        {
            ErrorTab.CrashNote =
                $"上一次会话以 terminate 结束：{FormatTime(ErrorTab.LastTerminateAt)}  "
                + ErrorTab.LastTerminateSentence;
        }
        else
        {
            ErrorTab.CrashNote = string.Empty;
        }

        _session = session;
        _expectedSession = session.StartedAt;

        ErrorTab.Clear();
        ContainerTab.Clear();
        PerformanceTab.Clear();
        _lastPerf = null;
        _lastPerfUtc = DateTime.UtcNow;

        // 版本交叉校验（§3.2.3.2）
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

        RefreshLiveness();

        SkipText = _skippedLines > 0 ? $"跳过 {_skippedLines} 行" : string.Empty;
        string baseStatus = $"错误 {ErrorTab.Items.Count} 条"
                            + (_session is null ? "　（等待引擎写出 session.json）" : string.Empty);

        // 首读大文件时曲线会边读边刷新；明确告诉用户“还在追历史”，
        // 避免把中间状态误认为实时数据。
        if (IsCatchingUp)
        {
            baseStatus = "正在读取历史数据…　" + baseStatus;
        }

        StatusText = DateTime.UtcNow < _transientUntil ? _transientStatus : baseStatus;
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
        ValidationTab.RunCheck();
        return ValidationTab.Summary;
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
