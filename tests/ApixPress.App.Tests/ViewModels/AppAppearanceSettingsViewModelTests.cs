using ApixPress.App.Models.DTOs;
using ApixPress.App.ViewModels;

namespace ApixPress.App.Tests.ViewModels;

public sealed class AppAppearanceSettingsViewModelTests
{
    [Fact]
    public void SwitchingSkin_UsesDefaultAccentAndPreservesSelection()
    {
        var saved = new List<AppShellSettingsDto>();
        var applied = new List<(string Skin, string Accent)>();
        var viewModel = new AppAppearanceSettingsViewModel(
            new AppShellSettingsDto { AccentTheme = "purple" },
            (skin, accent) => applied.Add((skin.Id, accent)),
            settings =>
            {
                saved.Add(settings);
                return Task.FromResult(true);
            });

        viewModel.Load(new AppShellSettingsDto { AccentTheme = "purple" });
        Assert.Empty(saved);
        Assert.Equal(("classic-dark", "purple"), applied.Last());

        viewModel.SelectedSkin = viewModel.Skins.Single(skin => skin.Id == "rose-pink");
        Assert.Equal("skin-default", viewModel.SelectedAccent!.Id);
        Assert.Equal(("rose-pink", "skin-default"), applied.Last());
        Assert.Equal("rose-pink", saved.Last().SkinId);

        viewModel.SelectedAccent = viewModel.AccentOptions.Single(option => option.Id == "blue");
        Assert.Equal(("rose-pink", "blue"), applied.Last());
        Assert.Equal("blue", saved.Last().AccentTheme);
    }
}
