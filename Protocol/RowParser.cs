using System;
using System.Collections.Generic;
using System.Text.Json;

namespace LuaWAGBluePrintController.Protocol;

/// <summary>
/// 把一行 JSON **宽松地**解析成显示用的 record（监视器专用，§5.6.1）。
///
/// 【它为什么和 <see cref="Schema"/> 是两套】
///   校验要"恰好这些键、类型严格"；监视只要"能取出我需要的字段"。
///   把两者合成一套，就会被迫二选一：要么监视太严（一有脏行就报错），
///   要么校验太松（漏检）。**这是 §5.6 的分工在代码里的体现。**
/// </summary>
public static class RowParser
{
    public static bool TrySession(string text, out SessionInfo info)
    {
        info = null!;
        if (!TryRoot(text, out JsonDocument doc))
        {
            return false;
        }
        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
            info = new SessionInfo(
                GetInt32(root, "version"),
                GetInt32(root, "pid"),
                GetInt64(root, "started_at"),
                GetString(root, "project"),
                GetString(root, "engine"));
            return info.StartedAt > 0;
        }
    }

    public static bool TryPerf(string text, out PerfSample sample)
    {
        sample = null!;
        if (!TryRoot(text, out JsonDocument doc))
        {
            return false;
        }
        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
            sample = new PerfSample(
                GetInt32(root, "version"),
                GetInt64(root, "session"),
                GetInt64(root, "t"),
                GetInt64(root, "frame"),
                GetDouble(root, "target_fps"),
                GetInt32(root, "containers"),
                GetInt32(root, "draw_calls"),
                GetDouble(root, "frame_ms"),
                GetOptionalInt32(root, "light_lights"),
                GetOptionalInt32(root, "light_occluders"),
                GetOptionalInt32(root, "light_commits"),
                GetOptionalDouble(root, "light_fill_ratio"),
                GetOptionalDouble(root, "light_exposure"),
                GetOptionalInt32(root, "light_bands"),
                ParseLights(root),
                root.TryGetProperty("lights_truncated", out JsonElement lt) &&
                    lt.ValueKind == JsonValueKind.True,
                GetOptionalDouble(root, "light_cpu_ms"),
                GetOptionalDouble(root, "light_mask_ms"),
                GetOptionalDouble(root, "light_composite_ms"));
            return sample.Session > 0;
        }
    }

    public static bool TryPool(string text, out PoolSample sample)
    {
        sample = null!;
        if (!TryRoot(text, out JsonDocument doc))
        {
            return false;
        }
        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }

            long session = GetInt64(root, "session");
            if (session <= 0)
            {
                return false;
            }

            var pools = new List<PoolSnapshot>();
            if (root.TryGetProperty("pools", out JsonElement array) &&
                array.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in array.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    pools.Add(new PoolSnapshot(
                        GetString(item, "name"),
                        GetInt32(item, "capacity"),
                        GetInt32(item, "active")));
                }
            }

            sample = new PoolSample(session, GetInt64(root, "t"), GetInt64(root, "frame"), pools);
            return true;
        }
    }

    public static bool TryError(string text, out ErrorRow row)
    {
        row = null!;
        if (!TryRoot(text, out JsonDocument doc))
        {
            return false;
        }
        using (doc)
        {
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return false;
            }
            long session = GetInt64(root, "session");
            if (session <= 0)
            {
                return false;
            }

            string? file = null;
            if (root.TryGetProperty("file", out JsonElement f) &&
                f.ValueKind == JsonValueKind.String)
            {
                file = f.GetString();
            }

            int? line = null;
            if (root.TryGetProperty("line", out JsonElement l) &&
                l.ValueKind == JsonValueKind.Number && l.TryGetInt32(out int n))
            {
                line = n;
            }

            int? userLine = null;
            if (root.TryGetProperty("user_line", out JsonElement ul) &&
                ul.ValueKind == JsonValueKind.Number && ul.TryGetInt32(out int un))
            {
                userLine = un;
            }

            List<ErrorStackFrame> stack = ParseStack(root);

            row = new ErrorRow(
                session,
                GetString(root, "level"),
                GetString(root, "cls"),
                GetString(root, "where"),
                GetString(root, "got"),
                GetString(root, "want"),
                file,
                line,
                GetString(root, "sentence"),
                GetInt64(root, "t"),
                GetInt64(root, "frame"),
                GetString(root, "code"),
                GetString(root, "hook"),
                GetString(root, "phase"),
                GetString(root, "source_line"),
                GetString(root, "user_file"),
                userLine,
                GetString(root, "user_source_line"),
                stack,
                root.TryGetProperty("stack_truncated", out JsonElement st) &&
                    st.ValueKind == JsonValueKind.True);
            return true;
        }
    }

    internal static List<LightEntry>? ParseLights(JsonElement root)
    {
        if (!root.TryGetProperty("lights", out JsonElement lights) ||
            lights.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var result = new List<LightEntry>();
        foreach (JsonElement item in lights.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            result.Add(new LightEntry(
                GetString(item, "kind"),
                GetDouble(item, "x"),
                GetDouble(item, "y"),
                GetDouble(item, "radius"),
                GetDouble(item, "width"),
                (uint)GetInt64(item, "color"),
                GetDouble(item, "intensity"),
                GetInt64(item, "layer"),
                GetString(item, "reach"),
                GetInt32(item, "depth"),
                GetDouble(item, "angle"),
                GetDouble(item, "spread"),
                GetDouble(item, "softness"),
                GetDouble(item, "falloff")));
        }

        return result;
    }

    internal static List<ErrorStackFrame> ParseStack(JsonElement root)
    {
        var stack = new List<ErrorStackFrame>();
        if (!root.TryGetProperty("stack", out JsonElement stackElement) ||
            stackElement.ValueKind != JsonValueKind.Array)
        {
            return stack;
        }

        foreach (JsonElement frame in stackElement.EnumerateArray())
        {
            if (frame.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            int? frameLine = null;
            if (frame.TryGetProperty("line", out JsonElement fl) &&
                fl.ValueKind == JsonValueKind.Number && fl.TryGetInt32(out int fn))
            {
                frameLine = fn > 0 ? fn : null;
            }

            bool external = frame.TryGetProperty("external", out JsonElement ex) &&
                            ex.ValueKind == JsonValueKind.True;

            stack.Add(new ErrorStackFrame(
                GetString(frame, "file"),
                frameLine,
                GetString(frame, "func"),
                GetString(frame, "what"),
                GetString(frame, "layer"),
                external));
        }

        return stack;
    }

    internal static int? GetOptionalInt32(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out JsonElement v) &&
            v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n))
        {
            return n;
        }

        return null;
    }

    internal static double? GetOptionalDouble(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out JsonElement v) &&
            v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d))
        {
            return d;
        }

        return null;
    }

    private static bool TryRoot(string text, out JsonDocument doc)
    {
        try
        {
            doc = JsonDocument.Parse(text);
            return true;
        }
        catch (JsonException)
        {
            doc = null!;
            return false;
        }
    }

    private static string GetString(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? string.Empty
            : string.Empty;

    private static int GetInt32(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number &&
        v.TryGetInt32(out int n)
            ? n
            : 0;

    private static long GetInt64(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number &&
        v.TryGetInt64(out long n)
            ? n
            : 0;

    private static double GetDouble(JsonElement root, string name) =>
        root.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number &&
        v.TryGetDouble(out double d)
            ? d
            : 0.0;
}
