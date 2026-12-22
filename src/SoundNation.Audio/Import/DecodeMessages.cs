using System.Globalization;
using SoundNation.Core.Localization;

namespace SoundNation.Audio.Import;

/// <summary>
/// What a user is told about a file. The warnings are only for the Lab, which is not translated. All texts are made
/// here, in the process that shows them, never in one that decodes.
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

    /// <summary>
    /// Makes the exception for a problem.
    /// </summary>
    /// <param name="problem">The problem.</param>
    /// <param name="detail">More about it, for the log.</param>
    /// <param name="inner">The decoder's own exception, if there was one.</param>
    /// <param name="format">The name of the file's format, where the message has one.</param>
    /// <param name="number">The number in the message; see <see cref="DecodeProblem"/>.</param>
    /// <param name="max">The longest sound that is taken, for <see cref="DecodeProblem.TooLong"/>.</param>
    public static SoundDecodeException Create(
        DecodeProblem problem,
        string? detail = null,
        Exception? inner = null,
        string format = "",
        int number = 0,
        TimeSpan max = default)
    {
        var (failure, message) = problem switch
        {
            DecodeProblem.NotRecognized => (SoundDecodeFailure.NotAudio, Texts.File_NotRecognized),
            DecodeProblem.Empty => (SoundDecodeFailure.NoAudio, Texts.File_Empty),
            DecodeProblem.TagWithoutSound => (SoundDecodeFailure.Damaged, Texts.File_TagWithoutSound),
            DecodeProblem.NoSound => (SoundDecodeFailure.NoAudio, Texts.File_NoSound),
            DecodeProblem.OggFlac => (SoundDecodeFailure.UnsupportedFormat, Texts.File_OggFlac),
            DecodeProblem.OtherOgg => (SoundDecodeFailure.UnsupportedFormat, Texts.File_OtherOgg),
            DecodeProblem.Aiff => (SoundDecodeFailure.UnsupportedFormat, Texts.File_Aiff),
            DecodeProblem.Midi => (SoundDecodeFailure.NotAudio, Texts.File_Midi),
            DecodeProblem.HeicImage => (SoundDecodeFailure.NotAudio, Texts.File_IsHeicImage),
            DecodeProblem.PngImage => (SoundDecodeFailure.NotAudio, Texts.File_IsImage.With("PNG")),
            DecodeProblem.JpegImage => (SoundDecodeFailure.NotAudio, Texts.File_IsImage.With("JPEG")),
            DecodeProblem.GifImage => (SoundDecodeFailure.NotAudio, Texts.File_IsImage.With("GIF")),
            DecodeProblem.WebPImage => (SoundDecodeFailure.NotAudio, Texts.File_IsImage.With("WebP")),
            DecodeProblem.AviVideo => (SoundDecodeFailure.NotAudio, Texts.File_IsAviVideo),
            DecodeProblem.Archive => (SoundDecodeFailure.NotAudio, Texts.File_IsArchive),
            DecodeProblem.Pdf => (SoundDecodeFailure.NotAudio, Texts.File_IsPdf),
            DecodeProblem.UnsupportedByWindows => (SoundDecodeFailure.UnsupportedFormat, Texts.File_UnsupportedByWindows.With(format)),
            DecodeProblem.UnsupportedWave => (SoundDecodeFailure.UnsupportedFormat, Texts.File_UnsupportedWave),
            DecodeProblem.SampleRate => (SoundDecodeFailure.UnsupportedFormat, Texts.File_SampleRate.With(number, 8_000, 384_000)),
            DecodeProblem.Channels => (SoundDecodeFailure.UnsupportedFormat, Texts.File_Channels.With(number)),
            DecodeProblem.SurroundVorbis => (SoundDecodeFailure.UnsupportedFormat, Texts.File_SurroundVorbis.With(number)),
            DecodeProblem.OpusTooNew => (SoundDecodeFailure.UnsupportedFormat, Texts.File_OpusTooNew),
            DecodeProblem.OpusLayout => (SoundDecodeFailure.UnsupportedFormat, Texts.File_OpusLayout),
            DecodeProblem.DecoderUnavailable => (SoundDecodeFailure.DecoderUnavailable, Texts.File_DecoderUnavailable.With(format)),
            DecodeProblem.TooLong => (SoundDecodeFailure.TooLong, number > 0
                ? Texts.File_TooLong.With(Format(TimeSpan.FromSeconds(number)), Format(max))
                : Texts.File_TooLongUnknown.With(Format(max))),
            _ => (SoundDecodeFailure.Damaged, Texts.File_Damaged),
        };
        return new(failure, message, detail, inner) { Problem = problem, Format = format, Number = number };
    }

    public static SoundDecodeException Damaged(string detail, Exception? inner = null) => Create(DecodeProblem.Damaged, detail, inner);

    public static SoundDecodeException Damaged(Exception inner) => Damaged($"{inner.GetType().Name}: {inner.Message}", inner);

    public static SoundDecodeException NoAudio(string? detail = null, Exception? inner = null) => Create(DecodeProblem.NoSound, detail, inner);

    public static SoundDecodeException UnsupportedByWindows(string name, string detail, Exception? inner = null) =>
        Create(DecodeProblem.UnsupportedByWindows, detail, inner, name);

    public static SoundDecodeException UnsupportedWave(string detail) => Create(DecodeProblem.UnsupportedWave, detail);

    public static SoundDecodeException UnsupportedSampleRate(int sampleRate) => Create(DecodeProblem.SampleRate, number: sampleRate);

    public static SoundDecodeException UnsupportedChannels(int channels) => Create(DecodeProblem.Channels, number: channels);

    public static SoundDecodeException SurroundVorbis(int channels) =>
        Create(DecodeProblem.SurroundVorbis, "NVorbis 0.10.5 can decode more than two channels wrongly.", number: channels);

    public static SoundDecodeException DecoderUnavailable(string name, string detail, Exception? inner = null) =>
        Create(DecodeProblem.DecoderUnavailable, detail, inner, name);

    public static SoundDecodeException TooLong(TimeSpan? length, TimeSpan max) =>
        Create(DecodeProblem.TooLong, number: (int)Math.Min(int.MaxValue, length?.TotalSeconds ?? 0), max: max);

    /// <summary>
    /// Makes one of the warnings that decoding itself can give.
    /// </summary>
    /// <param name="kind">The warning.</param>
    /// <param name="number">The milliseconds or the samples in it.</param>
    /// <returns>The warning, or <see langword="null"/> for one of the others.</returns>
    public static SoundDecodeWarning? Warning(SoundDecodeWarningKind kind, long number) => kind switch
    {
        SoundDecodeWarningKind.EndedEarly => EndedEarly(),
        SoundDecodeWarningKind.DamagedPartsReplaced => DamagedPartsReplaced(number),
        SoundDecodeWarningKind.OnlyFirstStream => OnlyFirstStream(),
        SoundDecodeWarningKind.SamplesCorrected => SamplesCorrected(number),
        _ => null,
    };

    public static SoundDecodeWarning ExtensionMismatch(string extension, string name) =>
        new(SoundDecodeWarningKind.ExtensionMismatch, $"Named {extension} but contains {name}; read as {name}.");

    public static SoundDecodeWarning EndedEarly() =>
        new(SoundDecodeWarningKind.EndedEarly, "The file ends early. The part that is there was kept.");

    public static SoundDecodeWarning DamagedPartsReplaced(long milliseconds) =>
        new(SoundDecodeWarningKind.DamagedPartsReplaced, string.Create(CultureInfo.InvariantCulture, $"Parts of the file are damaged; {milliseconds / 1000.0:0.0} s were replaced by silence."))
        {
            Number = milliseconds,
        };

    public static SoundDecodeWarning OnlyFirstStream() =>
        new(SoundDecodeWarningKind.OnlyFirstStream, "The file holds several sounds one after another. Only the first was read.");

    public static SoundDecodeWarning LongSound(TimeSpan length, long bytes) =>
        new(SoundDecodeWarningKind.LongSound, string.Create(CultureInfo.InvariantCulture, $"{Format(length)} long; uses {bytes / 1_000_000} MB of memory while loaded."));

    public static SoundDecodeWarning SamplesCorrected(long count) =>
        new(SoundDecodeWarningKind.SamplesCorrected, string.Create(CultureInfo.InvariantCulture, $"{count} invalid or extremely loud samples were corrected."))
        {
            Number = count,
        };

    private static string Format(TimeSpan length) => length.ToString(length.TotalHours >= 1 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.InvariantCulture);
}
