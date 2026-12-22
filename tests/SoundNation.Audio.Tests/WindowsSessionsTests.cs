using System.Collections.Concurrent;
using SoundNation.Audio.Sessions;
using SoundNation.Core.Mixer;

namespace SoundNation.Audio.Tests;

/// <summary>The rest needs Windows and a program to change: see <c>mixer try</c> of the Lab.</summary>
public sealed class WindowsSessionsTests
{
    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    public void EveryProgramButTheOwnOneIsAccepted(string? only)
    {
        var accepts = WindowsSessions.CreateFilter(only, @"C:\Programs\SoundNation.exe");
        Assert.True(accepts(1, @"C:\Programs\a.exe"));
        Assert.True(accepts(1, null));
        Assert.False(accepts(1, @"c:\programs\soundnation.exe"));
    }

    [Fact]
    public void ALimitLetsNothingElseThrough()
    {
        var accepts = WindowsSessions.CreateFilter("a.exe; b.exe;", @"C:\Programs\SoundNation.exe");
        Assert.True(accepts(1, @"C:\Programs\A.exe"));
        Assert.True(accepts(1, @"D:\b.exe"));
        Assert.False(accepts(1, @"C:\a.exe\c.exe"));

        // Not known, so perhaps another one.
        Assert.False(accepts(1, null));
    }

    [Fact]
    public void WithoutTheAudioServiceItIsTriedAgainUntilItIsThere()
    {
        var sink = new Sink();
        var catalog = new Catalog();
        List<string> log = [];
        using var sessions = new WindowsSessions(sink, catalog, (_, _) => false, log.Add) { RetryTime = TimeSpan.FromMilliseconds(1) };
        sessions.Start();
        Assert.False(sink.HasAccess);

        // It says so once.
        sink.RunNext();
        sink.RunNext();
        Assert.False(sink.HasAccess);
        Assert.Single(log, line => line.Contains("0x", StringComparison.Ordinal));

        catalog.Devices = [];
        sink.RunNext();
        Assert.True(sink.HasAccess);
    }

    [Fact]
    public void WithoutAJournalThereIsNothingToRecover()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "mixer-journal.json");
        Assert.True(MixerRecovery.Run(path, path + "2", (_, _) => throw new InvalidOperationException(), TimeSpan.FromSeconds(30), _ => { }));
        Assert.False(Directory.Exists(Path.GetDirectoryName(path)));
    }

    private sealed class Catalog : IAudioDeviceCatalog
    {
        public event EventHandler? DevicesChanged
        {
            add { }
            remove { }
        }

        public IReadOnlyList<AudioDeviceInfo>? Devices { get; set; }

        public IReadOnlyList<AudioDeviceInfo> Enumerate() => Devices ?? [];

        public IReadOnlyList<AudioDeviceInfo>? TryEnumerate() => Devices;
    }

    private sealed class Sink : ISessionSink
    {
        private readonly BlockingCollection<Action> _work = [];

        public bool? HasAccess { get; private set; }

        public void RunNext()
        {
            Assert.True(_work.TryTake(out var action, TimeSpan.FromSeconds(30)));
            action();
        }

        public bool TryPost(Action action) => _work.TryAdd(action);

        public void Appeared(IAppSession session) => Assert.Fail();

        public void Touched(IAppSession session, (float Volume, bool IsMuted) reported) => Assert.Fail();

        public void ActivityChanged(IAppSession session) => Assert.Fail();

        public void Ended(IAppSession session) => Assert.Fail();

        public void SetAccess(bool hasAccess) => HasAccess = hasAccess;
    }
}
