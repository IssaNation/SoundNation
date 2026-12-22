using Microsoft.Extensions.Time.Testing;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;

namespace SoundNation.Audio.Tests.Library;

/// <summary>A library in a temporary folder with a cache whose decoder and clock the test controls.</summary>
public abstract class LibraryTestBase : IAsyncLifetime
{
    /// <summary>A frame's size in memory.</summary>
    protected const int FrameBytes = 8;

    private readonly string _root = Path.Combine(Path.GetTempPath(), "SoundNation.Tests", Guid.NewGuid().ToString("N"));

    private protected static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    private protected SoundLibrary Library { get; private set; } = null!;

    private protected SoundCache Cache { get; private set; } = null!;

    private protected ControlledDecoder Decoder { get; } = new();

    private protected FakeTimeProvider Clock { get; } = new();

    private protected string MediaFolder => Path.Combine(_root, "Library", "Media");

    public async ValueTask InitializeAsync()
    {
        Library = await SoundLibrary.OpenAsync(Path.Combine(_root, "Library"), cancellationToken: Cancellation);
        UseCache(budgetBytes: 1 << 20);
    }

    public async ValueTask DisposeAsync()
    {
        Cache.Dispose();
        Decoder.Dispose();
        await Library.DisposeAsync();
        Assert.True(await EndsAsync(() => Decoder.Threads.All(thread => !thread.IsAlive)), "A decoding thread did not end.");
        Directory.Delete(_root, recursive: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Waits until something has happened on another thread.</summary>
    private protected static async Task<bool> EndsAsync(Func<bool> condition)
    {
        for (var i = 0; i < 3000 && !condition(); i++)
        {
            await Task.Delay(10, CancellationToken.None);
        }

        return condition();
    }

    private protected void UseCache(long budgetBytes)
    {
        Cache?.Dispose();
        Cache = new SoundCache(Library, budgetBytes, log: null, (file, _, options, cancellation) => Decoder.Decode(file, options, cancellation), Clock);
    }

    /// <summary>Writes a file to import, by default one the decoder understands.</summary>
    private protected string Source(string name, int frames = 1000, string? content = null, string folder = "source", string extension = ".mp3")
    {
        var path = Path.Combine(_root, folder, name + extension);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content ?? $"{name} {frames}");
        return path;
    }

    /// <summary>Adds a sound to the library without the importer. The cache begins to load it on its own.</summary>
    private protected async Task<Sound> AddAsync(string name, int frames = 1000, SoundAnalysis? analysis = null, string? content = null)
    {
        using var stored = await Library.Media.StoreAsync(Source(name, frames, content), Cancellation);
        return Library.AddSound(stored, analysis);
    }

    private protected string MediaPath(Sound sound) => Path.Combine(MediaFolder, sound.Media!.FileName);
}
