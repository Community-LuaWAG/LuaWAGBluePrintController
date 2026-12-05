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
    public void ExposureBandsAndLightSnapshotAreParsed()
    {
        const string json =
            "{\"version\":1,\"session\":1,\"t\":1000,\"frame\":10,"
            + "\"target_fps\":60.0,\"containers\":2,\"draw_calls\":3,"
            + "\"frame_ms\":1.5,\"light_lights\":4,\"light_occluders\":1,"
            + "\"light_commits\":1,\"light_fill_ratio\":0.293,"
            + "\"light_exposure\":1.0,\"light_bands\":1,"
            + "\"lights\":[{\"kind\":\"point\",\"x\":1.5,\"y\":2.5,"
            + "\"radius\":220,\"width\":0,\"color\":4286628095,"
            + "\"intensity\":1.2,\"layer\":0,\"reach\":\"below\","
            + "\"depth\":0,\"angle\":0,\"spread\":0,"
            + "\"softness\":2,\"falloff\":1}],"
            + "\"lights_truncated\":true}";

        Assert.True(RowParser.TryPerf(json, out PerfSample sample));
        Assert.Equal(1.0, sample.LightExposure);
        Assert.Equal(1, sample.LightBands);
        Assert.True(sample.LightsTruncated);
        LightEntry entry = Assert.Single(sample.Lights!);
        Assert.Equal("point", entry.Kind);
        Assert.Equal(220, entry.Radius);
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
