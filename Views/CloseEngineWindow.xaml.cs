using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace LuaWAGBluePrintController.Views;

/// <summary>
/// 关闭引擎的二次确认。非模态：主窗口仍可操作（但关闭期间按钮会被禁用）。
/// </summary>
public partial class CloseEngineWindow : Window
{
    public event EventHandler? Confirmed;

    public CloseEngineWindow(string enginePath)
    {
        InitializeComponent();
        EnginePathText.Text = enginePath;
        Loaded += (_, _) => CancelButton.Focus();
        ThemeManager.ThemeChanged += OnThemeChanged;
        Closed += (_, _) => ThemeManager.ThemeChanged -= OnThemeChanged;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyTitleBarTheme();
    }

    private void OnThemeChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(ApplyTitleBarTheme));
            return;
        }
        ApplyTitleBarTheme();
    }

    private void ApplyTitleBarTheme()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        int dark = ThemeManager.Current == AppTheme.Dark ? 1 : 0;
        if (DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int)) != 0)
        {
            // Windows 10 的旧属性号。
            _ = DwmSetWindowAttribute(handle, 19, ref dark, sizeof(int));
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd, int attribute, ref int value, int size);

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        Close();
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        Confirmed?.Invoke(this, EventArgs.Empty);
        Close();
    }
}
