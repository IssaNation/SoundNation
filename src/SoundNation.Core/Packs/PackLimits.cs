namespace SoundNation.Core.Packs;

/// <summary>
/// The most a sound pack may hold. A pack can come from a stranger, so nothing in it is read without a limit.
/// </summary>
internal sealed record PackLimits
{
    public static PackLimits Default { get; } = new();

    /// <summary>Gets the most sounds in a pack.</summary>
    public int MaxSounds { get; init; } = 1000;

    /// <summary>Gets the largest pack file.</summary>
    public long MaxFileBytes { get; init; } = 2L << 30;

    /// <summary>Gets the most that is unpacked from one pack, in all.</summary>
    public long MaxTotalBytes { get; init; } = 2L << 30;

    /// <summary>Gets the most files in the ZIP file: a sound and a picture for each sound, and some room.</summary>
    public int MaxEntries { get; init; } = 2500;

    /// <summary>Gets the largest list of files in the ZIP file.</summary>
    public int MaxDirectoryBytes { get; init; } = 1 << 20;

    /// <summary>Gets the largest <c>pack.json</c>.</summary>
    public int MaxManifestBytes { get; init; } = 4 << 20;

    /// <summary>Gets the longest all sounds of a pack may be together.</summary>
    public TimeSpan MaxDuration { get; init; } = TimeSpan.FromHours(10);
}
