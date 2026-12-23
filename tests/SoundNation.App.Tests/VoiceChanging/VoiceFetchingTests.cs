using System.Net;
using Avalonia.Headless.XUnit;
using SoundNation.App.VoiceChanging;
using SoundNation.Core.Tests.VoiceChanging.Fetching;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.App.Tests.VoiceChanging;

/// <summary>
/// Fetching free voices, from a stand-in for the internet.
/// </summary>
public sealed class VoiceFetchingTests
{
    [AvaloniaFact]
    public async Task VoicesAreThereWithTheirOriginAndLicense()
    {
        using var bench = await StartAsync();
        var progress = new Progress();

        Assert.Equal(2, await bench.Fetching.AddAsync(bench.Catalog.Voices, progress, CancellationToken.None));

        Assert.Equal(["Man, Irish", "Woman, Scottish"], bench.Changer.Voices.Select(voice => voice.Name).Order(StringComparer.Ordinal));
        var folder = bench.App.Services.Paths.VoicesDirectory;
        var texts = Directory.EnumerateFiles(folder, "*.json", SearchOption.AllDirectories).Select(File.ReadAllText).ToList();
        Assert.Contains(texts, text => text.Contains("Recordings of p1", StringComparison.Ordinal) && text.Contains("CC BY 4.0", StringComparison.Ordinal));
        Assert.Contains(texts, text => text.Contains("Recordings of p2", StringComparison.Ordinal));
        Assert.Empty(Directory.EnumerateFileSystemEntries(bench.Folder));
        Assert.Equal(1, progress.Values[^1]);
        Assert.Equal(progress.Values.Order(), progress.Values);
    }

    [AvaloniaFact]
    public async Task WhatWasAddedBeforeAFailureStays()
    {
        using var bench = await StartAsync();
        bench.Server.Instead = (request, _) => request.RequestUri!.AbsolutePath.EndsWith("p2.index", StringComparison.Ordinal) ? new(HttpStatusCode.NotFound) : null;

        var failure = await Assert.ThrowsAsync<FetchException>(() => bench.Fetching.AddAsync(bench.Catalog.Voices, null, CancellationToken.None));

        Assert.Equal(FetchProblem.Gone, failure.Problem);
        Assert.Equal("Woman, Scottish", Assert.Single(bench.Changer.Voices).Name);

        bench.Server.Instead = null;
        bench.Server.Requests.Clear();
        Assert.Equal(1, await bench.Fetching.AddAsync([bench.Catalog.Voices[1]], null, CancellationToken.None));
        Assert.Equal(["p2.index"], bench.Server.Requests.Select(request => request.Name));
        Assert.Equal(2, bench.Changer.Voices.Length);
    }

    [AvaloniaFact]
    public async Task StoppingKeepsWhatIsComplete()
    {
        using var bench = await StartAsync();
        using var stop = new CancellationTokenSource();
        bench.Server.Instead = (request, _) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("p2.pth", StringComparison.Ordinal))
            {
                stop.Cancel();
            }

            return null;
        };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => bench.Fetching.AddAsync(bench.Catalog.Voices, null, stop.Token));

        Assert.Equal("Woman, Scottish", Assert.Single(bench.Changer.Voices).Name);
        var mine = Path.Combine(bench.Folder, "mine.part");
        File.WriteAllText(mine, "mine");
        await bench.Fetching.CleanAsync();
        Assert.Equal([mine], Directory.EnumerateFileSystemEntries(bench.Folder));
        File.Delete(mine);
        await bench.Fetching.CleanAsync();
        Assert.False(Directory.Exists(bench.Folder));
        await bench.Fetching.CleanAsync();
    }

    private static async Task<Bench> StartAsync()
    {
        var bench = new Bench();
        await bench.App.StartAsync();
        return bench;
    }

    // Unlike the one of .NET, it tells everything at once.
    private sealed class Progress : IProgress<double>
    {
        public List<double> Values { get; } = [];

        public void Report(double value) => Values.Add(value);
    }

    private sealed class Bench : IDisposable
    {
        private readonly TemporaryDirectory _folder = new();
        private readonly HttpClient _client;

        public Bench()
        {
            _client = new(Server);
            App = new(TestApp.SetUp, directory: _folder.Path);
            Folder = App.Services.Paths.VoiceDownloadsDirectory;
            Changer = new(App.Engine, App.Settings, App.Services.Audio, new(App.Services.Paths.VoicesDirectory, _ => { }), new FakeEngineCage(), App.Services.Log.Write);
            App.Services.VoiceChanging = Changer;
            Catalog = new("Recordings of {0}", "CC BY 4.0", [Create("p1", "Woman, Scottish", 1), Create("p2", "Man, Irish", 2)]);
            Fetching = new(Catalog, new(_client), Folder, Changer, App.Services.Log.Write);
        }

        public TestApp App { get; }

        public FakeServer Server { get; } = new();

        public string Folder { get; }

        public VoiceChangerControl Changer { get; }

        public VoiceCatalog Catalog { get; }

        public VoiceFetching Fetching { get; }

        public void Dispose()
        {
            App.Dispose();
            _client.Dispose();
            _folder.Dispose();
        }

        private CatalogVoice Create(string speaker, string name, byte content)
        {
            var model = new byte[1 << 20];
            var index = new byte[1 << 12];
            (model[0], index[0]) = (content, content);
            return new(speaker, name, Server.Add(speaker + ".pth", model), Server.Add(speaker + ".index", index));
        }
    }
}
