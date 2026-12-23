using System.Diagnostics;
using SoundNation.Core.Mixer;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.Platform.Windows.Tests.Input;

/// <summary>
/// What runs and is in front on the PC that runs the tests is not known. It is only looked at.
/// </summary>
public class ProgramWatcherTests
{
    private readonly ProgramWatcher _watcher = new();

    [Theory]
    [InlineData(0, 0, 1920, 1080, true)]
    [InlineData(-8, -8, 1928, 1088, true)]
    [InlineData(0, 0, 1920, 1040, false)]
    [InlineData(1920, 0, 3840, 1080, false)]
    public void AWindowFillsTheScreenOnlyIfItCoversAllOfIt(int left, int top, int right, int bottom, bool expected)
    {
        var screen = new InputNativeMethods.RECT { Right = 1920, Bottom = 1080 };
        Assert.Equal(expected, ProgramWatcher.Covers(new() { Left = left, Top = top, Right = right, Bottom = bottom }, screen));
    }

    [Fact]
    public void WindowsIsAskedToTellOnlyWhileSomebodyListens()
    {
        _ = _watcher.FindInFront();
        Assert.False(_watcher.IsHooked);
        _watcher.ForegroundChanged += First;
        _watcher.ForegroundChanged += Second;
        Assert.True(_watcher.IsHooked);
        _watcher.ForegroundChanged -= First;
        _watcher.ForegroundChanged -= First;
        Assert.True(_watcher.IsHooked);
        _watcher.ForegroundChanged -= Second;
        Assert.False(_watcher.IsHooked);

        static void First(object? sender, EventArgs e)
        {
        }

        static void Second(object? sender, EventArgs e)
        {
        }
    }

    [Fact]
    public void AProcessRunsUntilItEndsAndOnlyAsItsOwnProgram()
    {
        // Its modules are not asked for: a process that has just begun has none yet.
        var path = Path.Combine(Environment.SystemDirectory, "cmd.exe");
        using var process = Process.Start(new ProcessStartInfo(path, "/k") { CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true })!;
        try
        {
            var found = new ProgramProcess((uint)process.Id, path, process.StartTime.ToFileTimeUtc());
            Assert.True(_watcher.IsRunning(found));

            // The one before it with the same ID.
            Assert.False(_watcher.IsRunning(found with { Started = found.Started - 1 }));
            Assert.False(_watcher.IsRunning(found with { Path = @"C:\Games\game.exe" }));
            Assert.EndsWith("cmd.exe", _watcher.FindRunning(["nothing.exe", "CMD.exe"])?.Path, StringComparison.OrdinalIgnoreCase);

            process.Kill();
            process.WaitForExit();

            // This test still has a handle, as an overlay or a launcher may have.
            Assert.False(_watcher.IsRunning(found));
        }
        finally
        {
            process.Kill();
        }

        // Process IDs are multiples of 4, so this one never exists.
        Assert.False(_watcher.IsRunning(new(3, @"C:\Games\game.exe", 0)));
        Assert.Null(_watcher.FindRunning(["nothing.exe"]));
    }

    [Fact]
    public void TheProgramsToChooseFromHaveNeitherThisOneNorTheDesktop()
    {
        var programs = _watcher.FindWithWindow();
        Assert.DoesNotContain(programs, program => program.Path == Environment.ProcessPath);
        Assert.DoesNotContain(programs, program => program.Key is "explorer.exe" or "applicationframehost.exe");
        Assert.Equal(programs.Count, programs.DistinctBy(program => program.Key).Count());
        Assert.All(programs, program => Assert.Equal(program.Key, AppSorting.Identify(program.Path!, File.Exists).Key));
        Assert.Equal(programs.OrderByDescending(program => program.IsLikelyGame).ThenBy(program => program.Name), programs);
    }
}
