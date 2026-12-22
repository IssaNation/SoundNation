using System.Collections.Immutable;

namespace SoundNation.Core.Library;

/// <summary>
/// Makes a library document that was read keep the rules the rest of the program relies on: every ID
/// unique, no board with an unknown sound, only values in range. Hand edits and other programs break them.
/// </summary>
internal static class LibraryRepair
{
    /// <summary>
    /// Repairs a document.
    /// </summary>
    /// <returns>The document, and how many things had to be changed.</returns>
    public static (LibraryDocument Document, int Repairs) Apply(LibraryDocument document)
    {
        // The program always writes both lists, so a missing one is a change by someone else.
        var repairs = (document.Sounds.IsDefault ? 1 : 0) + (document.Boards.IsDefault ? 1 : 0);

        var soundIds = new HashSet<SoundId>();
        var sounds = ImmutableArray.CreateBuilder<Sound>();
        foreach (var sound in document.Sounds.IsDefault ? [] : document.Sounds)
        {
            // A hand edit can put null in a list, whatever the type says.
            if (sound is null)
            {
                repairs++;
                continue;
            }

            var repaired = Repair(sound);
            if (repaired.Id.IsEmpty || !soundIds.Add(repaired.Id))
            {
                repaired = repaired with { Id = SoundId.New() };
                soundIds.Add(repaired.Id);
            }

            repairs += repaired == sound ? 0 : 1;
            sounds.Add(repaired);
        }

        var boardIds = new HashSet<BoardId>();
        var boards = ImmutableArray.CreateBuilder<Board>();
        foreach (var board in document.Boards.IsDefault ? [] : document.Boards)
        {
            if (board is null)
            {
                repairs++;
                continue;
            }

            var repaired = board with
            {
                Name = LibraryNames.ForBoard(board.Name, boards.Count),
                Items = KeepValidItems(board.Items, soundIds),
            };
            if (repaired.Id.IsEmpty || !boardIds.Add(repaired.Id))
            {
                repaired = repaired with { Id = BoardId.New() };
                boardIds.Add(repaired.Id);
            }

            repairs += repaired == board ? 0 : 1;
            boards.Add(repaired);
        }

        // Migrations from an older version go here, one step per version. Version 1 is the first.
        var schemaVersion = Math.Max(document.SchemaVersion, LibraryDocument.CurrentSchemaVersion);
        repairs += schemaVersion == document.SchemaVersion ? 0 : 1;

        return (document with { SchemaVersion = schemaVersion, Sounds = sounds.ToImmutable(), Boards = boards.ToImmutable() }, repairs);
    }

    /// <summary>
    /// Gets measurements that can be stored and used, or <see langword="null"/> if these cannot, so the
    /// sound is measured again.
    /// </summary>
    public static SoundAnalysis? Repair(SoundAnalysis? analysis) =>
        analysis is { FrameCount: > 0, AudibleStartFrame: >= 0 }
        && analysis.AudibleStartFrame <= analysis.AudibleEndFrame
        && analysis.AudibleEndFrame <= analysis.FrameCount
        && double.IsFinite(analysis.IntegratedLufs ?? 0)
        && double.IsFinite(analysis.TruePeakDbtp ?? 0)
            ? analysis
            : null;

    /// <summary>
    /// Brings a volume into range. Not a number means 0 dB.
    /// </summary>
    public static double RepairVolume(double volumeDb) =>
        double.IsNaN(volumeDb) ? 0 : Math.Clamp(volumeDb, PlaybackGain.MinVolumeDb, PlaybackGain.MaxVolumeDb);

    private static Sound Repair(Sound sound) => sound with
    {
        Name = LibraryNames.ForSound(sound.Name, sound.Media),
        Media = sound.Media is { IsValid: true } media
            ? media with { OriginalFileName = LibraryNames.ForFile(media.OriginalFileName) }
            : null,
        Analysis = Repair(sound.Analysis),
        VolumeDb = RepairVolume(sound.VolumeDb),
    };

    // The same array when nothing had to go, so the board compares equal to the one read.
    private static ImmutableArray<BoardItem> KeepValidItems(ImmutableArray<BoardItem> items, HashSet<SoundId> known)
    {
        if (items.IsDefault)
        {
            return [];
        }

        var seen = new HashSet<SoundId>();
        var kept = items.Where(item => item is not null && known.Contains(item.Sound) && seen.Add(item.Sound)).ToImmutableArray();
        return kept.Length == items.Length ? items : kept;
    }
}
