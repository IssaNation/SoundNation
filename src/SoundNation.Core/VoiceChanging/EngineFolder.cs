using System.Collections.Immutable;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.Core.VoiceChanging;

/// <summary>
/// Finds the RVC engine in a folder that the user chose. It only looks, and changes nothing.
/// </summary>
public static class EngineFolder
{
    // A whole drive has about a thousand folders at this depth.
    private const int MaxFolders = 5000;

    // The weights of the model that hears what is said. They come in two kinds, and one of them is enough.
    private static readonly string[] SpeechWeights = [@"assets\hubert_base\pytorch_model.bin", @"assets\hubert_base\model.safetensors"];

    /// <summary>
    /// Gets the files that the voice changer's process needs, or that stand for a part of the engine, below its folder. Beside these it needs
    /// the weights in <c>assets\hubert_base</c>: <c>pytorch_model.bin</c> or <c>model.safetensors</c>.
    /// </summary>
    public static ImmutableArray<string> RequiredFiles { get; } =
    [
        @"runtime\python.exe",
        @"infer\rtrvc.py",
        @"infer\hubert.py",
        @"infer\rmvpe.py",
        @"infer\module\models.py",
        @"tools\cuda_graph.py",
        @"tools\file_io.py",
        @"i18n\i18n.py",
        @"configs\config.py",

        // The engine reads all five when it starts, whatever the voice is.
        @"configs\v1\32k.json",
        @"configs\v1\40k.json",
        @"configs\v1\48k.json",
        @"configs\v2\32k.json",
        @"configs\v2\48k.json",
        @"assets\hubert_base\config.json",
        @"assets\rmvpe\rmvpe.pt",
    ];

    /// <summary>
    /// Tells whether a folder is that of the engine: it has everything that the voice changer needs.
    /// </summary>
    /// <remarks>
    /// The engine's folder gets a permission, which all in it inherits. So one on another PC is none, and one that is a link or
    /// has a part of the engine behind a link is none either.
    /// </remarks>
    /// <param name="folder">The full path of the folder.</param>
    public static bool IsEngine(string folder)
    {
        try
        {
            return IsOnThisPC(folder)
                && RequiredFiles.All(file => File.Exists(Path.Combine(folder, file)))
                && SpeechWeights.Any(file => File.Exists(Path.Combine(folder, file)))
                && !HasLink(folder);
        }
        catch (Exception exception) when (FolderSearch.IsPathProblem(exception))
        {
            return false;
        }
    }

    /// <summary>
    /// Finds the engine in a folder, or up to two folders deeper. One that SoundNation has not finished yet is none.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <returns>The full path of the engine's folder, or <see langword="null"/> if there is none.</returns>
    public static string? Find(string folder)
    {
        try
        {
            return IsOnThisPC(folder) && !IsLink(folder)
                ? FolderSearch.Walk(Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)), depth: 2, MaxFolders).FirstOrDefault(found => IsEngine(found) && !EngineInstaller.IsUnfinished(found))
                : null;
        }
        catch (Exception exception) when (FolderSearch.IsPathProblem(exception))
        {
            return null;
        }
    }

    /// <summary>
    /// Tells whether a folder is on a drive of this PC.
    /// </summary>
    /// <param name="folder">The path of the folder. It need not exist.</param>
    /// <exception cref="IOException">The drive is not there.</exception>
    internal static bool IsOnThisPC(string? folder) => folder is not null
        && Path.IsPathFullyQualified(folder)
        && Path.GetFullPath(folder) is var full

        // Two separators begin the path of another PC, and also spellings such as \\?\C:\ that nobody chooses.
        && !full.StartsWith(@"\\", StringComparison.Ordinal)
        && new DriveInfo(Path.GetPathRoot(full)!).DriveType != DriveType.Network;

    private static bool HasLink(string folder) => RequiredFiles
        .SelectMany(file => new[] { Path.GetDirectoryName(file)!, Path.GetDirectoryName(Path.GetDirectoryName(file))! })
        .Distinct()
        .Any(part => IsLink(Path.Combine(folder, part)));

    // Not by the attribute, which folders in OneDrive have too.
    private static bool IsLink(string folder) => new DirectoryInfo(Path.TrimEndingDirectorySeparator(folder)).LinkTarget is not null;
}
