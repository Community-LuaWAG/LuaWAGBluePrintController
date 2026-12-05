using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.Views;

/// <summary>
/// 最近 1 Hz 逐灯快照：按快照 min/max 自动缩放，只表达相对分布。
/// </summary>
public sealed class LightSnapshotView : FrameworkElement
{
    private static Brush LabelBrush => ThemeManager.Brush("TextMutedBrush", Color.FromRgb(0x66, 0x66, 0x66));
    private static Pen GridPen => ThemeManager.Pen("GridMinorBrush", Color.FromRgb(0xEE, 0xEE, 0xEE), 1);
    private static Pen AxisPen => ThemeManager.Pen("BorderBrush", Color.FromRgb(0xDD, 0xDD, 0xDD), 1);
    private static readonly Typeface Face = new("Segoe UI");
    private IReadOnlyList<LightEntry> _lights = Array.Empty<LightEntry>();
    private LightEntry? _selectedLight;

    public LightSnapshotView()
    {
        SnapsToDevicePixels = true;
        ClipToBounds = true;
        MinHeight = 180;
        ThemeManager.ThemeChanged += (_, _) => InvalidateVisual();
    }

    public IReadOnlyList<LightEntry> Lights
    {
        get => _lights;
        set
        {
            _lights = value ?? Array.Empty<LightEntry>();
            InvalidateVisual();
        }
    }

    public LightEntry? SelectedLight
    {
        get => _selectedLight;
        set
        {
            _selectedLight = value;
            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width;
        double height = double.IsInfinity(availableSize.Height) ? 240 : availableSize.Height;
        return new Size(width, height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        double w = ActualWidth;
        double h = ActualHeight;
        if (w <= 0 || h <= 0)
        {
            return;
        }

        dc.DrawRectangle(ThemeManager.Brush("SurfaceBrush", Colors.White), null,
                         new Rect(0, 0, w, h));
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (_lights.Count == 0)
        {
            FormattedText empty = Text("等待逐灯快照", dip, 12);
            dc.DrawText(empty, new Point((w - empty.Width) / 2, (h - empty.Height) / 2));
            return;
        }

        Rect plot = new(12, 24, Math.Max(1, w - 24), Math.Max(1, h - 36));
        DrawGrid(dc, plot);

        double minX = double.MaxValue, maxX = double.MinValue;
        double minY = double.MaxValue, maxY = double.MinValue;
        foreach (LightEntry light in _lights)
        {
            minX = Math.Min(minX, light.X);
            maxX = Math.Max(maxX, light.X);
            minY = Math.Min(minY, light.Y);
            maxY = Math.Max(maxY, light.Y);
        }

        double rangeX = Math.Max(1.0, maxX - minX);
        double rangeY = Math.Max(1.0, maxY - minY);
        double scale = Math.Min(plot.Width / rangeX, plot.Height / rangeY) * 0.82;
        double cx = (minX + maxX) / 2.0;
        double cy = (minY + maxY) / 2.0;
        Point Map(double x, double y) => new(
            plot.Left + plot.Width / 2.0 + (x - cx) * scale,
            plot.Top + plot.Height / 2.0 - (y - cy) * scale);

        foreach (LightEntry light in _lights)
        {
            Point p = Map(light.X, light.Y);
            double radius = Math.Max(3.0, Math.Max(light.Radius, light.Width) * 0.5 * scale);
            Color color = Color.FromArgb(80,
                (byte)((light.Color >> 16) & 0xFF),
                (byte)((light.Color >> 8) & 0xFF),
                (byte)(light.Color & 0xFF));
            var fill = new SolidColorBrush(color);
            fill.Freeze();
            var border = new SolidColorBrush(Color.FromRgb(
                (byte)((light.Color >> 16) & 0xFF),
                (byte)((light.Color >> 8) & 0xFF),
                (byte)(light.Color & 0xFF)));
            border.Freeze();
            dc.DrawEllipse(fill, new Pen(border, 1), p, radius, radius);
            if (ReferenceEquals(light, _selectedLight))
            {
                dc.DrawEllipse(null,
                    new Pen(ThemeManager.Brush("WarningBrush", Colors.DarkOrange), 2.5),
                    p, radius + 3, radius + 3);
            }
        }

        FormattedText count = Text($"{_lights.Count} 盏", dip, 12);
        dc.DrawText(count, new Point(12, 4));
        FormattedText note = Text("自动缩放", dip, 10);
        dc.DrawText(note, new Point(w - note.Width - 12, h - note.Height - 6));
    }

    private static void DrawGrid(DrawingContext dc, Rect plot)
    {
        for (int i = 0; i <= 4; i++)
        {
            double x = plot.Left + plot.Width * i / 4.0;
            dc.DrawLine(GridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
        }
        for (int i = 0; i <= 4; i++)
        {
            double y = plot.Top + plot.Height * i / 4.0;
            dc.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
        }
        dc.DrawLine(AxisPen, new Point(plot.Left + plot.Width / 2, plot.Top),
            new Point(plot.Left + plot.Width / 2, plot.Bottom));
        dc.DrawLine(AxisPen, new Point(plot.Left, plot.Top + plot.Height / 2),
            new Point(plot.Right, plot.Top + plot.Height / 2));
    }

    private static FormattedText Text(string value, double dip, double size) =>
        new(value, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Face, size, LabelBrush, dip);

    private static Brush MakeBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen MakePen(Color color, double thickness)
    {
        var pen = new Pen(MakeBrush(color), thickness);
        pen.Freeze();
        return pen;
    }
}
