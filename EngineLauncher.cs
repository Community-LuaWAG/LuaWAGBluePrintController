using System;
using System.Diagnostics;
using System.IO;

namespace LuaWAGBluePrintController;

/// <summary>
/// 以调试模式启动引擎。参数只在这里构造，避免 UI 拼命令行。
/// </summary>
internal static class EngineLauncher
{
    internal static ProcessStartInfo CreateStartInfo(string enginePath, string controlDirectory)
    {
        var fullEngine = Path.GetFullPath(enginePath);
        var fullControl = Path.TrimEndingDirectorySeparator(
            Path.GetFullPath(controlDirectory));

        var info = new ProcessStartInfo
        {
            FileName = fullEngine,
            WorkingDirectory = Path.GetDirectoryName(fullEngine) ?? AppContext.BaseDirectory,
            UseShellExecute = false,
            CreateNoWindow = false,
        };

        info.ArgumentList.Add("--diagnostics");
        info.ArgumentList.Add("--control=" + fullControl);
        info.ArgumentList.Add("--no-focus-pause");
        return info;
    }

    internal static Process Start(string enginePath, string controlDirectory)
    {
        var process = Process.Start(CreateStartInfo(enginePath, controlDirectory));
        if (process == null)
        {
            throw new InvalidOperationException("Process.Start 返回 null。");
        }
        process.EnableRaisingEvents = true;
        return process;
    }

    /// <summary>
    /// 同路径引擎是否已经在运行。无法读取 MainModule 时保守地按进程名判断，
    /// 宁可拒绝重复启动，也不让两个实例写同一个 debug/。
    /// </summary>
    internal static bool IsRunning(string enginePath)
    {
        if (string.IsNullOrWhiteSpace(enginePath)) return false;

        var fullPath = Path.GetFullPath(enginePath);
        var name = Path.GetFileNameWithoutExtension(fullPath);
        foreach (var process in Process.GetProcessesByName(name))
        {
            try
            {
                var module = process.MainModule?.FileName;
                if (string.IsNullOrEmpty(module)) return true;
                if (string.Equals(Path.GetFullPath(module), fullPath,
                        StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            catch
            {
                // 权限不足时无法确认路径；按“已有同名引擎”处理。
                return true;
            }
            finally
            {
                process.Dispose();
            }
        }
        return false;
    }
}
