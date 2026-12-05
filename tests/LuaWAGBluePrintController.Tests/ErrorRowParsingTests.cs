using LuaWAGBluePrintController.Protocol;
using LuaWAGBluePrintController.ViewModels;

namespace LuaWAGBluePrintController.Tests;

public sealed class ErrorRowParsingTests
{
    [Fact]
    public void StackAndUserFrameAreParsed()
    {
        const string json =
            "{\"version\":1,\"session\":1,\"t\":1000,\"frame\":1,"
            + "\"level\":\"warn\",\"cls\":\"script_error\",\"where\":\"\","
            + "\"got\":\"\",\"want\":\"\",\"file\":\"Luminosa/WagLib/input.lua\","
            + "\"line\":59,\"code\":\"script.runtime_error\","
            + "\"hook\":\"on_frame_main\",\"phase\":\"frame\","
            + "\"source_line\":\"    error(string.format(fmt, ...), 3)\","
            + "\"user_file\":\"Luminosa/Project/main.lua\",\"user_line\":46,"
            + "\"user_source_line\":\"    input.bind(\\\"fire\\\", {})\","
            + "\"stack\":["
            + "{\"file\":\"Luminosa/WagLib/input.lua\",\"line\":59,\"func\":\"fail\",\"what\":\"Lua\",\"layer\":\"waglib\"},"
            + "{\"file\":\"Luminosa/Project/main.lua\",\"line\":46,\"func\":\"fn\",\"what\":\"Lua\",\"layer\":\"project\"}"
            + "],\"sentence\":\"input.bind 未知按键\"}";

        Assert.True(RowParser.TryError(json, out ErrorRow row));
        Assert.Equal("script.runtime_error", row.Code);
        Assert.Equal("on_frame_main", row.Hook);
        Assert.Equal(46, row.UserLine);
        Assert.Equal(2, row.Stack!.Count);
        Assert.Equal("project", row.Stack[1].Layer);

        var vm = new ErrorRowViewModel(row);

        Assert.Equal("Luminosa/Project/main.lua:46", vm.Location);
        Assert.Equal("Luminosa/WagLib/input.lua:59", vm.ActualLocation);
        Assert.True(vm.HasUserFrame);
        Assert.Equal(2, vm.Stack.Count);
        Assert.True(vm.Stack[1].IsProject);
    }

    [Fact]
    public void OldRowWithoutNewFieldsStillParses()
    {
        const string json =
            "{\"version\":1,\"session\":1,\"t\":1000,\"frame\":1,"
            + "\"level\":\"warn\",\"cls\":\"script_error\",\"where\":\"\","
            + "\"got\":\"\",\"want\":\"\",\"file\":null,\"line\":null,"
            + "\"sentence\":\"old\"}";

        Assert.True(RowParser.TryError(json, out ErrorRow row));
        Assert.Empty(row.Stack!);
        Assert.Equal("", row.Code);

        var vm = new ErrorRowViewModel(row);
        Assert.False(vm.HasUserFrame);
        Assert.False(vm.HasStack);
    }
}
