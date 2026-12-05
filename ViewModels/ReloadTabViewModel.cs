using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 热重载页：只负责注入 `reload scripts` 命令、读取 `reload_status.json`。
///
/// 【边界】按钮不直接调用引擎；重载、预检、提交、回滚全部归引擎。
/// 【P0】消费 reload_id / scope / t / session / progress / total_errors / truncated。
///   点击后只接受本次请求的状态，避免把上一次 committed 当成新请求。
/// </summary>
public sealed class ReloadTabViewModel : ObservableObject
{
    private const int DefaultErrorLimit = 20;
    private const int MaxErrorLimit = 64;
    private const double CommittingStuckSeconds = 5.0;

    private string _debugDirectory = string.Empty;
    private string _commandPath = string.Empty;
    private string _statusPath = string.Empty;

    private string _phaseText = "idle";
    private string _statusText = "选择一个引擎 exe。";
    private string _messageText = string.Empty;
    private string _errorsText = string.Empty;
    private string _errorSummaryText = string.Empty;
    private string _controlDirectoryText = string.Empty;
    private string _reloadMetaText = "—";
    private string _progressText = string.Empty;
    private double _progressPercent;
    private bool _hasProgress;
    private bool _busy;
    private readonly List<ReloadErrorViewModel> _allErrors = new();
    private IReadOnlyList<ReloadErrorViewModel> _visibleErrors =
        Array.Empty<ReloadErrorViewModel>();
    private bool _errorsExpanded;
    private string _errorToggleText = "显示全部";
    private LivenessKind _engineLiveness = LivenessKind.Unknown;
    private string _engineStateText = "引擎未连接";
    private string _alertText = string.Empty;

    private long _lastReloadId;
    private long _requestedAt;
    private long _expectedSession;
    private long _statusT;
    private bool _waitingForNewStatus;

    public ReloadTabViewModel()
    {
        ReloadCommand = new RelayCommand(WriteReloadCommand, () => CanReload);
        ToggleErrorsCommand = new RelayCommand(ToggleErrors, () => CanExpandErrors);
    }

    public RelayCommand ReloadCommand { get; }
    public RelayCommand ToggleErrorsCommand { get; }

    public string PhaseText { get => _phaseText; private set => Set(ref _phaseText, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string MessageText { get => _messageText; private set => Set(ref _messageText, value); }
    public string ErrorsText { get => _errorsText; private set => Set(ref _errorsText, value); }
    public string ErrorSummaryText { get => _errorSummaryText; private set => Set(ref _errorSummaryText, value); }
    public string ControlDirectoryText { get => _controlDirectoryText; private set => Set(ref _controlDirectoryText, value); }
    public string ReloadMetaText { get => _reloadMetaText; private set => Set(ref _reloadMetaText, value); }
    public string ProgressText { get => _progressText; private set => Set(ref _progressText, value); }
    public double ProgressPercent { get => _progressPercent; private set => Set(ref _progressPercent, value); }
    public bool HasProgress { get => _hasProgress; private set => Set(ref _hasProgress, value); }
    public IReadOnlyList<ReloadErrorViewModel> VisibleErrors => _visibleErrors;
    public bool CanExpandErrors => _allErrors.Count > DefaultErrorLimit;
    public bool IsErrorsExpanded => _errorsExpanded;
    public string ErrorToggleText { get => _errorToggleText; private set => Set(ref _errorToggleText, value); }
    public string EngineStateText { get => _engineStateText; private set => Set(ref _engineStateText, value); }
    public string AlertText { get => _alertText; private set => Set(ref _alertText, value); }
    public bool HasAlert => _alertText.Length > 0;

    public bool CanReload =>
        !_busy &&
        !string.IsNullOrEmpty(_commandPath) &&
        _engineLiveness is LivenessKind.Running or LivenessKind.Stuck;

    public bool CanRestart => false;

    /// <summary>
    /// 挂接引擎 debug 目录（读状态）和控制目录（写命令）。
    /// 生产环境控制目录 = 控制台 exe 所在目录；状态目录 = 引擎 debug。
    /// </summary>
    public void Attach(string debugDirectory, string? controlDirectory = null)
    {
        _debugDirectory = debugDirectory;
        string control = string.IsNullOrEmpty(controlDirectory)
            ? AppContext.BaseDirectory
            : controlDirectory;
        _commandPath = Path.Combine(control, "command.txt");
        _statusPath = Path.Combine(debugDirectory, "reload_status.json");
        _controlDirectoryText = control;
        _busy = false;
        _waitingForNewStatus = false;
        _lastReloadId = 0;
        _requestedAt = 0;
        _statusT = 0;
        _engineLiveness = LivenessKind.Unknown;
        EngineStateText = "引擎未连接";
        AlertText = string.Empty;

        PhaseText = "idle";
        StatusText = "已挂接。先以 --control=<控制台目录> 启动引擎，再点“重载脚本”。";
        MessageText = string.Empty;
        ErrorsText = string.Empty;
        ErrorSummaryText = string.Empty;
        _allErrors.Clear();
        _errorsExpanded = false;
        _visibleErrors = Array.Empty<ReloadErrorViewModel>();
        ErrorToggleText = "显示全部";
        OnPropertyChanged(nameof(VisibleErrors));
        OnPropertyChanged(nameof(CanExpandErrors));
        OnPropertyChanged(nameof(IsErrorsExpanded));
        ToggleErrorsCommand.RaiseCanExecuteChanged();
        ReloadMetaText = "—";
        ProgressText = string.Empty;
        ProgressPercent = 0;
        HasProgress = false;
        NotifyAll();
        ReloadCommand.RaiseCanExecuteChanged();
    }

    /// <summary>当前期望的会话 id；0 表示尚未确定。</summary>
    public void SetExpectedSession(long session)
    {
        _expectedSession = session;
    }

    /// <summary>由 MainViewModel 的 liveness 驱动；Exited/Unknown 禁用重载。</summary>
    public void SetEngineState(LivenessKind liveness)
    {
        _engineLiveness = liveness;
        EngineStateText = liveness switch
        {
            LivenessKind.Running => "引擎运行中",
            LivenessKind.Stuck => "引擎无响应（可能暂停）",
            LivenessKind.Exited => "引擎已退出/失联",
            _ => "引擎未连接",
        };
        UpdateWatch();
        ReloadCommand.RaiseCanExecuteChanged();
    }

    private void UpdateWatch()
    {
        string alert = string.Empty;
        if (_engineLiveness == LivenessKind.Exited)
        {
            alert = "引擎已退出/失联；不能发起重载。";
        }
        else if (_engineLiveness == LivenessKind.Unknown)
        {
            alert = "引擎未连接；不能发起重载。";
        }
        else if (PhaseText == "committing" && _statusT > 0)
        {
            double age = Math.Max(0,
                (DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - _statusT) / 1000.0);
            if (age >= CommittingStuckSeconds)
            {
                alert = $"提交已 {age:F1} 秒没有更新，可能卡住；控制台不会杀进程。";
            }
        }
        else if (_engineLiveness == LivenessKind.Stuck)
        {
            alert = "引擎无响应（可能暂停）；仍可尝试重载。";
        }

        AlertText = alert;
        OnPropertyChanged(nameof(HasAlert));
    }

    /// <summary>每轮轮询读取一次状态文件。</summary>
    public void Poll()
    {
        if (string.IsNullOrEmpty(_statusPath))
        {
            return;
        }

        try
        {
            if (!File.Exists(_statusPath))
            {
                return;
            }

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(_statusPath));
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            long reloadId = GetInt64(root, "reload_id", 0);
            long statusT = GetInt64(root, "t", 0);
            string session = GetString(root, "session", string.Empty);

            if (_expectedSession > 0 && session.Length > 0 &&
                !string.Equals(session, _expectedSession.ToString(CultureInfo.InvariantCulture),
                    StringComparison.Ordinal))
            {
                return;
            }

            if (_waitingForNewStatus)
            {
                bool newerId = reloadId > _lastReloadId;
                bool newerThanRequest = statusT >= _requestedAt;
                if (!newerId && !newerThanRequest)
                {
                    return;
                }
                _waitingForNewStatus = false;
            }

            _lastReloadId = Math.Max(_lastReloadId, reloadId);
            _statusT = statusT;

            string phase = GetString(root, "phase", "unknown");
            string scope = GetString(root, "scope", "?");
            string message = GetString(root, "message", string.Empty);
            bool oldUsable = GetBool(root, "old_state_usable", true);
            int totalErrors = GetInt32(root, "total_errors", 0);
            bool truncated = GetBool(root, "truncated", false);

            var errors = new StringBuilder();
            _allErrors.Clear();
            if (root.TryGetProperty("errors", out JsonElement arr) &&
                arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement e in arr.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    string path = GetString(e, "path", "?");
                    string error = GetString(e, "message", "?");
                    errors.Append(path).Append("：").Append(error).AppendLine();
                    _allErrors.Add(new ReloadErrorViewModel(path, error));
                }
            }

            string phaseMessage = PhaseMessage(phase, oldUsable);
            PhaseText = phase;
            // phase 标准文案已经覆盖 message 时不再重复显示同一句。
            MessageText = string.Equals(message.Trim(), phaseMessage.Trim(),
                                        StringComparison.Ordinal)
                ? string.Empty
                : message;
            ErrorsText = errors.ToString();
            int displayed = _allErrors.Count;
            if (totalErrors <= 0)
            {
                totalErrors = displayed;
            }
            ErrorSummaryText = totalErrors == 0
                ? "无预检错误"
                : $"共 {totalErrors} 条错误"
                  + (truncated ? $"（仅显示前 {displayed} 条）" : string.Empty);
            RefreshVisibleErrors();

            JsonElement progress = default;
            bool showProgress = phase == "preflight" &&
                root.TryGetProperty("progress", out progress) &&
                progress.ValueKind == JsonValueKind.Object;
            if (showProgress)
            {
                int checkedCount = GetInt32(progress, "checked", 0);
                int total = GetInt32(progress, "total", 0);
                ProgressText = $"已检查 {checkedCount} / {total}";
                ProgressPercent = total > 0
                    ? Math.Clamp(checkedCount * 100.0 / total, 0.0, 100.0)
                    : 0.0;
                HasProgress = true;
            }
            else
            {
                ProgressText = string.Empty;
                ProgressPercent = 0;
                HasProgress = false;
            }

            TimeSpan age = statusT > 0
                ? TimeSpan.FromMilliseconds(Math.Max(0,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - statusT))
                : TimeSpan.Zero;
            ReloadMetaText =
                $"reload_id {reloadId}　scope {scope}　"
                + $"状态 {FormatTime(statusT)}（{age.TotalSeconds:F1} 秒前）";

            _busy = phase is "preflight" or "committing";
            StatusText = phaseMessage;
            UpdateWatch();
            ReloadCommand.RaiseCanExecuteChanged();
        }
        catch (Exception)
        {
            // 状态文件可能正在原子替换/半写；下一轮再读。
        }
    }

    private void RefreshVisibleErrors()
    {
        int limit = _errorsExpanded ? MaxErrorLimit : DefaultErrorLimit;
        _visibleErrors = _allErrors.Take(limit).ToList();
        ErrorToggleText = _errorsExpanded ? "收起" : "显示全部";
        OnPropertyChanged(nameof(VisibleErrors));
        OnPropertyChanged(nameof(CanExpandErrors));
        OnPropertyChanged(nameof(IsErrorsExpanded));
        ToggleErrorsCommand.RaiseCanExecuteChanged();
    }

    private void ToggleErrors()
    {
        if (!CanExpandErrors)
        {
            return;
        }
        _errorsExpanded = !_errorsExpanded;
        RefreshVisibleErrors();
    }

    private void WriteReloadCommand()
    {
        if (!CanReload)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_debugDirectory);
            // 引擎 control 使用 UTF-8 行读取；无 BOM 最稳。
            File.AppendAllText(_commandPath, "reload scripts\n",
                               new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            _busy = true;
            _waitingForNewStatus = true;
            _requestedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            PhaseText = "请求中";
            MessageText = string.Empty;
            ErrorsText = string.Empty;
            ErrorSummaryText = string.Empty;
            _allErrors.Clear();
            _errorsExpanded = false;
            RefreshVisibleErrors();
            ProgressText = string.Empty;
            ProgressPercent = 0;
            HasProgress = false;
            StatusText = "已写入命令；等待引擎 preflight。";
            ReloadCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            StatusText = "命令写入失败：" + ex.Message;
        }
    }

    private static string PhaseMessage(string phase, bool oldUsable)
    {
        return phase switch
        {
            "preflight" => "预检中",
            "rejected" => "预检失败，未重载；旧状态仍在运行",
            "ready" => "预检通过，允许重载",
            "committing" => "正在提交；旧状态已不可用",
            "committed" => "已提交；运行时错误见错误面板",
            "runtime_failed" => "提交失败；请重启引擎",
            _ => oldUsable ? $"阶段 {phase}；旧状态仍在" : $"阶段 {phase}；旧状态不可用",
        };
    }

    private static string FormatTime(long unixMs) =>
        unixMs > 0
            ? DateTimeOffset.FromUnixTimeMilliseconds(unixMs).LocalDateTime
                .ToString("HH:mm:ss", CultureInfo.InvariantCulture)
            : "—";

    private static string GetString(JsonElement obj, string name, string fallback)
    {
        return obj.TryGetProperty(name, out JsonElement value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;
    }

    private static bool GetBool(JsonElement obj, string name, bool fallback)
    {
        return obj.TryGetProperty(name, out JsonElement value) &&
               (value.ValueKind == JsonValueKind.True ||
                value.ValueKind == JsonValueKind.False)
            ? value.GetBoolean()
            : fallback;
    }

    private static int GetInt32(JsonElement obj, string name, int fallback)
    {
        return obj.TryGetProperty(name, out JsonElement value) &&
               value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n)
            ? n
            : fallback;
    }

    private static long GetInt64(JsonElement obj, string name, long fallback)
    {
        return obj.TryGetProperty(name, out JsonElement value) &&
               value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long n)
            ? n
            : fallback;
    }
}
