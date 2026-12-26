namespace SoundNation.Core.VoiceChanging.Fetching;

/// <summary>
/// Why an engine cannot be put somewhere.
/// </summary>
public enum PlaceProblem
{
    /// <summary>It can.</summary>
    None,

    /// <summary>The folder is not on a drive of this PC.</summary>
    NotOnThisPC,

    /// <summary>The drive is not one with permissions, which the engine's process needs.</summary>
    NotNtfs,

    /// <summary>OneDrive would upload all of it.</summary>
    Synchronized,

    /// <summary>The path is so long that Python would not find its files.</summary>
    PathTooLong,

    /// <summary>There is something else in the folder.</summary>
    NotEmpty,

    /// <summary>There is too little space.</summary>
    DiskFull,
}

/// <summary>
/// A place for the engine of the voice changer.
/// </summary>
/// <param name="Home">The full path of the folder that is made there.</param>
/// <param name="Problem">Why it cannot be there.</param>
/// <param name="NeededBytes">How much space has to be free while it is fetched.</param>
/// <param name="FreeBytes">How much is, or <see langword="null"/> if nobody knows.</param>
public sealed record EnginePlace(string Home, PlaceProblem Problem, long NeededBytes, long? FreeBytes)
{
    // Windows' limit without the end of the text. Python has no way around it.
    private const int MaxPath = 259;

    // What an engine's home gets before the longest path in the engine: "\engine.new\".
    private const int FolderCharacters = 12;

    // OneDrive tells every program where its folders are.
    private static readonly string[] SynchronizedVariables = ["OneDrive", "OneDriveConsumer", "OneDriveCommercial"];

    /// <summary>
    /// Looks at the place where an engine is to be.
    /// </summary>
    /// <param name="installer">What puts it there.</param>
    /// <param name="list">The engine.</param>
    public static EnginePlace Look(EngineInstaller installer, EngineList list) =>
        Look(installer, list, SynchronizedVariables.Select(Environment.GetEnvironmentVariable), path => new DriveInfo(path).DriveFormat);

    /// <summary>
    /// Does so for tests.
    /// </summary>
    /// <param name="installer">What puts it there.</param>
    /// <param name="list">The engine.</param>
    /// <param name="synchronized">The folders that are uploaded.</param>
    /// <param name="findFormat">Gets the format of a drive.</param>
    internal static EnginePlace Look(EngineInstaller installer, EngineList list, IEnumerable<string?> synchronized, Func<string, string> findFormat)
    {
        ArgumentNullException.ThrowIfNull(installer);
        ArgumentNullException.ThrowIfNull(list);
        var home = installer.Home;
        var needed = installer.AllNeededBytes;
        try
        {
            // Before anything else: another PC that does not answer takes its time.
            if (!EngineFolder.IsOnThisPC(home))
            {
                return new(home, PlaceProblem.NotOnThisPC, needed, null);
            }

            needed = installer.GetNeededBytes();
            var free = installer.FindFreeSpace(home);
            var problem = !string.Equals(findFormat(Path.GetPathRoot(home)!), "NTFS", StringComparison.OrdinalIgnoreCase) ? PlaceProblem.NotNtfs
                : synchronized.Any(folder => IsIn(home, folder)) ? PlaceProblem.Synchronized
                : home.Length + FolderCharacters + list.LongestPath > MaxPath ? PlaceProblem.PathTooLong
                : installer.IsTaken ? PlaceProblem.NotEmpty
                : free < needed ? PlaceProblem.DiskFull
                : PlaceProblem.None;
            return new(home, problem, needed, free);
        }
        catch (Exception exception) when (FolderSearch.IsPathProblem(exception))
        {
            return new(home, PlaceProblem.NotOnThisPC, needed, null);
        }
    }

    private static bool IsIn(string path, string? folder) =>
        !string.IsNullOrWhiteSpace(folder)
        && $"{path}{Path.DirectorySeparatorChar}".StartsWith($"{Path.TrimEndingDirectorySeparator(folder)}{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase);
}
