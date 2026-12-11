using System;
using System.IO;
using System.Text;

namespace LuaWAGBluePrintController.Protocol;

/// <summary>
/// 增量读取一个"追加型"文件（§5.2）。
///
/// 【它和 <see cref="JsonLines"/> 的分工】
///   · `JsonLines` 是**一次性从头读完**——校验器用（§5.3 定：整文件、从头）；
///   · `LiveTail` 是**记住偏移量、只读新字节**——监视器用（§5.6.1）。
///   两者读同一批文件，但**驱动逻辑不共用**（§5.6.3）。
///
/// 【三条纪律】
///   ① **只消费到最后一个 `\n`**（§5.1 规则 3）：其后的字节留着等下次。
///      `ReadLine()` 会把写了一半的行当完整行返回 ⇒ 误报"JSON 非法"。
///   ② **文件变短 ⇒ 偏移归零**（§5.1 规则 4）：引擎重启时可能先删后建。
///   ③ **单次有上限**：首次打开时文件可能几十 MB，一次读完会卡界面 ⇒ 分几次追上。
/// </summary>
public sealed class LiveTail
{
    /// <summary>每次 `Read` 的块大小。</summary>
    private const int ChunkSize = 64 * 1024;

    /// <summary>单次 <see cref="Pump"/> 最多消费多少字节（约 2 MB）。</summary>
    private const int MaxBytesPerPump = 2 * 1024 * 1024;

    private readonly string _path;
    private readonly byte[] _chunk = new byte[ChunkSize];

    /// <summary>尚未遇到 `\n` 的那一截（半行）。</summary>
    private byte[] _partial = new byte[4096];
    private int _partialLength;

    private long _offset;

    public LiveTail(string path)
    {
        _path = path;
    }

    /// <summary>已经消费到的字节位置。</summary>
    public long Offset => _offset;

    /// <summary>文件是否还没追平（首次打开时可能要走几次）。</summary>
    public bool HasBacklog { get; private set; }

    /// <summary>
    /// 上一次 <see cref="Pump"/> 是否因为文件缺失 / 变短而重置。
    /// 用于发现 perf_log 轮转，而不是每轮都扫目录。
    /// </summary>
    public bool WasReset { get; private set; }

    /// <summary>把"半行缓冲"和偏移一起丢弃（重新从文件头开始）。</summary>
    public void Reset()
    {
        _offset = 0;
        _partialLength = 0;
        WasReset = true;
    }

    /// <summary>
    /// 读新内容并逐行回调；返回本次读到的**完整行数**。
    /// 解析失败由调用方统计（监视模式"跳过 + 计数"，§5.6.2）。
    /// </summary>
    public int Pump(Action<string> onLine)
    {
        WasReset = false;
        if (!File.Exists(_path))
        {
            Reset();
            HasBacklog = false;
            return 0;
        }

        int lines = 0;
        try
        {
            using var stream = new FileStream(
                _path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            // ② 文件变短 ⇒ 被截断 / 转轮
            if (stream.Length < _offset)
            {
                Reset();
            }

            HasBacklog = stream.Length > _offset;
            if (stream.Length == _offset)
            {
                return 0;
            }

            stream.Seek(_offset, SeekOrigin.Begin);
            int budget = MaxBytesPerPump;
            while (budget > 0)
            {
                int want = Math.Min(_chunk.Length, budget);
                int read = stream.Read(_chunk, 0, want);
                if (read <= 0)
                {
                    break;
                }
                _offset += read;
                budget -= read;
                lines += Consume(_chunk.AsSpan(0, read), onLine);
            }
            HasBacklog = stream.Length > _offset;
        }
        catch (IOException)
        {
            // 引擎正在写 / 正在换文件 —— 下次再来，不算错误。
        }
        catch (UnauthorizedAccessException)
        {
        }

        return lines;
    }

    private int Consume(ReadOnlySpan<byte> bytes, Action<string> onLine)
    {
        Append(bytes);

        int count = 0;
        int start = 0;
        for (int i = 0; i < _partialLength; i++)
        {
            if (_partial[i] != (byte)'\n')
            {
                continue;
            }

            int length = i - start;
            // 容忍 CRLF：行尾的 \r 不算内容
            if (length > 0 && _partial[start + length - 1] == (byte)'\r')
            {
                length--;
            }
            if (length > 0)
            {
                onLine(Encoding.UTF8.GetString(_partial, start, length));
                count++;
            }
            start = i + 1;
        }

        if (start > 0)
        {
            int remaining = _partialLength - start;
            if (remaining > 0)
            {
                Buffer.BlockCopy(_partial, start, _partial, 0, remaining);
            }
            _partialLength = remaining;
        }

        return count;
    }

    private void Append(ReadOnlySpan<byte> bytes)
    {
        int needed = _partialLength + bytes.Length;
        if (needed > _partial.Length)
        {
            int size = _partial.Length;
            while (size < needed)
            {
                size *= 2;
            }
            Array.Resize(ref _partial, size);
        }
        bytes.CopyTo(_partial.AsSpan(_partialLength));
        _partialLength = needed;
    }
}
