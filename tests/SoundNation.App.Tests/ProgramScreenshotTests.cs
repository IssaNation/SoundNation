using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using FluentAvalonia.Styling;
using SoundNation.App.ViewModels;
using SoundNation.Core.Tests.Updates;
using SoundNation.Core.Updates;

namespace SoundNation.App.Tests;

/// <summary>
/// Draws what the user sees of updates, starting with Windows and the diagnostics, in each of their states. To keep
/// the pictures, set <c>SOUNDNATION_SCREENSHOTS</c> to a folder.
/// </summary>
public sealed class ProgramScreenshotTests
{
    private static readonly string[] States =
    [
        "strip-question", "strip-available", "strip-failed", "strip-ready", "strip-question-small", "strip-withdrawn-small",
        "setup-updates", "setup-updates-small",
        "startup-off", "startup-on", "startup-other", "startup-windows", "startup-elevated", "startup-windows-small",
        "updates-new", "updates-available", "updates-downloading", "updates-ready", "updates-failed", "updates-withdrawn", "updates-portable",
        "updates-available-small", "help", "help-small",
    ];

    public static TheoryData<string, string> StatesAndThemes => new MatrixTheoryData<string, string>(States, ["dark", "light", "contrast"]);

    [AvaloniaTheory]
    [MemberData(nameof(StatesAndThemes))]
    public async Task EveryStateCanBeDrawn(string state, string theme)
    {
        var service = new FakeUpdateService("0.3.0");
        var settings = state.StartsWith("setup", StringComparison.Ordinal) ? new()
            : state.StartsWith("strip-question", StringComparison.Ordinal) || state == "updates-new" ? SetupBench.Done
            : SetupBench.Done with { Updates = new() { Mode = UpdateMode.Notify } };
        using var bench = new SetupBench(settings, state == "updates-portable" ? null : service, isElevated: state == "startup-elevated");
        var registry = bench.App.Registry;
        registry.Command = state switch
        {
            "startup-other" => "\"D:\\Portable\\SoundNation\\SoundNation.exe\" --minimized",
            "startup-off" => null,
            _ => "\"C:\\Programs\\SoundNation\\SoundNation.exe\" --minimized",
        };
        registry.Approval = state.StartsWith("startup-windows", StringComparison.Ordinal) ? [3, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0] : null;

        await bench.ShowAsync(
            state.StartsWith("setup", StringComparison.Ordinal) ? AppPage.Setup : state.StartsWith("strip", StringComparison.Ordinal) ? AppPage.Soundboard : AppPage.Settings,
            theme switch
            {
                "dark" => ThemeVariant.Dark,
                "light" => ThemeVariant.Light,
                _ => FluentAvaloniaTheme.HighContrastTheme,
            });
        if (state.EndsWith("-small", StringComparison.Ordinal))
        {
            (bench.Window.Width, bench.Window.Height) = (640, 480);
            Dispatcher.UIThread.RunJobs();
        }

        await ReachAsync(bench, service, state);
        Dispatcher.UIThread.RunJobs();

        using var picture = TestApp.Capture(bench.Window);
        Assert.Equal(state.EndsWith("-small", StringComparison.Ordinal) ? new(640, 480) : new(1280, 800), picture.PixelSize);
        if (Environment.GetEnvironmentVariable("SOUNDNATION_SCREENSHOTS") is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
            picture.Save(Path.Combine(folder, $"program-{state}-{theme}.png"), new PngBitmapEncoderOptions());
        }
    }

    private static async Task ReachAsync(SetupBench bench, FakeUpdateService service, string state)
    {
        if (state.StartsWith("setup", StringComparison.Ordinal))
        {
            bench.Press("NextButton");
            bench.Answer("VoiceNo");
            bench.Press("NextButton");
            bench.Press("NextButton");
            bench.Find<RadioButton>("NoUpdatesAnswer").BringIntoView();
            return;
        }

        var what = state.Split('-').ElementAtOrDefault(1);
        if (what is "available" or "downloading" or "ready" or "withdrawn" || state is "strip-failed")
        {
            var updates = bench.App.Updates!;
            service.WithUpdate(what == "withdrawn" ? "0.2.1" : "0.4.0", isDowngrade: what == "withdrawn");
            updates.CheckNow();
            await TestApp.WaitUntilAsync(() => updates.State is { Available: not null, Check: UpdateProgress.Done });
            if (what is "downloading" or "failed")
            {
                service.OnDownload = async (_, progress, token) =>
                {
                    progress?.Report(40);
                    await (what == "failed" ? throw new HttpRequestException("No connection.") : Task.Delay(Timeout.Infinite, token));
                };
            }

            if (what is not ("available" or "withdrawn"))
            {
                updates.Download();
                await TestApp.WaitUntilAsync(() => what switch
                {
                    "downloading" => updates.State.DownloadPercent == 40,
                    "failed" => updates.State.Download == UpdateProgress.Failed,
                    _ => updates.State.Ready is not null,
                });
            }
        }
        else if (state == "updates-failed")
        {
            service.OnCheck = _ => throw new HttpRequestException("No connection.");
            bench.App.Updates!.CheckNow();
            await TestApp.WaitUntilAsync(() => bench.App.Updates.State.Check == UpdateProgress.Failed);
        }

        Control? target = state.Split('-')[0] switch
        {
            "startup" => bench.Find<ToggleSwitch>("StartHiddenSwitch") is { IsEffectivelyVisible: true } hidden ? hidden : bench.Find<TextBlock>("StartupNote"),
            "updates" => state == "updates-portable" ? bench.Find<Button>("ReleasesButton") : bench.Find<Button>("CheckNowButton"),
            "help" => bench.Find<Button>("CopyDiagnosticsButton"),
            _ => null,
        };
        target?.BringIntoView(new(0, -120, target.Bounds.Width, target.Bounds.Height + 240));
    }
}
