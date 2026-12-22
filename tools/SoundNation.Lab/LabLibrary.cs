using SoundNation.Audio;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;
using SoundNation.Core.Settings;

namespace SoundNation.Lab;

/// <summary>
/// A sound library named on the command line, with its cache and a player on the Lab's engine, put together
/// as in the app and with the app's default settings.
/// </summary>
internal sealed class LabLibrary : IAsyncDisposable
{
    private LabLibrary(SoundLibrary library, IAudioEngine engine, TextWriter output)
    {
        Library = library;
        Cache = new SoundCache(library, Settings.EffectiveMemoryBudgetBytes, line => output.WriteLine($"log: {line}"));
        Player = new LibrarySoundPlayer(library, Cache, engine, Settings);
    }

    public static SoundSettings Settings { get; } = new();

    public SoundLibrary Library { get; }

    public SoundCache Cache { get; }

    public LibrarySoundPlayer Player { get; }

    /// <summary>Opens the library in a folder.</summary>
    /// <param name="path">The folder; never the user's own library.</param>
    /// <param name="engine">The engine to play on.</param>
    /// <param name="output">Receives the library's log.</param>
    /// <param name="forImport">Whether to create a library if there is none, and to refuse one that cannot be changed.</param>
    /// <exception cref="LabUsageException">There is no usable library.</exception>
    public static async Task<LabLibrary> OpenAsync(string path, IAudioEngine engine, TextWriter output, bool forImport)
    {
        var folder = LibraryCommands.LibraryFolder(path);
        if (!forImport && !File.Exists(Path.Combine(folder, SoundLibrary.DocumentFileName)))
        {
            throw new LabUsageException($"There is no library in '{folder}'. Make one with 'library import'.");
        }

        var library = await SoundLibrary.OpenAsync(folder, log: line => output.WriteLine($"log: {line}"));
        if (forImport && library.ReadOnlyReason != LibraryReadOnlyReason.None)
        {
            await library.DisposeAsync();
            throw new LabUsageException($"The library in '{folder}' cannot be changed ({library.ReadOnlyReason}).");
        }

        return new LabLibrary(library, engine, output);
    }

    /// <summary>Gets the linear gain the player should use for a sound.</summary>
    public static float GainOf(Sound sound) => PlaybackGain.Linear(
        sound.Analysis, sound.VolumeDb, sound.Normalize ?? Settings.EffectiveNormalize, Settings.EffectiveTargetLufs);

    public async ValueTask DisposeAsync()
    {
        Player.Dispose();
        Cache.Dispose();
        await Library.DisposeAsync();
    }
}
