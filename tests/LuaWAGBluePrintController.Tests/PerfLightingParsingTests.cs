using LuaWAGBluePrintController.Protocol;

namespace LuaWAGBluePrintController.Tests;

public sealed class PerfLightingParsingTests
{
    [Fact]
    public void LightFieldsAreParsed()
    {
        const string json =
            "{\"version\":1,\"session\":1,\"t\":1000,\"frame\":10,"
            + "\"target_fps\":60.0,\"containers\":2,\"draw_calls\":3,"
            + "\"frame_ms\":1.5,\"light_lights\":12,\"light_occluders\":8,"
            + "\"light_commits\":3,\"light_fill_ratio\":0.42}";

        Assert.True(RowParser.TryPerf(json, out PerfSample sample));
        Assert.True(sample.HasLightData);
        Assert.Equal(12, sample.LightLights);
        Assert.Equal(8, sample.LightOccluders);
        Assert.Equal(3, sample.LightCommits);
        Assert.Equal(0.42, sample.LightFillRatio);
    }

    [Fact]
    public void OldPerfRowWithoutLightFieldsStillParses()
    {
        const string json =
            "{\"version\":1,\"session\":1,\"t\":1000,\"frame\":10,"
            + "\"target_fps\":60.0,\"containers\":2,\"draw_calls\":3,"
            + "\"frame_ms\":1.5}";

        Assert.True(RowParser.TryPerf(json, out PerfSample sample));
        Assert.False(sample.HasLightData);
        Assert.Null(sample.LightLights);
    }
}
