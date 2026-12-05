using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LuaWAGBluePrintController;

/// <summary>
/// 便携式配置（§3.2.6）：与控制台 exe 同级的 `settings.json`。
///
/// 【为什么只存 `engine_path`】§3.2.6（2026-11-14 定）：**用户选的永远是 exe**，
///   日志目录由它**推导**出来（`<exe 同级>/debug/`），**不单独存**——
///   存两份会出现"引擎换了、日志目录还是旧的"这种半吊子状态。
/// 【为什么不放 %APPDATA%】两个引擎 = 两份文件夹 = 零冲突；
///   而 `%APPDATA%` 会让"这个控制台"和"那个控制台"共享一份状态。
/// 【不可写时】只提示、**不静默换位置** —— 静默换位置 = 让人找不到自己的状态（§4.1）。
/// </summary>
internal sealed class AppSettings
{
    /// <summary>上次选中的引擎 exe。空 = 还没选过。</summary>
    public string EnginePath { get; set; } = string.Empty;

    /// <summary>上次选中的结点检查器 exe；空 = 还没选过。</summary>
    public string InspectorPath { get; set; } = string.Empty;

    /// <summary>性能曲线显示窗口（秒）；缺省/非法值都回退 30（§6.3.3）。</summary>
    public int PerfWindowSeconds { get; set; } = PerfWindow.DefaultSeconds;

    /// <summary>性能曲线纵轴；缺省/非法值回退线性。</summary>
    public PerfYAxis PerfYAxisMode { get; set; } = PerfYAxis.Linear;

    /// <summary>界面配色；缺省/非法值回退浅色。</summary>
    public AppTheme Theme { get; set; } = AppTheme.Light;

    private static string PathOf()
    {
        return Path.Combine(AppContext.BaseDirectory, "settings.json");
    }

    public static AppSettings Load()
    {
        try
        {
            string path = PathOf();
            if (!File.Exists(path))
            {
                return new AppSettings();
            }
            string text = File.ReadAllText(path);
            using JsonDocument doc = JsonDocument.Parse(text);
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
            {
                var loaded = new AppSettings();
                if (doc.RootElement.TryGetProperty("engine_path", out JsonElement engine) &&
                    engine.ValueKind == JsonValueKind.String)
                {
                    loaded.EnginePath = engine.GetString() ?? string.Empty;
                }
                if (doc.RootElement.TryGetProperty("inspector_path", out JsonElement inspector) &&
                    inspector.ValueKind == JsonValueKind.String)
                {
                    loaded.InspectorPath = inspector.GetString() ?? string.Empty;
                }
                if (doc.RootElement.TryGetProperty("perf_window_seconds", out JsonElement perfWindow) &&
                    perfWindow.ValueKind == JsonValueKind.Number &&
                    perfWindow.TryGetInt32(out int seconds))
                {
                    loaded.PerfWindowSeconds = PerfWindow.Normalize(seconds);
                }
                if (doc.RootElement.TryGetProperty("perf_y_axis", out JsonElement axis) &&
                    axis.ValueKind == JsonValueKind.String)
                {
                    loaded.PerfYAxisMode = axis.GetString()?.ToLowerInvariant() switch
                    {
                        "sqrt" => PerfYAxis.Sqrt,
                        "log" => PerfYAxis.Log,
                        _ => PerfYAxis.Linear,
                    };
                }
                if (doc.RootElement.TryGetProperty("theme", out JsonElement theme) &&
                    theme.ValueKind == JsonValueKind.String &&
                    string.Equals(theme.GetString(), "dark", StringComparison.OrdinalIgnoreCase))
                {
                    loaded.Theme = AppTheme.Dark;
                }
                return loaded;
            }
        }
        catch (Exception)
        {
            // 读不出来就用默认值 —— 配置坏了不该让程序起不来。
        }
        return new AppSettings();
    }

    /// <summary>保存；失败返回 false（由调用方提示，不静默换位置）。</summary>
    public bool TrySave()
    {
        try
        {
            string json = "{\"version\":1,\"engine_path\":"
                          + JsonSerializer.Serialize(EnginePath)
                          + ",\"inspector_path\":"
                          + JsonSerializer.Serialize(InspectorPath)
                          + ",\"perf_window_seconds\":"
                          + PerfWindowSeconds.ToString(CultureInfo.InvariantCulture)
                          + ",\"perf_y_axis\":"
                          + JsonSerializer.Serialize(AxisSaveName(PerfYAxisMode))
                          + ",\"theme\":"
                          + JsonSerializer.Serialize(Theme == AppTheme.Dark ? "dark" : "light")
                          + "}\n";
            File.WriteAllText(PathOf(), json);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string AxisSaveName(PerfYAxis axis) => axis switch
    {
        PerfYAxis.Sqrt => "sqrt",
        PerfYAxis.Log => "log",
        _ => "linear",
    };

    /// <summary>只改主题，保留其他字段。</summary>
    public bool TrySaveTheme(AppTheme theme)
    {
        try
        {
            string path = PathOf();
            JsonObject root;
            if (File.Exists(path))
            {
                if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject existing)
                {
                    return false;
                }
                root = existing;
            }
            else
            {
                root = new JsonObject();
            }

            root["version"] = 1;
            root["theme"] = theme == AppTheme.Dark ? "dark" : "light";
            File.WriteAllText(path, root.ToJsonString() + "\n");
            Theme = theme;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// 性能页抽屉专用：只改性能显示设置，保留 engine_path / inspector_path。
    /// 失败时不改内存值；由抽屉保留待保存值并提示。
    /// </summary>
    public bool TrySavePerformance(int seconds, PerfYAxis axis)
    {
        if (!PerfWindow.IsValid(seconds))
        {
            return false;
        }

        try
        {
            string path = PathOf();
            JsonObject root;
            if (File.Exists(path))
            {
                if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject existing)
                {
                    return false;
                }
                root = existing;
            }
            else
            {
                root = new JsonObject();
            }

            root["version"] = 1;
            root["perf_window_seconds"] = seconds;
            root["perf_y_axis"] = AxisSaveName(axis);
            File.WriteAllText(path, root.ToJsonString() + "\n");
            PerfWindowSeconds = seconds;
            PerfYAxisMode = axis;
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}

