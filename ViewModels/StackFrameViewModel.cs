using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.ViewModels;

/// <summary>错误页右侧调用栈的一帧。</summary>
public sealed class StackFrameViewModel
{
    public StackFrameViewModel(ErrorStackFrame frame)
    {
        File = frame.File;
        Line = frame.Line;
        Func = frame.Func;
        What = frame.What;
        Layer = frame.Layer;
        External = frame.External;
    }

    public string File { get; }
    public int? Line { get; }
    public string Func { get; }
    public string What { get; }
    public string Layer { get; }
    public bool External { get; }

    public bool IsProject => Layer == "project";

    public string Location => File.Length > 0
        ? (Line is { } n ? $"{File}:{n}" : File)
        : "[C]";

    public string LayerText => Layer switch
    {
        "project" => "项目",
        "waglib" => "WagLib",
        "lumi" => "Lumi",
        "nosa" => "Nosa",
        "external" => "外部",
        "engine" => "引擎",
        _ => Layer,
    };
}
