using Microsoft.Extensions.Time.Testing;
using NAudio.CoreAudioApi;
using SoundNation.Audio.Realtime;
using SoundNation.Audio.VoiceInput.Effects;

namespace SoundNation.Audio.Tests.Fakes;

/// <summary>
/// An engine on fake devices and a clock that stands still until the test moves it.
/// </summary>
internal sealed class EngineBench : IAsyncDisposable
{
    public const string Headphones = "headphones";
    public const string CableInput = "cable-input";
    public const string CableOutput = "cable-output";
    public const string Microphone = "microphone";

    public const int Block = 480;

    private static readonly TimeSpan BlockDuration = TimeSpan.FromMilliseconds(10);

    // Real time, after which a test fails rather than hangs.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    private readonly Lock _gate = new();
    private readonly List<EndpointStatus> _statuses = [];
    private readonly List<EngineEvent> _events = [];

    /// <param name="createSuppressor">What makes the noise suppression, if not the real one.</param>
    public EngineBench(Func<INoiseSuppressor>? createSuppressor = null)
    {
        HeadphonesDevice = System.Add(new FakeEndpoint(Headphones, "Headphones (USB Audio)", "USB Audio", AudioDeviceDirection.Render));
        CableDevice = System.Add(new FakeEndpoint(CableInput, "CABLE Input (Virtual Cable)", "Virtual Cable", AudioDeviceDirection.Render));
        CableFarEnd = System.Add(new FakeEndpoint(CableOutput, "CABLE Output (Virtual Cable)", "Virtual Cable", AudioDeviceDirection.Capture));
        MicrophoneDevice = System.Add(new FakeEndpoint(Microphone, "Microphone (Webcam)", "Webcam", AudioDeviceDirection.Capture));
        Engine = new AudioEngine(System, Time, createSuppressor);
        Engine.EndpointStatusChanged += (_, status) =>
        {
            lock (_gate)
            {
                _statuses.Add(status);
            }
        };
        Engine.EventRaised += (_, engineEvent) =>
        {
            lock (_gate)
            {
                _events.Add(engineEvent);
            }
        };
    }

    public static AudioEngineConfiguration Configuration { get; } = new()
    {
        Me = EndpointSelection.Device(Headphones, "Old headphones name"),
        Others = EndpointSelection.Device(CableInput),
        Microphone = EndpointSelection.Device(Microphone),
    };

    public FakeTimeProvider Time { get; } = new();

    public FakeEndpointSystem System { get; } = new();

    public AudioEngine Engine { get; }

    public FakeEndpoint HeadphonesDevice { get; }

    public FakeEndpoint CableDevice { get; }

    public FakeEndpoint CableFarEnd { get; }

    public FakeEndpoint MicrophoneDevice { get; }

    /// <summary>Gets what else runs in each <see cref="Tick"/>, once the microphone has delivered.</summary>
    public Action? AfterMicrophone { get; init; }

    /// <summary>Gets or sets what Windows says about each packet that <see cref="Tick"/> delivers.</summary>
    public AudioClientBufferFlags PacketFlags { get; set; }

    public IReadOnlyList<EndpointStatus> Statuses
    {
        get
        {
            lock (_gate)
            {
                return [.. _statuses];
            }
        }
    }

    public IReadOnlyList<EngineEvent> Events
    {
        get
        {
            lock (_gate)
            {
                return [.. _events];
            }
        }
    }

    public async Task StartAsync(AudioEngineConfiguration? configuration = null)
    {
        await Engine.StartAsync(configuration ?? Configuration, TestContext.Current.CancellationToken);
        await SettleAsync();
    }

    public EndpointState StateOf(EndpointRole role) => Engine.GetEndpointStatus(role).State;

    public EndpointProblem ProblemOf(EndpointRole role) => Engine.GetEndpointStatus(role).Problem;

    /// <summary>Waits until everything that can happen without time passing has happened.</summary>
    public Task SettleAsync() => WaitUntilAsync(() => Engine.IsIdle && Engine.IsIdle && Engine.IsIdle, "The engine did not settle.");

    /// <summary>Lets time pass in small steps, with everything due dealt with at each.</summary>
    public async Task AdvanceAsync(TimeSpan duration)
    {
        // What is still under way would otherwise begin its waits only after the first step.
        await SettleAsync();
        for (var step = TimeSpan.FromMilliseconds(50); duration > TimeSpan.Zero; duration -= step)
        {
            Time.Advance(duration < step ? duration : step);
            await SettleAsync();
        }
    }

    public static async Task WaitUntilAsync(Func<bool> condition, string message)
    {
        var started = TimeProvider.System.GetTimestamp();
        while (!condition())
        {
            Assert.True(TimeProvider.System.GetElapsedTime(started) < Limit, message);
            await Task.Delay(1, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// Lets 10 ms pass on all audio threads: the microphone hears <paramref name="voice"/>, then each open
    /// output asks for a block.
    /// </summary>
    /// <returns>What others hear, or an empty block when that output is closed.</returns>
    public float[] Tick(float voice = 0f)
    {
        var recordedFrom = AudioClock.Now(Time);
        Time.Advance(BlockDuration);
        if (System.StreamsOf(Microphone) is [.., FakeCaptureDevice { IsRunning: true } microphone])
        {
            microphone.Push(TestAudio.Constant(Block, voice), recordedFrom, PacketFlags);
        }

        AfterMicrophone?.Invoke();
        if (System.StreamsOf(Headphones) is [.., FakeRenderDevice { IsRunning: true } headphones])
        {
            headphones.Pump();
        }

        return System.StreamsOf(CableInput) is [.., FakeRenderDevice { IsRunning: true } cable] ? cable.Pump() : [];
    }

    /// <summary>Runs <see cref="Tick"/> a number of times and returns everything others heard.</summary>
    public float[] Run(int ticks, float voice = 0f)
    {
        List<float> heard = [];
        for (var i = 0; i < ticks; i++)
        {
            heard.AddRange(Tick(voice));
        }

        return [.. heard];
    }

    public ValueTask DisposeAsync() => Engine.DisposeAsync();
}
