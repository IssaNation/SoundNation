using System.Reflection;
using SoundNation.Audio;
using SoundNation.Audio.Diagnostics;
using SoundNation.Audio.Library;

namespace SoundNation.Lab;

/// <summary>
/// The part of <c>audio-check --library</c> that plays files: it imports a 1 kHz tone in each format, plays
/// each through the library, the cache and the engine to both outputs, and checks that it arrives whole and
/// at the gain worked out from its measurements.
/// </summary>
internal static class LibraryCheck
{
    private const int ToneHz = 1000;
    private const string ResourcePrefix = "Tones/";

    // The tones are at -6 dBFS, which is -6 LUFS. Evened out to -18 LUFS and with this volume they play at
    // -30 dBFS, the level of every test tone.
    private const double VolumeDb = -12;

    // Longer than the tone plus the delay to the farthest recording.
    private static readonly TimeSpan RecordingTime = TimeSpan.FromSeconds(1.5);

    public static async Task RunAsync(AudioRig rig, LabLibrary library, List<(string Name, bool Passed)> checks, TextWriter output, CancellationToken stop)
    {
        var imported = await ImportTonesAsync(library, stop);
        output.WriteLine($"Playing a {ToneHz} Hz tone in {imported.Count} formats from the library...");
        var glitchesBefore = rig.Engine.GlitchCount;
        var allAtFarEnd = true;
        foreach (var result in imported)
        {
            var name = Path.GetFileName(result.Path);
            if (result.Sound is not { } id)
            {
                output.WriteLine($"  {name}: {result.Outcome}. {result.Message}");
                checks.Add(($"{name} can be imported", false));
                continue;
            }

            library.Library.SetSoundVolume(id, VolumeDb);
            var loaded = await library.Cache.LoadNowAsync(id, stop);
            if (loaded.Clip is not { } clip || !library.Library.Snapshot.TryGetSound(id, out var sound))
            {
                output.WriteLine($"  {name}: {loaded.Outcome}. {loaded.Message}");
                checks.Add(($"{name} can be loaded", false));
                continue;
            }

            var source = ToneMeasurement.Of(clip.InterleavedStereo, ToneHz);
            var gainDb = ToneGenerator.LinearToDbfs(LabLibrary.GainOf(sound));

            rig.MeMonitor!.StartKeeping(RecordingTime);
            rig.OthersMonitor!.StartKeeping(RecordingTime);
            rig.OthersSentMonitor?.StartKeeping(RecordingTime);
            var played = library.Player.Play(id);
            await Task.Delay(RecordingTime, stop);
            var atMe = ToneMeasurement.Of(rig.MeMonitor.TakeKept(), ToneHz);
            var atOthers = ToneMeasurement.Of(rig.OthersMonitor.TakeKept(), ToneHz);
            ToneMeasurement? sent = rig.OthersSentMonitor is { } monitor ? ToneMeasurement.Of(monitor.TakeKept(), ToneHz) : null;

            output.WriteLine(
                $"  {name}: {AudioReport.Db(source.LevelDbfs)} dBFS with a gain of {AudioReport.Db(gainDb)} dB, so {AudioReport.Db(source.LevelDbfs + gainDb)} dBFS is expected; " +
                $"at me {atMe.Describe(source)}; at others {atOthers.Describe(source)}" +
                (sent is null ? string.Empty : $"; sent there {sent.Value.Describe(source)}"));

            // As with the test tones: what the engine did wrong is in both recordings of others.
            var isAtFarEnd = atOthers.IsWhole(source, gainDb);
            allAtFarEnd &= isAtFarEnd;
            checks.Add((
                $"{name} plays whole at its gain on both outputs",
                played is { Outcome: SoundPlayOutcome.Started, PlayingOn: AudioOutputs.Both }
                    && atMe.IsWhole(source, gainDb) && (isAtFarEnd || sent?.IsWhole(source, gainDb) == true)));
        }

        if (rig.OthersSentMonitor is not null)
        {
            checks.Add(("every format arrives whole at the far end (a check of the cable too, not only of the engine)", allAtFarEnd));
        }

        checks.Add(("no glitches counted by the engine while the library played", rig.Engine.GlitchCount == glitchesBefore));
    }

    private static async Task<IReadOnlyList<SoundImportResult>> ImportTonesAsync(LabLibrary library, CancellationToken stop)
    {
        var folder = Directory.CreateTempSubdirectory("SoundNation.Lab-");
        try
        {
            WriteTones(folder.FullName);
            var report = await new SoundImporter(library.Library, library.Cache).ImportAsync([folder.FullName], cancellationToken: stop);
            return report.Results;
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // One tone per format: those of the decoder tests, which are built into the Lab, and a WAV file.
    private static void WriteTones(string folder)
    {
        var assembly = Assembly.GetExecutingAssembly();
        foreach (var resource in assembly.GetManifestResourceNames().Where(name => name.StartsWith(ResourcePrefix, StringComparison.Ordinal)))
        {
            using var tone = assembly.GetManifestResourceStream(resource)!;
            using var file = File.Create(Path.Combine(folder, resource[ResourcePrefix.Length..]));
            tone.CopyTo(file);
        }

        // Like the others: a quarter of a second of silence, then the tone.
        var samples = new float[AudioEngineFormat.SampleRate * AudioEngineFormat.ChannelCount];
        var phase = 0.0;
        ToneGenerator.FillSine(samples.AsSpan(samples.Length / 4), ToneHz, ToneGenerator.DbfsToLinear(-6), ref phase);
        ImportCommand.WriteWav(Path.Combine(folder, "wav-48k.wav"), SoundClip.FromInterleavedStereo(samples));
    }
}
