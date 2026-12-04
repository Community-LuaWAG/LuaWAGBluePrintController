using System.Globalization;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 性能页：先搭 UI 框架。
///
/// 【当前有什么】最近一帧的四个指标（perf_log 最后一条）。
/// 【还没有什么】曲线时间序列、抽稀、图表控件；数据层下一轮补。
/// </summary>
public sealed class PerformanceTabViewModel : ObservableObject
{
    private string _frameMsText = "—";
    private string _containersText = "—";
    private string _drawCallsText = "—";
    private string _targetFpsText = "—";
    private string _statusText = "（无 perf 数据）";
    private int _windowSeconds = PerfWindow.DefaultSeconds;

    public string FrameMsText { get => _frameMsText; private set => Set(ref _frameMsText, value); }
    public string ContainersText { get => _containersText; private set => Set(ref _containersText, value); }
    public string DrawCallsText { get => _drawCallsText; private set => Set(ref _drawCallsText, value); }
    public string TargetFpsText { get => _targetFpsText; private set => Set(ref _targetFpsText, value); }
    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }

    public void Update(PerfSample? sample)
    {
        if (sample == null)
        {
            FrameMsText = "—";
            ContainersText = "—";
            DrawCallsText = "—";
            TargetFpsText = "—";
            StatusText = "（无 perf 数据）";
            return;
        }

        FrameMsText = sample.FrameMs.ToString("F3", CultureInfo.InvariantCulture) + " ms";
        ContainersText = sample.Containers.ToString(CultureInfo.InvariantCulture);
        DrawCallsText = sample.DrawCalls.ToString(CultureInfo.InvariantCulture);
        TargetFpsText = sample.TargetFps.ToString("F1", CultureInfo.InvariantCulture) + " fps";
        StatusText = "最近一帧";
    }

    public void Clear() => Update(null);

    /// <summary>由 MainViewModel 在设置保存成功后调用；本轮先只保存值，数据层后续接入。</summary>
    public void SetWindowSeconds(int seconds)
    {
        _windowSeconds = PerfWindow.Normalize(seconds);
    }
}
