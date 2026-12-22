using System.Collections.Immutable;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Library;

namespace SoundNation.Core.Packs;

/// <summary>
/// The content of <c>pack.json</c>, as docs/pack-format.md describes it.
/// </summary>
/// <remarks>
/// These are not the library's records: those keep keys they do not know, which would carry a stranger's
/// data into the library, or the user's out of it.
/// </remarks>
internal sealed record PackManifest
{
    public const string FormatName = "soundnation-pack";
    public const int CurrentVersion = 1;

    public string? Format { get; init; }

    public int Version { get; init; }

    public string? Name { get; init; }

    public string? Author { get; init; }

    public string? License { get; init; }

    public string? Description { get; init; }

    public ImmutableArray<PackSound> Sounds { get; init; } = [];
}

/// <summary>
/// The part of the file every version can read, whatever a newer one changed in the rest.
/// </summary>
internal sealed record PackHeader
{
    public string? Format { get; init; }

    public int Version { get; init; }
}

internal sealed record PackSound
{
    public string? Name { get; init; }

    public PackMedia? Media { get; init; }

    public double VolumeDb { get; init; }

    public bool? Normalize { get; init; }

    public string? Color { get; init; }

    public string? Emoji { get; init; }

    public PackImage? Image { get; init; }

    public PackPlay? Play { get; init; }

    public PackTrim? Trim { get; init; }

    public static PackSound From(Sound sound, bool withImage) => new()
    {
        Name = sound.Name,
        Media = new() { Sha256 = sound.Media!.Sha256, Extension = sound.Media.Extension, ByteLength = sound.Media.ByteLength },
        VolumeDb = sound.VolumeDb,
        Normalize = sound.Normalize,
        Color = sound.Color,
        Emoji = sound.Emoji,
        Image = withImage ? new() { Sha256 = sound.Image!.Sha256 } : null,
        Play = sound.Play is not { } play ? null : new()
        {
            Mode = play.Mode,
            Loop = play.Loop,
            Audience = play.Audience,
            StopOthers = play.StopOthers,
            MuteMicrophone = play.MuteMicrophone,
        },
        Trim = sound.Trim is not { } trim ? null : new() { Start = trim.Start, End = trim.End, FadeIn = trim.FadeIn, FadeOut = trim.FadeOut },
    };

    /// <summary>
    /// Gets the sound with every value cleaned like the library's own, still without an ID. Its file and its picture
    /// are as the pack names them, so the caller has to check them.
    /// </summary>
    public Sound ToSound()
    {
        var media = Media is null ? null : new SoundMedia { Sha256 = Media.Sha256 ?? "", Extension = Media.Extension ?? "", ByteLength = Media.ByteLength };
        var play = Play is null ? SoundPlaySettings.Default : new()
        {
            Mode = Play.Mode,
            Loop = Play.Loop,
            Audience = Play.Audience,
            StopOthers = Play.StopOthers,
            MuteMicrophone = Play.MuteMicrophone,
        };
        return new()
        {
            Name = LibraryNames.ForSound(Name, media: null),
            Media = media,
            VolumeDb = LibraryRepair.RepairVolume(VolumeDb),
            Normalize = Normalize,
            Color = Color is not null && SoundPalette.Names.Contains(Color) ? Color : null,
            Emoji = LibraryNames.ForEmoji(Emoji),
            Image = Image is null ? null : new() { Sha256 = Image.Sha256 ?? "" },
            Play = play == SoundPlaySettings.Default ? null : play,
            Trim = Trim is null ? null : SoundTrim.Repair(new() { Start = Trim.Start, End = Trim.End, FadeIn = Trim.FadeIn, FadeOut = Trim.FadeOut }),
        };
    }
}

internal sealed record PackMedia
{
    public string? Sha256 { get; init; }

    public string? Extension { get; init; }

    public long ByteLength { get; init; }
}

internal sealed record PackImage
{
    public string? Sha256 { get; init; }
}

internal sealed record PackPlay
{
    public PlayMode Mode { get; init; }

    public bool Loop { get; init; }

    public SoundAudience Audience { get; init; }

    public bool StopOthers { get; init; }

    public bool MuteMicrophone { get; init; }
}

internal sealed record PackTrim
{
    public double Start { get; init; }

    public double? End { get; init; }

    public double FadeIn { get; init; }

    public double FadeOut { get; init; }
}

// Source-generated serialization: no reflection, so it is trim- and Native AOT-safe.
[JsonSerializable(typeof(PackManifest))]
[JsonSerializable(typeof(PackHeader))]
internal sealed partial class PackJsonContext : JsonSerializerContext
{
    public const int MaxDepth = 16;

    /// <summary>
    /// How <c>pack.json</c> is read and written. Stricter than the library file, which people edit by hand.
    /// </summary>
    public static PackJsonContext Strict { get; } = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        MaxDepth = MaxDepth,
        AllowDuplicateProperties = false,
    });
}
