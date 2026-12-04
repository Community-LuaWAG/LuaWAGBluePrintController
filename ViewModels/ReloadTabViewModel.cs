using System;
using System.IO;
using System.Text;
using System.Text.Json;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 热重载页：只负责注入 `reload scripts` 命令、读取 `reload_status.json`。
///
/// 【边界】按钮不直接调用引擎；重载、预检、提交、回滚全部归引擎。
/// 【命令目录】默认是引擎 exe 同级的 `debug/`。
///   引擎必须用 `--control=<这个目录>` 启动，否则命令文件不会被消费。
/// </summary>
public sealed class ReloadTabViewModel : ObservableObject
{
    private string _debugDirectory = string.Empty;
    private string _commandPath = string.Empty;
    private string _statusPath = string.Empty;

    private string _phaseText = "idle";
    private string _statusText = "选择一个引擎 exe。";
    private string _messageText = string.Empty;
    private string _errorsText = string.Empty;
    private string _controlDirectoryText = string.Empty;
    private bool _busy;

    public ReloadTabViewModel()
    {
        ReloadCommand = new RelayCommand(WriteReloadCommand, () => CanReload);
    }

    public RelayCommand ReloadCommand { get; }

    public string PhaseText
    {
        get => _phaseText;
        private set => Set(ref _phaseText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    public string MessageText
    {
        get => _messageText;
        private set => Set(ref _messageText, value);
    }

    public string ErrorsText
    {
        get => _errorsText;
        private set => Set(ref _errorsText, value);
    }

    public string ControlDirectoryText
    {
        get => _controlDirectoryText;
        private set => Set(ref _controlDirectoryText, value);
    }

    public bool CanReload => !_busy && !string.IsNullOrEmpty(_commandPath);

    public bool CanRestart => false;

    /// <summary>挂接一个引擎 exe 的 debug 目录。</summary>
    public void Attach(string debugDirectory)
    {
        _debugDirectory = debugDirectory;
        _commandPath = Path.Combine(debugDirectory, "command.txt");
        _statusPath = Path.Combine(debugDirectory, "reload_status.json");
        _controlDirectoryText = debugDirectory;
        _busy = false;

        PhaseText = "idle";
        StatusText = "已挂接。先以 --control=<引擎 debug 目录> 启动引擎，再点“重载脚本”。";
        MessageText = string.Empty;
        ErrorsText = string.Empty;
        NotifyAll();
        ReloadCommand.RaiseCanExecuteChanged();
    }

    /// <summary>每轮轮询读取一次状态文件。</summary>
    public void Poll()
    {
        if (string.IsNullOrEmpty(_statusPath))
        {
            return;
        }

        try
        {
            if (!File.Exists(_statusPath))
            {
                return;
            }

            using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(_statusPath));
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            string phase = GetString(root, "phase", "unknown");
            string message = GetString(root, "message", string.Empty);
            bool oldUsable = GetBool(root, "old_state_usable", true);

            PhaseText = phase;
            MessageText = message;

            var errors = new StringBuilder();
            if (root.TryGetProperty("errors", out JsonElement arr) &&
                arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement e in arr.EnumerateArray())
                {
                    if (e.ValueKind != JsonValueKind.Object)
                    {
                        continue;
                    }
                    string path = GetString(e, "path", "?");
                    string error = GetString(e, "message", "?");
                    errors.Append(path).Append("：").Append(error).AppendLine();
                }
            }
            ErrorsText = errors.ToString();

            _busy = phase is "preflight" or "committing";
            string usable = oldUsable ? "旧状态仍在" : "旧状态不可用";
            StatusText = string.IsNullOrEmpty(message)
                ? $"阶段 {phase}　{usable}"
                : $"{message}　{usable}";
            ReloadCommand.RaiseCanExecuteChanged();
        }
        catch (Exception)
        {
            // 状态文件可能正在原子替换/半写；下一轮再读。
        }
    }

    private void WriteReloadCommand()
    {
        if (!CanReload)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_debugDirectory);
            // 引擎 control 使用 UTF-8 行读取；无 BOM 最稳。
            File.AppendAllText(_commandPath, "reload scripts\n",
                               new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            _busy = true;
            PhaseText = "请求中";
            MessageText = string.Empty;
            ErrorsText = string.Empty;
            StatusText = "已写入命令；等待引擎 preflight。";
            ReloadCommand.RaiseCanExecuteChanged();
        }
        catch (Exception ex)
        {
            StatusText = "命令写入失败：" + ex.Message;
        }
    }

    private static string GetString(JsonElement obj, string name, string fallback)
    {
        return obj.TryGetProperty(name, out JsonElement value) &&
               value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? fallback
            : fallback;
    }

    private static bool GetBool(JsonElement obj, string name, bool fallback)
    {
        return obj.TryGetProperty(name, out JsonElement value) &&
               (value.ValueKind == JsonValueKind.True ||
                value.ValueKind == JsonValueKind.False)
            ? value.GetBoolean()
            : fallback;
    }
}
