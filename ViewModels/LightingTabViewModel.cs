using System.Globalization;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 光照页：只消费 perf_log 已有的四项光照字段。
///
/// 【数据边界】不伪造曝光 / 带 / 逐灯数据；这些仍待导出。
/// 【刷新】Append 只收样本，Refresh 每轮轮询只刷新一次 UI（与性能页同节奏）。
/// </summary>
public sealed class LightingTabViewModel : ObservableObject
{
    private PerfSample? _latest;
    private string _statusText = "（无 perf 数据）";
    private string _lightsText = "—";
    private string _occludersText = "—";
    private string _commitsText = "—";
    private string _budgetText = "—";
    private string _footnoteText = "光图填充率：—";
    private bool _isOverBudget;

    public string StatusText { get => _statusText; private set => Set(ref _statusText, value); }
    public string LightsText { get => _lightsText; private set => Set(ref _lightsText, value); }
    public string OccludersText { get => _occludersText; private set => Set(ref _occludersText, value); }
    public string CommitsText { get => _commitsText; private set => Set(ref _commitsText, value); }
    public string BudgetText { get => _budgetText; private set => Set(ref _budgetText, value); }
    public string FootnoteText { get => _footnoteText; private set => Set(ref _footnoteText, value); }
    public bool IsOverBudget { get => _isOverBudget; private set => Set(ref _isOverBudget, value); }

    /// <summary>MainViewModel 每读到一条当前会话的 perf 就调用；不做 UI 通知。</summary>
    public void Append(PerfSample sample)
    {
        _latest = sample;
    }

    /// <summary>每轮轮询结束时调用一次。</summary>
    public void Refresh()
    {
        if (_latest is not { } sample)
        {
            StatusText = "（无 perf 数据）";
            LightsText = "—";
            OccludersText = "—";
            CommitsText = "—";
            BudgetText = "—";
            FootnoteText = "光图填充率：—";
            IsOverBudget = false;
            return;
        }

        if (!sample.HasLightData)
        {
            StatusText = "当前引擎未导出光照字段。";
            LightsText = "—";
            OccludersText = "—";
            CommitsText = "—";
            BudgetText = "—";
            FootnoteText = "光图填充率：—　·　曝光、带、逐灯数据尚未导出";
            IsOverBudget = false;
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

        int over = 0;
        if (lights > 256) over++;
        if (commits > 8) over++;
        if (fill > 32.0) over++;

        IsOverBudget = over > 0;
        BudgetText = over == 0 ? "正常" : $"超 {over} 项";
        FootnoteText = string.Format(
            CultureInfo.InvariantCulture,
            "光图填充率：{0:F2}× / 32×　·　曝光、带、逐灯数据尚未导出",
            fill);
    }

    public void Clear()
    {
        _latest = null;
        Refresh();
    }
}
