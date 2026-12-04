using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

using LuaWAGBluePrintController.ViewModels;

using Microsoft.Win32;

namespace LuaWAGBluePrintController.Views;

public partial class NodeView : UserControl
{
    public event Action<string>? InspectorPicked;

    public NodeView() => InitializeComponent();

    private void OnPickInspector(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择结点检查器",
            Filter = "LuminosaGraphNodeInspector.exe|LuminosaGraphNodeInspector.exe|可执行文件|*.exe",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        if (DataContext is NodeTabViewModel vm)
        {
            vm.SetInspector(dialog.FileName);
        }
        InspectorPicked?.Invoke(dialog.FileName);
    }

    private void OnListDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is NodeTabViewModel vm && vm.JumpCommand.CanExecute(null))
        {
            vm.JumpCommand.Execute(null);
        }
    }
}
