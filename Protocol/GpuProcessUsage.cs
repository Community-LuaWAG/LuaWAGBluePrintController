using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace LuaWAGBluePrintController.Protocol;

/// <summary>
/// 整进程 GPU 占用：Windows GPU Engine 计数器，按引擎 pid 过滤。
/// 不是 light pass / composite 的 GPU 时间，也不是显存。
/// 读不到就返回“—”，不抛给 UI。
/// </summary>
public sealed class GpuProcessUsage : IDisposable
{
    private const string CategoryName = "GPU Engine";
    private const string CounterName = "Utilization Percentage";

    private readonly Dictionary<string, PerformanceCounter> _counters =
        new(StringComparer.OrdinalIgnoreCase);
    private string[] _instances = Array.Empty<string>();
    private int _pid;
    private DateTime _nextSampleUtc = DateTime.MinValue;
    private string _text = "—";
    private bool _unavailable;

    public string Read(int pid)
    {
        if (pid <= 0 || _unavailable)
        {
            return "—";
        }

        if (pid != _pid)
        {
            _pid = pid;
            ResetCounters();
            _nextSampleUtc = DateTime.MinValue;
            _text = "—";
        }

        if (DateTime.UtcNow < _nextSampleUtc)
        {
            return _text;
        }

        _nextSampleUtc = DateTime.UtcNow.AddSeconds(1);
        try
        {
            var category = new PerformanceCounterCategory(CategoryName);
            string[] instances = category
                .GetInstanceNames()
                .Where(name => name.Contains($"pid_{pid}_", StringComparison.OrdinalIgnoreCase))
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToArray();

            if (!instances.SequenceEqual(_instances, StringComparer.OrdinalIgnoreCase))
            {
                RebuildCounters(instances);
                PrimeCounters();
                return _text;
            }

            if (_counters.Count == 0)
            {
                return "—";
            }

            double sum = 0.0;
            foreach (PerformanceCounter counter in _counters.Values)
            {
                sum += Math.Max(0.0, counter.NextValue());
            }

            sum = Math.Clamp(sum, 0.0, 100.0);
            _text = $"{sum:0}%";
            return _text;
        }
        catch (Exception)
        {
            // 计数器类别/权限/进程退出都只能降级为“—”，不能打断控制台。
            _unavailable = true;
            _text = "—";
            return _text;
        }
    }

    private void RebuildCounters(string[] instances)
    {
        foreach (PerformanceCounter counter in _counters.Values)
        {
            counter.Dispose();
        }
        _counters.Clear();
        _instances = instances;

        foreach (string instance in instances)
        {
            try
            {
                _counters[instance] = new PerformanceCounter(
                    CategoryName, CounterName, instance, readOnly: true);
            }
            catch (Exception)
            {
                // 个别实例消失时跳过；下一次 1 秒会重新对齐。
            }
        }
    }

    private void PrimeCounters()
    {
        foreach (PerformanceCounter counter in _counters.Values)
        {
            try
            {
                _ = counter.NextValue();
            }
            catch (Exception)
            {
                // 下一次采样继续尝试。
            }
        }
    }

    private void ResetCounters()
    {
        foreach (PerformanceCounter counter in _counters.Values)
        {
            counter.Dispose();
        }
        _counters.Clear();
        _instances = Array.Empty<string>();
        _unavailable = false;
    }

    public void Dispose()
    {
        ResetCounters();
    }
}
