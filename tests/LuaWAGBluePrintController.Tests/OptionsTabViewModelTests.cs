using LuaWAGBluePrintController.ViewModels;

using Xunit;

namespace LuaWAGBluePrintController.Tests;

public sealed class OptionsTabViewModelTests
{
    [Fact]
    public void SelectingDarkSavesAndApplies()
    {
        AppTheme applied = AppTheme.Light;
        var vm = new OptionsTabViewModel(AppTheme.Light, theme =>
        {
            applied = theme;
            return true;
        });

        vm.IsDark = true;

        Assert.Equal(AppTheme.Dark, applied);
        Assert.True(vm.IsDark);
        Assert.False(vm.IsLight);
        Assert.Contains("深色", vm.StatusText);
    }

    [Fact]
    public void SaveFailureKeepsPreviousTheme()
    {
        var vm = new OptionsTabViewModel(AppTheme.Light, _ => false);
        vm.IsDark = true;

        Assert.True(vm.IsLight);
        Assert.Contains("失败", vm.StatusText);
    }
}
