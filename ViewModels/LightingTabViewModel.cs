using System.Globalization;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 光照页：消费 perf_log 的四项统计 + 曝光/带/逐灯快照。
///
/// 【数据边界】逐灯快照来自 perf_log 的约 1 Hz 可选数组；本页只显示条数，
///   不展开逐灯列表。
/// 【刷新】Append 只收样本，Refresh 每轮轮询只刷新一次 UI（与性能页同节奏）。
/// </summary>
public sealed class LightingTabViewModel : ObservableObject
{
    private PerfSample? _latest;
    private int? _lastLightCount;
    private bool _lastLightsTruncated;
    private string _statusText = "（无 perf 数据）";
    private string _lightsText = "—";
    private string _occludersText = "—";
    private string _commitsText = "—";
    private string _budgetText = "—";
    private string _exposureText = "—";
    private string _bandsText = "—";
    private string _lightDataText = "—";
    private string _fillText = "—";
    private bool _isOverBudget;

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string LightsText { get => _lightsText; private set => Set(ref _lightsText, value); }
    public string OccludersText { get => _occludersText; private set => Set(ref _occludersText, value); }
    public string CommitsText { get => _commitsText; private set => Set(ref _commitsText, value); }
    public string BudgetText { get => _budgetText; private set => Set(ref _budgetText, value); }
    public string ExposureText { get => _exposureText; private set => Set(ref _exposureText, value); }
    public string BandsText { get => _bandsText; private set => Set(ref _bandsText, value); }
    public string LightDataText { get => _lightDataText; private set => Set(ref _lightDataText, value); }
    public string FillText { get => _fillText; private set => Set(ref _fillText, value); }
    public bool IsOverBudget { get => _isOverBudget; private set => Set(ref _isOverBudget, value); }

    /// <summary>MainViewModel 每读到一条当前会话的 perf 就调用；不做 UI 通知。</summary>
    public void Append(PerfSample sample)
    {
        _latest = sample;
        if (sample.Lights is { } lights)
        {
            _lastLightCount = lights.Count;
            _lastLightsTruncated = sample.LightsTruncated;
        }
    }

    /// <summary>每轮轮询结束时调用一次。</summary>
    public void Refresh()
    {
        if (_latest is not { } sample)
        {
            ClearValues("（无 perf 数据）");
            return;
        }

        if (!sample.HasLightData)
        {
            ClearValues("当前引擎未导出光照字段。");
            return;
        }

        int lights = sample.LightLights!.Value;
        int occluders = sample.LightOccluders!.Value;
        int commits = sample.LightCommits!.Value;
        double fill = sample.LightFillRatio!.Value;

        StatusText = "perf_log 最近一帧";
        LightsText = lights.ToString(CultureInfo.InvariantCulture);
        OccludersText = occluders.ToString(CultureInfo.InvariantCulture);
        CommitsText = commits.ToString(CultureInfo.InvariantCulture);
        ExposureText = sample.LightExposure is { } exposure
            ? exposure.ToString("F2", CultureInfo.InvariantCulture)
            : "—";
        BandsText = sample.LightBands is { } bands
            ? bands.ToString(CultureInfo.InvariantCulture)
            : "—";
        LightDataText = _lastLightCount is { } count
            ? count.ToString(CultureInfo.InvariantCulture) + (_lastLightsTruncated ? "+ 条" : " 条")
            : "—";
        FillText = fill.ToString("F2", CultureInfo.InvariantCulture) + "×";

        int over = 0;
        if (lights > 256) over++;
        if (commits > 8) over++;
        if (fill > 32.0) over++;

        IsOverBudget = over > 0;
        BudgetText = over == 0 ? "正常" : $"超 {over} 项";
    }

    public void Clear()
    {
        _latest = null;
        _lastLightCount = null;
        _lastLightsTruncated = false;
        ClearValues("（无 perf 数据）");
    }

    private void ClearValues(string status)
    {
        StatusText = status;
        LightsText = "—";
        OccludersText = "—";
        CommitsText = "—";
        BudgetText = "—";
        ExposureText = "—";
        BandsText = "—";
        LightDataText = "—";
        FillText = "—";
        IsOverBudget = false;
    }
}
