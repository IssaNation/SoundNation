using System.Diagnostics;
using System.Globalization;
using SoundNation.Audio;
using SoundNation.Audio.Diagnostics;

namespace SoundNation.Lab;

/// <summary>
/// <c>audio-soak</c>: runs the engine for minutes or hours with a quiet repeating test tone on both
/// outputs and optional microphone passthrough, and prints the glitch counters, buffer levels and
/// garbage collections every interval, then a summary. Optional synthetic load (CPU and GC churn)
/// shows whether the audio threads keep up under pressure. With a library it also plays files; see
/// <see cref="LibrarySoak"/>.
/// </summary>
internal static class AudioSoakCommand
{
    private static readonly string[] ValueOptions = [.. AudioRig.ValueOptions, "--minutes", "--interval-seconds", "--library"];
    private static readonly string[] FlagOptions = [.. AudioRig.FlagOptions, "--verify", "--expect-reconnect", "--expect-mixed-rates", "--stress-cpu", "--stress-gc", "--pass-mic"];
    private static readonly TimeSpan LastWaitSlack = TimeSpan.FromMilliseconds(20);

    // Longer than the microphone takes to reach the recording of others.
    private static readonly TimeSpan MicrophoneLead = TimeSpan.FromMilliseconds(500);

    public static async Task<int> RunAsync(IEnumerable<string> args, TextWriter output, TextWriter error)
    {
        var arguments = LabArguments.Parse(args, ValueOptions, FlagOptions, AudioRig.RepeatableOptions);
        var minutes = arguments.GetDouble("--minutes", double.NaN, 0.1, 24 * 60);
        if (double.IsNaN(minutes))
        {
            throw new LabUsageException("Option '--minutes' is required.");
        }

        arguments.GetRequired("--mic");
        var interval = TimeSpan.FromSeconds(arguments.GetInt("--interval-seconds", 10, 1, 3600));
        var duration = TimeSpan.FromMinutes(minutes);
        var stressCpu = arguments.HasFlag("--stress-cpu");
        var stressGc = arguments.HasFlag("--stress-gc");
        if ((stressCpu || stressGc) && duration > SyntheticLoad.MaxDuration)
        {
            throw new LabUsageException($"Synthetic load runs for at most {SyntheticLoad.MaxDuration.TotalMinutes} minutes; use --minutes 5 or less.");
        }

        var verify = arguments.HasFlag("--verify");
        if (verify && arguments.HasFlag("--pass-mic"))
        {
            throw new LabUsageException("--pass-mic puts a live microphone on others, which --verify cannot check; use one or the other.");
        }

        var expectReconnect = arguments.HasFlag("--expect-reconnect");

        await using var rig = AudioRig.Create(arguments);
        await using var library = arguments.GetValue("--library") is { } folder
            ? await LabLibrary.OpenAsync(folder, rig.Engine, output, forImport: false)
            : null;
        rig.Describe(output);
        var sounds = library is null ? [] : await LibrarySoak.LoadAsync(library, output);

        // The me side records only the Lab's own sound, so that a game or a call playing to the same
        // headset is not counted as a glitch. With a fed microphone that sound holds three tones,
        // more than the analyzer follows, so me is then recorded at its device (a virtual rig).
        var recordOwnSoundAtMe = rig.MicrophoneFeedDevice is null;
        if (await rig.StartAsync(monitorOutputs: verify, recordOwnSoundAtMe, output) is { } refusal)
        {
            error.WriteLine($"Refused: {refusal}. Nothing was played.");
            return AudioCommands.Refused;
        }

        var engine = rig.Engine;
        if (arguments.HasFlag("--expect-mixed-rates") && AllAtEngineRate(engine))
        {
            error.WriteLine($"Failed: every device runs at {AudioEngineFormat.SampleRate} Hz, so this would not test mixed sample rates. " +
                "Choose a device with another rate in the Windows sound settings.");
            return AudioCommands.Failed;
        }

        var endpoints = rig.Endpoints!;
        var stop = rig.GuardTripped;
        using var gc = new GcMonitor();
        SyntheticLoad? load = null;
        var summary = new SoakSummary();
        ToneAnalyzer? meAnalyzer = null;
        ToneAnalyzer? othersAnalyzer = null;
        ToneAnalyzer? othersSentAnalyzer = null;
        ToneAnalyzer? microphoneSourceAnalyzer = null;
        try
        {
            if (rig.MicrophoneDevice is not null)
            {
                await AudioCheckCommand.WaitForMicrophoneQueuesAsync(engine, stop);
            }

            PlayTone(rig, EndpointRole.Me);
            PlayTone(rig, EndpointRole.Others);

            // A tone ends with its device; it starts again when the device is back.
            endpoints.Recovered += role => PlayTone(rig, role);
            endpoints.TrackOutages();
            if (verify)
            {
                // Checked from the steady state on, as in audio-check. The microphone's source is checked
                // a little longer, so that whatever is on its way to others was seen there too.
                await Task.Delay(AudioRig.SettleTime - MicrophoneLead, stop);
                if (rig.MicrophoneMonitor is not null)
                {
                    microphoneSourceAnalyzer = new ToneAnalyzer([AudioRig.MicrophoneToneHz]);
                    rig.MicrophoneMonitor.Analyze(microphoneSourceAnalyzer);
                }

                await Task.Delay(MicrophoneLead, stop);
                (meAnalyzer, othersAnalyzer) = StartVerifying(rig, expectReconnect);
                if (rig.OthersSentMonitor is not null)
                {
                    othersSentAnalyzer = new ToneAnalyzer(othersAnalyzer!.Frequencies);
                    rig.OthersSentMonitor.Analyze(othersSentAnalyzer);
                }
            }

            if (stressCpu || stressGc)
            {
                load = SyntheticLoad.Start(stressCpu, stressGc);
                output.WriteLine($"load:       {load.CpuThreads} busy threads{(load.ChurnsGarbage ? " + 1 GC churn thread (forced full GC every 2 s)" : string.Empty)}, below-normal priority, of {Environment.ProcessorCount} logical processors");
            }

            output.WriteLine($"Soaking for {AudioReport.Time(duration)}, a report every {interval.TotalSeconds} s. Ctrl+C stops early.");
            output.WriteLine();

            // Start-up is behind us: the min/max windows start now.
            engine.ResetMinMaxStatistics();
            gc.TakeWindowMaxPause();
            var startUsage = ProcessUsage.Read();
            await using var librarySoak = library is null ? null : LibrarySoak.Start(library, engine, sounds);
            var started = Stopwatch.StartNew();
            var startGc = GcMonitor.ReadCounts();
            var lastGc = startGc;
            using var cancelKey = new ConsoleCancel();
            // A timer can wake up to one system tick (about 16 ms) early. What is left then is not
            // another interval: waiting for it rounded down to 0 ms and printed the last row again
            // and again until the time was up.
            while (duration - started.Elapsed > LastWaitSlack && !cancelKey.Requested)
            {
                var wait = Math.Min(interval.Ticks, (duration - started.Elapsed).Ticks);
                await cancelKey.DelayAsync(TimeSpan.FromTicks(Math.Max(0, wait)), stop);

                var statistics = engine.GetStatistics();
                engine.ResetMinMaxStatistics();
                var counts = GcMonitor.ReadCounts();
                var gcWindow = counts - lastGc;
                lastGc = counts;
                var windowMaxPause = gc.TakeWindowMaxPause();
                summary.Add(statistics);
                WriteRow(output, started.Elapsed, statistics, gcWindow, windowMaxPause, meAnalyzer, othersAnalyzer, othersSentAnalyzer, microphoneSourceAnalyzer);
            }

            var endUsage = ProcessUsage.Read();
            var libraryReport = new StringWriter();
            var libraryPassed = librarySoak is null || await librarySoak.FinishAsync(libraryReport);
            var final = engine.GetStatistics();
            load?.Dispose();
            load = null;
            rig.MeMonitor?.Analyze(null);
            rig.OthersMonitor?.Analyze(null);
            rig.OthersSentMonitor?.Analyze(null);
            rig.MicrophoneMonitor?.Analyze(null);
            endpoints.StopTracking();
            await engine.StopAsync();

            output.WriteLine();
            output.WriteLine($"Summary after {AudioReport.Time(started.Elapsed)}{(cancelKey.Requested ? " (stopped early)" : string.Empty)}:");
            summary.Write(output, final, GcMonitor.ReadCounts() - startGc, gc);
            output.WriteLine($"{"process",-11} at the start {startUsage}; at the end {endUsage}");
            output.Write(libraryReport);
            if (meAnalyzer is not null && rig.MeMonitor is not null)
            {
                AudioReport.WriteSignal(output, "at me", rig.MeMonitor, meAnalyzer);
            }

            if (othersAnalyzer is not null && rig.OthersMonitor is not null)
            {
                AudioReport.WriteSignal(output, "at others", rig.OthersMonitor, othersAnalyzer);
            }

            if (othersSentAnalyzer is not null && rig.OthersSentMonitor is not null)
            {
                AudioReport.WriteSignal(output, "sent there", rig.OthersSentMonitor, othersSentAnalyzer);
            }

            if (microphoneSourceAnalyzer is not null && rig.MicrophoneMonitor is not null)
            {
                // Glitches in the source are the feed's, not the engine's; they show up at others too.
                AudioReport.WriteSignal(output, "at mic", rig.MicrophoneMonitor, microphoneSourceAnalyzer);
            }

            var (outages, notRecovered) = endpoints.WriteOutages(output);
            var badOutages = expectReconnect ? notRecovered : outages;

            // A gap already in the fed microphone reaches others too; it is the feed's, not the engine's.
            var sourceGlitches = microphoneSourceAnalyzer?.Glitches ?? 0;
            var othersGlitches = Math.Max(0, (othersAnalyzer?.Glitches ?? 0) - sourceGlitches);
            var glitches = final.GlitchCount + (meAnalyzer?.Glitches ?? 0) + othersGlitches;
            output.WriteLine(
                $"audio-soak: {(glitches == 0 ? "no glitches" : $"{glitches} glitches")} (engine {final.GlitchCount}, heard at me {Count(meAnalyzer)}, " +
                $"at others {Count(othersAnalyzer)}{(othersSentAnalyzer is null ? string.Empty : $" with {othersSentAnalyzer.Glitches} already in what was sent to the cable")}{(microphoneSourceAnalyzer is null ? string.Empty : $", already in the microphone source {sourceGlitches}")}); " +
                $"{outages} outage{(outages == 1 ? string.Empty : "s")}{(outages == 0 ? string.Empty : $", {badOutages} counted as failed")}.{(libraryPassed ? string.Empty : " The library's sounds FAILED.")}");
            return glitches == 0 && sourceGlitches == 0 && badOutages == 0 && libraryPassed ? LabCommandLine.Success : AudioCommands.Failed;
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            error.WriteLine($"Stopped: {rig.GuardReason}. Both outputs were muted at once.");
            return AudioCommands.Refused;
        }
        finally
        {
            load?.Dispose();
        }
    }

    private static void PlayTone(AudioRig rig, EndpointRole role)
    {
        if (role != EndpointRole.Microphone)
        {
            rig.PlayTone(role == EndpointRole.Me ? AudioCheckCommand.MeToneHz : AudioCheckCommand.OthersToneHz, role);
        }
    }

    private static bool AllAtEngineRate(AudioEngine engine) => Enum.GetValues<EndpointRole>()
        .Select(engine.GetEndpointStatus)
        .All(status => status.State != EndpointState.Running || status.DeviceSampleRate == AudioEngineFormat.SampleRate);

    private static (ToneAnalyzer? Me, ToneAnalyzer? Others) StartVerifying(AudioRig rig, bool expectReconnect)
    {
        // A microphone without a --mic-feed tone has been muted since before the engine started.
        List<double> othersTones = [AudioCheckCommand.OthersToneHz];
        if (rig.MicrophoneFeedDevice is not null)
        {
            othersTones.Add(AudioRig.MicrophoneToneHz);
        }

        // The Lab's own sound, recorded at me, holds both outputs' tones.
        List<double> meTones = rig.MeRecordsOwnSound || rig.OutputsRecordedTogether
            ? [AudioCheckCommand.MeToneHz, .. othersTones]
            : [AudioCheckCommand.MeToneHz];

        // Unplugging me interrupts its tone and its recording, so only others is checked then.
        var me = meTones.Count <= 2 && !expectReconnect ? new ToneAnalyzer(meTones) : null;
        var others = rig.OthersMonitor is null ? null : new ToneAnalyzer(othersTones);

        rig.MeMonitor?.Analyze(me);
        rig.OthersMonitor?.Analyze(others);
        return (me, others);
    }

    private static void WriteRow(
        TextWriter output,
        TimeSpan elapsed,
        AudioEngineStatistics statistics,
        GcCounts gcWindow,
        TimeSpan maxPause,
        ToneAnalyzer? meAnalyzer,
        ToneAnalyzer? othersAnalyzer,
        ToneAnalyzer? othersSentAnalyzer,
        ToneAnalyzer? microphoneSourceAnalyzer)
    {
        var row = $"[{AudioReport.Time(elapsed)}] glitches {statistics.GlitchCount}"
            + $" | me {Output(statistics.Me)} | others {Output(statistics.Others)}";
        if (statistics.Microphone.Packets > 0)
        {
            row += $" | mic q me {Queue(statistics.Me.MicrophoneQueue)} others {Queue(statistics.Others.MicrophoneQueue)}"
                + $" ovr {statistics.Microphone.Overruns} disc {statistics.Microphone.Discontinuities} jumps {statistics.Microphone.PositionJumps}";
        }

        row += $" | gc {gcWindow.Gen0}/{gcWindow.Gen1}/{gcWindow.Gen2} max {AudioReport.Ms(maxPause.TotalMilliseconds)} ms";
        if (meAnalyzer is not null || othersAnalyzer is not null)
        {
            row += $" | heard glitches me {Count(meAnalyzer)} others {Count(othersAnalyzer)}";
            if (othersSentAnalyzer is not null)
            {
                row += $" (sent to it {Count(othersSentAnalyzer)})";
            }

            if (microphoneSourceAnalyzer is not null)
            {
                row += $" (mic source {Count(microphoneSourceAnalyzer)})";
            }
        }

        output.WriteLine(row);
    }

    private static string Output(OutputStatistics statistics) =>
        $"u{statistics.Underruns} late {statistics.LateCallbacks} gap {AudioReport.Ms(statistics.MaxCallbackIntervalMilliseconds)}"
        + $" head {AudioReport.Ms(statistics.MinHeadroomMilliseconds)} lat {AudioReport.Ms(statistics.MinLatencyMilliseconds)}-{AudioReport.Ms(statistics.MaxLatencyMilliseconds)}";

    private static string Count(ToneAnalyzer? analyzer) => analyzer is null ? "-" : analyzer.Glitches.ToString(CultureInfo.InvariantCulture);

    private static string Queue(MicrophoneQueueStatistics queue) =>
        $"{AudioReport.Ms(queue.MinLevelMilliseconds)}-{AudioReport.Ms(queue.MaxLevelMilliseconds)} {AudioReport.Ppm(queue.CorrectionPpm)}ppm";
}
