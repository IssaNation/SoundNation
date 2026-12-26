using System.Collections.Immutable;
using System.Text.Json;
using System.Text.RegularExpressions;
using SoundNation.Core.Library;

namespace SoundNation.Core.VoiceChanging;

/// <summary>
/// Finds voices that can be added. It only looks at names and sizes, never into a voice.
/// </summary>
public static partial class VoiceFinder
{
    /// <summary>The size below which a file is no voice.</summary>
    internal const long MinModelBytes = 1L << 20;

    /// <summary>The size above which a file is no voice.</summary>
    internal const long MaxModelBytes = 4L << 30;

    private const string ModelExtension = ".pth";
    private const string IndexExtension = ".index";
    private const int MaxPresetBytes = 64 << 10;
    private const int MaxDepth = 4;
    private const int MaxFolders = 5000;
    private const int MaxFiles = 1000;

    /// <summary>
    /// Makes a voice of a file that the user chose, with the index that belongs to it if one is found.
    /// </summary>
    /// <param name="model">The full path of the voice (.pth).</param>
    /// <returns>The voice, or <see langword="null"/> if the file is not there or cannot be one.</returns>
    public static NewVoice? FromFile(string model)
    {
        try
        {
            if (model is null || !Path.IsPathFullyQualified(model) || !HasExtension(model, ModelExtension))
            {
                return null;
            }

            var file = new FileInfo(Path.GetFullPath(model));
            return file is { Exists: true, Length: >= MinModelBytes and <= MaxModelBytes }
                ? Create(VoiceLibrary.CleanName(NameOf(file.FullName)), file, FindIndex(file.FullName), VoiceTuning.Default)
                : null;
        }
        catch (Exception exception) when (FolderSearch.IsPathProblem(exception))
        {
            return null;
        }
    }

    /// <summary>
    /// Finds the voices of a folder: first those that the presets of Gaming-Voice-Changer name (config\presets\*.json), then the other ones.
    /// </summary>
    /// <param name="folder">The full path of the folder.</param>
    /// <returns>The voices, each model once at most. Both kinds are sorted by name.</returns>
    public static ImmutableArray<NewVoice> FindIn(string folder)
    {
        try
        {
            if (folder is null || !Path.IsPathFullyQualified(folder))
            {
                return [];
            }

            folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            var presets = FindPresets(folder).DistinctBy(voice => voice.Model, StringComparer.OrdinalIgnoreCase).ToList();
            var known = presets.Select(voice => voice.Model).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var others = FolderSearch.Walk(folder, MaxDepth, MaxFolders, HasNoVoices)
                .SelectMany(folder => FolderSearch.FindFiles(folder, "*" + ModelExtension, MaxFiles))
                .Where(model => !known.Contains(model))
                .Select(FromFile)
                .OfType<NewVoice>()
                .Take(MaxFiles);
            return [.. Sort(presets), .. Sort(others.GroupBy(voice => voice.Name, StringComparer.OrdinalIgnoreCase).SelectMany(TellApart))];
        }
        catch (Exception exception) when (FolderSearch.IsPathProblem(exception))
        {
            return [];
        }
    }

    // What RVC puts behind the name of a voice that it saves during the training: _e200_s27000.
    [GeneratedRegex(@"(?<=.)_e\d+(_s\d+)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ModelEnding();

    // What it puts around the name of an index: added_IVF3463_Flat_nprobe_1_name_v2.
    [GeneratedRegex(@"^(.*_)?added_IVF\d+_Flat_nprobe_\d+_|_v[12]$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex IndexDecoration();

    private static bool HasExtension(string path, string extension) => Path.GetExtension(path).Equals(extension, StringComparison.OrdinalIgnoreCase);

    private static string NameOf(string model) => ModelEnding().Replace(Path.GetFileNameWithoutExtension(model), "");

    private static NewVoice Create(string name, FileInfo model, FileInfo? index, VoiceTuning tuning) =>
        new(name, model.FullName, index?.FullName, index is null ? tuning with { IndexRate = 0 } : tuning) { Bytes = model.Length + (index?.Length ?? 0) };

    private static IEnumerable<NewVoice> Sort(IEnumerable<NewVoice> voices) =>
        voices.OrderBy(voice => voice.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(voice => voice.Model, StringComparer.OrdinalIgnoreCase);

    // Several states of one training have the same name without their endings, and the user has to choose between them.
    private static IEnumerable<NewVoice> TellApart(IEnumerable<NewVoice> sameName)
    {
        var voices = sameName.ToList();
        return voices.Count == 1 ? voices : voices.Select(voice => voice with { Name = VoiceLibrary.CleanName(Path.GetFileNameWithoutExtension(voice.Model)) });
    }

    private static FileInfo? FindIndex(string model)
    {
        var (folder, name) = (Path.GetDirectoryName(model)!, NameOf(model));
        var beside = FindIndexes(folder);
        if (ChooseNamed(beside, name) is { } named)
        {
            return named;
        }

        // The only one there is, unless it has the name of another voice beside it.
        if (beside is [var only] && !FolderSearch.FindFiles(folder, "*" + ModelExtension, MaxFiles).Exists(other => ChooseNamed(beside, NameOf(other)) is not null))
        {
            return only;
        }

        // Where RVC keeps them: the voices are in assets\weights, and what the training made is in logs.
        if (!Path.GetFileName(folder).Equals("weights", StringComparison.OrdinalIgnoreCase)
            || Path.GetDirectoryName(folder) is not { } assets
            || !Path.GetFileName(assets).Equals("assets", StringComparison.OrdinalIgnoreCase)
            || Path.GetDirectoryName(assets) is not { } engine)
        {
            return null;
        }

        var trained = FindIndexes(Path.Combine(engine, "logs", name));
        return ChooseNamed(trained, name)
            ?? (trained is [var onlyTrained] ? onlyTrained : ChooseNamed(FindIndexes(Path.Combine(assets, "indices")), name));
    }

    private static List<FileInfo> FindIndexes(string folder) =>
        [.. FolderSearch.FindFiles(folder, "*" + IndexExtension, MaxFiles).Select(path => new FileInfo(path)).Where(IsIndex)];

    // One that is called "trained" is what RVC made on the way to the one that is called "added": nothing is in it yet.
    private static bool IsIndex(FileInfo file) => file is { Exists: true, Length: > 0 }
        && HasExtension(file.Name, IndexExtension)
        && !file.Name.StartsWith("trained_", StringComparison.OrdinalIgnoreCase)
        && !file.Name.Contains("trained_IVF", StringComparison.OrdinalIgnoreCase);

    // The shortest name that has it is the one with the least that is not of this voice.
    private static FileInfo? ChooseNamed(List<FileInfo> indexes, string name) => indexes
        .Select(file => (File: file, Name: IndexDecoration().Replace(Path.GetFileNameWithoutExtension(file.Name), "")))
        .Where(index => index.Name.Contains(name, StringComparison.OrdinalIgnoreCase))
        .OrderBy(index => index.Name.Length)
        .FirstOrDefault().File;

    // An engine comes with models to train from, and the training leaves its own. None of them is a voice, though they have the same extension.
    private static bool HasNoVoices(string folder)
    {
        var parent = Path.GetDirectoryName(folder);
        return Path.GetFileName(folder).ToUpperInvariant() switch
        {
            "RUNTIME" or "LOGS" => IsLikeEngine(parent),
            "WEIGHTS" => false,
            _ => Path.GetFileName(parent)?.Equals("assets", StringComparison.OrdinalIgnoreCase) == true && IsLikeEngine(Path.GetDirectoryName(parent)),
        };
    }

    // Also one that the voice changer cannot use, such as an older one.
    private static bool IsLikeEngine(string? folder) => folder is not null && Directory.Exists(Path.Combine(folder, "assets", "weights"));

    private static IEnumerable<NewVoice> FindPresets(string folder)
    {
        var project = new[] { folder, Path.GetDirectoryName(folder) }
            .Concat(FolderSearch.Walk(folder, depth: 1, MaxFolders))
            .OfType<string>()
            .FirstOrDefault(folder => Directory.Exists(PresetsOf(folder)));
        return project is null ? [] : FolderSearch.FindFiles(PresetsOf(project), "*.json", MaxFiles).Select(file => ReadPreset(file, project)).OfType<NewVoice>();

        static string PresetsOf(string folder) => Path.Combine(folder, "config", "presets");
    }

    // Presets can be from anywhere, like voices.
    private static NewVoice? ReadPreset(string file, string project)
    {
        try
        {
            using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            if (stream.Length > MaxPresetBytes
                || JsonSerializer.Deserialize(stream, VoiceJsonContext.Default.VoicePresetFile) is not { Settings: { } settings } preset
                || FindFile(project, settings.Model) is not { } model
                || FromFile(model) is not { } voice)
            {
                return null;
            }

            var index = voice.Index;
            if (!string.IsNullOrWhiteSpace(settings.Index))
            {
                if (FindFile(project, settings.Index) is not { } named)
                {
                    return null;
                }

                index = IsIndex(new(named)) ? named : index;
            }

            var usual = VoiceTuning.Default;
            var tuning = new VoiceTuning(
                settings.Pitch ?? usual.Pitch,
                settings.Formant ?? usual.Formant,
                settings.IndexRate ?? usual.IndexRate,
                settings.VolumeRate ?? usual.VolumeRate).Clamp();
            var name = LibraryNames.Clean(preset.Label, VoiceLibrary.MaxNameLength);
            return Create(name.Length > 0 ? name : voice.Name, new(voice.Model), index is null ? null : new(index), tuning) with { IsPreset = true };
        }
        catch (Exception exception) when (exception is JsonException || FolderSearch.IsPathProblem(exception))
        {
            return null;
        }
    }

    // A path may name a place on this PC, or one in the project. Even to look for a file on another PC would tell that one who the user is.
    private static string? FindFile(string project, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        if (Path.IsPathRooted(path))
        {
            return Path.IsPathFullyQualified(path) && Path.GetFullPath(path) is var full && !full.StartsWith(@"\\", StringComparison.Ordinal) ? full : null;
        }

        var inside = Path.GetFullPath(Path.Combine(project, path));
        return inside.StartsWith(Path.TrimEndingDirectorySeparator(project) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ? inside : null;
    }
}
