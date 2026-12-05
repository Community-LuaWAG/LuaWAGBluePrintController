namespace LuaWAGBluePrintController.ViewModels;

/// <summary>从逐帧样本推导出的一次光照预算区间。</summary>
public sealed record LightEventViewModel(
    string TimeText,
    string Type,
    string DurationText,
    string PeakText);
