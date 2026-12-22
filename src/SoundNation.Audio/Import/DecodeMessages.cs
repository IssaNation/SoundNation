using System.Globalization;

namespace SoundNation.Audio.Import;

/// <summary>
/// Every text about a file that a user can see, in one place so that it can be translated later.
/// </summary>
internal static class DecodeMessages
{
    public const string Empty = "This file is empty.";

    public const string NotRecognized = "SoundNation does not recognize this file as a sound.";

    public const string TagWithoutSound = "This file starts like an MP3 file, but no sound was found in it.";

    public const string OggFlac = "This is FLAC sound inside an Ogg file, which SoundNation cannot read. Convert it to a plain .flac file.";

    public const string OtherOgg = "This Ogg file holds neither Vorbis nor Opus sound, so SoundNation cannot read it.";

    public const string Aiff = "SoundNation cannot read AIFF files. Convert it to WAV or FLAC.";

    public const string Midi = "This is a MIDI file. It holds notes, not recorded sound.";

    public const string UnknownExtension = "SoundNation does not import this kind of file.";

    public const string FileMissing = "This file does not exist any more or cannot be reached.";

    public const string FileTooLarge = "This file is larger than 2 GB. SoundNation does not import files that large.";

    public const string ContentChanged = "The library's copy of this sound is damaged. Choose its original file again to restore it.";

    public const string TimedOut = "Reading this file took too long, so SoundNation gave up on it.";

    // The low half of the HResult is the Windows error code.
    private const int SharingViolation = 32;
    private const int LockViolation = 33;
    private const int DiskFull = 112;

    public static string FileError(Exception exception) => (exception, exception.HResult & 0xFFFF) switch
    {
        (UnauthorizedAccessException, _) => "Windows denied access to this file.",
        (IOException, SharingViolation or LockViolation) => "Another program is using this file.",
        (IOException, DiskFull) => "There is not enough free disk space for a copy of this file.",
        (OutOfMemoryException, _) => "There is not enough free memory for this sound.",
        _ => "This file could not be read or copied.",
    };

    public static string NotASound(string name) => $"This is a {name}, not a sound.";

    public static SoundDecodeException Refused(DetectedFormat format) =>
        new(format.Refusal, format.RefusalMessage ?? NotRecognized);

    public static SoundDecodeException Damaged(string detail, Exception? inner = null) =>
        new(SoundDecodeFailure.Damaged, "This file is damaged and could not be read.", detail, inner);

    public static SoundDecodeException Damaged(Exception inner) => Damaged($"{inner.GetType().Name}: {inner.Message}", inner);

    public static SoundDecodeException NoAudio(string? detail = null, Exception? inner = null) =>
        new(SoundDecodeFailure.NoAudio, "This file holds no sound.", detail, inner);

    public static SoundDecodeException Unsupported(string message, string? detail = null, Exception? inner = null) =>
        new(SoundDecodeFailure.UnsupportedFormat, message, detail, inner);

    public static SoundDecodeException UnsupportedByWindows(string name, string detail, Exception? inner = null) =>
        Unsupported($"Windows could not decode this {name} file. Convert it to MP3, FLAC or WAV.", detail, inner);

    public static SoundDecodeException UnsupportedWave(string detail) =>
        Unsupported("This kind of WAV file is not supported. Save it as 16-bit or 24-bit PCM.", detail);

    public static SoundDecodeException UnsupportedSampleRate(int sampleRate) =>
        Unsupported(string.Create(CultureInfo.InvariantCulture, $"This sound has a sample rate of {sampleRate} Hz. SoundNation reads 8,000 to 384,000 Hz."));

    public static SoundDecodeException UnsupportedChannels(int channels) =>
        Unsupported(string.Create(CultureInfo.InvariantCulture, $"This sound has {channels} channels. SoundNation reads 1 to 8."));

    public static SoundDecodeException SurroundVorbis(int channels) =>
        Unsupported(
            string.Create(CultureInfo.InvariantCulture, $"This Ogg Vorbis file has {channels} channels. SoundNation reads mono and stereo ones. Convert it to stereo, FLAC or Opus."),
            "NVorbis 0.10.5 can decode more than two channels wrongly.");

    public static SoundDecodeException DecoderUnavailable(string name, string detail, Exception? inner = null) =>
        new(
            SoundDecodeFailure.DecoderUnavailable,
            $"{name} files need Windows Media Foundation, which this edition of Windows does not include. "
            + "Install the Media Feature Pack (Settings > Apps > Optional features) and import again.",
            detail,
            inner);

    public static SoundDecodeException TooLong(TimeSpan? length, TimeSpan max) =>
        new(
            SoundDecodeFailure.TooLong,
            length is { } known
                ? $"This sound is {Format(known)} long. SoundNation keeps sounds in memory and takes sounds up to {Format(max)}."
                : $"This sound is longer than {Format(max)}. SoundNation keeps sounds in memory and does not take longer ones.");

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
