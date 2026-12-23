using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using SoundNation.Audio;
using SoundNation.Audio.Import;
using SoundNation.Audio.VoiceChanging;
using SoundNation.Platform.Windows.Workers;

namespace SoundNation.Lab;

/// <summary>
/// <c>voice-changer</c>: speaks a recording through the voice changer as a microphone would, writes what others would hear, and measures
/// it. It opens no audio device. The engine runs in a container that is only the Lab's, and nothing of it is left at the end.
/// </summary>
internal static class VoiceChangerCommand
{
    private const int Failed = 1;
    private const int Refused = 3;
    private const string ContainerName = "SoundNation.Lab.VoiceChanger";
    private const string OpenEngine = "--yes-open-engine";

    public static int Run(string[] args, TextWriter output, TextWriter error)
    {
        string input;
        string result;
        string engine;
        ChangedVoice voice;
        VoiceChangerTiming timing;
        int times;
        bool mayOpenEngine;
        try
        {
            var arguments = LabArguments.Parse(
                args,
                ["--in", "--out", "--engine", "--voice", "--index", "--pitch", "--formant", "--index-rate", "--volume-rate", "--piece", "--allowance", "--times"],
                [OpenEngine]);
            mayOpenEngine = arguments.HasFlag(OpenEngine);
            input = GetFile(arguments.GetRequired("--in"));
            result = Path.GetFullPath(arguments.GetRequired("--out"));
            engine = Path.GetFullPath(arguments.GetRequired("--engine"));
            _ = GetFile(Path.Combine(engine, "runtime", "python.exe"));
            timing = new VoiceChangerTiming() with { Piece = arguments.GetInt("--piece", 25, 5, 50), Allowance = arguments.GetInt("--allowance", 10, 1, 50) };
            times = arguments.GetInt("--times", 1, 1, 1000);
            voice = new(GetFile(arguments.GetRequired("--voice")), arguments.GetValue("--index") is { } index ? GetFile(index) : null)
            {
                Pitch = arguments.GetDouble("--pitch", 0, -24, 24),
                Formant = arguments.GetDouble("--formant", 0, -12, 12),
                IndexRate = arguments.GetDouble("--index-rate", 0.5, 0, 1),
                VolumeRate = arguments.GetDouble("--volume-rate", 0.5, 0, 1),
            };
            if (string.Equals(input, result, StringComparison.OrdinalIgnoreCase))
            {
                throw new LabUsageException("--out must be another file than --in.");
            }
        }
        catch (LabUsageException exception)
        {
            error.WriteLine(exception.Message);
            error.WriteLine("""
                Usage: SoundNation.Lab voice-changer --yes-open-engine --in <file> --out <file.wav> --engine <folder> --voice <file.pth> [--index <file.index>]
                       [--pitch -24..24] [--formant -12..12] [--index-rate 0..1] [--volume-rate 0..1] [--piece 5..50] [--allowance 1..50] [--times N]
                --piece and --allowance are in steps of 10 ms. --yes-open-engine lets the engine's process read the engine's folder, until it ends.
                """);
            return LabCommandLine.UsageError;
        }

        try
        {
            using var stream = File.OpenRead(input);
            var clip = new SoundFileDecoder().Decode(stream, input).Clip;
            if (clip.FrameCount == 0)
            {
                error.WriteLine("The file has no sound in it.");
                return Failed;
            }

            if (!mayOpenEngine)
            {
                error.WriteLine($"""
                    The engine runs in a container that can read nothing but what is opened to it. For that, the folder {engine}
                    gets one more permission, which is taken back at the end. Run this again with {OpenEngine} if that is fine.
                    """);
                return Refused;
            }

            var helper = Path.Combine(AppContext.BaseDirectory, "voice_helper.py");
            var container = WorkerContainer.Create(ContainerName);
            try
            {
                container.Open(helper);
                container.Open(engine);
                return SpeakAsync(clip, times, voice, timing, engine, helper, container, result, output, error).GetAwaiter().GetResult();
            }
            finally
            {
                container.Close(engine);
                container.Close(helper);
                WorkerContainer.Delete(ContainerName);
            }
        }
        catch (Exception exception) when (exception is SoundDecodeException or IOException or UnauthorizedAccessException or Win32Exception)
        {
            error.WriteLine(exception.Message);
            return Failed;
        }
    }

    private static async Task<int> SpeakAsync(
        SoundClip clip,
        int times,
        ChangedVoice voice,
        VoiceChangerTiming timing,
        string engine,
        string helper,
        WorkerContainer container,
        string result,
        TextWriter output,
        TextWriter error)
    {
        WorkerProcess? process = null;
        using var changer = new VoiceChanger(
            () => process = WorkerProcess.Start(
                Path.Combine(engine, "runtime", "python.exe"),
                VoiceChanger.Arguments(helper, engine),
                VoiceChanger.MemoryBytes,
                container),
            timing,
            error.WriteLine);
        var watch = Stopwatch.StartNew();
        var changes = new SemaphoreSlim(0);
        changer.StatusChanged += () => changes.Release();
        changer.Use(voice);
        for (var last = VoiceChangerState.Off; changer.Status.State != VoiceChangerState.Ready; await changes.WaitAsync().ConfigureAwait(false))
        {
            var status = changer.Status;
            if (status.State == VoiceChangerState.Failed)
            {
                error.WriteLine($"It failed: {status.Problem}. {status.Detail}");
                return Failed;
            }

            if (status.State != last)
            {
                last = status.State;
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{last}: after {watch.Elapsed.TotalSeconds:0.0} s"));
            }
        }

        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"Ready: after {watch.Elapsed.TotalSeconds:0.0} s"));
        using var cancel = new ConsoleCancel();
        var run = await VoiceChangerRun.SpeakAsync(clip, times, changer, timing, cancel).ConfigureAwait(false);
        var peak = GetPeakMemory(process!);
        if (run.ComputeMilliseconds.Length == 0)
        {
            error.WriteLine("Not one piece was changed.");
            return Failed;
        }

        ImportCommand.WriteWav(result, run.Output);
        var bus = run.Bus;
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"pieces:     {run.ComputeMilliseconds.Length} of {timing.Piece * 10} ms"));
        output.WriteLine($"engine:     {Describe(run.ComputeMilliseconds)}");
        output.WriteLine($"round trip: {Describe(run.RoundTripMilliseconds)}");
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"delay:      {bus.LatencyMilliseconds:0} ms in the voice bus, and {timing.Crossfade * 10} to {(timing.Crossfade * 10) + 10} ms in the crossfade"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"voice bus:  {bus.BlocksPlayed} blocks played, {bus.MissingBlocks} missing, {bus.LateBlocks} late, {bus.Gaps} gaps, {bus.Stalls} stalls, {bus.Resyncs} resyncs"));
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"memory:     {peak / 1048576.0:0} MB at most"));
        output.WriteLine($"written:    {result}");
        return bus is { MissingBlocks: 0, Stalls: 0 } ? LabCommandLine.Success : Failed;
    }

    private static string Describe(double[] sorted)
    {
        double At(double part) => sorted[(int)Math.Ceiling(sorted.Length * part) - 1];
        return string.Create(CultureInfo.InvariantCulture, $"median {At(0.5):0.0} ms, 99 % within {At(0.99):0.0} ms, longest {sorted[^1]:0.0} ms");
    }

    private static long GetPeakMemory(WorkerProcess process)
    {
        try
        {
            return process.PeakMemoryBytes;
        }
        catch (Exception exception) when (exception is ObjectDisposedException or Win32Exception)
        {
            return 0;
        }
    }

    private static string GetFile(string path) => File.Exists(path) ? Path.GetFullPath(path) : throw new LabUsageException($"There is no file '{path}'.");
}
