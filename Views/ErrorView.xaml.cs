using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace LuaWAGBluePrintController.Views;

public partial class ErrorView : UserControl
{
    public ErrorView() => InitializeComponent();

    private void PaneSplitter_DragDelta(object sender, DragDeltaEventArgs e)
    {
        double total = LeftPaneColumn.ActualWidth + RightPaneColumn.ActualWidth;
        if (total <= 0)
        {
            return;
        }

        double left = LeftPaneColumn.ActualWidth + e.HorizontalChange;
        left = Math.Max(LeftPaneColumn.MinWidth, left);
        left = Math.Min(total - RightPaneColumn.MinWidth, left);

        LeftPaneColumn.Width = new GridLength(left, GridUnitType.Pixel);
        RightPaneColumn.Width = new GridLength(total - left, GridUnitType.Pixel);
    }
}
