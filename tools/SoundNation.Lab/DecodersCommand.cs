using System.Diagnostics;
using SoundNation.Audio.Import;

namespace SoundNation.Lab;

/// <summary>
/// Prints which sound formats this PC can decode: the decoders inside SoundNation, and what Windows'
/// Media Foundation offers.
/// </summary>
internal static class DecodersCommand
{
    public static int Run(TextWriter output)
    {
        output.WriteLine("Inside SoundNation:");
        output.WriteLine("  WAV         own reader");
        output.WriteLine("  Ogg Vorbis  own Ogg reader with NVorbis");
        output.WriteLine("  Opus        own Ogg reader with Concentus");
        output.WriteLine();
        if (MediaFoundationSupport.UnavailableReason is { } reason)
        {
            output.WriteLine("Windows Media Foundation: not available. MP3, AAC, M4A and FLAC files cannot be read.");
            output.WriteLine($"  {reason}");
            return LabCommandLine.Success;
        }

        // The version of Media Foundation, which Windows Update can change.
        var library = Path.Combine(Environment.SystemDirectory, "mfplat.dll");
        output.WriteLine($"Windows Media Foundation: available ({FileVersionInfo.GetVersionInfo(library).ProductVersion})");
        foreach (var format in (string[])["MP3", "AAC", "ALAC", "FLAC"])
        {
            output.WriteLine($"  {format,-10}  {(MediaFoundationSupport.CanDecode(format) ? "yes" : "NO")}");
        }

        output.WriteLine();
        output.WriteLine($"Installed audio decoders: {MediaFoundationSupport.InstalledCodecs.Count}");
        foreach (var codec in MediaFoundationSupport.InstalledCodecs)
        {
            output.WriteLine($"  {codec.Name}: {string.Join(", ", codec.Formats)}");
        }

        return LabCommandLine.Success;
    }
}
