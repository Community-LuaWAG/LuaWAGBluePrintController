namespace LuaWAGBluePrintController.ViewModels;

/// <summary>校验页的文件行数汇总。</summary>
public sealed class FileRowViewModel
{
    public FileRowViewModel(string name, int lines, bool exists, bool emptyIsNormal = false)
    {
        Name = name;
        Lines = lines;
        StatusText = lines > 0
            ? "正常"
            : emptyIsNormal
                ? "正常（无错误）"
                : exists ? "空文件" : "缺失";
    }

    public string Name { get; }
    public int Lines { get; }
    public string LinesText => Lines.ToString(System.Globalization.CultureInfo.InvariantCulture);
    public string StatusText { get; }
}
