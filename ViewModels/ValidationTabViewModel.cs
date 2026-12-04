using System;
using System.Collections.ObjectModel;
using System.IO;

using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>
/// 校验页：完整校验（一次、整文件、严格）。
///
/// 【与错误页的分工】错误页是实时 tail；这里是按钮触发的一次性 Checker。
/// </summary>
public sealed class ValidationTabViewModel : ObservableObject
{
    private string _debugDirectory = string.Empty;
    private string _summary = "尚未运行完整校验。";

    public ValidationTabViewModel()
    {
        RunCommand = new RelayCommand(RunCheck);
    }

    public ObservableCollection<string> Issues { get; } = new();

    public RelayCommand RunCommand { get; }

    public string Summary
    {
        get => _summary;
        private set => Set(ref _summary, value);
    }

    public string DebugDirectory
    {
        get => _debugDirectory;
        set => Set(ref _debugDirectory, value);
    }

    public void RunCheck()
    {
        Issues.Clear();

        if (_debugDirectory.Length == 0 || !Directory.Exists(_debugDirectory))
        {
            Issues.Add($"[error] 目录不存在：{_debugDirectory}");
            Summary = "CHECK FAILED：目录不存在";
            return;
        }

        try
        {
            CheckResult result = Checker.Run(_debugDirectory);
            if (result.Fatal != null)
            {
                Issues.Add($"[error] {result.Fatal}");
                Summary = result.Fatal;
                return;
            }

            foreach (Issue issue in result.Issues)
            {
                string tag = issue.Severity == Severity.Error ? "error" : "warning";
                string where = issue.Line > 0 ? $"{issue.File}:{issue.Line}" : issue.File;
                Issues.Add($"[{tag}] {where}  {issue.Message}");
            }

            Summary = result.ErrorCount == 0
                ? $"CHECK OK —— 0 error，{result.WarningCount} warning"
                : $"CHECK FAILED —— {result.ErrorCount} error，{result.WarningCount} warning";
        }
        catch (Exception ex)
        {
            Issues.Add($"[error] {ex.Message}");
            Summary = "校验失败：" + ex.Message;
        }
    }
}
