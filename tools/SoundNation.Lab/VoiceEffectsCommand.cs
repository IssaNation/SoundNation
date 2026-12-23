using System.Globalization;
using SoundNation.Audio;
using SoundNation.Audio.Import;
using SoundNation.Audio.VoiceInput.Effects;
using SoundNation.Core.Voice;

namespace SoundNation.Lab;

/// <summary>
/// <c>voice-effects</c>: sends a sound file through the app's voice effects and writes what others would hear. It opens no audio device.
/// </summary>
internal static class VoiceEffectsCommand
{
    private const int Failed = 1;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        string input;
        string result;
        VoicePreset preset;
        try
        {
            var arguments = LabArguments.Parse(args, ["--in", "--out", "--preset"], []);
            input = Path.GetFullPath(arguments.GetRequired("--in"));
            result = Path.GetFullPath(arguments.GetRequired("--out"));
            var id = arguments.GetValue("--preset") ?? VoicePresets.ClearId;
            preset = VoicePresets.All.FirstOrDefault(preset => string.Equals(preset.Id, id, StringComparison.OrdinalIgnoreCase))
                ?? throw new LabUsageException($"There is no preset '{id}'. There are: {string.Join(", ", VoicePresets.All.Select(preset => preset.Id))}.");
            if (!File.Exists(input))
            {
                throw new LabUsageException($"There is no file '{input}'.");
            }

            if (string.Equals(input, result, StringComparison.OrdinalIgnoreCase))
            {
                throw new LabUsageException("--out must be another file than --in.");
            }
        }
        catch (LabUsageException exception)
        {
            error.WriteLine(exception.Message);
            error.WriteLine("Usage: SoundNation.Lab voice-effects --in <file> --out <file.wav> [--preset <id>]");
            return LabCommandLine.UsageError;
        }

        try
        {
            SoundClip clip;
            using (var stream = File.OpenRead(input))
            {
                clip = new SoundFileDecoder().Decode(stream, input).Clip;
            }

            if (clip.FrameCount == 0)
            {
                error.WriteLine("The file has no sound in it.");
                return Failed;
            }

            RnNoise.Prepare();
            var run = VoiceEffectsRun.Process(clip, preset.Effects, new RnNoise());

            // Beside it first: --out can be the same file as --in by another name.
            var written = $"{result}.{Guid.NewGuid():N}.tmp";
            try
            {
                ImportCommand.WriteWav(written, run.Output);
                File.Move(written, result, overwrite: true);
            }
            finally
            {
                File.Delete(written);
            }

            output.WriteLine($"preset:     {preset.Id}");
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"sound:      {clip.Duration.TotalSeconds:0.000} s, {run.PacketMilliseconds.Length} packets of 10 ms"));
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"per packet: mean {run.Mean:0.0000} ms, 99 % within {run.Percentile99:0.0000} ms, longest {run.Longest:0.0000} ms"));
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"allocated:  {run.AllocatedBytes} bytes"));
            output.WriteLine($"written:    {result}");
            return run.AllocatedBytes == 0 ? LabCommandLine.Success : Failed;
        }
        catch (Exception exception) when (exception is SoundDecodeException or IOException or UnauthorizedAccessException)
        {
            error.WriteLine(exception.Message);
            return Failed;
        }
    }
}
