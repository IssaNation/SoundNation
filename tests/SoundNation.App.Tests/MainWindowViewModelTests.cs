using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;

namespace SoundNation.App.Tests;

public sealed class MainWindowViewModelTests
{
    [Fact]
    public void StartsOnTheMixer()
    {
        using var viewModel = TestViewModels.MainWindow();

        Assert.IsType<MixerPageViewModel>(viewModel.CurrentPage);
        Assert.Equal("SoundNation", viewModel.Title);
    }

    [Theory]
    [InlineData(nameof(AppPage.Mixer), typeof(MixerPageViewModel))]
    [InlineData(nameof(AppPage.Soundboard), typeof(SoundboardPageViewModel))]
    [InlineData(nameof(AppPage.Microphone), typeof(MicrophonePageViewModel))]
    [InlineData(nameof(AppPage.Devices), typeof(DevicesPageViewModel))]
    [InlineData(nameof(AppPage.Settings), typeof(SettingsPageViewModel))]
    public void NavigateToShowsThePage(string page, Type expected)
    {
        using var viewModel = TestViewModels.MainWindow();

        // AppPage is internal, so the data passes its name; a public test method cannot take it.
        viewModel.NavigateTo(Enum.Parse<AppPage>(page));

        Assert.IsType(expected, viewModel.CurrentPage);
    }

    [Fact]
    public void ThePageIsKeptBetweenVisits()
    {
        using var viewModel = TestViewModels.MainWindow();
        viewModel.NavigateTo(AppPage.Settings);
        var first = viewModel.CurrentPage;

        viewModel.NavigateTo(AppPage.Mixer);
        viewModel.NavigateTo(AppPage.Settings);

        Assert.Same(first, viewModel.CurrentPage);
    }
}
