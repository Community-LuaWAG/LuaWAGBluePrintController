using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>校验页的一条问题；保留结构，不拍平成字符串。</summary>
public sealed class IssueRowViewModel
{
    public IssueRowViewModel(Issue issue)
    {
        Severity = issue.Severity;
        File = issue.File;
        Line = issue.Line;
        Message = issue.Message;
    }

    public Severity Severity { get; }
    public string File { get; }
    public int Line { get; }
    public string Message { get; }

    public bool IsError => Severity == Severity.Error;

    public string SeverityText => IsError ? "error" : "warning";

    public string Location => Line > 0 ? $"{File}:{Line}" : File;
}
