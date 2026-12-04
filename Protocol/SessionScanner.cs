using System;
using System.IO;
using System.Text.Json;

namespace LuaWAGBluePrintController.Protocol;

/// <summary>
/// 降级路径专用：当 session.json 不可用、或没有任何一行匹配它时，
/// 扫三个 .jsonl 收集 session 值，取最新的一个（V3 §5.5.1 乙）。
///
/// 【为什么不在主路径调用】这是整文件扫描，只在主路径失败时执行；
///   正常读取仍然只按 session.json 的 started_at 过滤。
/// </summary>
internal static class SessionScanner
{
    private static readonly string[] Files =
    {
        "perf_log.jsonl",
        "pool_log.jsonl",
        "errors.jsonl",
    };

    /// <summary>返回三个文件中最大的 session；没有任何合法行时返回 0。</summary>
    public static long FindLatestSession(string debugDirectory)
    {
        long latest = 0;

        foreach (string name in Files)
        {
            string path = Path.Combine(debugDirectory, name);
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                foreach ((int _, string line) in JsonLines.Read(path))
                {
                    long session = ReadSession(line);
                    if (session > latest)
                    {
                        latest = session;
                    }
                }
            }
            catch (IOException)
            {
                // 引擎正在写/换文件：降级扫描这次跳过，下次再试。
            }
            catch (UnauthorizedAccessException)
            {
            }
        }

        return latest;
    }

    /// <summary>只读 session 字段；坏行/缺字段直接跳过，不拖垮整次扫描。</summary>
    private static long ReadSession(string line)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(line);
            if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                doc.RootElement.TryGetProperty("session", out JsonElement value) &&
                value.ValueKind == JsonValueKind.Number &&
                value.TryGetInt64(out long session))
            {
                return session;
            }
        }
        catch (JsonException)
        {
        }

        return 0;
    }
}
