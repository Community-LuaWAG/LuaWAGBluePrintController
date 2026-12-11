using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;

using LuaWAGBluePrintController.ViewModels;

using Microsoft.Win32;

namespace LuaWAGBluePrintController.Views;

/// <summary>
/// 主窗口壳：全局上下文 + 左侧导航 + 内容区 + 状态栏。
///
/// 【标签切换不重建】每个 View 在构造时各建一次，保存在字典里；
///   导航只换 ContentControl.Content，不 new View、不重建 ViewModel。
/// 【隐藏页继续采样】DispatcherTimer 始终跑；所有子 VM 都收到数据，
///   只是不在可视化树里的页不渲染。
/// </summary>
public partial class MainWindow : Window
{
    private readonly AppSettings _settings;
    private readonly MainViewModel _vm;
    private readonly DispatcherTimer _timer;
    private readonly Dictionary<string, UserControl> _tabs = new();
    private bool _viewsReady;
    private Process? _engineProcess;
    private DispatcherTimer? _debugWaitTimer;
    private DateTime _launchStartedUtc;
    private DateTime _debugWaitDeadline;
    private CloseEngineWindow? _closeEngineWindow;
    private bool _engineClosing;

    public MainWindow()
    {
        _settings = AppSettings.Load();
        ThemeManager.Apply(_settings.Theme);
        _vm = new MainViewModel(_settings, TryApplyTheme);

        InitializeComponent();

        DataContext = _vm;

        _tabs["Error"] = new ErrorView { DataContext = _vm.ErrorTab };
        _tabs["Validation"] = new ValidationView { DataContext = _vm.ValidationTab };
        _tabs["Container"] = new ContainerView { DataContext = _vm.ContainerTab };
        _tabs["Performance"] = new PerformanceView { DataContext = _vm.PerformanceTab };
        _tabs["Lighting"] = new LightingView { DataContext = _vm.LightingTab };
        _tabs["Reload"] = new ReloadView { DataContext = _vm.ReloadTab };
        var nodeView = new NodeView { DataContext = _vm.NodeTab };
        nodeView.InspectorPicked += path =>
        {
            _settings.InspectorPath = path;
            _settings.TrySave();
        };
        _tabs["Node"] = nodeView;
        _tabs["Settings"] = new SettingsView { DataContext = _vm.OptionsTab };
        _viewsReady = true;

        TabContent.Content = _tabs["Error"];
        NavError.IsChecked = true;

        _timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(MainViewModel.PollIntervalMs),
        };
        _timer.Tick += (_, _) => Poll();

        ThemeManager.ThemeChanged += (_, _) => ApplyWindowTheme();

        if (!string.IsNullOrWhiteSpace(_settings.InspectorPath))
        {
            _vm.NodeTab.SetInspector(_settings.InspectorPath);
        }

        if (!string.IsNullOrWhiteSpace(_settings.EnginePath) &&
            System.IO.File.Exists(_settings.EnginePath))
        {
            Attach(_settings.EnginePath);
        }
        else if (!string.IsNullOrWhiteSpace(_settings.EnginePath))
        {
            // §3.2.5：路径失效 ⇒ 提示 + 保留原值，不静默清空
            EngineBox.Text = _settings.EnginePath;
            _vm.SetStatus("引擎位置已失效，请重新选择。");
        }

        RefreshLaunchState();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyWindowTheme();
    }

    private void ApplyWindowTheme()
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

    private bool TryApplyTheme(AppTheme theme)
    {
        if (!_settings.TrySaveTheme(theme))
        {
            return false;
        }

        ThemeManager.Apply(theme);
        return true;
    }

    private void OnNavChecked(object sender, RoutedEventArgs e)
    {
        if (!_viewsReady || sender is not RadioButton { Tag: string key })
        {
            return;
        }
        if (_tabs.TryGetValue(key, out UserControl? view))
        {
            TabContent.Content = view;
        }
    }

    private void OnTopmostChanged(object sender, RoutedEventArgs e)
    {
        Topmost = TopmostBox.IsChecked == true;
    }

    private void OnPickExe(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择 LuaWAG 引擎",
            Filter = "LuaWAG.exe|LuaWAG.exe|可执行文件|*.exe",
            CheckFileExists = true,
        };
        if (!string.IsNullOrWhiteSpace(_settings.EnginePath))
        {
            string? dir = System.IO.Path.GetDirectoryName(_settings.EnginePath);
            if (!string.IsNullOrEmpty(dir) && System.IO.Directory.Exists(dir))
            {
                dialog.InitialDirectory = dir;
            }
        }
        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        _settings.EnginePath = dialog.FileName;
        if (!_settings.TrySave())
        {
            // §3.2.6：不静默换位置
            _vm.SetStatus("（设置保存失败：控制台目录不可写。本次仍然可用。）");
        }
        Attach(dialog.FileName);
    }

    private void OnStartEngine(object sender, RoutedEventArgs e)
    {
        if (_engineProcess != null && !_engineProcess.HasExited)
        {
            ShowCloseEngineConfirmation();
            return;
        }

        var enginePath = _settings.EnginePath;
        if (string.IsNullOrWhiteSpace(enginePath) || !File.Exists(enginePath))
        {
            _vm.SetStatus("请先选择一个存在的引擎 exe。");
            RefreshLaunchState();
            return;
        }

        if (EngineLauncher.IsRunning(enginePath))
        {
            _vm.SetStatus("已有同路径引擎在运行；不会启动第二个。");
            RefreshLaunchState();
            return;
        }

        try
        {
            _launchStartedUtc = DateTime.UtcNow;
            _engineClosing = false;
            _engineProcess = EngineLauncher.Start(enginePath, AppContext.BaseDirectory);
            _engineProcess.Exited += OnEngineExited;

            Attach(enginePath);
            _vm.SetStatus("引擎已启动（调试模式），等待 debug 写入…");
            StartDebugWait();
            RefreshLaunchState();
        }
        catch (Exception ex)
        {
            _engineProcess = null;
            _vm.SetStatus("启动引擎失败：" + ex.Message);
            RefreshLaunchState();
        }
    }

    private void ShowCloseEngineConfirmation()
    {
        if (_engineProcess == null || _engineProcess.HasExited)
        {
            RefreshLaunchState();
            return;
        }

        if (_closeEngineWindow != null)
        {
            _closeEngineWindow.Activate();
            return;
        }

        var window = new CloseEngineWindow(_settings.EnginePath)
        {
            Owner = this,
        };
        window.Confirmed += (_, _) => CloseOwnedEngine();
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_closeEngineWindow, window))
            {
                _closeEngineWindow = null;
            }
        };
        _closeEngineWindow = window;
        window.Show();
    }

    private async void CloseOwnedEngine()
    {
        Process? process = _engineProcess;
        if (process == null || process.HasExited)
        {
            RefreshLaunchState();
            return;
        }

        _engineClosing = true;
        RefreshLaunchState();
        string? error;
        try
        {
            error = await Task.Run(() =>
                EngineLauncher.Close(process, TimeSpan.FromSeconds(3)));
        }
        catch (Exception ex)
        {
            error = ex.Message;
        }

        if (error != null)
        {
            _engineClosing = false;
            _vm.SetStatus("关闭引擎失败：" + error);
            RefreshLaunchState();
        }
    }

    private void StartDebugWait()
    {
        _debugWaitTimer?.Stop();
        _debugWaitDeadline = DateTime.UtcNow.AddSeconds(10);
        _debugWaitTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(200),
        };
        _debugWaitTimer.Tick += (_, _) => CheckDebugReady();
        _debugWaitTimer.Start();
    }

    private void CheckDebugReady()
    {
        if (_engineProcess == null || _engineProcess.HasExited)
        {
            _debugWaitTimer?.Stop();
            _vm.SetStatus("引擎已退出。");
            RefreshLaunchState();
            return;
        }

        string? engineDir = Path.GetDirectoryName(_settings.EnginePath);
        string sessionPath = Path.Combine(engineDir ?? string.Empty, "debug", "session.json");
        try
        {
            if (File.Exists(sessionPath) &&
                File.GetLastWriteTimeUtc(sessionPath) >= _launchStartedUtc.AddSeconds(-2))
            {
                _debugWaitTimer?.Stop();
                _vm.SetStatus("引擎已连接，debug 数据已就绪。");
                RefreshLaunchState();
                return;
            }
        }
        catch
        {
            // 文件尚不可读时继续等待。
        }

        if (DateTime.UtcNow >= _debugWaitDeadline)
        {
            _debugWaitTimer?.Stop();
            _vm.SetStatus("引擎已启动，但未检测到 debug/session.json；请检查目录可写与 --diagnostics。");
            RefreshLaunchState();
        }
    }

    private void OnEngineExited(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_engineProcess == null) return;
            if (sender is Process exited && !ReferenceEquals(exited, _engineProcess)) return;
            _debugWaitTimer?.Stop();
            try
            {
                _engineProcess.Dispose();
            }
            catch
            {
                // 进程已退出时 Dispose 失败不影响状态。
            }
            _engineProcess = null;
            _engineClosing = false;
            _closeEngineWindow?.Close();
            _closeEngineWindow = null;
            _vm.SetStatus("引擎已退出。");
            RefreshLaunchState();
        }));
    }

    private void RefreshLaunchState()
    {
        string path = _settings.EnginePath;
        bool exists = !string.IsNullOrWhiteSpace(path) && File.Exists(path);
        bool ownRunning = _engineProcess != null && !_engineProcess.HasExited;
        bool externalRunning = exists && !ownRunning && EngineLauncher.IsRunning(path);

        if (ownRunning)
        {
            StartEngineButton.Content = _engineClosing ? "正在关闭…" : "关闭引擎";
            StartEngineButton.IsEnabled = !_engineClosing;
            StartEngineButton.ToolTip = "关闭由本控制台启动的引擎；会先请求正常退出。";
            return;
        }

        StartEngineButton.Content = "启动引擎";
        StartEngineButton.IsEnabled = exists && !externalRunning;
        StartEngineButton.ToolTip = externalRunning
            ? "检测到同路径引擎已在运行；请先关闭它。"
            : "以调试模式启动：\n--diagnostics\n--control=<控制台目录>\n--no-focus-pause";
    }

    /// <summary>挂接一个引擎 exe：只从这里来（§3.2.1：不收目录）。</summary>
    private void Attach(string enginePath)
    {
        EngineBox.Text = enginePath;
        _vm.Attach(enginePath);
        _timer.Start();
        RefreshLaunchState();
    }

    private void Poll()
    {
        try
        {
            _vm.Poll();
        }
        catch (Exception)
        {
            // 原型机不因为一次读失败就退出；下一次轮询会再试。
        }
    }
}
