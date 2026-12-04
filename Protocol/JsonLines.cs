using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LuaWAGBluePrintController.Protocol;

/// <summary>
/// 逐行读一个"追加型"文件（§5.2）。
///
/// 【为什么流式】§5.4.2 决策 4：只记当前 session、上一行、计数 ⇒
///   64 MB 也不会把整个文件读进内存。
/// 【共享标志】§5.1 规则 2：引擎在写、我们在读，两边都必须允许共享。
///   `FileShare.Delete` 也是必需的 —— 引擎重启时可能先删后建。
/// </summary>
public static class JsonLines
{
    /// <summary>逐行产出 (行号, 文本)。空行跳过但**计行号**。</summary>
    public static IEnumerable<(int Number, string Text)> Read(string path)
    {
        using var stream = new FileStream(
            path, FileMode.Open, FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);

        int number = 0;
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            number++;
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }
            yield return (number, line);
        }
    }
}
