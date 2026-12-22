using SoundNation.Audio.Import;

namespace SoundNation.Audio.Tests.Import;

/// <summary>The files in the Corpus folder. Its README says what they hold.</summary>
internal static class CorpusFiles
{
    public static string Folder { get; } = Path.Combine(AppContext.BaseDirectory, "Corpus");

    public static byte[] Read(string name) => File.ReadAllBytes(Path.Combine(Folder, "Supported", name));

    public static byte[] ReadRefused(string name) => File.ReadAllBytes(Path.Combine(Folder, "Refused", name));

    public static DecodedSound Decode(byte[] file, string? name = null, SoundDecodeOptions? options = null) =>
        new SoundFileDecoder().Decode(new MemoryStream(file), name, options, TestContext.Current.CancellationToken);

    /// <summary>Skips the test when Windows cannot decode the codec, as on the N editions.</summary>
    public static void NeedWindowsCodec(string codec) => Assert.SkipUnless(
        MediaFoundationSupport.CanDecode(codec),
        MediaFoundationSupport.UnavailableReason ?? $"Windows has no {codec} decoder here.");
}
