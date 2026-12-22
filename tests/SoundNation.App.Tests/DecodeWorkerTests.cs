using System.Diagnostics;
using System.Globalization;
using System.Security.Principal;
using Avalonia.Headless.XUnit;
using Microsoft.Win32.SafeHandles;
using SkiaSharp;
using SoundNation.App.Services;
using SoundNation.Audio.Import;
using SoundNation.Audio.Import.Workers;
using SoundNation.Audio.Library;
using SoundNation.Core.Workers;
using SoundNation.Platform.Windows.Workers;
using static SoundNation.Platform.Windows.Workers.WorkerNativeMethods;

namespace SoundNation.App.Tests;

/// <summary>
/// The app's own program as the process that decodes files.
/// </summary>
public sealed class DecodeWorkerTests : IDisposable
{
    private const string IdFileVariable = "SOUNDNATION_TEST_WORKER_ID_FILE";

    // Only so that a mistake does not hang the tests: everything here takes a moment.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private static readonly string Program = Path.Combine(AppContext.BaseDirectory, "SoundNation.exe");
    private static readonly string Corpus = Path.Combine(AppContext.BaseDirectory, "Corpus");

    private readonly TemporaryDirectory _directory = new();
    private readonly List<string> _log = [];

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void EverySoundIsTheSameAsWithoutAProcess()
    {
        using var decoders = MediaDecoders.InWorkers(Program, _log.Add);
        var files = Directory.GetFiles(Corpus, "*", SearchOption.AllDirectories);
        Assert.True(files.Length > 20);

        foreach (var file in files)
        {
            // What Windows cannot decode on this PC is refused in the same words.
            AssertSame(Decode(new SoundFileDecoder().Decode, file), Decode(decoders.DecodeSound, file), file);
        }

        // Nothing failed, and the process had its fences.
        Assert.Empty(_log);
    }

    [Fact]
    public void AFileThatKillsTheProcessCostsOnlyThatFile()
    {
        var starts = 0;
        using var pool = new WorkerPool(readsNothing => new DyingProcess(Start(readsNothing), diesAtFile: ++starts <= 2), _log.Add);
        var decoder = new WorkerSoundDecoder(pool);
        var file = Path.Combine(Corpus, "Supported", "vorbis-44k.ogg");

        Assert.Equal(SoundDecodeFailure.Damaged, Assert.IsType<SoundDecodeException>(Decode(decoder.Decode, file)).Failure);
        AssertSame(Decode(new SoundFileDecoder().Decode, file), Decode(decoder.Decode, file), file);

        Assert.Equal(3, starts);
        Assert.Equal(Enumerable.Repeat("The process that decodes files ended with 0x00000001.", 2), _log);
    }

    [Fact]
    public void AProcessGetsNoMoreMemoryThanItsLimit()
    {
        // The largest picture needs 256 MB for its pixels alone.
        var picture = PictureMakerTests.Encode(8192, 8192, SKEncodedImageFormat.Png);
        using var pool = new WorkerPool(readsNothing => Start(readsNothing, DecodeWorker.Pictures, memoryBytes: 200 << 20), _log.Add);
        var drawer = new WorkerPictureDrawer(pool);

        Assert.Null(drawer.Draw(picture, TestContext.Current.CancellationToken).Picture);
        Assert.NotNull(drawer.Draw(PictureMakerTests.Encode(100, 100, SKEncodedImageFormat.Png), TestContext.Current.CancellationToken).Picture);
    }

    [Fact]
    public void AProcessEndsWhenItIsNoLongerWanted()
    {
        using var process = Start();
        using var watched = Process.GetProcessById(process.Id);
        ReadHello(process);

        process.Requests.Dispose();

        Assert.Equal(0, process.WaitForExit(Limit));

        var other = Start();
        using var watchedOther = Process.GetProcessById(other.Id);
        other.Dispose();
        Assert.True(watchedOther.HasExited);
    }

    [Fact]
    public async Task AProcessEndsWithTheAppHoweverThatEnds()
    {
        // This test program again, with only the test below. It stands for an app that is killed.
        var idFile = Path.Combine(_directory.Path, "id");
        var start = new ProcessStartInfo(Environment.ProcessPath!.EndsWith("dotnet.exe", StringComparison.OrdinalIgnoreCase)
            ? Path.ChangeExtension(typeof(DecodeWorkerTests).Assembly.Location, ".exe")
            : Environment.ProcessPath)
        {
            ArgumentList = { "-explicit", "only", "-method", $"{typeof(DecodeWorkerTests).FullName}.{nameof(StartsAProcessAndWaits)}" },
            Environment = { [IdFileVariable] = idFile },
            CreateNoWindow = true,
        };
        using var app = Process.Start(start)!;
        try
        {
            var waited = Stopwatch.StartNew();
            while (!File.Exists(idFile))
            {
                Assert.False(app.HasExited);
                Assert.True(waited.Elapsed < Limit);
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            using var process = Process.GetProcessById(int.Parse(await File.ReadAllTextAsync(idFile, TestContext.Current.CancellationToken), CultureInfo.InvariantCulture));
            Assert.Equal("SoundNation", process.ProcessName);

            app.Kill();

            Assert.True(process.WaitForExit(Limit));
        }
        finally
        {
            app.Kill();
        }
    }

    [Fact(Explicit = true)]
    public async Task StartsAProcessAndWaits()
    {
        var idFile = Environment.GetEnvironmentVariable(IdFileVariable);
        Assert.SkipWhen(idFile is null, "Only for the test above.");
        using var process = Start();
        ReadHello(process);
        await File.WriteAllTextAsync(idFile + ".new", process.Id.ToString(CultureInfo.InvariantCulture), TestContext.Current.CancellationToken);
        File.Move(idFile + ".new", idFile);
        await Task.Delay(Limit, TestContext.Current.CancellationToken);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public unsafe void AProcessCanChangeNothing(bool readsNothing)
    {
        using var process = Start(readsNothing);
        using var watched = Process.GetProcessById(process.Id);
        Assert.True(OpenProcessToken(watched.Handle, TokenQuery, out var token));
        using (token)
        {
            // Low integrity: it can change nothing of the user.
            var label = stackalloc byte[256];
            Assert.True(GetTokenInformation(token, TokenIntegrityLevel, label, 256, out _));
            Assert.Equal("S-1-16-4096", new SecurityIdentifier((nint)((SID_AND_ATTRIBUTES*)label)->Sid).Value);

            // At most the one privilege that everybody has, to walk through folders.
            const int TokenPrivileges = 3;
            var privileges = stackalloc byte[1024];
            Assert.True(GetTokenInformation(token, TokenPrivileges, privileges, 1024, out _));
            Assert.InRange(*(uint*)privileges, 0u, 1u);
        }
    }

    [AvaloniaFact]
    public async Task TheAppDecodesInProcessesThatEndWithIt()
    {
        using var app = new TestApp(decoders: MediaDecoders.InWorkers(Program, _log.Add));
        await app.StartAsync();

        await app.AddSoundsAsync("Horn");
        var png = await app.Services.PictureMaker.MakeAsync(PictureMakerTests.Open(PictureMakerTests.Encode(300, 200, SKEncodedImageFormat.Webp)), TestContext.Current.CancellationToken);
        using var picture = SKBitmap.Decode(png);
        Assert.Equal((256, 171), (picture.Width, picture.Height));

        app.Quit();

        Assert.DoesNotContain(app.LogLines, line => line.Contains("process", StringComparison.Ordinal));
        Assert.Empty(_log);
    }

    private static WorkerProcess Start(bool readsNothing = true, string kind = DecodeWorker.Sounds, long memoryBytes = DecodeWorker.SoundMemoryBytes) =>
        WorkerProcess.Start(Program, $"{DecodeWorker.Switch} {kind}", memoryBytes, readsNothing);

    private static void ReadHello(WorkerProcess process) => process.Answers.ReadExactly(new byte[6]);

    // The sound, or the exception that says why there is none.
    private static object Decode(SoundCache.DecodeFile decode, string path)
    {
        using var file = File.OpenRead(path);
        try
        {
            return decode(file, path, null, TestContext.Current.CancellationToken);
        }
        catch (SoundDecodeException exception)
        {
            return exception;
        }
    }

    private static void AssertSame(object expected, object actual, string file)
    {
        if (expected is DecodedSound expectedSound)
        {
            var sound = Assert.IsType<DecodedSound>(actual);
            Assert.True(expectedSound.Clip.ToArray().AsSpan().SequenceEqual(sound.Clip.ToArray()), file);
            Assert.Equal(expectedSound.Analysis, sound.Analysis);
        }
        else
        {
            Assert.Equal(((SoundDecodeException)expected).Message, Assert.IsType<SoundDecodeException>(actual).Message);
        }
    }

    // A process that is killed the moment it gets a file, as one that a file crashes.
    private sealed class DyingProcess(WorkerProcess process, bool diesAtFile) : IWorkerProcess
    {
        public Stream Requests => process.Requests;

        public Stream Answers => process.Answers;

        public long Share(SafeFileHandle file)
        {
            var shared = process.Share(file);
            if (diesAtFile)
            {
                process.Kill();
                Assert.NotNull(process.WaitForExit(Limit));
            }

            return shared;
        }

        public void Kill() => process.Kill();

        public int? WaitForExit(TimeSpan limit) => process.WaitForExit(limit);

        public void Dispose() => process.Dispose();
    }
}
