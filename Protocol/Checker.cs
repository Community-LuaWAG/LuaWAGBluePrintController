using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace LuaWAGBluePrintController.Protocol;

public enum Severity
{
    Warning,
    Error,
}

/// <summary>一条问题。</summary>
public readonly record struct Issue(Severity Severity, string File, int Line, string Message);

/// <summary>校验结果：**问题清单**（供 CLI）与**解析后的数据**（供界面）。</summary>
public sealed class CheckResult
{
    /// <summary>已报告的条目（每个文件上限 <see cref="Checker.MaxIssuesPerFile"/>）。</summary>
    public List<Issue> Issues { get; } = new();

    /// <summary>真实计数（不设上限）—— 封顶只影响"报几条"，不影响"有几条"。</summary>
    public int ErrorCount { get; internal set; }

    public int WarningCount { get; internal set; }

    /// <summary>每个文件读到的行数（用于汇总行）。</summary>
    public Dictionary<string, int> LineCounts { get; } = new();

    public SessionInfo? Session { get; internal set; }

    /// <summary>`pool_log.jsonl` 最后一行里的池（界面用）。</summary>
    public List<PoolSnapshot> Pools { get; } = new();

    /// <summary>`errors.jsonl` 的全部错误行（界面用；量大时由界面自己截）。</summary>
    public List<ErrorRow> Errors { get; } = new();

    /// <summary>`perf_log.jsonl` 的**最后一行**（界面用）。
    ///
    /// 【为什么只留一行】曲线要"窗口化的样本列表"，而画哪几条指标还没定（C2 暂缓）。
    ///   等定了再补列表 —— 现在就攒一份没人用的数组只是浪费。
    /// </summary>
    public PerfSample? LastPerf { get; internal set; }

    /// <summary>工具自身用错（目录不存在等）⇒ 退出码 2。</summary>
    public string? Fatal { get; internal set; }

    private readonly Dictionary<string, int> _reported = new();

    internal void Report(Severity severity, string file, int line, string message)
    {
        if (severity == Severity.Error)
        {
            ErrorCount++;
        }
        else
        {
            WarningCount++;
        }

        _reported.TryGetValue(file, out int shown);
        if (shown >= Checker.MaxIssuesPerFile)
        {
            return; // 已经报够 —— 但计数继续
        }
        _reported[file] = shown + 1;
        Issues.Add(new Issue(severity, file, line, message));
    }

    internal void ReportError(string file, int line, string message) =>
        Report(Severity.Error, file, line, message);

    internal void ReportWarning(string file, int line, string message) =>
        Report(Severity.Warning, file, line, message);
}

/// <summary>
/// 校验器（4a 的 `--check`）。
///
/// 【判据出处】§5.3.1（两列判据）、§5.4（数据模型）、§5.4.5（跨文件）、§5.4.6（缺失/空文件）。
/// </summary>
public static class Checker
{
    /// <summary>每个文件最多报告多少条（§5.4.2 决策 1）。</summary>
    public const int MaxIssuesPerFile = 20;

    /// <summary>协议版本。高于它的文件整份失败（§5.3.2）。</summary>
    private const int SupportedVersion = 1;

    public static CheckResult Run(string directory)
    {
        var result = new CheckResult();

        if (!Directory.Exists(directory))
        {
            result.Fatal = $"目录不存在：{directory}";
            return result;
        }

        var cross = new CrossFileState();

        LoadSession(result, cross, directory);
        CheckJsonl(result, cross, directory, "perf_log.jsonl", Schema.Perf,
            AbsencePolicy.Error, CheckPerfRow);
        CheckJsonl(result, cross, directory, "pool_log.jsonl", Schema.Pool,
            AbsencePolicy.Warning, CheckPoolRow);
        CheckJsonl(result, cross, directory, "errors.jsonl", Schema.Error,
            AbsencePolicy.Silent, CheckErrorRow);

        CheckCrossFile(result, cross);
        return result;
    }

    // =========================================================================
    //  session.json —— 单个对象，不是 JSONL
    // =========================================================================

    private static void LoadSession(CheckResult result, CrossFileState cross, string directory)
    {
        const string file = "session.json";
        string path = Path.Combine(directory, file);

        if (!File.Exists(path))
        {
            result.ReportError(file, 0, "文件缺失（引擎一定会写它）");
            return;
        }

        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (IOException e)
        {
            result.ReportError(file, 0, $"读不出来：{e.Message}");
            return;
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            result.ReportError(file, 0, "文件为空");
            return;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(text);
        }
        catch (JsonException e)
        {
            result.ReportError(file, 1, $"JSON 非法：{e.Message}");
            return;
        }

        using (doc)
        {
            JsonElement root = doc.RootElement;
            foreach (string message in Schema.ValidateObject(root, Schema.Session))
            {
                result.ReportError(file, 1, message);
            }

            if (root.TryGetProperty("light", out JsonElement light) &&
                light.ValueKind == JsonValueKind.Object)
            {
                foreach (string message in Schema.ValidateObject(light, Schema.SessionLight))
                {
                    result.ReportError(file, 1, "light." + message);
                }
            }

            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            // ---- 值域 ----
            if (root.TryGetProperty("version", out var v) &&
                v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int version))
            {
                cross.VersionsByFile[file] = version;
                if (version != SupportedVersion)
                {
                    result.ReportError(file, 1, VersionMismatch(version));
                    return;
                }
            }

            if (root.TryGetProperty("pid", out var pid) &&
                pid.ValueKind == JsonValueKind.Number && pid.TryGetInt32(out int pidValue) &&
                pidValue <= 0)
            {
                result.ReportError(file, 1, $"pid 必须 > 0，实际是 {pidValue}");
            }

            if (root.TryGetProperty("started_at", out var at) &&
                at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out long startedAt) &&
                startedAt <= 0)
            {
                result.ReportError(file, 1, $"started_at 必须 > 0，实际是 {startedAt}");
            }

            // ---- 供界面显示（字段缺失时给安全默认值）----
            result.Session = new SessionInfo(
                GetInt32(root, "version"),
                GetInt32(root, "pid"),
                GetInt64(root, "started_at"),
                GetString(root, "project"),
                GetString(root, "engine"));

            if (result.Session.Project.Length == 0)
            {
                result.ReportError(file, 1, "project 必须非空");
            }
            if (result.Session.Engine.Length == 0)
            {
                result.ReportError(file, 1, "engine 必须非空");
            }
        }
    }

    // =========================================================================
    //  三个 .jsonl 的公共骨架
    // =========================================================================

    /// <summary>一个会话内的"上一行"状态。</summary>
    private sealed class Tracker
    {
        public bool Has;
        public long LastT;
        public long LastFrame;
    }

    private sealed class CrossFileState
    {
        public Dictionary<string, HashSet<long>> SessionsByFile { get; } = new();
        public Dictionary<string, int> VersionsByFile { get; } = new();
    }

    /// <summary>
    /// 一个文件"缺失 / 0 行"时该报什么（§5.4.6）。
    ///
    /// 【为什么需要三档】`errors.jsonl` 是**惰性打开**（§4.6）：没有错误就不建文件。
    ///   若把它判成失败或警告，**每次干净的运行都会红**。
    /// </summary>
    private enum AbsencePolicy
    {
        Error,
        Warning,
        Silent,
    }

    private static void CheckJsonl(
        CheckResult result,
        CrossFileState cross,
        string directory,
        string file,
        FieldSpec[] spec,
        AbsencePolicy absence,
        Action<CheckResult, JsonElement, string, int> extra)
    {
        string path = Path.Combine(directory, file);

        if (!File.Exists(path))
        {
            ReportAbsence(result, file, absence, "文件缺失");
            result.LineCounts[file] = 0;
            return;
        }

        var perSession = new Dictionary<long, Tracker>();
        var sessions = new HashSet<long>();
        cross.SessionsByFile[file] = sessions;

        int lines = 0;
        try
        {
            foreach ((int number, string text) in JsonLines.Read(path))
            {
                lines++;

                JsonDocument doc;
                try
                {
                    doc = JsonDocument.Parse(text);
                }
                catch (JsonException e)
                {
                    result.ReportError(file, number, $"JSON 非法：{e.Message}");
                    continue;
                }

                using (doc)
                {
                    JsonElement root = doc.RootElement;

                    foreach (string message in Schema.ValidateObject(root, spec))
                    {
                        result.ReportError(file, number, message);
                    }
                    if (root.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }

                    // ---- version：高于本工具 ⇒ 整份失败（§5.3.2）----
                    if (root.TryGetProperty("version", out var v) &&
                        v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int version))
                    {
                        cross.VersionsByFile[file] = version;
                        if (version != SupportedVersion)
                        {
                            // 版本失败也要保留已经读到的行数，汇总不能丢。
                            result.LineCounts[file] = lines;
                            result.ReportError(file, number, VersionMismatch(version));
                            return; // 不再往下读 —— 一个原因不该污染成几百条
                        }
                    }

                    // ---- session / t / frame ----
                    if (!root.TryGetProperty("session", out var s) ||
                        s.ValueKind != JsonValueKind.Number || !s.TryGetInt64(out long sessionId) ||
                        sessionId <= 0)
                    {
                        continue; // schema 已报过
                    }
                    sessions.Add(sessionId);

                    if (!root.TryGetProperty("t", out var t) ||
                        t.ValueKind != JsonValueKind.Number || !t.TryGetInt64(out long time))
                    {
                        continue;
                    }
                    if (time <= 0)
                    {
                        result.ReportError(file, number, $"t 必须 > 0，实际是 {time}");
                    }
                    else if (result.Session is { StartedAt: > 0 } currentSession &&
                             sessionId == currentSession.StartedAt &&
                             time < currentSession.StartedAt)
                    {
                        // §5.4.5 第 5 条：同 session 的 t 早于会话启动，只给 warning。
                        result.ReportWarning(file, number,
                            $"t 早于会话 started_at（{time} < {currentSession.StartedAt}）");
                    }

                    if (!root.TryGetProperty("frame", out var f) ||
                        f.ValueKind != JsonValueKind.Number || !f.TryGetInt64(out long frame))
                    {
                        continue;
                    }
                    if (frame < 0)
                    {
                        result.ReportError(file, number, $"frame 必须 ≥ 0，实际是 {frame}");
                    }

                    if (!perSession.TryGetValue(sessionId, out Tracker? tracker))
                    {
                        tracker = new Tracker();
                        perSession[sessionId] = tracker;
                    }

                    if (tracker.Has)
                    {
                        // 【两列判据，§5.3.1】
                        //   frame 重复 = 合法（暂停帧，frame_count 只在 normal 帧递增）
                        //   frame 回退 = 异常（同一会话内）
                        if (frame < tracker.LastFrame)
                        {
                            result.ReportError(file, number,
                                $"帧号回退（同一会话内 {tracker.LastFrame} → {frame}）");
                        }
                        //   t 回退 = 只是警告（系统时钟可能被 NTP 调整过）
                        if (time < tracker.LastT)
                        {
                            result.ReportWarning(file, number,
                                $"t 比上一行小（{tracker.LastT} → {time}）");
                        }
                    }
                    tracker.Has = true;
                    tracker.LastT = time;
                    tracker.LastFrame = frame;

                    extra(result, root, file, number);
                }
            }
        }
        catch (IOException e)
        {
            result.ReportError(file, lines + 1, $"读文件失败：{e.Message}");
        }

        result.LineCounts[file] = lines;

        // 【末尾半行】§5.3.3：崩溃 / 被杀时会留下没有 \n 的半行。
        //   报 warning 而不是 error：崩溃要**可见**，但"没写完"不等于"数据错了"。
        if (HasUnterminatedTail(path))
        {
            result.ReportWarning(file, 0, "文件末尾有 1 行不完整（可能被截断）");
        }

        // 【空文件】§5.4.6：perf 有 0 行 = 导出没工作；pool 0 行 = 可能没建池；errors 0 行 = 正常
        if (lines == 0 && absence != AbsencePolicy.Silent)
        {
            ReportAbsence(result, file, absence, "文件存在但一行数据都没有");
        }
    }

    /// <summary>文件最后一个字节不是 `\n` ⇒ 末尾有一行没写完（§5.3.3）。</summary>
    private static bool HasUnterminatedTail(string path)
    {
        try
        {
            using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length == 0)
            {
                return false;
            }
            stream.Seek(-1, SeekOrigin.End);
            return stream.ReadByte() != '\n';
        }
        catch (IOException)
        {
            return false;
        }
    }

    private static void ReportAbsence(
        CheckResult result, string file, AbsencePolicy absence, string what)
    {
        switch (absence)
        {
            case AbsencePolicy.Error:
                result.ReportError(file, 0, what + "（这次运行没有产出）");
                break;
            case AbsencePolicy.Warning:
                result.ReportWarning(file, 0, what + "（可能这次运行没有数据）");
                break;
            case AbsencePolicy.Silent:
                // 正常 —— `errors.jsonl` 没有错误就不建文件（§4.6 惰性打开）
                break;
        }
    }

    // =========================================================================
    //  各文件特有的判据
    // =========================================================================

    private static void CheckPerfRow(CheckResult result, JsonElement root, string file, int line)
    {
        if (root.TryGetProperty("containers", out var c) &&
            c.ValueKind == JsonValueKind.Number && c.TryGetInt32(out int containers) &&
            containers < 0)
        {
            result.ReportError(file, line, $"containers 必须 ≥ 0，实际是 {containers}");
        }

        // 【draw_calls 是批次数，不是对象数】§4.4.1
        if (root.TryGetProperty("draw_calls", out var r) &&
            r.ValueKind == JsonValueKind.Number && r.TryGetInt32(out int calls) &&
            calls < 0)
        {
            result.ReportError(file, line, $"draw_calls 必须 ≥ 0，实际是 {calls}");
        }

        if (root.TryGetProperty("frame_ms", out var m) &&
            m.ValueKind == JsonValueKind.Number && m.TryGetDouble(out double ms) && ms < 0)
        {
            result.ReportError(file, line, $"frame_ms 必须 ≥ 0，实际是 {ms}");
        }

        // 【§6.10】声明值必须 > 0 —— 它要与实测对照"落了多少"，0 或负数没有意义。
        if (root.TryGetProperty("target_fps", out var tf) &&
            tf.ValueKind == JsonValueKind.Number && tf.TryGetDouble(out double targetFps) &&
            targetFps <= 0)
        {
            result.ReportError(file, line, $"target_fps 必须 > 0，实际是 {targetFps}");
        }

        // 【界面只留最后一行】曲线需要窗口化的样本列表，等 C2 定了"画哪几条"再实现。
        double tfs = 0.0;
        double fms = 0.0;
        if (root.TryGetProperty("target_fps", out var t2) && t2.ValueKind == JsonValueKind.Number)
        {
            t2.TryGetDouble(out tfs);
        }
        if (root.TryGetProperty("frame_ms", out var f2) && f2.ValueKind == JsonValueKind.Number)
        {
            f2.TryGetDouble(out fms);
        }
        int? lightLights = RowParser.GetOptionalInt32(root, "light_lights");
        int? lightOccluders = RowParser.GetOptionalInt32(root, "light_occluders");
        int? lightCommits = RowParser.GetOptionalInt32(root, "light_commits");
        double? lightFillRatio = RowParser.GetOptionalDouble(root, "light_fill_ratio");
        double? lightExposure = RowParser.GetOptionalDouble(root, "light_exposure");
        int? lightBands = RowParser.GetOptionalInt32(root, "light_bands");
        List<LightEntry>? lights = RowParser.ParseLights(root);

        if (lightLights is < 0)
        {
            result.ReportError(file, line, $"light_lights 必须 ≥ 0，实际是 {lightLights}");
        }
        if (lightOccluders is < 0)
        {
            result.ReportError(file, line, $"light_occluders 必须 ≥ 0，实际是 {lightOccluders}");
        }
        if (lightCommits is < 0)
        {
            result.ReportError(file, line, $"light_commits 必须 ≥ 0，实际是 {lightCommits}");
        }
        if (lightFillRatio is < 0)
        {
            result.ReportError(file, line, $"light_fill_ratio 必须 ≥ 0，实际是 {lightFillRatio}");
        }

        result.LastPerf = new PerfSample(
            GetInt32(root, "version"),
            GetInt64(root, "session"),
            GetInt64(root, "t"),
            GetInt64(root, "frame"),
            tfs,
            GetInt32(root, "containers"),
            GetInt32(root, "draw_calls"),
            fms,
            lightLights,
            lightOccluders,
            lightCommits,
            lightFillRatio,
            lightExposure,
            lightBands,
            lights,
            root.TryGetProperty("lights_truncated", out var lt) &&
                lt.ValueKind == JsonValueKind.True,
            RowParser.GetOptionalDouble(root, "light_cpu_ms"),
            RowParser.GetOptionalDouble(root, "light_mask_ms"),
            RowParser.GetOptionalDouble(root, "light_composite_ms"));
    }

    private static void CheckPoolRow(CheckResult result, JsonElement root, string file, int line)
    {
        if (!root.TryGetProperty("pools", out var pools) ||
            pools.ValueKind != JsonValueKind.Array)
        {
            return; // schema 已报过
        }

        var snapshot = new List<PoolSnapshot>();
        int index = 0;
        foreach (JsonElement item in pools.EnumerateArray())
        {
            index++;
            foreach (string message in Schema.ValidateObject(item, Schema.PoolItem))
            {
                result.ReportError(file, line, $"pools[{index - 1}]：{message}");
            }
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            string name = GetString(item, "name");
            int capacity = GetInt32(item, "capacity");
            int active = GetInt32(item, "active");

            if (name.Length == 0)
            {
                result.ReportError(file, line, $"pools[{index - 1}]：name 必须非空");
            }
            if (capacity <= 0)
            {
                result.ReportError(file, line, $"pools[{index - 1}]：capacity 必须 > 0，实际是 {capacity}");
            }
            if (active < 0 || (capacity > 0 && active > capacity))
            {
                result.ReportError(file, line,
                    $"pools[{index - 1}]：active 必须落在 0..capacity，实际是 {active} / {capacity}");
            }

            snapshot.Add(new PoolSnapshot(name, capacity, active));
        }

        // 界面只要**最后一行**的池占用
        result.Pools.Clear();
        result.Pools.AddRange(snapshot);
    }

    private static void CheckErrorRow(CheckResult result, JsonElement root, string file, int line)
    {
        string level = GetString(root, "level");
        if (level is not ("record" or "warn" or "raise" or "terminate"))
        {
            result.ReportError(file, line,
                $"level 必须是 record|warn|raise|terminate，实际是 \"{level}\"");
        }

        // line 非 null 时必须 > 0
        if (root.TryGetProperty("line", out var l) &&
            l.ValueKind == JsonValueKind.Number && l.TryGetInt32(out int scriptLine) &&
            scriptLine <= 0)
        {
            result.ReportError(file, line, $"line 非 null 时必须 > 0，实际是 {scriptLine}");
        }

        // ---------------------------------------------------------------------
        //  file 必须是**相对安装根**的路径（V3 §4.2.2，2026-11-18 新增）
        //
        //  【为什么这条要进校验器】"绝对路径"是**发布前必须消失**的开发机痕迹；
        //    靠人眼看几百行 JSON 是查不出来的，只有工具能替我们盯着。
        // ---------------------------------------------------------------------
        if (root.TryGetProperty("file", out var fileElement) &&
            fileElement.ValueKind == JsonValueKind.String)
        {
            string path = fileElement.GetString() ?? "";
            bool absolute =
                path.Length >= 3 && path[1] == ':' && (path[2] == '\\' || path[2] == '/') ||
                path.StartsWith('/') || path.StartsWith('\\');
            if (absolute)
            {
                result.ReportError(file, line,
                    $"file 必须是**相对安装根**的路径，不能是绝对路径：{path}");
            }
            if (path.Contains('\\'))
            {
                result.ReportError(file, line,
                    $"file 里的分隔符必须是 '/'（V3 §4.2.2），实际是：{path}");
            }
            if (path.StartsWith("./"))
            {
                result.ReportError(file, line,
                    $"file 不带 './' 前缀（V3 §4.2.2），实际是：{path}");
            }
        }

        // 【空句子 ⇒ warning】一条没有信息的错误记录，通常是引擎侧漏填
        if (GetString(root, "sentence").Length == 0)
        {
            result.ReportWarning(file, line, "sentence 是空串（这条记录没有给人读的信息）");
        }

        result.Errors.Add(new ErrorRow(
            GetInt64(root, "session"),
            level,
            GetString(root, "cls"),
            GetString(root, "where"),
            GetString(root, "got"),
            GetString(root, "want"),
            root.TryGetProperty("file", out var f) && f.ValueKind == JsonValueKind.String
                ? f.GetString() : null,
            root.TryGetProperty("line", out var ln) && ln.ValueKind == JsonValueKind.Number &&
            ln.TryGetInt32(out int n) ? n : null,
            GetString(root, "sentence"),
            GetInt64(root, "t"),
            GetInt64(root, "frame"),
            GetString(root, "code"),
            GetString(root, "hook"),
            GetString(root, "phase"),
            GetString(root, "source_line"),
            GetString(root, "user_file"),
            RowParser.GetOptionalInt32(root, "user_line"),
            GetString(root, "user_source_line"),
            RowParser.ParseStack(root),
            root.TryGetProperty("stack_truncated", out var st) &&
                st.ValueKind == JsonValueKind.True));
    }

    // =========================================================================
    //  跨文件一致性（§5.4.5）
    // =========================================================================

    private static void CheckCrossFile(CheckResult result, CrossFileState cross)
    {
        // 跨文件 version 一致性（§5.4.5 第 4 条）：
        // 即使 session.json 本身无效，也先把已知版本放在一起报。
        var versions = cross.VersionsByFile
            .Select(pair => pair.Value)
            .Distinct()
            .ToList();
        if (versions.Count > 1)
        {
            string detail = string.Join(
                "；",
                cross.VersionsByFile
                    .OrderBy(pair => pair.Key, System.StringComparer.Ordinal)
                    .Select(pair => $"{pair.Key}={pair.Value}"));
            result.ReportError("session.json", 0,
                $"跨文件 version 不一致：{detail}");
        }

        if (result.Session == null || result.Session.StartedAt <= 0)
        {
            return; // session.json 已经报过
        }
        long current = result.Session.StartedAt;

        foreach ((string file, HashSet<long> sessions) in cross.SessionsByFile)
        {
            if (sessions.Count == 0)
            {
                continue; // 空文件另有判据
            }

            // ① 每个 jsonl 至少要有一行属于本次会话
            if (!sessions.Contains(current))
            {
                result.ReportError(file, 0,
                    $"没有任何一行的 session 等于本次 started_at（{current}）—— session 字段可能没接上");
            }

            // ② 不得出现"未来会话"
            foreach (long s in sessions)
            {
                if (s > current)
                {
                    result.ReportError(file, 0,
                        $"出现来自未来的 session（{s} > started_at {current}）");
                }
            }
        }
    }

    // =========================================================================
    //  小工具
    // =========================================================================

    private static string VersionMismatch(int version) =>
        $"该文件的协议版本为 {version}，本工具只支持 {SupportedVersion}。请升级检查器/控制台。";

    private static string GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? string.Empty
            : string.Empty;

    private static int GetInt32(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number &&
        v.TryGetInt32(out int n)
            ? n
            : 0;

    private static long GetInt64(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number &&
        v.TryGetInt64(out long n)
            ? n
            : 0;
}
