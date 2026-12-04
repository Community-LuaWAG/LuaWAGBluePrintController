using System;
using System.IO;
using System.Windows;

using LuaWAGBluePrintController.Cli;

namespace LuaWAGBluePrintController;

/// <summary>
/// 唯一入口（§3.3.3）。
///
/// 【为什么要自己的 Main】`--check` 必须**不进 WPF**：不创建 Application、不开窗，
///   只为让 CI 能在没有桌面的环境里验协议。
///
/// 【为什么不用 App.xaml】`ApplicationDefinition` 会自动生成一个 Main，
///   和自己的 Main 撞车（两个入口点）。⇒ 干脆不要 ApplicationDefinition。
/// </summary>
internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        // ---- `--check <目录>`：命令行模式 ----
        if (args.Length > 0 && args[0] == "--check")
        {
            // 【必须在任何 Console 输出之前】WinExe 没有控制台（§3.3.4）。
            ConsoleAttach.ToParent();
            return CheckCommand.Run(args);
        }

        // ---- 其余：GUI 模式 ----
        // 【为什么要显式 new Application】没有 App.xaml ⇒ 没有自动创建的那个实例。
        var app = new Application
        {
            // 界面上出错时不要弹 WPF 默认的"未处理异常"对话框——
            // 那是原型机，宁可让它崩在明处。
            ShutdownMode = ShutdownMode.OnMainWindowClose,
        };

        // 原型机没有控制台；把未处理异常落在 exe 同级，便于定位崩溃。
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            TryWriteCrashLog(e.ExceptionObject as Exception);
        };
        app.DispatcherUnhandledException += (_, e) =>
        {
            TryWriteCrashLog(e.Exception);
        };

        app.Run(new Views.MainWindow());
        return 0;
    }

    private static void TryWriteCrashLog(Exception? exception)
    {
        try
        {
            File.WriteAllText(Path.Combine(AppContext.BaseDirectory, "console_crash.txt"),
                              exception?.ToString() ?? "unknown exception");
        }
        catch (Exception)
        {
            // 日志失败不能掩盖原始异常。
        }
    }
}
