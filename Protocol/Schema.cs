using System;
using System.Collections.Generic;
using System.Text.Json;

namespace LuaWAGBluePrintController.Protocol;

/// <summary>一个字段期望的类型。</summary>
public enum FieldKind
{
    Int32,
    Int64,
    Double,
    String,
    /// <summary>字符串或 <c>null</c>（`file`）。</summary>
    StringOrNull,
    /// <summary>整数或 <c>null</c>（`line`）。</summary>
    Int32OrNull,
    Array,
    /// <summary>布尔（`external`）。</summary>
    Bool,
    Object,
}

/// <summary>一个字段的规格。<see cref="Required"/> 现在恒为 true（§5.4.2 决策 2：恰好这些键）。</summary>
public sealed record FieldSpec(string Name, FieldKind Kind, bool Optional = false);

/// <summary>
/// 协议 schema（**手写**，§5.4.1 方案乙）。
///
/// 【为什么是手写的而不是从 record 反射出来】checker 的**全部价值**就是当独立证人：
///   它照协议文档写，不照实现写。若 schema 从 App 的 record 反射得到，
///   引擎改了字段名 ⇒ 两者一起改、一起错 ⇒ 恰好在最该报警的时候沉默。
/// </summary>
public static class Schema
{
    /// <summary>`session.json`（单个对象，不是 JSONL）。</summary>
    public static readonly FieldSpec[] Session =
    {
        new("version", FieldKind.Int32),
        new("pid", FieldKind.Int32),
        new("started_at", FieldKind.Int64),
        new("project", FieldKind.String),
        new("engine", FieldKind.String),
        // 0.2.0 起引擎附带光照资源上限；旧会话没有，按可选处理。
        new("light", FieldKind.Object, Optional: true),
    };

    /// <summary>`session.json.light` 的光照容量字段。</summary>
    public static readonly FieldSpec[] SessionLight =
    {
        new("cap", FieldKind.Int32),
        new("bands", FieldKind.Int32),
        new("fill_k", FieldKind.Int32),
    };

    /// <summary>`perf_log.jsonl` 的每一行（§4.4）。</summary>
    public static readonly FieldSpec[] Perf =
    {
        new("version", FieldKind.Int32),
        new("session", FieldKind.Int64),
        new("t", FieldKind.Int64),
        new("frame", FieldKind.Int64),
        // 【2026-11-14 新增】声明值，用于"声明 vs 实测"的对照（§4.4）。
        //   注意：它**不是** Y 轴刻度的来源 —— 刻度是"时间颗粒 / 4"（§6.10）。
        new("target_fps", FieldKind.Double),
        new("containers", FieldKind.Int32),
        // 【2026-11-14 改名】原 `render_objects`。语义是**批次数**（glDrawElements 次数），
        //   不是"对象数"—— 图元数 ≈ 容器数，只有批次数反映合批效率（V3 §4.4.1）。
        new("draw_calls", FieldKind.Int32),
        new("frame_ms", FieldKind.Double),
        // 光照统计：引擎已写；旧会话可能没有，按可选字段处理。
        new("light_lights", FieldKind.Int32, Optional: true),
        new("light_occluders", FieldKind.Int32, Optional: true),
        new("light_commits", FieldKind.Int32, Optional: true),
        new("light_fill_ratio", FieldKind.Double, Optional: true),
        new("light_exposure", FieldKind.Double, Optional: true),
        new("light_bands", FieldKind.Int32, Optional: true),
        new("lights", FieldKind.Array, Optional: true),
        new("lights_truncated", FieldKind.Bool, Optional: true),
        new("light_cpu_ms", FieldKind.Double, Optional: true),
        new("light_mask_ms", FieldKind.Double, Optional: true),
        new("light_composite_ms", FieldKind.Double, Optional: true),
    };

    /// <summary>`pool_log.jsonl` 的每一行（§4.5）。</summary>
    public static readonly FieldSpec[] Pool =
    {
        new("version", FieldKind.Int32),
        new("session", FieldKind.Int64),
        new("t", FieldKind.Int64),
        new("frame", FieldKind.Int64),
        new("pools", FieldKind.Array),
    };

    /// <summary>`pools[]` 的每个元素。</summary>
    public static readonly FieldSpec[] PoolItem =
    {
        new("name", FieldKind.String),
        new("capacity", FieldKind.Int32),
        new("active", FieldKind.Int32),
    };

    /// <summary>`errors.jsonl` 的每一行（§4.6）。</summary>
    public static readonly FieldSpec[] Error =
    {
        new("version", FieldKind.Int32),
        new("session", FieldKind.Int64),
        new("t", FieldKind.Int64),
        new("frame", FieldKind.Int64),
        new("level", FieldKind.String),
        new("cls", FieldKind.String),
        new("where", FieldKind.String),
        new("got", FieldKind.String),
        new("want", FieldKind.String),
        new("file", FieldKind.StringOrNull),
        new("line", FieldKind.Int32OrNull),
        // 【2026-11-18 新增】只在"文件在安装根之外"时出现（V3 §4.2.2）：
        //   出现时 file 只写 basename，绝不写绝对路径。
        new("external", FieldKind.Bool, Optional: true),
        // V3 §17：错误现场可选字段。
        new("code", FieldKind.String, Optional: true),
        new("hook", FieldKind.String, Optional: true),
        new("phase", FieldKind.String, Optional: true),
        new("source_line", FieldKind.String, Optional: true),
        new("user_file", FieldKind.String, Optional: true),
        new("user_line", FieldKind.Int32OrNull, Optional: true),
        new("user_source_line", FieldKind.String, Optional: true),
        new("stack", FieldKind.Array, Optional: true),
        new("stack_truncated", FieldKind.Bool, Optional: true),
        new("sentence", FieldKind.String),
    };

    /// <summary>
    /// 检查一个对象**恰好**含有 <paramref name="spec"/> 里的键、且类型正确。
    ///
    /// 【"恰好"是关键】允许多余的键 ⇒ "引擎加了个拼错的字段"永远不会被发现。
    /// </summary>
    /// <returns>发现的问题（人类可读），最多返回前若干条由调用方截断。</returns>
    public static IEnumerable<string> ValidateObject(
        JsonElement element, IReadOnlyList<FieldSpec> spec)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            yield return $"应是 JSON 对象，实际是 {Describe(element.ValueKind)}";
            yield break;
        }

        // ---- ① 必需键 + 类型 ----
        foreach (var field in spec)
        {
            if (!element.TryGetProperty(field.Name, out var value))
            {
                // 可选字段缺失是合法的（如 `external`，V3 §4.2.2）。
                if (!field.Optional)
                {
                    yield return $"缺字段 {field.Name}";
                }
                continue;
            }

            string? problem = CheckKind(value, field.Kind);
            if (problem != null)
            {
                yield return $"字段 {field.Name} {problem}";
            }
        }

        // ---- ② 多余的键 ----
        foreach (var property in element.EnumerateObject())
        {
            if (!Contains(spec, property.Name))
            {
                yield return $"多出字段 {property.Name}（协议里没有）";
            }
        }
    }

    private static bool Contains(IReadOnlyList<FieldSpec> spec, string name)
    {
        for (int i = 0; i < spec.Count; i++)
        {
            if (spec[i].Name == name)
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>返回 null 表示类型正确；否则返回一句"哪里不对"。</summary>
    private static string? CheckKind(JsonElement value, FieldKind kind)
    {
        switch (kind)
        {
            case FieldKind.Int32:
                return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _)
                    ? null
                    : $"应是 32 位整数，实际是 {Describe(value.ValueKind)}";
            case FieldKind.Int64:
                return value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out _)
                    ? null
                    : $"应是 64 位整数，实际是 {Describe(value.ValueKind)}";
            case FieldKind.Double:
                if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double d))
                {
                    return $"应是数字，实际是 {Describe(value.ValueKind)}";
                }
                // 【为什么单独查有限性】JSON 里不可能出现 NaN/Inf 字面量，
                //   但 1e999 这类会解析成 Infinity ⇒ 仍然要拦。
                return double.IsFinite(d)
                    ? null
                    : "必须是有限实数（NaN / 无穷不是一帧的耗时）";
            case FieldKind.String:
                return value.ValueKind == JsonValueKind.String
                    ? null
                    : $"应是字符串，实际是 {Describe(value.ValueKind)}";
            case FieldKind.StringOrNull:
                return value.ValueKind is JsonValueKind.String or JsonValueKind.Null
                    ? null
                    : $"应是字符串或 null，实际是 {Describe(value.ValueKind)}";
            case FieldKind.Int32OrNull:
                if (value.ValueKind == JsonValueKind.Null)
                {
                    return null;
                }
                return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _)
                    ? null
                    : $"应是整数或 null，实际是 {Describe(value.ValueKind)}";
            case FieldKind.Array:
                return value.ValueKind == JsonValueKind.Array
                    ? null
                    : $"应是数组，实际是 {Describe(value.ValueKind)}";
            case FieldKind.Object:
                return value.ValueKind == JsonValueKind.Object
                    ? null
                    : $"应是对象，实际是 {Describe(value.ValueKind)}";
            case FieldKind.Bool:
                return value.ValueKind is JsonValueKind.True or JsonValueKind.False
                    ? null
                    : $"应是布尔，实际是 {Describe(value.ValueKind)}";
            default:
                return "（schema 自身有误：未处理的类型）";
        }
    }

    private static string Describe(JsonValueKind kind) => kind switch
    {
        JsonValueKind.Object => "对象",
        JsonValueKind.Array => "数组",
        JsonValueKind.String => "字符串",
        JsonValueKind.Number => "数字",
        JsonValueKind.True or JsonValueKind.False => "布尔",
        JsonValueKind.Null => "null",
        _ => "未定义",
    };
}
