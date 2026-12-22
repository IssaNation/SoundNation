using Microsoft.Extensions.Time.Testing;
using SoundNation.Core.Diagnostics;
using SoundNation.Core.Updates;

namespace SoundNation.Core.Tests.Updates;

public sealed class FileUpdateLogTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 20, 9, 30, 5, 250, TimeSpan.Zero));

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void LinesAreTimestampedAndTheFolderIsCreated()
    {
        var path = _directory.Combine(Path.Combine("Logs", "updates.log"));
        var log = new FileUpdateLog(path, _clock);

        log.Info("Checking.");
        _clock.Advance(TimeSpan.FromSeconds(1));
        log.Failure("Update check failed.", new HttpRequestException("No connection."));

        var lines = File.ReadAllLines(path);
        Assert.Equal(
            [
                "2026-12-20T09:30:05.250Z INFO  Checking.",
                "2026-12-20T09:30:06.250Z ERROR Update check failed. | System.Net.Http.HttpRequestException: No connection.",
            ],
            lines);
    }

    [Fact]
    public void TheFileHasNoByteOrderMark()
    {
        var path = _directory.Combine("updates.log");

        new FileUpdateLog(path, _clock).Info("x");

        Assert.Equal((byte)'2', File.ReadAllBytes(path)[0]);
    }

    [Fact]
    public void AFullFileIsSetAsideAndANewOneStarted()
    {
        var path = _directory.Combine("updates.log");
        File.WriteAllText(path, new string('x', (int)LogFile.MaxBytes));
        File.WriteAllText(path + ".old", "older");
        var log = new FileUpdateLog(path, _clock);

        log.Info("After the roll.");

        Assert.Equal(LogFile.MaxBytes, new FileInfo(path + ".old").Length);
        Assert.Equal(["2026-12-20T09:30:05.250Z INFO  After the roll."], File.ReadAllLines(path));
    }

    [Fact]
    public void ALockedFileDoesNotThrow()
    {
        var path = _directory.Combine("updates.log");
        var log = new FileUpdateLog(path, _clock);
        log.Info("First.");

        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            log.Info("Dropped.");
        }

        log.Info("Third.");
        Assert.Equal(2, File.ReadAllLines(path).Length);
    }

    [Fact]
    public void TwoLogsOnOneFileLoseNoLine()
    {
        var path = _directory.Combine("updates.log");
        var first = new FileUpdateLog(path, _clock);
        var second = new FileUpdateLog(path, _clock);

        Parallel.Invoke(
            () => WriteLines(first, "first"),
            () => WriteLines(second, "second"));

        var lines = File.ReadAllLines(path);
        Assert.Equal(600, lines.Length);
        Assert.Equal(300, lines.Count(line => line.Contains(" first ", StringComparison.Ordinal)));

        static void WriteLines(FileUpdateLog log, string name)
        {
            for (var i = 0; i < 300; i++)
            {
                log.Info($"{name} {i}");
            }
        }
    }
}
