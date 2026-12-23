using System.Collections.Immutable;

namespace SoundNation.Core.VoiceChanging;

/// <summary>
/// Finds voices that can be added. It only looks at names and sizes, never into a voice.
/// </summary>
public static class VoiceFinder
{
    /// <summary>
    /// Makes a voice of a file that the user chose, with the index that belongs to it if one is found.
    /// </summary>
    /// <param name="model">The full path of the voice (.pth).</param>
    /// <returns>The voice, or <see langword="null"/> if the file is not there or cannot be one.</returns>
    public static NewVoice? FromFile(string model) => throw new NotImplementedException();

    /// <summary>
    /// Finds the voices of a folder: first those that the presets of Gaming-Voice-Changer name (config\presets\*.json), then the other ones.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <returns>The voices, each model once at most.</returns>
    public static ImmutableArray<NewVoice> FindIn(string folder) => throw new NotImplementedException();
}
