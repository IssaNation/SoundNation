using System.Diagnostics;
using SoundNation.Audio;
using SoundNation.Audio.Diagnostics;

namespace SoundNation.Lab;

/// <summary>
/// <c>audio-check</c>: a short automated self-test of the engine on real devices. It plays a
/// different quiet tone to each output (and passes a fed tone through the microphone if asked),
/// records what reached each device, and checks levels, continuity, glitch counters, audio-thread
/// allocations and priority. While the others tone goes on, it pauses the me tone and closes and
/// reopens the me device. Then it offers the cable's far end as the microphone, which must be refused,
/// and times short pulses from <c>PlaySound</c> to the device. With a library it then plays files; see
/// <see cref="LibraryCheck"/>.
/// </summary>
internal static class AudioCheckCommand
{
    // Neither has a whole number of cycles in 10 or 20 ms. With 1000 Hz, a lost 10 ms packet would leave a
    // perfect tone, and the check could not see it.
    public const int MeToneHz = 1030;
    public const int OthersToneHz = 770;

    private const int LatencyPulses = 5;
    private const int PulseToneHz = 2000;

    // The fewest 100 ms blocks with the tone in a short check; the analyzer skips the first few.
    private const int ShortCheckBlocks = 4;

    private static readonly TimeSpan ShortCheckTime = TimeSpan.FromSeconds(1);

    // Longer than a fade plus the delay to the recording.
    private static readonly TimeSpan ChangeTime = TimeSpan.FromMilliseconds(500);

    private static readonly string[] ValueOptions = [.. AudioRig.ValueOptions, "--seconds", "--library"];

    public static async Task<int> RunAsync(IEnumerable<string> args, TextWriter output, TextWriter error)
    {
        var arguments = LabArguments.Parse(args, ValueOptions, AudioRig.FlagOptions, AudioRig.RepeatableOptions);
        var seconds = arguments.GetInt("--seconds", 5, 2, 120);

        await using var rig = AudioRig.Create(arguments);
        var folder = arguments.GetValue("--library");
        if (folder is not null && rig.OutputsShareDevice)
        {
            throw new LabUsageException("--library needs --me and --others to be different devices.");
        }

        await using var library = folder is null ? null : await LabLibrary.OpenAsync(folder, rig.Engine, output, forImport: true);
        rig.Describe(output);
        output.WriteLine();

        if (await rig.StartAsync(monitorOutputs: true, recordOwnSoundAtMe: false, output) is { } refusal)
        {
            error.WriteLine($"Refused: {refusal}. Nothing was played.");
            return AudioCommands.Refused;
        }

        var engine = rig.Engine;
        var stop = rig.GuardTripped;
        var checks = new List<(string Name, bool Passed)>();
        try
        {
            // A microphone without a --mic-feed tone was muted before the engine started (an unknown
            // signal would hide the test tones); its queues are still checked.
            var hasMicrophone = rig.MicrophoneDevice is not null;
            if (hasMicrophone)
            {
                await WaitForMicrophoneQueuesAsync(engine, stop);
            }

            // Each output gets its own tone, so that a tone on the wrong output shows up as a glitch.
            List<double> meTones = [MeToneHz];
            List<double> othersTones = [OthersToneHz];
            if (hasMicrophone && rig.MicrophoneFeedDevice is not null)
            {
                othersTones.Add(AudioRig.MicrophoneToneHz);
            }

            if (rig.OutputsRecordedTogether)
            {
                meTones.AddRange(othersTones);
            }

            var meAnalyzer = meTones.Count <= 2 ? new ToneAnalyzer(meTones) : null;
            var othersAnalyzer = rig.OthersMonitor is null ? null : new ToneAnalyzer(othersTones);
            var othersSentAnalyzer = rig.OthersSentMonitor is null ? null : new ToneAnalyzer(othersTones);
            var microphoneSourceAnalyzer = rig.MicrophoneMonitor is null ? null : new ToneAnalyzer([AudioRig.MicrophoneToneHz]);
            var meVoice = rig.PlayTone(MeToneHz, EndpointRole.Me);
            rig.PlayTone(OthersToneHz, EndpointRole.Others);
            output.WriteLine($"Playing {MeToneHz} Hz to me and {OthersToneHz} Hz to others at {AudioRig.TestToneDbfs} dBFS for {seconds} s...");

            // The recordings are checked from the steady state on: the devices, the recordings
            // and the tones have all started by then.
            await Task.Delay(AudioRig.SettleTime, stop);
            rig.MeMonitor!.Analyze(meAnalyzer);
            rig.OthersMonitor?.Analyze(othersAnalyzer);
            rig.OthersSentMonitor?.Analyze(othersSentAnalyzer);
            rig.MicrophoneMonitor?.Analyze(microphoneSourceAnalyzer);
            await Task.Delay(TimeSpan.FromSeconds(seconds), stop);

            var statistics = engine.GetStatistics();
            rig.MeMonitor.Analyze(null);

            // Others is recorded and checked right through both of these.
            var changes = new List<(string Name, bool Passed)>();
            if (rig.OutputsRecordedTogether)
            {
                output.WriteLine("Pausing a sound and reopening me are not checked: one recording holds both outputs.");
            }
            else
            {
                await CheckPauseAsync(rig, meVoice, changes, output, stop);
                await CheckReopenAsync(rig, changes, output, stop);
            }

            rig.OthersMonitor?.Analyze(null);
            rig.OthersSentMonitor?.Analyze(null);
            rig.MicrophoneMonitor?.Analyze(null);

            engine.StopAllSounds();
            engine.SetChannelMuted(EngineChannel.Microphone, true);
            await CheckFarEndRefusedAsync(rig, changes, output, stop);
            var glitchesAfterChanges = engine.GlitchCount;

            // Latency: everything is silent; time short pulses from PlaySound to the device.
            await Task.Delay(TimeSpan.FromMilliseconds(300), stop);
            var (meDelays, othersDelays) = await MeasurePlayLatencyAsync(rig, stop);

            var libraryChecks = new List<(string Name, bool Passed)>();
            if (library is not null)
            {
                await LibraryCheck.RunAsync(rig, library, libraryChecks, output, stop);
            }

            output.WriteLine();
            AudioReport.WriteOutput(output, "me", statistics.Me);
            AudioReport.WriteOutput(output, "others", statistics.Others);
            if (hasMicrophone)
            {
                AudioReport.WriteMicrophone(output, statistics.Microphone);
            }

            if (meAnalyzer is not null)
            {
                AudioReport.WriteSignal(output, "at me", rig.MeMonitor, meAnalyzer);
            }
            else
            {
                output.WriteLine("at me       not analyzed: one device carries more than two tones.");
            }

            if (othersAnalyzer is not null)
            {
                AudioReport.WriteSignal(output, "at others", rig.OthersMonitor!, othersAnalyzer);
            }

            if (othersSentAnalyzer is not null)
            {
                AudioReport.WriteSignal(output, "sent there", rig.OthersSentMonitor!, othersSentAnalyzer);
            }

            if (microphoneSourceAnalyzer is not null)
            {
                AudioReport.WriteSignal(output, "at mic", rig.MicrophoneMonitor!, microphoneSourceAnalyzer);
            }

            WriteDelays(output, "me", meDelays);
            if (!rig.OutputsRecordedTogether)
            {
                WriteDelays(output, "others", othersDelays);
            }

            // The verdict.
            checks.Add(("both outputs playing", statistics.Me.IsPlaying && statistics.Others.IsPlaying));
            checks.Add(("no glitches counted by the engine", statistics.GlitchCount == 0));
            checks.Add(("no allocations on the output threads", statistics.Me.AudioThreadAllocatedBytes == 0 && statistics.Others.AudioThreadAllocatedBytes == 0));
            checks.Add(("output threads run at raised (MMCSS) priority", statistics.Me.AudioThreadPriority > 0 && statistics.Others.AudioThreadPriority > 0));
            if (hasMicrophone)
            {
                checks.Add(("microphone capturing, no allocations, raised priority", statistics.Microphone.IsCapturing
                    && statistics.Microphone.AudioThreadAllocatedBytes == 0 && statistics.Microphone.AudioThreadPriority > 0));
                checks.Add(("microphone queues running", statistics.Me.MicrophoneQueue.IsRunning && statistics.Others.MicrophoneQueue.IsRunning));
            }

            var expectedBlocks = (seconds * 10) - 10;
            if (meAnalyzer is not null)
            {
                checks.Add(($"me carries its tone whole at {AudioRig.TestToneDbfs} dBFS", SignalPassed(meAnalyzer, expectedBlocks, meTones.Count == 1 ? 1 : 2)));
            }

            if (microphoneSourceAnalyzer is not null)
            {
                // A gap already in the source reaches others too; it is the feed's or the virtual
                // device's, so it is reported here and not held against the engine below.
                checks.Add(("the fed microphone arrives whole at its source (a test-rig check, not the engine)", microphoneSourceAnalyzer.Glitches == 0));
            }

            if (othersAnalyzer is not null)
            {
                // A gap in what the engine sent is in both recordings of others. One that is in a single
                // recording comes from the cable, which now and then drops a little on either way out.
                var sourceGlitches = microphoneSourceAnalyzer?.Glitches ?? 0;
                var heardWhole = SignalPassed(othersAnalyzer, expectedBlocks, 1, sourceGlitches);
                var sentWhole = othersSentAnalyzer is not null && SignalPassed(othersSentAnalyzer, expectedBlocks, 1, sourceGlitches);
                checks.Add(($"others carries its tone whole at {AudioRig.TestToneDbfs} dBFS", heardWhole || sentWhole));
                if (othersSentAnalyzer is not null)
                {
                    checks.Add(("it arrives whole at the far end (a check of the cable too, not only of the engine)", heardWhole));
                }
            }

            var microphoneAnalyzer = othersAnalyzer ?? meAnalyzer;
            if (microphoneAnalyzer is not null && microphoneAnalyzer.Frequencies.Contains(AudioRig.MicrophoneToneHz))
            {
                var level = microphoneAnalyzer.ToneLevelDbfs(microphoneAnalyzer.Frequencies.Count - 1);
                output.WriteLine($"microphone  the fed tone arrived at {AudioReport.Db(level)} dBFS; expected {AudioReport.Db(rig.ExpectedMicrophoneDbfs)} (feed plus the microphone's own level)");
                checks.Add(("others carries the microphone at the expected level (within 3 dB)", Math.Abs(level - rig.ExpectedMicrophoneDbfs) <= 3));
            }

            checks.AddRange(changes);
            checks.Add(("none of these changes counted as a glitch", glitchesAfterChanges == statistics.GlitchCount));
            checks.Add(("every latency pulse arrived", meDelays.Count == LatencyPulses && (rig.OutputsRecordedTogether || othersDelays.Count == LatencyPulses)));
            checks.AddRange(libraryChecks);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested)
        {
            error.WriteLine($"Stopped: {rig.GuardReason}. Both outputs were muted at once.");
            return AudioCommands.Refused;
        }

        await engine.StopAsync();
        output.WriteLine();
        foreach (var (name, passed) in checks)
        {
            output.WriteLine($"  {(passed ? "pass" : "FAIL")}  {name}");
        }

        var allPassed = checks.All(check => check.Passed);
        output.WriteLine(allPassed ? "audio-check passed." : "audio-check FAILED.");
        return allPassed ? LabCommandLine.Success : AudioCommands.Failed;
    }

    /// <summary>Waits until both outputs read the microphone, then a little longer, so the check starts in steady state.</summary>
    internal static async Task WaitForMicrophoneQueuesAsync(AudioEngine engine, CancellationToken stop)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < TimeSpan.FromSeconds(3))
        {
            var statistics = engine.GetStatistics();
            if (statistics.Me.MicrophoneQueue.IsRunning && statistics.Others.MicrophoneQueue.IsRunning)
            {
                break;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(20), stop);
        }

        await Task.Delay(TimeSpan.FromMilliseconds(500), stop);
    }

    private static async Task CheckPauseAsync(AudioRig rig, VoiceId voice, List<(string Name, bool Passed)> checks, TextWriter output, CancellationToken stop)
    {
        output.WriteLine("Pausing and resuming the me tone...");
        rig.Engine.PauseSound(voice);
        await Task.Delay(ChangeTime, stop);
        var paused = StateOf(rig.Engine, voice);
        var silence = await AnalyzeMeAsync(rig, stop);

        rig.Engine.ResumeSound(voice);
        await Task.Delay(ChangeTime, stop);
        var resumed = StateOf(rig.Engine, voice);
        var tone = await AnalyzeMeAsync(rig, stop);

        checks.Add(("a paused sound is silent", paused == VoicePlayState.Paused && silence.FramesAnalyzed > 0 && silence.PeakDbfs < -80));
        checks.Add(("a resumed sound plays whole again", resumed == VoicePlayState.Playing && SignalPassed(tone, ShortCheckBlocks, 1)));
    }

    private static async Task CheckReopenAsync(AudioRig rig, List<(string Name, bool Passed)> checks, TextWriter output, CancellationToken stop)
    {
        output.WriteLine("Closing and reopening me while others plays on...");
        var closed = await rig.Engine.SelectEndpointAsync(EndpointRole.Me, EndpointSelection.None, stop);
        await Task.Delay(ChangeTime, stop);
        var reopened = await rig.Engine.SelectEndpointAsync(EndpointRole.Me, rig.Configuration.Me, stop);

        // The tone ended with the device; it does not come back seconds later on its own.
        rig.PlayTone(MeToneHz, EndpointRole.Me);
        await Task.Delay(AudioRig.SettleTime, stop);
        var tone = await AnalyzeMeAsync(rig, stop);

        checks.Add(("me closes and opens again on its own", closed.State == EndpointState.Off && reopened.State == EndpointState.Running));
        checks.Add(("me plays whole after it", SignalPassed(tone, ShortCheckBlocks, 1)));
    }

    private static async Task CheckFarEndRefusedAsync(AudioRig rig, List<(string Name, bool Passed)> checks, TextWriter output, CancellationToken stop)
    {
        if (rig.OthersFarEnd is not { } farEnd)
        {
            output.WriteLine("The feedback rule is not checked: the others device has no recording end.");
            return;
        }

        output.WriteLine($"Offering '{farEnd.LastKnownName}', the far end of others, as the microphone...");
        var refused = await rig.Engine.SelectEndpointAsync(EndpointRole.Microphone, farEnd, stop);
        checks.Add(("the far end of others is refused as the microphone", refused is { State: EndpointState.Blocked, Problem: EndpointProblem.FeedbackLoop }));

        var restored = await rig.Engine.SelectEndpointAsync(EndpointRole.Microphone, rig.Configuration.Microphone, stop);
        if (!rig.Configuration.Microphone.IsNone)
        {
            checks.Add(("the microphone opens again after it", restored.State == EndpointState.Running));
        }
    }

    // Records me for a second.
    private static async Task<ToneAnalyzer> AnalyzeMeAsync(AudioRig rig, CancellationToken stop)
    {
        var analyzer = new ToneAnalyzer([MeToneHz]);
        rig.MeMonitor!.Analyze(analyzer);
        await Task.Delay(ShortCheckTime, stop);
        rig.MeMonitor.Analyze(null);
        return analyzer;
    }

    private static VoicePlayState? StateOf(AudioEngine engine, VoiceId voice)
    {
        Span<VoiceInfo> voices = stackalloc VoiceInfo[48];
        foreach (ref readonly var info in voices[..engine.GetVoices(voices)])
        {
            if (info.Voice == voice)
            {
                return info.State;
            }
        }

        return null;
    }

    private static bool SignalPassed(ToneAnalyzer analyzer, int expectedBlocks, int tonesAtTestLevel, long sourceGlitches = 0)
    {
        var levelsOk = Enumerable.Range(0, tonesAtTestLevel).All(index => Math.Abs(analyzer.ToneLevelDbfs(index) - AudioRig.TestToneDbfs) <= 1);
        return analyzer.Glitches <= sourceGlitches && analyzer.LevelBlocks >= expectedBlocks && levelsOk;
    }

    private static async Task<(List<TimeSpan> Me, List<TimeSpan> Others)> MeasurePlayLatencyAsync(AudioRig rig, CancellationToken stop)
    {
        var pulse = ToneGenerator.CreatePulse(PulseToneHz, AudioRig.TestToneDbfs, TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(30));
        var me = new List<TimeSpan>();
        var others = new List<TimeSpan>();
        for (var i = 0; i < LatencyPulses; i++)
        {
            var started = Stopwatch.GetTimestamp();
            rig.MeMonitor!.ArmOnset(started);
            rig.OthersMonitor?.ArmOnset(started);
            rig.Engine.PlaySound(pulse);
            await Task.Delay(TimeSpan.FromMilliseconds(400), stop);
            if (rig.MeMonitor.TryGetOnset(out var meDelay))
            {
                me.Add(meDelay);
            }

            if (rig.OthersMonitor is not null && rig.OthersMonitor.TryGetOnset(out var othersDelay))
            {
                others.Add(othersDelay);
            }
        }

        return (me, others);
    }

    private static void WriteDelays(TextWriter output, string name, List<TimeSpan> delays)
    {
        if (delays.Count == 0)
        {
            output.WriteLine($"{"play to " + name,-11} no pulse arrived");
            return;
        }

        var milliseconds = delays.Select(delay => delay.TotalMilliseconds).ToList();
        output.WriteLine(
            $"{"play to " + name,-11} PlaySound to first sample at the device: mean {AudioReport.Ms(milliseconds.Average())} ms, " +
            $"{AudioReport.Ms(milliseconds.Min())} to {AudioReport.Ms(milliseconds.Max())} ms over {delays.Count} pulses");
    }
}
