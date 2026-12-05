using System;
using System.Windows;
using System.Windows.Controls;

using LuaWAGBluePrintController.ViewModels;

namespace LuaWAGBluePrintController.Views;

/// <summary>
/// 性能页壳：只负责把 PerformanceTabViewModel 的 ChartFrame 交给自绘控件。
/// 图表类型（FrameworkElement / DrawingContext）只留在这里和 PerformanceChart。
/// </summary>
public partial class PerformanceView : UserControl
{
    private PerformanceTabViewModel? _vm;

    public PerformanceView()
    {
        InitializeComponent();

        // DataContext 由 MainWindow 在对象初始化器里设置，可能晚于构造函数。
        DataContextChanged += OnDataContextChanged;
        Chart.SizeChanged += OnChartSizeChanged;
        Loaded += (_, _) => UpdateChart();
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        // 切换 DataContext 时先退订旧 VM，避免旧页继续往这里推帧。
        if (_vm != null)
        {
            _vm.ChartChanged -= OnChartChanged;
        }

        _vm = DataContext as PerformanceTabViewModel;
        if (_vm != null)
        {
            _vm.ChartChanged += OnChartChanged;
            Chart.NearestSampleProvider = _vm.FindNearest;
            SetChartColumns();
        }
        else
        {
            Chart.NearestSampleProvider = null;
        }

        UpdateChart();
    }

    private void OnChartChanged(object? sender, EventArgs e) => UpdateChart();

    private void OnChartSizeChanged(object sender, SizeChangedEventArgs e) => SetChartColumns();

    // Border 负责命中测试，图表控件只负责按控件坐标计算最近样本。
    private void OnChartMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        => Chart.UpdateHover(e.GetPosition(Chart));

    private void OnChartMouseLeave(object sender, System.Windows.Input.MouseEventArgs e)
        => Chart.ClearHover();

    /// <summary>
    /// 把控件宽度换算成抽稀列数。减去 Y 标签和左右边距；
    /// 实际绘图区在 PerformanceChart 内还会再精确一次，这里只决定采样密度。
    /// </summary>
    private void SetChartColumns()
    {
        if (_vm == null)
        {
            return;
        }

        double width = Chart.ActualWidth;
        if (width <= 0)
        {
            return;
        }

        _vm.SetChartColumns(Math.Max(1, (int)(width - 100)));
    }

    private void UpdateChart()
    {
        if (_vm != null)
        {
            Chart.AxisScale = _vm.AxisScale;
            Chart.Frame = _vm.ChartFrame;
        }
    }
}
