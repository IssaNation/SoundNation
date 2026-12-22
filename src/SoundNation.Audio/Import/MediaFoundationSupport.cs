using NAudio.MediaFoundation;

namespace SoundNation.Audio.Import;

/// <summary>
/// What Windows can decode on this PC. MP3, AAC, M4A and FLAC files need it; WAV, Ogg Vorbis and Opus
/// do not.
/// </summary>
/// <remarks>
/// The N editions of Windows come without Media Foundation until the Media Feature Pack is installed.
/// </remarks>
public static class MediaFoundationSupport
{
    // The Media Foundation subtype of Vorbis, which NAudio does not name.
    private static readonly Guid VorbisSubtype = new("8D2FD10B-5841-4A6B-8905-588FEC1ADED9");

    // Started once and never shut down: it belongs to the process, and decoders can run at any time.
    private static readonly Lazy<string?> Startup = new(Start);

    private static readonly Lazy<IReadOnlyList<MediaFoundationCodec>> Codecs = new(ListCodecs);

    /// <summary>
    /// Gets why Media Foundation cannot be used, or <see langword="null"/> when it can.
    /// </summary>
    public static string? UnavailableReason => Startup.Value;

    /// <summary>
    /// Gets the installed audio decoders. Empty when Media Foundation cannot be used.
    /// </summary>
    public static IReadOnlyList<MediaFoundationCodec> InstalledCodecs => Codecs.Value;

    /// <summary>
    /// Gets whether an installed decoder reads a format.
    /// </summary>
    /// <param name="format">A format as named in <see cref="MediaFoundationCodec.Formats"/>, for example "MP3", "AAC" or "FLAC".</param>
    /// <returns><see langword="true"/> when one does.</returns>
    public static bool CanDecode(string format) => InstalledCodecs.Any(codec => codec.Formats.Contains(format, StringComparer.OrdinalIgnoreCase));

    private static string? Start()
    {
        try
        {
            MediaFoundationApi.Startup();
            return null;
        }
        catch (Exception exception)
        {
            // A missing DLL, a missing function or an error code, depending on the edition.
            return $"Media Foundation did not start: {exception.GetType().Name} 0x{exception.HResult:X8}: {exception.Message}";
        }
    }

    private static List<MediaFoundationCodec> ListCodecs()
    {
        if (UnavailableReason is not null)
        {
            return [];
        }

        var codecs = new List<MediaFoundationCodec>();
        foreach (var transform in MediaFoundationApi.EnumerateTransforms(MediaFoundationTransformCategories.AudioDecoder))
        {
            using (transform)
            {
                try
                {
                    var types = transform.GetBlobAsArrayOf<MftRegisterTypeInfo>(MediaFoundationAttributes.MFT_INPUT_TYPES_Attributes);
                    codecs.Add(new MediaFoundationCodec(
                        transform.GetString(MediaFoundationAttributes.MFT_FRIENDLY_NAME_Attribute),
                        [.. types.Select(type => FormatName(type.SubType)).Distinct()]));
                }
                catch (MediaFoundationException)
                {
                    // A decoder without a name or input types cannot be described; the others still can.
                }
            }
        }

        return codecs;
    }

    private static string FormatName(Guid subtype)
    {
        var known = subtype switch
        {
            _ when subtype == AudioSubtypes.MFAudioFormat_MP3 => "MP3",
            _ when subtype == AudioSubtypes.MFAudioFormat_AAC => "AAC",
            _ when subtype == AudioSubtypes.MFAudioFormat_FLAC => "FLAC",
            _ when subtype == AudioSubtypes.MFAudioFormat_ALAC => "ALAC",
            _ when subtype == AudioSubtypes.MFAudioFormat_Opus => "Opus",
            _ when subtype == VorbisSubtype => "Vorbis",
            _ when subtype == AudioSubtypes.MFAudioFormat_MPEG => "MPEG",
            _ when subtype == AudioSubtypes.MFAudioFormat_Dolby_AC3 => "AC-3",
            _ when subtype == AudioSubtypes.MFAudioFormat_WMAudioV8 => "WMA",
            _ when subtype == AudioSubtypes.MFAudioFormat_WMAudioV9 => "WMA Pro",
            _ when subtype == AudioSubtypes.MFAudioFormat_WMAudio_Lossless => "WMA Lossless",
            _ when subtype == AudioSubtypes.MFAudioFormat_ADTS => "ADTS",
            _ => null,
        };
        if (known is not null)
        {
            return known;
        }

        // Most other subtypes hold a WAVE format tag in their first four bytes.
        var tag = BitConverter.ToUInt32(subtype.ToByteArray());
        return tag < 0x10000 ? $"0x{tag:X4}" : subtype.ToString();
    }
}
