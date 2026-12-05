using System.Globalization;
using System.Windows.Media;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>逐灯表格的一行；只包装已有快照字段，不伪造状态。</summary>
public sealed class LightRowViewModel
{
    public LightRowViewModel(LightEntry entry, int index)
    {
        Entry = entry;
        Index = index;
    }

    public LightEntry Entry { get; }
    public int Index { get; }
    public string IndexText => (Index + 1).ToString(CultureInfo.InvariantCulture);
    public string Kind => Entry.Kind;
    public string Layer => Entry.Layer.ToString(CultureInfo.InvariantCulture);
    public string Reach => Entry.Reach;
    public string PositionText =>
        string.Format(CultureInfo.InvariantCulture, "{0:F0}, {1:F0}", Entry.X, Entry.Y);
    public string RadiusText =>
        string.Format(CultureInfo.InvariantCulture, "{0:F0}", Entry.Radius);
    public string WidthText =>
        string.Format(CultureInfo.InvariantCulture, "{0:F0}", Entry.Width);
    public string IntensityText =>
        string.Format(CultureInfo.InvariantCulture, "{0:F2}", Entry.Intensity);
    public string DepthText => Entry.Depth.ToString(CultureInfo.InvariantCulture);
    public string ColorText => $"0x{Entry.Color:X8}";

    public Brush ColorBrush
    {
        get
        {
            var brush = new SolidColorBrush(Color.FromArgb(
                (byte)((Entry.Color >> 24) & 0xFF),
                (byte)((Entry.Color >> 16) & 0xFF),
                (byte)((Entry.Color >> 8) & 0xFF),
                (byte)(Entry.Color & 0xFF)));
            brush.Freeze();
            return brush;
        }
    }
    public string AngleText => string.Format(CultureInfo.InvariantCulture, "{0:F1}°", Entry.Angle);
    public string SpreadText => string.Format(CultureInfo.InvariantCulture, "{0:F1}°", Entry.Spread);
    public string SoftnessText => string.Format(CultureInfo.InvariantCulture, "{0:F2}", Entry.Softness);
    public string FalloffText => string.Format(CultureInfo.InvariantCulture, "{0:F2}", Entry.Falloff);
}
