using LuaWAGBluePrintController.Protocol;
using LuaWAGBluePrintController.ViewModels;

namespace LuaWAGBluePrintController.Tests;

public sealed class PoolRowViewModelTests
{
    [Fact]
    public void WarningUsesEngineCeilingAt80Percent()
    {
        var row = new PoolRowViewModel(new PoolSnapshot("bullets", 32767, 0));

        Assert.Equal(26214, row.WarningAt);
        Assert.False(row.IsWarning);
        Assert.False(row.IsFull);

        row.Update(new PoolSnapshot("bullets", 32767, 26213));
        Assert.False(row.IsWarning);

        row.Update(new PoolSnapshot("bullets", 32767, 26214));
        Assert.True(row.IsWarning);
        Assert.False(row.IsFull);
        Assert.Equal("预警", row.StatusText);
        Assert.Equal("80.0%", row.UsageText);

        row.Update(new PoolSnapshot("bullets", 32767, 32767));
        Assert.True(row.IsFull);
        Assert.False(row.IsWarning);
        Assert.Equal("满", row.StatusText);
    }

    [Fact]
    public void PeakIsObservationMaximumAndNeverDecreases()
    {
        var row = new PoolRowViewModel(new PoolSnapshot("bullets", 32767, 100));

        row.Update(new PoolSnapshot("bullets", 32767, 300));
        row.Update(new PoolSnapshot("bullets", 32767, 50));

        Assert.Equal(50, row.Active);
        Assert.Equal(300, row.PeakActive);
        Assert.Equal("0.9%", row.PeakText);
    }

    [Fact]
    public void EmptyPoolIsNormalButMarkedEmpty()
    {
        var row = new PoolRowViewModel(new PoolSnapshot("empty", 32767, 0));

        Assert.True(row.IsEmpty);
        Assert.False(row.IsWarning);
        Assert.False(row.IsFull);
        Assert.Equal("正常", row.StatusText);
        Assert.Equal("0 / 32767", row.ActiveCapacityText);
    }
}
