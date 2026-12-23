using Avalonia.Headless.XUnit;
using SoundNation.App.Diagnostics;
using SoundNation.App.ViewModels;
using SoundNation.App.VoiceChanging;
using SoundNation.Audio;
using SoundNation.Core.VoiceChanging.Fetching;
using SoundNation.Platform.Windows;

namespace SoundNation.App.Tests;

/// <summary>
/// The log of the app and "Copy diagnostics": what is in them and, above all, what is not.
/// </summary>
public sealed class DiagnosticsTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void LinesAreWrittenInOrderAndAllOfThemWhenItEnds()
    {
        using (var log = new AppLog(_directory.Path, TimeProvider.System))
        {
            for (var i = 0; i < 200; i++)
            {
                log.Write($"Line {i}.");
            }
        }

        var lines = File.ReadAllLines(LogPath);
        Assert.Equal(Enumerable.Range(0, 200).Select(i => $"Line {i}."), lines.Select(line => line[(line.IndexOf(' ', StringComparison.Ordinal) + 1)..]));
        Assert.All(lines, line => Assert.EndsWith("Z", line.Split(' ')[0], StringComparison.Ordinal));
    }

    [Fact]
    public void ACrashIsOnTheDiskWithItsTypesAndItsStackButNotItsMessages()
    {
        using var log = new AppLog(_directory.Path, TimeProvider.System);

        log.WriteCrash(Assert.Throws<InvalidOperationException>(Crash));

        var text = File.ReadAllText(LogPath);
        Assert.Contains("SoundNation ends because of an unhandled exception.", text, StringComparison.Ordinal);
        Assert.Contains($"InvalidOperationException 0x{new InvalidOperationException().HResult:X8}", text, StringComparison.Ordinal);
        Assert.Contains($"FileNotFoundException 0x{new FileNotFoundException().HResult:X8}", text, StringComparison.Ordinal);
        Assert.Contains(nameof(Crash), text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain(".cs", text, StringComparison.Ordinal);

        static void Crash()
        {
            try
            {
                throw new FileNotFoundException("secret song", "secret.mp3");
            }
            catch (FileNotFoundException exception)
            {
                throw new InvalidOperationException("secret", exception);
            }
        }
    }

    [AvaloniaFact]
    public async Task TheLogFollowsTheDevicesTheLibraryAndTheGaps()
    {
        using var app = new TestApp();
        await app.StartAsync();
        await TestApp.WaitUntilAsync(() => app.LogLines.Any(line => line.Contains("Device Microphone: Running", StringComparison.Ordinal)));
        Assert.Single(app.LogLines, line => line.Contains("Library ready: 0 sounds", StringComparison.Ordinal));

        // Unplugged, then tried again and again.
        var lost = app.Engine.GetEndpointStatus(EndpointRole.Others) with
        {
            State = EndpointState.Waiting,
            Problem = EndpointProblem.NotPresent,
            HResult = unchecked((int)0x88890004),
        };
        for (var i = 0; i < 3; i++)
        {
            app.Engine.SetStatus(lost with { State = EndpointState.Opening });
            app.Engine.SetStatus(lost);
        }

        Assert.Single(app.LogLines, line => line.EndsWith("Device Others: Waiting, NotPresent 0x88890004.", StringComparison.Ordinal));
        Assert.DoesNotContain(app.LogLines, line => line.Contains("Opening", StringComparison.Ordinal));

        using (var session = new SessionLog(app.Services.Log, app.Engine, app.Services.Session, TimeProvider.System))
        {
            session.WriteGlitches();
            app.Engine.GlitchCount = 3;
            session.WriteGlitches();
            session.WriteGlitches();
            app.Engine.GlitchCount = 5;
        }

        Assert.Equal(
            ["Gaps in the sound: 3, 3 of them new.", "Gaps in the sound: 5, 2 of them new."],
            app.LogLines.Where(line => line.Contains("Gaps", StringComparison.Ordinal)).Select(line => line[(line.IndexOf(' ', StringComparison.Ordinal) + 1)..]));
    }

    [AvaloniaFact]
    public async Task TheReportHelpsWithoutNamingSoundsBoardsOrDevices()
    {
        using var app = new TestApp();
        await app.StartAsync();
        await app.AddSoundsAsync("Private song", "Another secret");
        for (var i = 0; i < 150; i++)
        {
            app.Services.Log.Write($"Line {i}.");
        }

        await app.Services.Devices.Load();
        app.Changer.Show(VoiceChangingState.Failed, VoiceChangingProblem.Memory);
        app.Fetching.Show(FetchState.Failed, new(InstallStep.Downloading, 5 << 20, 9 << 20), problem: FetchProblem.Proxy);
        app.Engine.SetStatus(app.Engine.GetEndpointStatus(EndpointRole.Me) with
        {
            DeviceSampleRate = 44100,
            DeviceChannelCount = 2,
            Detail = "secret, from the driver",
        });
        var report = DiagnosticsReport.Create(app.Services, PersonalData.Current);

        Assert.Contains("Me: Running, 44100 Hz, 2 channels", report, StringComparison.Ordinal);
        Assert.Contains("2 sounds", report, StringComparison.Ordinal);
        Assert.Contains("Failed, problem: Memory, on: yes, gaps: no, delay: ", report, StringComparison.Ordinal);
        Assert.Contains("Engine chosen: yes, voice chosen: yes, voices: 2, shorter delay: no, kept ready: no", report, StringComparison.Ordinal);
        Assert.Contains("Fetching the engine: Failed, problem: Proxy, Downloading 5 of 9 MB, engine in use was fetched: no", report, StringComparison.Ordinal);
        Assert.Contains("Buffer: 40 ms, voice source: Microphone", report, StringComparison.Ordinal);
        Assert.Equal(DiagnosticsReport.LogLines, report[report.IndexOf("Log" + Environment.NewLine, StringComparison.Ordinal)..].Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries).Length - 1);
        Assert.Contains("Line 149.", report, StringComparison.Ordinal);
        foreach (var name in new[]
        {
            "Private", "secret", "{0.0", TestApp.Cable.Name, TestApp.Headphones.Name, TestApp.Microphone.Name, app.Directory,
            FakeVoiceChanging.Mia.Name, FakeVoiceChanging.Robot.Name, app.Changer.EngineFolder!, "RVC", ".pth",
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        })
        {
            Assert.DoesNotContain(name, report, StringComparison.OrdinalIgnoreCase);
        }
    }

    [AvaloniaTheory]
    [InlineData("CABLE Input (VB-Audio Virtual Cable)", "yes")]
    [InlineData("Speakers (Realtek Audio)", "no")]
    [InlineData("A device that is gone", "unknown")]
    public async Task TheReportSaysWhetherOthersHearThroughAKnownCable(string device, string expected)
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Settings);
        var id = bench.App.Services.Devices.Playback.FirstOrDefault(known => known.Name == device)?.Id;

        bench.App.Engine.SetStatus(bench.App.Engine.GetEndpointStatus(EndpointRole.Others) with { DeviceId = id ?? device });

        Assert.Contains($"known virtual cable: {expected}", DiagnosticsReport.Create(bench.App.Services, PersonalData.Current), StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task ThePageCopiesTheReportAndOpensTheFolder()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Settings);

        bench.Press("CopyDiagnosticsButton");
        await TestApp.WaitUntilAsync(() => bench.App.Dialogs.Copied is not null);
        Assert.StartsWith("SoundNation ", bench.App.Dialogs.Copied, StringComparison.Ordinal);
        await TestApp.WaitUntilAsync(() => Notice(bench) == "Diagnostics copied. Paste them where you ask for help.");

        bench.App.Dialogs.CanCopy = false;
        bench.Press("CopyDiagnosticsButton");
        await TestApp.WaitUntilAsync(() => Notice(bench)?.StartsWith("The diagnostics could not be copied.", StringComparison.Ordinal) == true);

        bench.Press("LogFolderButton");
        Assert.Equal(new Uri(bench.App.Services.Paths.LogsDirectory), Assert.Single(bench.App.Dialogs.Opened));
        Assert.True(Directory.Exists(bench.App.Services.Paths.LogsDirectory));
    }

    [Theory]
    [InlineData(@"C:\Users\maria.k\Music and c:/users/MARIA.K/x", @"[profile]\Music and [profile]/x")]
    [InlineData(@"DESKTOP-1\Maria said maria.k", @"[computer]\[user] said [user]")]
    [InlineData("Nothing to hide.", "Nothing to hide.")]
    public void WhoTheUserIsIsReplacedWhereverItIs(string text, string expected) =>
        Assert.Equal(expected, new PersonalData("Maria", "DESKTOP-1", @"C:\Users\maria.k").RemoveFrom(text));

    [Fact]
    public void AVeryShortNameIsReplacedOnlyAsAWord()
    {
        var personal = new PersonalData("Al", "PC", @"C:\Users\Al");

        Assert.Equal(@"All [user] calls, [profile]\x, [user] [computer]", personal.RemoveFrom(@"All al calls, C:\Users\Al\x, Al PC"));
        Assert.Equal("Same", new PersonalData("", "", "").RemoveFrom("Same"));
    }

    [Fact]
    public void ACopyThatCanReachNeitherTheFirstOneNorItsSlotTellsTheUser()
    {
        var id = $"SoundNation.Tests.{Guid.NewGuid():N}";
        var told = 0;
        bool TryBecomeFirst(SingleInstance instance) =>
            Program.TryBecomeFirst(instance, TimeSpan.FromMilliseconds(50), TimeSpan.FromMilliseconds(50), () => told++);

        // It holds the slot and does not listen.
        using (var silent = new SingleInstance(id))
        using (var second = new SingleInstance(id))
        {
            Assert.True(TryBecomeFirst(silent));
            Assert.Equal(0, told);
            Assert.False(TryBecomeFirst(second));
            Assert.Equal(1, told);

            // The first one goes away: this one takes its place without a word.
            silent.Dispose();
            Assert.True(TryBecomeFirst(second));
            Assert.Equal(1, told);
        }
    }

    [Fact]
    public void ACopyThatIsLetInSaysNothing()
    {
        var id = $"SoundNation.Tests.{Guid.NewGuid():N}";
        using var first = new SingleInstance(id);
        first.ListenForActivation();
        using var second = new SingleInstance(id);

        Assert.False(Program.TryBecomeFirst(second, TimeSpan.FromSeconds(20), TimeSpan.Zero, () => Assert.Fail("The user was told.")));
    }

    private string LogPath => Path.Combine(_directory.Path, AppLog.FileName);

    private static string? Notice(SetupBench bench) => bench.App.Services.Notices.Text;
}
