using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using SoundNation.Audio;
using SoundNation.Audio.Import;
using SoundNation.Audio.Library;
using SoundNation.Core.Library;

namespace SoundNation.Lab;

/// <summary>
/// Decodes and measures sound files the way the app imports them, and prints the result. It changes
/// nothing and opens no audio device.
/// </summary>
internal static class ImportCommand
{
    private const int Failed = 1;

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        List<string> files;
        string? wavFolder;
        string? program;
        bool json;
        try
        {
            // Files and folders come first, then the options.
            var paths = args.TakeWhile(arg => !arg.StartsWith("--", StringComparison.Ordinal)).ToList();
            var options = LabArguments.Parse(args.Skip(paths.Count), ["--write-wav", "--worker"], ["--json"]);
            files = FindFiles(paths);
            wavFolder = options.GetValue("--write-wav");
            program = options.GetValue("--worker") is { } path ? Path.GetFullPath(path) : null;
            if (program is not null && !File.Exists(program))
            {
                throw new LabUsageException($"There is no program '{program}'.");
            }

            json = options.HasFlag("--json");
        }
        catch (LabUsageException exception)
        {
            error.WriteLine(exception.Message);
            error.WriteLine("Usage: SoundNation.Lab import <files|folders> [--write-wav <folder>] [--worker <SoundNation.exe>] [--json]");
            return LabCommandLine.UsageError;
        }

        if (wavFolder is not null)
        {
            Directory.CreateDirectory(wavFolder);
        }

        var reports = new List<ImportReport>();
        var hadRights = false;
        foreach (var file in files)
        {
            // A new process for each file: the most memory that one has used says nothing about its second file.
            using var worker = program is null ? null : new ImportWorker(program, line => error.WriteLine($"log: {line}"));
            var report = Import(file, wavFolder, worker is null ? new SoundFileDecoder().Decode : worker.Decode) with
            {
                WorkerPeakBytes = worker?.PeakMemoryBytes,
            };
            reports.Add(report);
            hadRights |= worker is { CanRead: true };
            if (!json)
            {
                Print(report, output);
            }
        }

        var failures = reports.Count(report => !report.Succeeded);
        if (json)
        {
            output.WriteLine(JsonSerializer.Serialize(reports, ImportJsonContext.Default.ListImportReport));
        }
        else
        {
            output.WriteLine($"{reports.Count} files, {failures} failed.");
        }

        if (hadRights)
        {
            error.WriteLine("The process that decodes files only started so that it can read the files of the user.");
        }

        return failures == 0 && !hadRights ? LabCommandLine.Success : Failed;
    }

    // A file given by name is always tried. From a folder only files with a sound's extension are.
    private static List<string> FindFiles(List<string> paths)
    {
        var files = new List<string>();
        foreach (var path in paths)
        {
            if (Directory.Exists(path))
            {
                files.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                    .Where(file => SoundFormatDetector.AdvertisedExtensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    .Order(StringComparer.OrdinalIgnoreCase));
            }
            else if (File.Exists(path))
            {
                files.Add(path);
            }
            else
            {
                throw new LabUsageException($"There is no file or folder '{path}'.");
            }
        }

        return files.Count > 0 ? files : throw new LabUsageException("No sound files given.");
    }

    private static ImportReport Import(string file, string? wavFolder, SoundCache.DecodeFile decode)
    {
        var stopwatch = Stopwatch.StartNew();
        DetectedFormat? format = null;
        try
        {
            using var stream = File.OpenRead(file);
            format = SoundFormatDetector.Detect(stream);
            var sound = decode(stream, file, null, CancellationToken.None);
            var elapsed = stopwatch.Elapsed.TotalMilliseconds;
            if (wavFolder is not null)
            {
                WriteWav(Path.Combine(wavFolder, Path.GetFileName(file) + ".wav"), sound.Clip);
            }

            var analysis = sound.Analysis!;
            return new ImportReport
            {
                File = file,
                Succeeded = true,
                Format = format.Name,
                Decoder = format.Decoder.ToString(),
                SampleRate = analysis.SourceSampleRate,
                Channels = analysis.SourceChannels,
                Seconds = sound.Clip.Duration.TotalSeconds,
                IntegratedLufs = analysis.IntegratedLufs,
                TruePeakDbtp = analysis.TruePeakDbtp,
                GainDb = PlaybackGain.NormalizationDb(analysis, PlaybackGain.DefaultTargetLufs),
                ElapsedMilliseconds = elapsed,
                Warnings = [.. sound.Warnings.Select(warning => warning.Message)],
            };
        }
        catch (SoundDecodeException exception)
        {
            return Failure(exception.Failure.ToString(), exception.Message, exception.TechnicalDetail);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Failure("FileError", exception.Message, null);
        }

        ImportReport Failure(string failure, string message, string? detail) => new()
        {
            File = file,
            Succeeded = false,
            Format = format?.Name,
            ElapsedMilliseconds = stopwatch.Elapsed.TotalMilliseconds,
            Failure = failure,
            Message = message,
            Detail = detail,
        };
    }

    private static void Print(ImportReport report, TextWriter output)
    {
        output.WriteLine(report.File);
        if (report.Succeeded)
        {
            output.WriteLine(string.Create(
                CultureInfo.InvariantCulture,
                $"  {report.Format} ({report.Decoder}), {report.SampleRate} Hz, {report.Channels} ch, {report.Seconds:0.000} s, {Number(report.IntegratedLufs)} LUFS, {Number(report.TruePeakDbtp)} dBTP, gain {report.GainDb:+0.0;-0.0;0.0} dB, {report.ElapsedMilliseconds:0.0} ms"));
        }
        else
        {
            output.WriteLine($"  FAILED {report.Failure}: {report.Message}");
            if (report.Detail is not null)
            {
                output.WriteLine($"    {report.Detail}");
            }
        }

        if (report.WorkerPeakBytes is { } peak)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  worker: {peak / 1048576.0:0.0} MB at most"));
        }

        foreach (var warning in report.Warnings)
        {
            output.WriteLine($"  warning: {warning}");
        }
    }

    private static string Number(double? value) => value?.ToString("0.0", CultureInfo.InvariantCulture) ?? "-";

    /// <summary>Writes 48 kHz stereo 32-bit float, exactly what the engine would play.</summary>
    internal static void WriteWav(string path, SoundClip clip)
    {
        const int FrameLength = AudioEngineFormat.ChannelCount * sizeof(float);
        using var writer = new BinaryWriter(File.Create(path), Encoding.ASCII);
        var dataLength = clip.FrameCount * FrameLength;
        writer.Write("RIFF"u8);
        writer.Write(36 + dataLength);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)3);
        writer.Write((short)AudioEngineFormat.ChannelCount);
        writer.Write(AudioEngineFormat.SampleRate);
        writer.Write(AudioEngineFormat.SampleRate * FrameLength);
        writer.Write((short)FrameLength);
        writer.Write((short)32);
        writer.Write("data"u8);
        writer.Write(dataLength);
        foreach (var sample in clip.ToArray())
        {
            writer.Write(sample);
        }
    }
}
