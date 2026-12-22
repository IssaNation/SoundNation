using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using FluentAvalonia.Styling;
using SoundNation.App.ViewModels;
using SoundNation.Audio;

namespace SoundNation.App.Tests;

/// <summary>
/// Draws every page in every theme. To keep the pictures, set <c>SOUNDNATION_SCREENSHOTS</c> to a folder.
/// </summary>
public sealed class ScreenshotTests
{
    public static TheoryData<string, string> PagesAndThemes => new MatrixTheoryData<string, string>(
        Enum.GetNames<AppPage>(), ["dark", "light", "contrast"]);

    [AvaloniaTheory]
    [MemberData(nameof(PagesAndThemes))]
    public async Task EveryPageCanBeDrawn(string page, string theme)
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("Applause", "Laugh track", "Drum roll", "Air horn", "Crickets", "Quack");
        app.Services.Session.TryEdit(library =>
        {
            library.SetSoundLook(sounds[0], "blue", "\U0001F44F", null);
            library.SetSoundLook(sounds[1], "yellow", "\U0001F602", null);
            library.SetSoundLook(sounds[2], "green", "\U0001F941", null);
        });
        var window = app.ShowWindow(theme switch
        {
            "dark" => ThemeVariant.Dark,
            "light" => ThemeVariant.Light,
            _ => FluentAvaloniaTheme.HighContrastTheme,
        });
        window.Width = 1280;
        window.Height = 800;
        app.Services.NavigateTo(Enum.Parse<AppPage>(page));
        app.Services.Playback.Play(sounds[2]);
        app.Services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Me, 0.55);
        app.Services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Others, 0.72);
        app.Engine.Meters.Me.Update(0.1f, 480);
        app.Engine.Meters.Others.Update(0.8f, 480);
        app.Engine.Meters.Microphone.Update(0.2f, 480);
        if (page == nameof(AppPage.Microphone))
        {
            app.Engine.SetStatus(new()
            {
                Role = EndpointRole.Others,
                State = EndpointState.Waiting,
                Problem = EndpointProblem.NotPresent,
                DeviceName = "CABLE Input",
            });
        }
        else if (page == nameof(AppPage.Devices))
        {
            app.Services.Notices.Show("Air horn is ready now.", "Play", () => { });
        }

        app.Services.Poll.Tick();
        await Task.Delay(50, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();

        using var picture = TestApp.Capture(window);

        Assert.Equal(1280, picture.PixelSize.Width);
        if (Environment.GetEnvironmentVariable("SOUNDNATION_SCREENSHOTS") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            picture.Save(Path.Combine(folder, $"{page.ToLowerInvariant()}-{theme}.png"), new PngBitmapEncoderOptions());
        }

        window.Close();
    }
}
