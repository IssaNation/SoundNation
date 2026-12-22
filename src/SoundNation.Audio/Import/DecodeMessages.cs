using System.Globalization;
using SoundNation.Core.Localization;

namespace SoundNation.Audio.Import;

/// <summary>
/// What a user is told about a file. The warnings are only for the Lab, which is not translated.
/// </summary>
internal static class DecodeMessages
{
    // The low half of the HResult is the Windows error code.
    private const int SharingViolation = 32;
    private const int LockViolation = 33;
    private const int DiskFull = 112;

    public static string FileError(Exception exception) => (exception, exception.HResult & 0xFFFF) switch
    {
        (UnauthorizedAccessException, _) => Texts.File_AccessDenied,
        (IOException, SharingViolation or LockViolation) => Texts.File_InUse,
        (IOException, DiskFull) => Texts.File_DiskFull,
        (OutOfMemoryException, _) => Texts.File_NoMemory,
        _ => Texts.File_Unreadable,
    };

    public static SoundDecodeException Refused(DetectedFormat format) =>
        new(format.Refusal, format.RefusalMessage ?? Texts.File_NotRecognized);

    public static SoundDecodeException Damaged(string detail, Exception? inner = null) =>
        new(SoundDecodeFailure.Damaged, Texts.File_Damaged, detail, inner);

    public static SoundDecodeException Damaged(Exception inner) => Damaged($"{inner.GetType().Name}: {inner.Message}", inner);

    public static SoundDecodeException NoAudio(string? detail = null, Exception? inner = null) =>
        new(SoundDecodeFailure.NoAudio, Texts.File_NoSound, detail, inner);

    public static SoundDecodeException Unsupported(string message, string? detail = null, Exception? inner = null) =>
        new(SoundDecodeFailure.UnsupportedFormat, message, detail, inner);

    public static SoundDecodeException UnsupportedByWindows(string name, string detail, Exception? inner = null) =>
        Unsupported(Texts.File_UnsupportedByWindows.With(name), detail, inner);

    public static SoundDecodeException UnsupportedWave(string detail) =>
        Unsupported(Texts.File_UnsupportedWave, detail);

    public static SoundDecodeException UnsupportedSampleRate(int sampleRate) =>
        Unsupported(Texts.File_SampleRate.With(sampleRate, 8_000, 384_000));

    public static SoundDecodeException UnsupportedChannels(int channels) =>
        Unsupported(Texts.File_Channels.With(channels));

    public static SoundDecodeException SurroundVorbis(int channels) =>
        Unsupported(
            Texts.File_SurroundVorbis.With(channels),
            "NVorbis 0.10.5 can decode more than two channels wrongly.");

    public static SoundDecodeException DecoderUnavailable(string name, string detail, Exception? inner = null) =>
        new(
            SoundDecodeFailure.DecoderUnavailable,
            Texts.File_DecoderUnavailable.With(name),
            detail,
            inner);

    public static SoundDecodeException TooLong(TimeSpan? length, TimeSpan max) =>
        new(
            SoundDecodeFailure.TooLong,
            length is { } known
                ? Texts.File_TooLong.With(Format(known), Format(max))
                : Texts.File_TooLongUnknown.With(Format(max)));

    public static SoundDecodeWarning ExtensionMismatch(string extension, string name) =>
        new(SoundDecodeWarningKind.ExtensionMismatch, $"Named {extension} but contains {name}; read as {name}.");

    public static SoundDecodeWarning EndedEarly() =>
        new(SoundDecodeWarningKind.EndedEarly, "The file ends early. The part that is there was kept.");

    public static SoundDecodeWarning DamagedPartsReplaced(TimeSpan length) =>
        new(SoundDecodeWarningKind.DamagedPartsReplaced, string.Create(CultureInfo.InvariantCulture, $"Parts of the file are damaged; {length.TotalSeconds:0.0} s were replaced by silence."));

    public static SoundDecodeWarning OnlyFirstStream() =>
        new(SoundDecodeWarningKind.OnlyFirstStream, "The file holds several sounds one after another. Only the first was read.");

    public static SoundDecodeWarning LongSound(TimeSpan length, long bytes) =>
        new(SoundDecodeWarningKind.LongSound, string.Create(CultureInfo.InvariantCulture, $"{Format(length)} long; uses {bytes / 1_000_000} MB of memory while loaded."));

    public static SoundDecodeWarning SamplesCorrected(long count) =>
        new(SoundDecodeWarningKind.SamplesCorrected, string.Create(CultureInfo.InvariantCulture, $"{count} invalid or extremely loud samples were corrected."));

    private static string Format(TimeSpan length) => length.ToString(length.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
}
