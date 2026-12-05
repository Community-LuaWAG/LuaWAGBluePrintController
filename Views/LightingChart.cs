using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

using LuaWAGBluePrintController.Protocol;
using LuaWAGBluePrintController.ViewModels;

namespace LuaWAGBluePrintController.Views;

/// <summary>
/// 光照预算利用率时间轴：固定 30 秒、三条归一化曲线、100% 预算线。
/// 自绘，不引入图表库。
/// </summary>
public sealed class LightingChart : FrameworkElement
{
    private const double YMax = 2.0;
    private const double LabelFontSize = 10.0;

    private static Brush LabelBrush => ThemeManager.Brush("TextSecondaryBrush", Color.FromRgb(0x55, 0x55, 0x55));
    private static Pen GridPen => ThemeManager.Pen("GridMinorBrush", Color.FromRgb(0xEE, 0xEE, 0xEE), 1);
    private static Pen AxisPen => ThemeManager.Pen("AxisBrush", Color.FromRgb(0xBB, 0xBB, 0xBB), 1);
    private static Pen BudgetPen => MakeDashedPen(Color.FromRgb(0xC6, 0x28, 0x28), 1);
    private static Pen HoverPen => MakeDashedPen(Color.FromRgb(0x88, 0x88, 0x88), 1);
    private static readonly Typeface Face = new("Segoe UI");
    private static Brush LightBrush => ThemeManager.Brush("LightSeriesBrush", Color.FromRgb(0x2E, 0x6D, 0xB4));
    private static Brush CommitBrush => ThemeManager.Brush("CommitSeriesBrush", Color.FromRgb(0xE0, 0x7A, 0x1F));
    private static Brush FillBrush => ThemeManager.Brush("FillSeriesBrush", Color.FromRgb(0x7B, 0x3F, 0xA8));
    private static Brush TooltipBg => ThemeManager.Brush("TooltipBackgroundBrush", Color.FromArgb(245, 255, 255, 255));
    private static Pen TooltipPen => ThemeManager.Pen("TooltipBorderBrush", Color.FromRgb(0xBB, 0xBB, 0xBB), 1);

    private LightChartFrame _frame = LightChartFrame.Empty();
    private Func<long, PerfSample?>? _nearest;
    private bool _inside;
    private long _hoverT;
    private PerfSample? _hoverSample;

    public LightingChart()
    {
        SnapsToDevicePixels = true;
        ClipToBounds = true;
        MinHeight = 180;
        ThemeManager.ThemeChanged += (_, _) => InvalidateVisual();
    }

    public LightChartFrame Frame
    {
        get => _frame;
        set
        {
            _frame = value ?? LightChartFrame.Empty();
            InvalidateVisual();
        }
    }

    public Func<long, PerfSample?>? NearestSampleProvider
    {
        get => _nearest;
        set
        {
            _nearest = value;
            ClearHover();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? 500 : availableSize.Width;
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

        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Rect plot = GetPlotRect(dip);
        if (plot.Width <= 0 || plot.Height <= 0)
        {
            return;
        }

        dc.DrawRectangle(ThemeManager.Brush("SurfaceBrush", Colors.White), null,
                         new Rect(0, 0, w, h));
        DrawGrid(dc, plot, dip);
        if (!_frame.HasData)
        {
            DrawCenteredText(dc, "（没有光照数据）", plot, dip, 12);
            return;
        }

        DrawSeries(dc, plot, _frame.LightUse, LightBrush);
        DrawSeries(dc, plot, _frame.CommitUse, CommitBrush);
        DrawSeries(dc, plot, _frame.FillUse, FillBrush);
        DrawLegend(dc, plot, dip);
        DrawHover(dc, plot, dip);
    }

    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
        => new PointHitTestResult(this, hitTestParameters.HitPoint);

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UpdateHover(e.GetPosition(this));
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        ClearHover();
    }

    public void UpdateHover(Point p)
    {
        if (!_frame.HasData || _nearest is null)
        {
            return;
        }

        Rect plot = GetPlotRect(VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (!plot.Contains(p))
        {
            ClearHover();
            return;
        }

        long windowMs = Math.Max(1, _frame.WindowSeconds) * 1000L;
        long start = _frame.LatestT - windowMs;
        double ratio = (p.X - plot.Left) / plot.Width;
        _hoverT = start + (long)(ratio * windowMs);
        PerfSample? sample = _nearest(_hoverT);
        if (sample is null)
        {
            ClearHover();
            return;
        }

        _inside = true;
        _hoverSample = sample;
        InvalidateVisual();
    }

    public void ClearHover()
    {
        if (!_inside && _hoverSample is null)
        {
            return;
        }
        _inside = false;
        _hoverSample = null;
        _hoverT = 0;
        InvalidateVisual();
    }

    private void DrawGrid(DrawingContext dc, Rect plot, double dip)
    {
        for (int i = 0; i <= 4; i++)
        {
            double y = plot.Top + plot.Height * i / 4.0;
            dc.DrawLine(i == 2 ? BudgetPen : GridPen,
                new Point(plot.Left, y), new Point(plot.Right, y));
            string label = ((4 - i) * 50).ToString(CultureInfo.InvariantCulture) + "%";
            FormattedText ft = Text(label, dip);
            dc.DrawText(ft, new Point(plot.Left - ft.Width - 6, y - ft.Height / 2));
        }

        for (int i = 0; i <= 6; i++)
        {
            double x = plot.Left + plot.Width * i / 6.0;
            dc.DrawLine(GridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            string label = i == 6 ? "现在" : $"-{30 - i * 5}s";
            FormattedText ft = Text(label, dip);
            dc.DrawText(ft, new Point(x - ft.Width / 2, plot.Bottom + 4));
        }

        dc.DrawLine(AxisPen, new Point(plot.Left, plot.Bottom),
            new Point(plot.Right, plot.Bottom));
        dc.DrawLine(AxisPen, new Point(plot.Left, plot.Top),
            new Point(plot.Left, plot.Bottom));
    }

    private void DrawSeries(DrawingContext dc, Rect plot, double[] values, Brush brush)
    {
        var geometry = new StreamGeometry();
        using (StreamGeometryContext ctx = geometry.Open())
        {
            bool started = false;
            for (int i = 0; i < _frame.T.Length; i++)
            {
                double x = plot.Left + (i / (double)Math.Max(1, _frame.T.Length - 1)) * plot.Width;
                double y = plot.Bottom - Math.Min(values[i], YMax) / YMax * plot.Height;
                if (!started)
                {
                    ctx.BeginFigure(new Point(x, y), false, false);
                    started = true;
                }
                else
                {
                    ctx.LineTo(new Point(x, y), true, false);
                }
            }
        }
        geometry.Freeze();
        dc.DrawGeometry(null, new Pen(brush, 1.4), geometry);
    }

    private void DrawLegend(DrawingContext dc, Rect plot, double dip)
    {
        FormattedText a = Text("光源", dip);
        FormattedText b = Text("合成", dip);
        FormattedText c = Text("填充", dip);
        double x = plot.Left + 8;
        double y = plot.Top + 6;
        dc.DrawRectangle(LightBrush, null, new Rect(x, y + 3, 14, 3));
        dc.DrawText(a, new Point(x + 18, y));
        x += 58;
        dc.DrawRectangle(CommitBrush, null, new Rect(x, y + 3, 14, 3));
        dc.DrawText(b, new Point(x + 18, y));
        x += 58;
        dc.DrawRectangle(FillBrush, null, new Rect(x, y + 3, 14, 3));
        dc.DrawText(c, new Point(x + 18, y));
    }

    private void DrawHover(DrawingContext dc, Rect plot, double dip)
    {
        if (!_inside || _hoverSample is not { } sample)
        {
            return;
        }

        long windowMs = Math.Max(1, _frame.WindowSeconds) * 1000L;
        long start = _frame.LatestT - windowMs;
        double ratio = (sample.T - start) / (double)windowMs;
        double x = plot.Left + Math.Clamp(ratio, 0, 1) * plot.Width;
        dc.DrawLine(HoverPen, new Point(x, plot.Top), new Point(x, plot.Bottom));

        string text = string.Format(CultureInfo.InvariantCulture,
            "-{0:F1}s\n光源 {1} / 256\n合成 {2} / 8\n填充 {3:F2}× / 32×",
            (sample.T - start) / 1000.0,
            sample.LightLights ?? 0,
            sample.LightCommits ?? 0,
            sample.LightFillRatio ?? 0.0);
        FormattedText ft = Text(text, dip);
        double bw = ft.Width + 16;
        double bh = ft.Height + 12;
        double bx = Math.Min(x + 8, plot.Right - bw);
        double by = plot.Top + 8;
        dc.DrawRoundedRectangle(TooltipBg, TooltipPen,
            new Rect(bx, by, bw, bh), 3, 3);
        dc.DrawText(ft, new Point(bx + 8, by + 6));
    }

    private Rect GetPlotRect(double dip)
    {
        FormattedText longest = Text("200%", dip);
        double left = Math.Max(42, longest.Width + 12);
        return new Rect(left, 22, Math.Max(0, ActualWidth - left - 10),
            Math.Max(0, ActualHeight - 22 - 26));
    }

    private static FormattedText Text(string value, double dip) =>
        new(value, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Face, LabelFontSize, LabelBrush, dip);

    private static void DrawCenteredText(DrawingContext dc, string text, Rect plot,
                                         double dip, double size)
    {
        FormattedText ft = new(text, CultureInfo.CurrentCulture,
            FlowDirection.LeftToRight, Face, size, LabelBrush, dip);
        dc.DrawText(ft, new Point(plot.Left + (plot.Width - ft.Width) / 2,
            plot.Top + (plot.Height - ft.Height) / 2));
    }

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

    private static Pen MakeDashedPen(Color color, double thickness)
    {
        var pen = new Pen(MakeBrush(color), thickness)
        {
            DashStyle = new DashStyle(new double[] { 4, 3 }, 0),
        };
        pen.Freeze();
        return pen;
    }
}
