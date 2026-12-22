using System.Collections.Concurrent;
using SoundNation.Core.Mixer;
using static SoundNation.Core.Tests.Mixer.MixerWorld;

namespace SoundNation.Core.Tests.Mixer;

/// <summary>The real thread with the real file, and a Windows that is not real.</summary>
public sealed class MixerThreadTests : IDisposable
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    private readonly TemporaryDirectory _directory = new();
    private readonly FakeWindows _windows = new(TimeProvider.System) { Devices = new() };
    private readonly BlockingCollection<MixerSnapshot> _snapshots = [];
    private readonly ConcurrentQueue<string> _log = [];
    private MixerThread? _mixer;

    public void Dispose()
    {
        _mixer?.Dispose();
        _snapshots.Dispose();
        _directory.Dispose();
    }

    [Fact]
    public async Task ItAppliesRestoresAndPutsBack()
    {
        var app = _windows.Open(App);
        var mixer = Start(new());
        Assert.Equal(App, Assert.Single(Next(_ => true).Apps).Key);

        mixer.SetWish(Level(50));
        Next(snapshot => !snapshot.Changes.IsEmpty);
        Assert.Equal(0.5f, app.Volume);

        Assert.True(await mixer.RestoreAsync(new()));
        Assert.Equal(1, app.Volume);

        mixer.SetWish(Level(50, isMuted: true));
        var other = _windows.Open(App);
        Next(snapshot => snapshot.Apps[0].Sessions.Length == 2 && snapshot.Changes.Length == 1);
        Assert.True(mixer.Stop(Long));
        Assert.All([app, other], session => Assert.Equal((1, false, true), (session.Volume, session.IsMuted, session.IsReleased)));
        Assert.Empty(_log);

        // It does not mind being asked when it has ended.
        mixer.SetWish(new());
        Assert.False(await mixer.RestoreAsync(new()));
        Assert.True(mixer.Stop(Long));
    }

    [Fact]
    public async Task ItChoosesDevicesAndPutsThemBack()
    {
        var program = _windows.Open(App).ProgramFile!;
        var mixer = Start(new());
        Assert.True(Next(_ => true).CanChooseDevice);

        mixer.SetDevice(App, "Headset");
        Assert.Equal("Headset", Next(snapshot => !snapshot.DeviceChanges.IsEmpty).Apps[0].Device?.Id);
        Assert.Equal(["Headset", "Headset", "Headset"], _windows.Devices![program]);

        // The user takes it back in Windows, and wants to keep the next one.
        _windows.Devices.SetOutside(program, AppDeviceRole.Console, "Monitor");
        Assert.True(await mixer.LookAtDeviceAsync(null));
        Next(snapshot => snapshot.Apps[0].Device?.Kind == MixerDeviceKind.Mixed);
        Assert.True(await mixer.KeepDeviceAsync(program));
        Next(snapshot => snapshot.DeviceChanges.IsEmpty);

        mixer.SetDevice(App, null);
        Next(snapshot => !snapshot.DeviceChanges.IsEmpty);
        Assert.True(await mixer.RestoreAsync(new()));
        Assert.Equal(["Monitor", "Headset", "Headset"], _windows.Devices[program]);
        Assert.True(mixer.Stop(Long));
        Assert.Empty(_log);
    }

    [Fact]
    public void ALevelIsAppliedToWhatIsThereAndToWhatComes()
    {
        var first = _windows.Open(App);
        Start(Level(50));
        Next(snapshot => !snapshot.Changes.IsEmpty);
        Assert.Equal(0.5f, first.Volume);

        var second = _windows.Open(App, "Headset");
        Next(snapshot => snapshot.Changes.Length == 2);
        Assert.Equal(0.5f, second.Volume);
    }

    [Fact]
    public void MetersAreReadOnlyWhileSomebodyWatches()
    {
        var app = _windows.Open(App);
        app.Peak = 0.5f;
        var mixer = Start(new());
        using var meters = new BlockingCollection<MixerMeters>();
        mixer.WatchMeters(meters.Add);
        Assert.True(meters.TryTake(out var first, Long) && meters.TryTake(out _, Long));
        Assert.Equal(0.5f, first!.Apps[App]);

        mixer.WatchMeters(null);
        Assert.True(mixer.Stop(Long));
        while (meters.TryTake(out _))
        {
        }
    }

    [Fact]
    public void AnErrorIsLoggedWithoutNamesAndEndsNothing()
    {
        var app = _windows.Open(App);
        var isBroken = true;
        _windows.OnSet = (_, isAfter) =>
        {
            if (isBroken && !isAfter)
            {
                isBroken = false;
                throw new InvalidOperationException("app.exe");
            }
        };
        var mixer = Start(Level(50));
        mixer.SetWish(Level(40));
        Next(snapshot => !snapshot.Changes.IsEmpty);
        Assert.True(mixer.Stop(Long));
        Assert.Equal(1, app.Volume);
        Assert.Contains(nameof(InvalidOperationException), Assert.Single(_log), StringComparison.Ordinal);
        Assert.DoesNotContain(App, _log.Single(), StringComparison.Ordinal);
    }

    [Fact]
    public void ItStopsWhenTheSessionsCannotBeSeen()
    {
        _mixer = new(_directory.Combine("journal.json"), _directory.Combine("devices.json"), _ => throw new InvalidOperationException(), new(), _log.Enqueue);
        _mixer.Start();
        Assert.True(_mixer.Stop(Long));
        Assert.Single(_log);
    }

    private MixerThread Start(MixerWish wish)
    {
        _mixer = new(_directory.Combine("journal.json"), _directory.Combine("devices.json"), _windows.Connect, wish, _log.Enqueue);
        _mixer.Changed += _snapshots.Add;
        _mixer.Start();
        return _mixer;
    }

    private MixerSnapshot Next(Func<MixerSnapshot, bool> condition)
    {
        while (_snapshots.TryTake(out var snapshot, Long))
        {
            if (condition(snapshot))
            {
                return snapshot;
            }
        }

        throw new TimeoutException();
    }
}
