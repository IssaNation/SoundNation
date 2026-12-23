using System.Net;
using Avalonia.Headless.XUnit;
using Microsoft.Extensions.Time.Testing;
using SoundNation.App.VoiceChanging;
using SoundNation.Core.Tests.VoiceChanging.Fetching;
using SoundNation.Core.VoiceChanging;
using SoundNation.Core.VoiceChanging.Fetching;
using SoundNation.Platform.Windows.Graphics;

namespace SoundNation.App.Tests.VoiceChanging;

/// <summary>
/// Fetching the engine for the voice changer of the app, from a stand-in for the internet.
/// </summary>
public sealed class EngineFetchingTests
{
    [AvaloniaFact]
    public async Task TheVoiceChangerUsesTheEngineOnceItIsComplete()
    {
        using var bench = await StartAsync();
        Assert.Equal(FetchState.None, bench.Fetching.State);

        bench.Fetching.Start(bench.Home);

        Assert.Equal(FetchState.Running, bench.Fetching.State);
        Assert.Equal(new(InstallStep.Downloading, 0, bench.List.DownloadBytes), bench.Fetching.Progress);
        await bench.WaitForAsync(FetchState.None);
        Assert.Equal(bench.Engine, bench.Changer.EngineFolder);
        Assert.True(bench.Fetching.IsOwn);
        Assert.Equal([$"open {bench.Engine}"], bench.Cage.Calls);
        Assert.Equal(VoiceChangingState.NoVoice, bench.Changer.State);
        Assert.Null(bench.App.Settings.Current.Audio.Changer.EngineHome);
    }

    [AvaloniaFact]
    public async Task AnotherPlaceIsRemembered()
    {
        using var bench = await StartAsync();
        var chosen = Path.Combine(bench.App.Directory, "chosen");
        Directory.CreateDirectory(chosen);

        var offer = await bench.Fetching.LookAsync(chosen);
        Assert.Equal((EngineInstaller.GetHomeIn(chosen), NvidiaCheck.Suitable), (offer.Place.Home, offer.Card));
        Assert.False(Directory.Exists(offer.Place.Home));
        bench.Server.Instead = (_, _) => new(HttpStatusCode.NotFound);
        bench.Fetching.Start(offer.Place.Home);
        await bench.WaitForAsync(FetchState.Failed);

        Assert.Equal(offer.Place.Home, bench.App.Settings.Current.Audio.Changer.EngineHome);
        Assert.Equal(offer.Place.Home, (await bench.Fetching.LookAsync(null)).Place.Home);

        bench.Server.Instead = null;
        bench.Fetching.Continue();
        await bench.WaitForAsync(FetchState.None);
        Assert.Equal(Path.Combine(offer.Place.Home, "engine"), bench.Changer.EngineFolder);
        Assert.True(bench.Fetching.IsOwn);

        Assert.True(await bench.Fetching.DeleteAsync());
        Assert.Null(bench.App.Settings.Current.Audio.Changer.EngineHome);
        Assert.Empty(Directory.EnumerateFileSystemEntries(chosen));
    }

    [AvaloniaFact]
    public async Task ItCanBeStoppedAndGoesOn()
    {
        using var bench = await StartAsync();
        bench.Compile = cancellation => Task.Delay(Timeout.Infinite, cancellation);
        bench.Fetching.Start(bench.Home);
        await TestApp.WaitUntilAsync(() => bench.IsCompiling);

        bench.Fetching.Pause();
        await bench.WaitForAsync(FetchState.Paused);

        Assert.Equal(new(InstallStep.Downloading, bench.List.DownloadBytes, bench.List.DownloadBytes), bench.Fetching.Progress);
        Assert.Null(bench.Changer.EngineFolder);
        bench.Compile = null;
        bench.Server.Requests.Clear();
        bench.Fetching.Continue();
        await bench.WaitForAsync(FetchState.None);
        Assert.Equal(bench.Engine, bench.Changer.EngineFolder);
        Assert.Empty(bench.Server.Requests);
    }

    [AvaloniaFact]
    public async Task WhatWentWrongIsSaidAndCanBeTriedAgain()
    {
        using var bench = await StartAsync();
        bench.Server.Instead = (_, _) => new(HttpStatusCode.NotFound);
        bench.Fetching.Start(bench.Home);
        await bench.WaitForAsync(FetchState.Failed);
        Assert.Equal(FetchProblem.Gone, bench.Fetching.Problem);
        Assert.Contains(bench.App.LogLines, line => line.Contains("404", StringComparison.Ordinal));

        bench.Server.Instead = null;
        bench.Fetching.Continue();
        Assert.Equal((FetchState.Running, FetchProblem.None), (bench.Fetching.State, bench.Fetching.Problem));
        await bench.WaitForAsync(FetchState.None);
        Assert.Equal(bench.Engine, bench.Changer.EngineFolder);
    }

    [AvaloniaFact]
    public async Task AnEngineThatWindowsDoesNotAllowIsKeptForTheNextTry()
    {
        using var bench = await StartAsync();
        bench.Cage.OpenFailure = new(VoiceChangingProblem.EngineNotAllowed, "No.");
        bench.Fetching.Start(bench.Home);
        await bench.WaitForAsync(FetchState.Failed);
        Assert.Equal(FetchProblem.None, bench.Fetching.Problem);
        Assert.False(bench.Fetching.IsOwn);

        bench.Cage.OpenFailure = null;
        bench.Server.Requests.Clear();
        bench.Fetching.Continue();
        await bench.WaitForAsync(FetchState.None);
        Assert.True(bench.Fetching.IsOwn);
        Assert.Empty(bench.Server.Requests);
    }

    // The window's thread is blocked while the app quits.
    [AvaloniaFact]
    public async Task QuittingStopsItAndTheNextStartWaitsForTheUser()
    {
        using var folder = new TemporaryDirectory();
        using (var bench = await StartAsync(folder.Path))
        {
            bench.Compile = cancellation => Task.Delay(Timeout.Infinite, cancellation);
            bench.Fetching.Start(bench.Home);
            await TestApp.WaitUntilAsync(() => bench.IsCompiling);
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bench.App.Quit();
            Assert.False(bench.IsCompiling);
            Assert.InRange(watch.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(4));
        }

        using var next = await StartAsync(folder.Path);
        await next.WaitForAsync(FetchState.Paused);
        Assert.Equal(next.List.DownloadBytes, next.Fetching.Progress.Done);
        Assert.Empty(next.Server.Requests);
        Assert.Null(next.Changer.EngineFolder);
    }

    // As after a crash between the two.
    [AvaloniaFact]
    public async Task ACompleteEngineThatNobodyUsesIsOffered()
    {
        using var bench = await StartAsync();
        bench.Fetching.Start(bench.Home);
        await bench.WaitForAsync(FetchState.None);
        await bench.Changer.RemoveEngineAsync();

        await bench.Fetching.StartAsync();

        Assert.Equal(FetchState.Paused, bench.Fetching.State);
        Assert.Equal(bench.List.DownloadBytes, bench.Fetching.Progress.Done);
        bench.Fetching.Continue();
        await bench.WaitForAsync(FetchState.None);
        Assert.Equal(bench.Engine, bench.Changer.EngineFolder);
    }

    [AvaloniaFact]
    public async Task DeletingTheEngineInUseNeverLetsTheRealVoiceThrough()
    {
        using var bench = await StartAsync(hasVoice: true);
        bench.Fetching.Start(bench.Home);
        await bench.WaitForAsync(FetchState.None);
        bench.Changer.SetOn(true);
        await TestApp.WaitUntilAsync(() => bench.Changer.State == VoiceChangingState.Ready);
        bench.App.Engine.WatchMicrophone();

        var deleting = bench.Fetching.DeleteAsync();
        Assert.False(await bench.Fetching.DeleteAsync());

        Assert.True(await deleting);
        Assert.False(bench.App.Engine.WasMicrophoneHeard);
        Assert.True(bench.App.Services.Audio.Microphone.Muted);
        Assert.False(bench.Changer.IsOn);
        Assert.Equal((VoiceChangingState.NoEngine, FetchState.None), (bench.Changer.State, bench.Fetching.State));
        Assert.False(Directory.Exists(bench.Home));
        Assert.Equal([$"open {bench.Engine}", $"start {bench.Engine}", $"close {bench.Engine}", "delete"], bench.Cage.Calls);
        Assert.Single(bench.Changer.Voices);
    }

    [AvaloniaFact]
    public async Task WhatIsBeingFetchedCanBeDeleted()
    {
        using var bench = await StartAsync();
        bench.Compile = cancellation => Task.Delay(Timeout.Infinite, cancellation);
        bench.Fetching.Start(bench.Home);
        await TestApp.WaitUntilAsync(() => bench.IsCompiling);

        Assert.True(await bench.Fetching.DeleteAsync());

        Assert.Equal(FetchState.None, bench.Fetching.State);
        Assert.False(Directory.Exists(bench.Home));
        Assert.Null(bench.Changer.EngineFolder);
    }

    [AvaloniaFact]
    public async Task WhatCannotBeDeletedNowCanBeLater()
    {
        using var bench = await StartAsync();
        bench.Fetching.Start(bench.Home);
        await bench.WaitForAsync(FetchState.None);
        using (File.Open(Path.Combine(bench.Engine, @"runtime\python.exe"), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(await bench.Fetching.DeleteAsync());
        }

        // Nothing of it was touched, so it could be used again as well.
        Assert.Equal((FetchState.Paused, bench.List.DownloadBytes), (bench.Fetching.State, bench.Fetching.Progress.Done));
        Assert.Null(bench.Changer.EngineFolder);
        Assert.True(await bench.Fetching.DeleteAsync());
        Assert.False(Directory.Exists(bench.Home));
    }

    [AvaloniaFact]
    public async Task TheTimeThatIsLeftComesFromTheLastSeconds()
    {
        var time = new FakeTimeProvider();
        using var bench = await StartAsync(time: time);
        var mayGoOn = new ManualResetEventSlim();
        var content = new HeldStream(new byte[1000], mayGoOn);
        bench.Server.Instead = (_, all) => new(HttpStatusCode.OK) { Content = new StreamContent(content) { Headers = { ContentLength = all.Length } } };
        bench.Fetching.Start(bench.Home);
        bench.Fetching.Update();
        Assert.Null(bench.Fetching.TimeLeft);

        mayGoOn.Set();
        await TestApp.WaitUntilAsync(() =>
        {
            bench.Fetching.Update();
            return bench.Fetching.Progress.Done == 1000;
        });
        Assert.Null(bench.Fetching.TimeLeft);
        time.Advance(TimeSpan.FromSeconds(10));
        bench.Fetching.Update();

        var left = (bench.List.DownloadBytes - 1000) / 100.0;
        Assert.Equal(left, bench.Fetching.TimeLeft!.Value.TotalSeconds, tolerance: 0.01);
        bench.Fetching.Pause();
        await bench.WaitForAsync(FetchState.Paused);
        Assert.Null(bench.Fetching.TimeLeft);
    }

    [AvaloniaFact]
    public async Task UninstallingDeletesWhatWasFetched()
    {
        using var bench = await StartAsync();
        bench.Fetching.Start(bench.Home);
        await bench.WaitForAsync(FetchState.None);
        var other = Path.Combine(bench.App.Directory, "other");
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(other, EngineInstaller.MarkerFileName), "{}");
        var cage = new FakeEngineCage();

        EngineRemoval.Run(new() { Engine = bench.Engine, EngineHome = other }, bench.Home, cage);

        Assert.False(Directory.Exists(bench.Home));
        Assert.False(Directory.Exists(other));
        Assert.Equal(["delete"], cage.Calls);
    }

    [AvaloniaFact]
    public void UninstallingLeavesTheEngineThatTheUserBrought()
    {
        using var folder = new TemporaryDirectory();
        var engine = Path.Combine(folder.Path, "engine");
        Directory.CreateDirectory(engine);
        File.WriteAllText(Path.Combine(engine, "a.txt"), "a");
        var cage = new FakeEngineCage();

        EngineRemoval.Run(new() { Engine = engine, EngineHome = "not a full path" }, Path.Combine(folder.Path, "none"), cage);

        Assert.True(File.Exists(Path.Combine(engine, "a.txt")));
        Assert.Equal([$"close {engine}", "delete"], cage.Calls);
    }

    private static async Task<Bench> StartAsync(string? directory = null, bool hasVoice = false, TimeProvider? time = null)
    {
        var folder = directory is null ? new TemporaryDirectory() : null;
        var bench = new Bench(new TestApp(TestApp.SetUp, directory: directory ?? folder!.Path), folder, time);
        if (hasVoice)
        {
            var model = Path.Combine(bench.App.Directory, "voice.pth");
            await File.WriteAllBytesAsync(model, new byte[1 << 20]);
            await bench.App.StartAsync();
            await bench.Changer.AddAsync([new("Voice", model, null, VoiceTuning.Default)], null, CancellationToken.None);
        }
        else
        {
            await bench.App.StartAsync();
        }

        return bench;
    }

    // Gives nothing until it may, and then nothing more after its end until it is cancelled.
    private sealed class HeldStream(byte[] content, ManualResetEventSlim mayGoOn) : MemoryStream(content)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Run(() => mayGoOn.Wait(cancellationToken), cancellationToken);
            if (Position == Length)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return await base.ReadAsync(buffer, cancellationToken);
        }
    }

    private sealed class Bench : IDisposable
    {
        private readonly TemporaryDirectory? _folder;
        private readonly HttpClient _client;

        public Bench(TestApp app, TemporaryDirectory? folder, TimeProvider? time)
        {
            _folder = folder;
            _client = new(Server);
            App = app;
            var library = new byte[50_000];
            new Random(1).NextBytes(library);
            List = FakeEngine.CreateList(Server, library);
            Home = app.Services.Paths.VoiceEngineDirectory;
            Changer = new(app.Engine, app.Settings, app.Services.Audio, new(app.Services.Paths.VoicesDirectory, _ => { }), Cage, app.Services.Log.Write);
            Fetching = new(app.Settings, app.Services.Audio, Changer, Home, List, new(_client), CompileAsync, () => NvidiaCheck.Suitable, app.Services.Log.Write, time);
            app.Services.VoiceChanging = Changer;
            app.Services.EngineFetching = Fetching;
        }

        public TestApp App { get; }

        public FakeServer Server { get; } = new();

        public FakeEngineCage Cage { get; } = new();

        public EngineList List { get; }

        public string Home { get; }

        public string Engine => Path.Combine(Home, "engine");

        public VoiceChangerControl Changer { get; }

        public EngineFetching Fetching { get; }

        public Func<CancellationToken, Task>? Compile { get; set; }

        public volatile bool IsCompiling;

        public Task WaitForAsync(FetchState state) => TestApp.WaitUntilAsync(() => Fetching.State == state);

        public void Dispose()
        {
            App.Dispose();
            _client.Dispose();
            _folder?.Dispose();
        }

        private async Task CompileAsync(string engine, CancellationToken cancellation)
        {
            IsCompiling = true;
            try
            {
                await (Compile?.Invoke(cancellation) ?? Task.CompletedTask);
            }
            finally
            {
                IsCompiling = false;
            }
        }
    }
}
