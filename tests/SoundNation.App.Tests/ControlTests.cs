using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SkiaSharp;
using SoundNation.App.Controls;
using SoundNation.App.Services;
using SoundNation.Core.Library;

namespace SoundNation.App.Tests;

public sealed class ControlTests
{
    [AvaloniaFact]
    public void ALevelSliderWorksInWholePercentAndTellsItsLevel()
    {
        var (window, slider, inner) = ShowLevelSlider(new() { Header = "Me", Level = 0.5 });

        Assert.Equal(50, inner.Value);
        Assert.Equal("50%", slider.LevelText);
        inner.Value = 72.4;
        Assert.Equal(0.72, slider.Level);
        Assert.Equal("72%", slider.LevelText);
        slider.Level = 0.25;
        Assert.Equal(25, inner.Value);
        window.Close();
    }

    // An older version, or a hand in the file, may have saved more than the slider goes to.
    [AvaloniaFact]
    public void ALevelBeyondTheSliderStaysUntilTheUserMovesIt()
    {
        var (window, slider, inner) = ShowLevelSlider(new() { Level = 1.5 });

        Assert.Equal(100, inner.Value);
        Assert.Equal(1.5, slider.Level);
        Assert.Equal("150%", slider.LevelText);

        slider.Maximum = 2;
        Assert.Equal(150, inner.Value);
        Assert.Equal(1.5, slider.Level);
        inner.Value = 90;
        Assert.Equal(0.9, slider.Level);
        window.Close();
    }

    [AvaloniaFact]
    public void AMutedSliderKeepsItsLevelAndShowsNoPeak()
    {
        var (window, slider, inner) = ShowLevelSlider(new() { Level = 0.6, Peak = 0.4 });
        Assert.Equal(0.4, slider.MeterPeak);

        slider.IsMuted = true;
        Assert.Equal("Muted", slider.LevelText);
        Assert.Equal(0, slider.MeterPeak);
        Assert.Equal(60, inner.Value);
        slider.Peak = 0.5;
        Assert.Equal(0, slider.MeterPeak);

        slider.IsMuted = false;
        Assert.Equal("60%", slider.LevelText);
        Assert.Equal(0.5, slider.MeterPeak);
        window.Close();
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.0001, 0)]
    [InlineData(0.001, 0)]
    [InlineData(0.0316227766, 0.5)]
    [InlineData(1, 1)]
    [InlineData(4, 1)]
    public void AMeterShowsSixtyDecibels(double peak, double fraction) =>
        Assert.Equal(fraction, PeakBar.FractionOf(peak), precision: 6);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(0.00001, 0)]
    [InlineData(0.01, 0.5)]
    [InlineData(0.1, 0.8333333333)]
    [InlineData(1, 1)]
    public void AMeterCanHaveAnotherScale(double peak, double fraction) =>
        Assert.Equal(fraction, PeakBar.FractionOf(peak, minimum: -70, maximum: -10), precision: 6);

    [Theory]
    [InlineData("Airhorn", "A")]
    [InlineData("  éclair", "É")]
    [InlineData("99 problems", "9")]
    [InlineData("\U0001F44F Clap", "\U0001F44F")]
    [InlineData("", "?")]
    public void ASoundWithoutALookHasTheFirstLetterOfItsName(string name, string expected) =>
        Assert.Equal(expected, SoundArt.FirstLetterOf(name));

    [AvaloniaFact]
    public async Task PicturesAreDecodedOnceAndOneThatIsMissingIsAskedForAgain()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var pictures = app.Services.Pictures;
        var images = app.Services.Session.Library!.Images;
        using var stored = await images.StoreAsync(CreatePng(64, 1), TestContext.Current.CancellationToken);

        var first = await pictures.GetAsync(stored.Image);
        Assert.Equal(64, first!.PixelSize.Width);
        Assert.Same(first, await pictures.GetAsync(stored.Image));

        var missing = new SoundImage { Sha256 = new string('0', 64) };
        Assert.Null(await pictures.GetAsync(missing));
        Assert.Null(await pictures.GetAsync(missing));
        Assert.Equal(2, pictures.Count);
    }

    [AvaloniaFact]
    public async Task OnlySoManyPicturesAreKept()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var images = app.Services.Session.Library!.Images;

        for (var i = 0; i < SoundPictures.Capacity + 5; i++)
        {
            using var stored = await images.StoreAsync(CreatePng(8, i), TestContext.Current.CancellationToken);
            Assert.NotNull(await app.Services.Pictures.GetAsync(stored.Image));
        }

        Assert.Equal(SoundPictures.Capacity, app.Services.Pictures.Count);
    }

    // Each seed gives another picture.
    private static byte[] CreatePng(int size, int seed)
    {
        using var bitmap = new SKBitmap(size, size);
        bitmap.Erase(new SKColor((uint)(0xFF000000 + (seed * 1000))));
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    private static (Window Window, LevelSlider Slider, Slider Inner) ShowLevelSlider(LevelSlider slider)
    {
        var window = new Window { Content = slider, Width = 300, Height = 100 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        return (window, slider, slider.GetVisualDescendants().OfType<Slider>().Single());
    }
}
