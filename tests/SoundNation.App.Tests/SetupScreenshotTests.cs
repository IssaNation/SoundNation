using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Audio;
using SoundNation.Core.Library;

namespace SoundNation.App.Tests;

/// <summary>
/// Draws the setup, and the pages about devices, in the states a user can get into. To keep the pictures, set
/// <c>SOUNDNATION_SCREENSHOTS</c> to a folder.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class SetupScreenshotTests
{
    private static readonly string[] States =
    [
        "setup-1", "setup-1-headset-missing", "setup-2", "setup-2-testing", "setup-3", "setup-3-no-cable", "setup-3-feedback",
        "setup-4", "setup-4-heard", "setup-4-not-heard", "setup-4-only-for-me",
        "devices", "devices-no-cable", "devices-headset-missing", "devices-feedback", "devices-heard", "devices-not-heard", "devices-unknown-end",
        "microphone", "microphone-muted", "microphone-off", "microphone-no-cable", "microphone-silenced", "settings",
    ];

    private static string? Folder =>
        Environment.GetEnvironmentVariable("SOUNDNATION_SCREENSHOTS") is { Length: > 0 } folder ? folder : null;

    public static TheoryData<string, string> StatesAndThemes => new MatrixTheoryData<string, string>(States, ["dark", "light", PseudoLanguage.Theme]);

    [AvaloniaTheory]
    [MemberData(nameof(StatesAndThemes))]
    public async Task EveryStateCanBeDrawn(string state, string theme)
    {
        using var language = PseudoLanguage.For(theme);
        using var bench = new SetupBench(state.StartsWith("setup", StringComparison.Ordinal) ? null : SetupBench.Done);
        var show = () => bench.ShowAsync(
            Enum.Parse<AppPage>(state.Split('-')[0], ignoreCase: true), PlayerBarTests.Themes.Named(theme));
        await ReachAsync(bench, state, show);
        bench.App.Engine.Meters.Microphone.Update(0.2f, 480);
        bench.App.Services.Poll.Tick();
        Dispatcher.UIThread.RunJobs();

        Save(bench, $"{state}-{theme}");

        if (Folder is null)
        {
            return;
        }

        // What does not fit in the window.
        var scroller = bench.Window.GetVisualDescendants().OfType<ScrollViewer>()
            .FirstOrDefault(viewer => viewer is { IsEffectivelyVisible: true, TemplatedParent: null });
        if (scroller is not null && scroller.Extent.Height > scroller.Viewport.Height + 1)
        {
            scroller.Offset = new Vector(0, scroller.Extent.Height);
            Save(bench, $"{state}-{theme}-below");
        }
    }

    private static async Task ReachAsync(SetupBench bench, string state, Func<Task> show)
    {
        switch (state)
        {
            case "setup-1-headset-missing" or "devices-headset-missing":
                bench.App.Catalog.Devices = [SetupBench.Headphones, SetupBench.CableInput, SetupBench.CableOutput, SetupBench.Microphone];
                bench.App.Engine.Problems[EndpointRole.Me] = EndpointProblem.NotPresent;
                await show();
                await bench.ChangeDevicesAsync(SetupBench.CableInput, SetupBench.CableOutput, SetupBench.Microphone);
                return;
            case "setup-3-no-cable" or "devices-no-cable" or "microphone-no-cable":
                bench.App.Catalog.Devices = [SetupBench.Headphones, SetupBench.Speakers, SetupBench.Microphone];
                break;
            case "devices-feedback":
                bench.App.Engine.Problems[EndpointRole.Microphone] = EndpointProblem.FeedbackLoop;
                bench.App.Settings.Save(settings => settings with
                {
                    Audio = settings.Audio with { Microphone = TestApp.Choose(SetupBench.CableOutput) },
                });
                break;
        }

        if (state is "devices-no-cable" or "microphone-no-cable")
        {
            bench.App.Services.Audio.SelectDevice(EndpointRole.Others, null);
        }
        else if (state == "devices-unknown-end")
        {
            bench.App.Services.Audio.SelectDevice(EndpointRole.Others, SetupBench.HeadsetOut);
        }

        await show();
        if (bench.Page is SetupPageViewModel)
        {
            ReachStep(bench, state);
        }
        else if (state is "devices-heard" or "devices-not-heard")
        {
            bench.Press("StartCheckButton");
            bench.EndCheck(state == "devices-heard" ? CableRouteOutcome.Heard : CableRouteOutcome.Silent);
        }
        else if (bench.Page is MicrophonePageViewModel page)
        {
            page.IsMuted = state == "microphone-muted";
            page.HearsSelf = state == "microphone";
            page.IsOn = state != "microphone-off";
            bench.App.Services.Audio.SilencingSounds = state == "microphone-silenced" ? [SoundId.New()] : [];
        }
    }

    private static void ReachStep(SetupBench bench, string state)
    {
        var step = state["setup-".Length] - '0';
        if (step >= 2)
        {
            bench.Press("NextButton");
            bench.Answer("VoiceYes");
        }

        if (state == "setup-2-testing")
        {
            bench.Press("MicrophoneTestButton");
        }
        else if (state == "setup-3-feedback")
        {
            bench.Setup.Microphone.Chosen = bench.Setup.Microphone.Choices.Single(choice => choice.Id == SetupBench.CableOutput.Id);
        }

        if (step >= 3)
        {
            bench.Press("NextButton");
        }

        if (state == "setup-4-only-for-me")
        {
            bench.Answer("OnlyForMe");
        }

        if (step >= 4)
        {
            bench.Press("NextButton");
        }

        if (state is "setup-4-heard" or "setup-4-not-heard")
        {
            bench.Press("StartCheckButton");
            bench.EndCheck(state == "setup-4-heard" ? CableRouteOutcome.Heard : CableRouteOutcome.Silent);
        }
    }

    private static void Save(SetupBench bench, string name)
    {
        using var picture = TestApp.Capture(bench.Window);

        Assert.Equal(new(1280, 800), picture.PixelSize);
        if (Folder is { } folder)
        {
            Directory.CreateDirectory(folder);
            picture.Save(Path.Combine(folder, $"{name}.png"), new PngBitmapEncoderOptions());
        }
    }
}
