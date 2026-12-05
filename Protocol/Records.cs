namespace LuaWAGBluePrintController.Protocol;

/// <summary>
/// 各文件的一行"解析后的视图"——**只用于显示**，不用于校验。
///
/// 【为什么校验不靠它】§5.4.1 方案乙：校验必须是**独立**的一遍（见 <see cref="Schema"/>）。
///   这里的 record 是给界面看的，字段名与协议同名（§4.8 的要求）。
/// </summary>
public sealed record SessionInfo(
    int Version, int Pid, long StartedAt, string Project, string Engine);

/// <summary>`pool_log.jsonl` 里的一个池。</summary>
public sealed record PoolSnapshot(string Name, int Capacity, int Active);

/// <summary>`pool_log.jsonl` 的一行。</summary>
public sealed record PoolSample(long Session, long T, long Frame, List<PoolSnapshot> Pools);

/// <summary>`perf_log.jsonl` 的一行（§4.4）。
///
/// 【只有显示用】校验仍走 <see cref="Schema"/> 的独立一遍（§5.4.1 方案乙）。
/// </summary>
public sealed record LightEntry(
    string Kind, double X, double Y, double Radius, double Width,
    uint Color, double Intensity, long Layer, string Reach, int Depth,
    double Angle, double Spread, double Softness, double Falloff);

public sealed record PerfSample(
    int Version, long Session, long T, long Frame,
    double TargetFps, int Containers, int DrawCalls, double FrameMs,
    int? LightLights = null,
    int? LightOccluders = null,
    int? LightCommits = null,
    double? LightFillRatio = null,
    double? LightExposure = null,
    int? LightBands = null,
    List<LightEntry>? Lights = null,
    bool LightsTruncated = false,
    double? LightCpuMs = null,
    double? LightMaskMs = null,
    double? LightCompositeMs = null)
{
    /// <summary>这一行是否带光照统计字段（旧引擎可能没有）。</summary>
    public bool HasLightData =>
        LightLights is not null && LightOccluders is not null &&
        LightCommits is not null && LightFillRatio is not null;
}

/// <summary>`errors.jsonl` 的一帧调用栈（V3 §16/§17）。</summary>
public sealed record ErrorStackFrame(
    string File, int? Line, string Func, string What, string Layer, bool External);

/// <summary>`errors.jsonl` 的一行。</summary>
///
/// 【`Session` 为什么在这里】监视要按会话过滤（§5.5.1），而过滤发生在**解析之后**。
public sealed record ErrorRow(
    long Session,
    string Level, string Cls, string Where, string Got, string Want,
    string? File, int? Line, string Sentence, long T, long Frame,
    string Code = "",
    string Hook = "",
    string Phase = "",
    string SourceLine = "",
    string UserFile = "",
    int? UserLine = null,
    string UserSourceLine = "",
    List<ErrorStackFrame>? Stack = null,
    bool StackTruncated = false)
{
    /// <summary>是不是 L4 遗言那一行（§7.3）。</summary>
    public bool IsTerminate => Level == "terminate";
}
