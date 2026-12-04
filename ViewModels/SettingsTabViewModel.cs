using System;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 设置页：只负责“待保存值”和保存动作。
///
/// 【边界】V3 §13.7.4：
///   · 不直接读 perf_log.jsonl；
///   · 不直接碰 PerformanceTab；
///   · 不直接读 settings.json —— 初始值和保存动作由 MainViewModel 注入。
/// </summary>
public sealed class SettingsTabViewModel : ObservableObject
{
    private readonly Func<int, bool> _save;
    private int _savedWindow;
    private int _pendingWindow;
    private string _statusText = string.Empty;

    public SettingsTabViewModel(int savedWindow, Func<int, bool> save)
    {
        _savedWindow = PerfWindow.Normalize(savedWindow);
        _pendingWindow = _savedWindow;
        _save = save;
        SaveCommand = new RelayCommand(Save, () => HasPendingChanges);
    }

    public RelayCommand SaveCommand { get; }

    public bool Is15
    {
        get => _pendingWindow == 15;
        set { if (value) SelectWindow(15); }
    }

    public bool Is30
    {
        get => _pendingWindow == 30;
        set { if (value) SelectWindow(30); }
    }

    public bool Is60
    {
        get => _pendingWindow == 60;
        set { if (value) SelectWindow(60); }
    }

    public bool Is120
    {
        get => _pendingWindow == 120;
        set { if (value) SelectWindow(120); }
    }

    public bool HasPendingChanges => _pendingWindow != _savedWindow;

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    private void SelectWindow(int seconds)
    {
        if (!PerfWindow.IsValid(seconds) || _pendingWindow == seconds)
        {
            return;
        }

        _pendingWindow = seconds;
        OnPropertyChanged(nameof(Is15));
        OnPropertyChanged(nameof(Is30));
        OnPropertyChanged(nameof(Is60));
        OnPropertyChanged(nameof(Is120));
        OnPropertyChanged(nameof(HasPendingChanges));
        StatusText = "有未保存的修改";
        SaveCommand.RaiseCanExecuteChanged();
    }

    private void Save()
    {
        if (!HasPendingChanges)
        {
            return;
        }

        if (!_save(_pendingWindow))
        {
            StatusText = "保存失败：控制台目录不可写，或 settings.json 损坏。";
            return;
        }

        _savedWindow = _pendingWindow;
        StatusText = $"已保存：{_savedWindow} 秒";
        OnPropertyChanged(nameof(HasPendingChanges));
        SaveCommand.RaiseCanExecuteChanged();
    }
}
