using System;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 选项页：只放全局偏好。主题切换即时保存并应用。
/// </summary>
public sealed class OptionsTabViewModel : ObservableObject
{
    private readonly Func<AppTheme, bool> _apply;
    private AppTheme _current;
    private string _statusText = string.Empty;

    public OptionsTabViewModel(AppTheme initial, Func<AppTheme, bool> apply)
    {
        _current = initial;
        _apply = apply;
    }

    public bool IsLight
    {
        get => _current == AppTheme.Light;
        set { if (value) Select(AppTheme.Light); }
    }

    public bool IsDark
    {
        get => _current == AppTheme.Dark;
        set { if (value) Select(AppTheme.Dark); }
    }

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    private void Select(AppTheme theme)
    {
        if (_current == theme)
        {
            return;
        }

        if (!_apply(theme))
        {
            StatusText = "主题保存失败：控制台目录不可写，或 settings.json 损坏。";
            return;
        }

        _current = theme;
        OnPropertyChanged(nameof(IsLight));
        OnPropertyChanged(nameof(IsDark));
        StatusText = theme == AppTheme.Dark ? "已切换为深色" : "已切换为浅色";
    }
}
