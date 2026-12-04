using System;
using System.Runtime.InteropServices;

namespace LuaWAGBluePrintController.Cli;

/// <summary>
/// 把 WinExe 挂到**父进程的控制台**上（§3.3.4）。
///
/// 【为什么必须有这一步】WPF 项目的 OutputType 是 WinExe（Windows 子系统）
///   ⇒ 它**没有控制台**，`Console.WriteLine` 写到一个空句柄。
///   最阴的地方是：`dotnet run` 时宿主是控制台程序，**开发期看得见**；
///   而发布出来的 exe 一跑，输出**静默消失**。
///   ⇒ 所以它必须在第一次 `dotnet publish` 之前就写进去。
///
/// 【为什么是 ATTACH_PARENT_PROCESS 而不是 AllocConsole】
///   AllocConsole 会**新开一个黑框**；而我们要的是"写进调用者的那个终端"。
///   从 cmd / PowerShell / CI 启动时，父进程有控制台 ⇒ 挂上去即可。
///   若父进程没有控制台（双击启动），attach 失败 ⇒ 静默继续（exit code 仍然正确）。
/// </summary>
internal static class ConsoleAttach
{
    private const int AttachParentProcess = -1;

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool AttachConsole(int processId);

    /// <summary>尽力挂上父控制台；失败不抛、不报错。</summary>
    public static void ToParent()
    {
        if (!OperatingSystem.IsWindows())
        {
            return; // 本程序只在 Windows 上跑（WPF），这里只是防御
        }

        try
        {
            AttachConsole(AttachParentProcess);
        }
        catch (DllNotFoundException)
        {
            // 理论上不会发生；但诊断工具不该因为"挂不上终端"而失败。
        }
        catch (EntryPointNotFoundException)
        {
        }
    }
}
