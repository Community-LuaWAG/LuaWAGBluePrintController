using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

using LuaWAGBluePrintController.Protocol;
using LuaWAGBluePrintController.ViewModels;

namespace LuaWAGBluePrintController.Views;

/// <summary>
/// 蓝图控制台自己的性能曲线（V3 §6.1 / §6.12）。
///
/// 【为什么自绘】当前只需要一条固定刻度、无缩放平移的 frame_ms 曲线；
///   通用图表库的 Scaler / Axis / ChartPoint / 贝塞尔路径都太重。
/// 【边界】只画 frame_ms 主曲线；容器数、绘制调用、声明目标仍在卡片里。
///   X 轴用真实 t；右边界 = 最后一条样本；Y 轴固定 0–133.3 ms。
/// </summary>
public sealed class PerformanceChart : FrameworkElement
{
    // 一格 = 1/240 s；32 格 = 133.3 ms。与 V3 §6.10 的固定刻度一致。
    private const double GridStepMs = 1000.0 / 240.0;
    private const int GridCount = 32;
    private const int MajorEvery = 4;
    private const double YMaxMs = GridStepMs * GridCount;
    private const double SqrtYMaxMs = 144.0;
    private const double SqrtRootMax = 12.0;
    private const double LogYMinMs = 0.01;
    private const double LogYMaxMs = 1000.0;
    private const double LogDecades = 5.0;
    private const double LabelFontSize = 10.0;
    private static readonly double[] SqrtTicks =
        { 0, 1, 4, 9, 16, 25, 36, 49, 64, 81, 100, 121, 144 };
    private static readonly double[] LogTicks =
        { 0.01, 0.1, 1, 10, 100, 1000 };

    // 颜色在每次绘制时从主题资源取；主题切换由 ThemeManager 触发重绘。
    private static Brush LabelBrush => ThemeManager.Brush("TextPrimaryBrush", Color.FromRgb(0x44, 0x44, 0x44));
    private static Pen MinorGridPen => ThemeManager.Pen("GridMinorBrush", Color.FromRgb(0xEE, 0xEE, 0xEE), 1);
    private static Pen MajorGridPen => ThemeManager.Pen("GridMajorBrush", Color.FromRgb(0xDD, 0xDD, 0xDD), 1);
    private static Pen AxisPen => ThemeManager.Pen("AxisBrush", Color.FromRgb(0xBB, 0xBB, 0xBB), 1);
    private static Pen CurvePen => ThemeManager.Pen("CurveBrush", Color.FromRgb(0x3A, 0x7D, 0xB8), 1);
    private static Pen HoverPen => MakeDashedPen(Color.FromRgb(0x88, 0x88, 0x88), 1);
    private static Pen TooltipBorderPen => ThemeManager.Pen("TooltipBorderBrush", Color.FromRgb(0xBB, 0xBB, 0xBB), 1);
    private static Brush TooltipBackground =>
        ThemeManager.Brush("TooltipBackgroundBrush", Color.FromArgb(245, 255, 255, 255));
    private static readonly Typeface LabelTypeface = new("Segoe UI");

    // 先给一个空帧，保证首帧 OnRender 不会因为 null 走特殊分支。
    private PerfChartFrame _frame = PerfChartFrame.Empty(PerfWindow.DefaultSeconds);
    private PerfYAxis _axisScale = PerfYAxis.Linear;

    // Tooltip 不直接读文件：由 PerformanceView 注入“按 t 找最近原始样本”的回调。
    private Func<long, PerfSample?>? _nearestSampleProvider;
    private long _hoverT;
    private PerfSample? _hoverSample;
    private bool _pointerInside;

    public PerformanceChart()
    {
        // 1 px 线在非整数坐标上会发虚；这两个开关让网格更干净。
        SnapsToDevicePixels = true;
        ClipToBounds = true;
        MinHeight = 300;
        ThemeManager.ThemeChanged += (_, _) => InvalidateVisual();
    }

    /// <summary>
    /// 按时间找最近原始样本；由 PerformanceView 注入，避免图表控件直接依赖 ViewModel。
    /// </summary>
    public Func<long, PerfSample?>? NearestSampleProvider
    {
        get => _nearestSampleProvider;
        set
        {
            _nearestSampleProvider = value;
            ClearHover();
        }
    }

    /// <summary>线性或根号纵轴；切换只改变 Y 映射与刻度，不改曲线数据。</summary>
    public PerfYAxis AxisScale
    {
        get => _axisScale;
        set
        {
            if (_axisScale == value)
            {
                return;
            }
            _axisScale = value;
            InvalidateVisual();
        }
    }

    /// <summary>由 PerformanceView 在 ChartChanged 时设置；数组已由 VM 抽稀。</summary>
    public PerfChartFrame Frame
    {
        get => _frame;
        set
        {
            PerfChartFrame next = value ?? PerfChartFrame.Empty(PerfWindow.DefaultSeconds);
            bool windowChanged = next.WindowSeconds != _frame.WindowSeconds;
            _frame = next;

            if (windowChanged)
            {
                // 窗口变了，旧鼠标位置对应的 t 已经没有意义；先收掉 Tooltip，
                // 下一次 MouseMove 再按新窗口重新定位。
                ClearHover();
            }
            else if (_pointerInside && _nearestSampleProvider is not null)
            {
                // 同一窗口内数据刷新：保留悬停位置，只重新解析最近样本。
                _hoverSample = _nearestSampleProvider(_hoverT);
            }

            InvalidateVisual();
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        // 放在 Grid 的 * 行里时，父级会给有限尺寸；无穷尺寸只可能出现在
        // 未约束的测量阶段，这里给一个最小可用尺寸，避免 0×0。
        double width = double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width;
        double height = double.IsInfinity(availableSize.Height) ? 300 : availableSize.Height;
        return new Size(width, height);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);

        double width = ActualWidth;
        double height = ActualHeight;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        double pixelsPerDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        Rect plot = GetPlotRect(pixelsPerDip);
        if (plot.Width <= 0 || plot.Height <= 0)
        {
            return;
        }

        // 先铺白底，再按“网格 → 坐标轴 → 曲线”的顺序画；曲线最后，保证压住网格。
        dc.DrawRectangle(ThemeManager.Brush("SurfaceBrush", Colors.White), null,
                         new Rect(0, 0, width, height));
        DrawYAxis(dc, plot, pixelsPerDip);
        DrawXAxis(dc, plot, pixelsPerDip);
        DrawCurve(dc, plot);
        DrawHover(dc, plot, pixelsPerDip);
    }

    // 整个控件都参与命中测试；否则白色绘图区可能收不到 MouseMove。
    protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters)
    {
        return new PointHitTestResult(this, hitTestParameters.HitPoint);
    }

    protected override void OnMouseMove(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseMove(e);
        UpdateHover(e.GetPosition(this));
    }

    /// <summary>
    /// 供外层 Border 调用：Border 的白色背景保证鼠标一定能命中；
    /// 不依赖自定义 FrameworkElement 的命中测试。
    /// </summary>
    public void UpdateHover(Point pointer)
    {
        if (!_frame.HasData || _nearestSampleProvider is null)
        {
            return;
        }

        Rect plot = GetPlotRect(VisualTreeHelper.GetDpi(this).PixelsPerDip);
        if (!plot.Contains(pointer))
        {
            ClearHover();
            return;
        }

        long windowMs = Math.Max(1, _frame.WindowSeconds) * 1000L;
        long startT = _frame.LatestT - windowMs;
        double ratio = (pointer.X - plot.Left) / plot.Width;
        _hoverT = startT + (long)(ratio * windowMs);

        PerfSample? sample = _nearestSampleProvider(_hoverT);
        if (sample is null)
        {
            ClearHover();
            return;
        }

        bool changed = !_pointerInside || _hoverSample?.T != sample.T;
        _pointerInside = true;
        _hoverSample = sample;

        // 只在“最近样本变了”时重绘；鼠标在同一列里移动不重复画整张图。
        if (changed)
        {
            InvalidateVisual();
        }
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        ClearHover();
    }

    public void ClearHover()
    {
        if (!_pointerInside && _hoverSample is null)
        {
            return;
        }

        _pointerInside = false;
        _hoverSample = null;
        _hoverT = 0;
        InvalidateVisual();
    }

    /// <summary>
    /// 计算绘图区：左侧留给 Y 标签，底部留给 X 时间标签。
    /// 不引入通用布局引擎，只量当前 9 个 Y 主标签的最大宽度。
    /// </summary>
    private Rect GetPlotRect(double pixelsPerDip)
    {
        double maxLabelWidth = 0;
        if (_axisScale == PerfYAxis.Log)
        {
            foreach (double ms in LogTicks)
            {
                FormattedText text = MakeText(FormatLogLabel(ms), pixelsPerDip);
                if (text.Width > maxLabelWidth)
                {
                    maxLabelWidth = text.Width;
                }
            }
        }
        else if (_axisScale == PerfYAxis.Sqrt)
        {
            foreach (double ms in SqrtTicks)
            {
                FormattedText text = MakeText(FormatYLabel(ms), pixelsPerDip);
                if (text.Width > maxLabelWidth)
                {
                    maxLabelWidth = text.Width;
                }
            }
        }
        else
        {
            for (int grid = 0; grid <= GridCount; grid += MajorEvery)
            {
                FormattedText text = MakeText(FormatYLabel(grid), pixelsPerDip);
                if (text.Width > maxLabelWidth)
                {
                    maxLabelWidth = text.Width;
                }
            }
        }

        double left = Math.Max(84, maxLabelWidth + 14);
        double right = 10;
        double top = 8;
        double bottom = 24;

        return new Rect(
            left,
            top,
            Math.Max(0, ActualWidth - left - right),
            Math.Max(0, ActualHeight - top - bottom));
    }

    private void DrawYAxis(DrawingContext dc, Rect plot, double pixelsPerDip)
    {
        if (_axisScale == PerfYAxis.Log)
        {
            // 每个数量级等高；≤0.01 ms 压平到 0.01。
            foreach (double ms in LogTicks)
            {
                double y = MapY(ms, plot, PerfYAxis.Log);
                dc.DrawLine(MajorGridPen, new Point(plot.Left, y), new Point(plot.Right, y));
                FormattedText text = MakeText(FormatLogLabel(ms), pixelsPerDip);
                dc.DrawText(
                    text,
                    new Point(plot.Left - 6 - text.Width, y - text.Height / 2));
            }
        }
        else if (_axisScale == PerfYAxis.Sqrt)
        {
            // 平方毫秒刻度：屏幕等距，标签是真实 ms。
            foreach (double ms in SqrtTicks)
            {
                double y = MapY(ms, plot, PerfYAxis.Sqrt);
                dc.DrawLine(MajorGridPen, new Point(plot.Left, y), new Point(plot.Right, y));
                FormattedText text = MakeText(FormatYLabel(ms), pixelsPerDip);
                dc.DrawText(
                    text,
                    new Point(plot.Left - 6 - text.Width, y - text.Height / 2));
            }
        }
        else
        {
            // grid = 0 在底部，grid = 32 在顶部；Y 轴天然是屏幕坐标的反向。
            for (int grid = 0; grid <= GridCount; grid++)
            {
                double y = plot.Bottom - grid / (double)GridCount * plot.Height;
                Pen pen = grid % MajorEvery == 0 ? MajorGridPen : MinorGridPen;
                dc.DrawLine(pen, new Point(plot.Left, y), new Point(plot.Right, y));

                // 每 4 格一个主标签；次网格仍然每 1 格一条。
                if (grid % MajorEvery != 0)
                {
                    continue;
                }

                FormattedText text = MakeText(FormatYLabel(grid), pixelsPerDip);
                dc.DrawText(
                    text,
                    new Point(plot.Left - 6 - text.Width, y - text.Height / 2));
            }
        }

        // 只画左侧竖轴和底部横轴；上/右边框由外部 Border 提供。
        dc.DrawLine(AxisPen, new Point(plot.Left, plot.Top), new Point(plot.Left, plot.Bottom));
        dc.DrawLine(AxisPen, new Point(plot.Left, plot.Bottom), new Point(plot.Right, plot.Bottom));
    }

    private void DrawXAxis(DrawingContext dc, Rect plot, double pixelsPerDip)
    {
        PerfChartFrame frame = _frame;
        if (!frame.HasData)
        {
            return;
        }

        // 右边界固定为最后一条样本，不跟墙钟走；引擎停止时曲线冻结。
        int windowSeconds = Math.Max(1, frame.WindowSeconds);
        long windowMs = windowSeconds * 1000L;
        long startT = frame.LatestT - windowMs;
        long stepMs = XStepSeconds(windowSeconds) * 1000L;

        // 从整秒边界起画，避免标签落在 16:40:03 这种随机偏移上。
        long first = startT >= 0
            ? (startT + stepMs - 1) / stepMs * stepMs
            : startT;

        int count = 0;
        for (long tick = first; tick <= frame.LatestT && count < 100; tick += stepMs, count++)
        {
            double x = MapX(tick, plot, startT, windowMs);
            dc.DrawLine(MinorGridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            dc.DrawLine(AxisPen, new Point(x, plot.Bottom), new Point(x, plot.Bottom + 3));

            FormattedText text = MakeText(
                DateTimeOffset.FromUnixTimeMilliseconds(tick)
                    .LocalDateTime
                    .ToString("HH:mm:ss", CultureInfo.InvariantCulture),
                pixelsPerDip);

            // 首尾标签超出绘图区时直接不画，而不是压到边框上。
            double labelX = x - text.Width / 2;
            if (labelX < plot.Left || labelX + text.Width > plot.Right)
            {
                continue;
            }

            dc.DrawText(text, new Point(labelX, plot.Bottom + 5));
        }
    }

    private void DrawCurve(DrawingContext dc, Rect plot)
    {
        PerfChartFrame frame = _frame;
        if (!frame.HasData)
        {
            FormattedText empty = MakeText("（无 perf 数据）", VisualTreeHelper.GetDpi(this).PixelsPerDip);
            dc.DrawText(
                empty,
                new Point(
                    plot.Left + (plot.Width - empty.Width) / 2,
                    plot.Top + (plot.Height - empty.Height) / 2));
            return;
        }

        int windowSeconds = Math.Max(1, frame.WindowSeconds);
        long windowMs = windowSeconds * 1000L;
        long startT = frame.LatestT - windowMs;

        // 先映射成一组 Point，再一次性生成 StreamGeometry；
        // 不要为每个点创建 Line/Rectangle 控件。
        var points = new Point[frame.T.Length];
        for (int i = 0; i < points.Length; i++)
        {
            points[i] = new Point(
                MapX(frame.T[i], plot, startT, windowMs),
                MapY(frame.FrameMs[i], plot, _axisScale));
        }

        var geometry = new StreamGeometry();
        using (StreamGeometryContext context = geometry.Open())
        {
            context.BeginFigure(points[0], false, false);
            for (int i = 1; i < points.Length; i++)
            {
                context.LineTo(points[i], true, false);
            }
        }
        geometry.Freeze();

        // 只裁剪曲线，不裁剪坐标轴；超出 0–133.3 的尖峰不会画到标签区。
        dc.PushClip(new RectangleGeometry(plot));
        dc.DrawGeometry(null, CurvePen, geometry);
        dc.Pop();
    }

    /// <summary>
    /// 悬停层：一条竖向参考线 + 靠近鼠标的读数框。
    /// 不把圆点钉在折线上：折线是 min/max 抽稀后的包络，原始样本不一定落在线上。
    /// </summary>
    private void DrawHover(DrawingContext dc, Rect plot, double pixelsPerDip)
    {
        if (!_pointerInside || _hoverSample is not { } sample || !_frame.HasData)
        {
            return;
        }

        int windowSeconds = Math.Max(1, _frame.WindowSeconds);
        long windowMs = windowSeconds * 1000L;
        long startT = _frame.LatestT - windowMs;

        double x = MapX(sample.T, plot, startT, windowMs);
        if (x < plot.Left || x > plot.Right)
        {
            return;
        }

        dc.DrawLine(HoverPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
        DrawTooltip(dc, plot, x, sample, pixelsPerDip);
    }

    private void DrawTooltip(
        DrawingContext dc,
        Rect plot,
        double anchorX,
        PerfSample sample,
        double pixelsPerDip)
    {
        string time = DateTimeOffset.FromUnixTimeMilliseconds(sample.T)
            .LocalDateTime
            .ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

        string[] lines =
        {
            time,
            string.Format(CultureInfo.InvariantCulture, "{0:F3} ms", sample.FrameMs),
            "容器 " + sample.Containers.ToString(CultureInfo.InvariantCulture),
            "绘制调用 " + sample.DrawCalls.ToString(CultureInfo.InvariantCulture),
            string.Format(CultureInfo.InvariantCulture, "声明目标 {0:F1} fps", sample.TargetFps),
        };

        var texts = new FormattedText[lines.Length];
        double contentWidth = 0;
        double contentHeight = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            texts[i] = MakeText(lines[i], pixelsPerDip);
            contentWidth = Math.Max(contentWidth, texts[i].Width);
            contentHeight += texts[i].Height;
        }

        const double Padding = 6;
        const double LineGap = 2;

        // 以控件边界为准，不只信 plot：窗口缩放/DPI 下 plot 可能比可视区域更宽。
        double maxRight = Math.Min(plot.Right, ActualWidth - 2);
        double maxBottom = Math.Min(plot.Bottom, ActualHeight - 2);
        double boxWidth = Math.Min(
            Math.Max(1, maxRight - plot.Left - 4),
            contentWidth + Padding * 2);
        double boxHeight = contentHeight + LineGap * (texts.Length - 1) + Padding * 2;

        // 默认放在参考线右侧；右边放不下就翻到左侧，最后再钳进控件。
        double boxX = anchorX + 10;
        if (boxX + boxWidth > maxRight)
        {
            boxX = anchorX - boxWidth - 10;
        }
        boxX = Math.Max(plot.Left + 2, Math.Min(boxX, maxRight - boxWidth));
        boxX = Math.Max(2, boxX);

        // 正常高度下固定在绘图区上方；窗口极矮时向上/下钳住，避免读数框出界。
        double boxY = plot.Top + 8;
        boxY = Math.Max(2, Math.Min(boxY, maxBottom - boxHeight - 2));

        dc.DrawRoundedRectangle(
            TooltipBackground,
            TooltipBorderPen,
            new Rect(boxX, boxY, boxWidth, boxHeight),
            3,
            3);

        double textY = boxY + Padding;
        foreach (FormattedText text in texts)
        {
            dc.DrawText(text, new Point(boxX + Padding, textY));
            textY += text.Height + LineGap;
        }
    }

    /// <summary>时间 t（Unix 毫秒）→ 绘图区 X。窗口右边界 = latestT。</summary>
    private static double MapX(long t, Rect plot, long startT, long windowMs)
    {
        return plot.Left + (t - startT) / (double)windowMs * plot.Width;
    }

    /// <summary>
    /// frame_ms → 绘图区 Y；0 在底部，Y 轴向上增长。
    /// 曲线上下各留 1 px：0 ms 的线正好压在坐标轴/边框上时会被盖住，
    /// 这不是数据问题，而是 1 px 线宽与边界重叠的渲染问题。
    /// 负值在协议里非法（§4.4），这里仍钳到 0，避免画到绘图区外。
    /// </summary>
    private static double MapY(double frameMs, Rect plot, PerfYAxis axis)
    {
        double usableHeight = Math.Max(1, plot.Height - 2);
        if (axis == PerfYAxis.Log)
        {
            double clamped = Math.Clamp(frameMs, LogYMinMs, LogYMaxMs);
            double ratio = (Math.Log10(clamped) - Math.Log10(LogYMinMs)) / LogDecades;
            return plot.Bottom - 1 - ratio * usableHeight;
        }

        if (axis == PerfYAxis.Sqrt)
        {
            double clamped = Math.Clamp(frameMs, 0, SqrtYMaxMs);
            double root = Math.Sqrt(clamped) / SqrtRootMax;
            return plot.Bottom - 1 - root * usableHeight;
        }

        double linear = Math.Clamp(frameMs, 0, YMaxMs);
        return plot.Bottom - 1 - linear / YMaxMs * usableHeight;
    }

    private static double MapY(double frameMs, Rect plot)
        => MapY(frameMs, plot, PerfYAxis.Linear);

    /// <summary>Y 主标签同时显示毫秒与格数，例如 “16.7 ms / 4格”。</summary>
    private static string FormatYLabel(int grid)
    {
        double ms = grid * GridStepMs;
        return string.Format(
            CultureInfo.InvariantCulture,
            "{0:F1} ms / {1}格",
            ms,
            grid);
    }

    /// <summary>根号轴标签：真实毫秒，不显示 sqrt 中间值。</summary>
    private static string FormatYLabel(double ms)
    {
        return ms == Math.Floor(ms)
            ? string.Format(CultureInfo.InvariantCulture, "{0:F0} ms", ms)
            : string.Format(CultureInfo.InvariantCulture, "{0:F1} ms", ms);
    }

    /// <summary>对数轴标签：0.01 / 0.1 / 1 / 10 / 100 / 1000。</summary>
    private static string FormatLogLabel(double ms)
    {
        if (ms < 0.1)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:F2} ms", ms);
        }
        if (ms < 1)
        {
            return string.Format(CultureInfo.InvariantCulture, "{0:F1} ms", ms);
        }
        return string.Format(CultureInfo.InvariantCulture, "{0:F0} ms", ms);
    }

    private FormattedText MakeText(string text, double pixelsPerDip)
    {
        // WPF 文本必须显式带上 DPI 缩放，否则 125% 缩放下标签会偏大/偏小。
        return new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            LabelTypeface,
            LabelFontSize,
            LabelBrush,
            pixelsPerDip);
    }

    /// <summary>X 主轴步长：窗口越大，标签越稀；四档之外回退到 5 秒。</summary>
    private static int XStepSeconds(int windowSeconds) => windowSeconds switch
    {
        15 => 3,
        30 => 5,
        60 => 10,
        120 => 20,
        _ => 5,
    };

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
