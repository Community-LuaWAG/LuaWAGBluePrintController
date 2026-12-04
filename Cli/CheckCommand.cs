using System;
using System.Collections.Generic;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.Cli;

/// <summary>
/// `--check &lt;目录&gt;`：命令行校验模式（§5.3 / §5.4.4）。
///
/// 【输入为什么是目录不是 exe】"exe → debug/"的推导属于 GUI（§3.2）；
///   校验器不该重复那条逻辑。
/// 【退出码三档】0 = 无 error；1 = 数据有 error；2 = 工具自身用错。
///   把"我跑错了"和"你数据错了"混成同一个码，CI 里就分不清该修哪边。
/// </summary>
public static class CheckCommand
{
    public static int Run(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("用法: LuaWAGBluePrintController --check <目录>");
            Console.Error.WriteLine("      目录 = 引擎 exe 同级的 debug\\");
            return 2;
        }

        string directory = args[1];
        CheckResult result = Checker.Run(directory);

        if (result.Fatal != null)
        {
            Console.Error.WriteLine(result.Fatal);
            return 2;
        }

        // ---- 逐条 ----
        foreach (Issue issue in result.Issues)
        {
            string tag = issue.Severity == Severity.Error ? "[error]  " : "[warning]";
            string where = issue.Line > 0 ? $"{issue.File}:{issue.Line}" : issue.File;
            Console.WriteLine($"{tag} {where}  {issue.Message}");
        }

        // ---- 每个文件的行数（方便一眼看出"哪个文件没数据"）----
        if (result.LineCounts.Count > 0)
        {
            Console.WriteLine();
            foreach (KeyValuePair<string, int> pair in result.LineCounts)
            {
                Console.WriteLine($"  {pair.Key,-16} {pair.Value,8} 行");
            }
            Console.WriteLine();
        }

        // ---- 末行固定格式（便于 CI grep，§5.4.4）----
        bool ok = result.ErrorCount == 0;
        string summary = ok
            ? $"CHECK OK: {result.LineCounts.Count} 文件, 0 error, {result.WarningCount} warning"
            : $"CHECK FAILED: {result.ErrorCount} error, {result.WarningCount} warning";
        Console.WriteLine(summary);

        return ok ? 0 : 1;
    }
}
