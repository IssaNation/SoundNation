namespace SoundNation.Core.VoiceChanging;

/// <summary>
/// Finds the RVC engine in a folder that the user chose. It only looks, and changes nothing.
/// </summary>
public static class EngineFolder
{
    /// <summary>
    /// Tells whether a folder is that of the engine: it has everything that the voice changer needs.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    public static bool IsEngine(string folder) => throw new NotImplementedException();

    /// <summary>
    /// Finds the engine in a folder, or up to two folders deeper.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <returns>The full path of the engine's folder, or <see langword="null"/> if there is none.</returns>
    public static string? Find(string folder) => throw new NotImplementedException();
}
