using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace LuaWAGBluePrintController.Views;

/// <summary>
/// 运行时主题切换：只替换一个合并字典，其他资源保持不动。
/// 自定义 DrawingContext 控件通过 ThemeChanged 重绘。
/// </summary>
public static class ThemeManager
{
    public static AppTheme Current { get; private set; } = AppTheme.Light;

    public static event EventHandler? ThemeChanged;

    public static void Apply(AppTheme theme)
    {
        Application? app = Application.Current;
        if (app is null)
        {
            Current = theme;
            return;
        }

        string name = theme == AppTheme.Dark ? "DarkTheme.xaml" : "LightTheme.xaml";
        var next = new ResourceDictionary
        {
            Source = new Uri($"pack://application:,,,/Views/Themes/{name}", UriKind.Absolute),
        };

        var old = app.Resources.MergedDictionaries
            .FirstOrDefault(d => d.Source?.OriginalString.Contains("Views/Themes/") == true);
        if (old is not null)
        {
            int index = app.Resources.MergedDictionaries.IndexOf(old);
            app.Resources.MergedDictionaries[index] = next;
        }
        else
        {
            app.Resources.MergedDictionaries.Add(next);
        }

        Current = theme;
        ThemeChanged?.Invoke(null, EventArgs.Empty);
    }

    public static Brush Brush(string key, Color fallback)
    {
        if (Application.Current?.TryFindResource(key) is Brush brush)
        {
            return brush;
        }

        var solid = new SolidColorBrush(fallback);
        solid.Freeze();
        return solid;
    }

    public static Pen Pen(string key, Color fallback, double thickness)
    {
        var pen = new Pen(Brush(key, fallback), thickness);
        pen.Freeze();
        return pen;
    }
}
