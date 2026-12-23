using Avalonia.Headless.XUnit;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;

namespace SoundNation.App.Tests;

public sealed class MainWindowViewModelTests
{
    [AvaloniaFact]
    public void StartsOnTheSoundboard()
    {
        using var viewModel = TestViewModels.MainWindow();

        Assert.IsType<SoundboardPageViewModel>(viewModel.CurrentPage);
        Assert.Equal("SoundNation", viewModel.Title);
    }

    [AvaloniaTheory]
    [InlineData(nameof(AppPage.Mixer), typeof(MixerPageViewModel))]
    [InlineData(nameof(AppPage.Soundboard), typeof(SoundboardPageViewModel))]
    [InlineData(nameof(AppPage.Microphone), typeof(MicrophonePageViewModel))]
    [InlineData(nameof(AppPage.Devices), typeof(DevicesPageViewModel))]
    [InlineData(nameof(AppPage.Profiles), typeof(ProfilesPageViewModel))]
    [InlineData(nameof(AppPage.Settings), typeof(SettingsPageViewModel))]
    [InlineData(nameof(AppPage.Setup), typeof(SetupPageViewModel))]
    public void NavigateToShowsThePage(string page, Type expected)
    {
        using var viewModel = TestViewModels.MainWindow();

        // AppPage is internal, so the data passes its name; a public test method cannot take it.
        viewModel.NavigateTo(Enum.Parse<AppPage>(page));

        Assert.IsType(expected, viewModel.CurrentPage);
    }

    [AvaloniaFact]
    public void ThePageIsKeptBetweenVisits()
    {
        using var viewModel = TestViewModels.MainWindow();
        viewModel.NavigateTo(AppPage.Settings);
        var first = viewModel.CurrentPage;

        viewModel.NavigateTo(AppPage.Devices);
        viewModel.NavigateTo(AppPage.Settings);

        Assert.Same(first, viewModel.CurrentPage);
    }
}
