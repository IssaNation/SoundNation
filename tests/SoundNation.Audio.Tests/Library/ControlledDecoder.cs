using System.Collections.Concurrent;
using System.Globalization;
using SoundNation.Audio.Import;
using SoundNation.Core.Library;

namespace SoundNation.Audio.Tests.Library;

/// <summary>
/// Stands in for the real decoder. A file's text is its name and its length in frames, such as "horn 1000".
/// The test decides when a held file is finished.
/// </summary>
internal sealed class ControlledDecoder : IDisposable
{
    private readonly ConcurrentDictionary<string, ManualResetEventSlim> _held = new();
    private readonly SemaphoreSlim _startSignal = new(0);
    private readonly Lock _gate = new();
    private int _running;

    /// <summary>The names of the files, in the order their decoding began.</summary>
    public ConcurrentQueue<string> Started { get; } = new();

    public ConcurrentDictionary<string, SoundDecodeOptions?> Options { get; } = new();

    public ConcurrentDictionary<string, SoundDecodeFailure> Failures { get; } = new();

    public ConcurrentBag<Thread> Threads { get; } = [];

    /// <summary>The most files that were decoded at the same time.</summary>
    public int MostAtOnce { get; private set; }

    /// <summary>Whether held files ignore being cancelled, as a hung decoder does.</summary>
    public bool Hangs { get; set; }

    public static SoundAnalysis Analysis(int frames) => new() { FrameCount = frames, AudibleEndFrame = frames, IntegratedLufs = -12 };

    public void Hold(params string[] names)
    {
        foreach (var name in names)
        {
            _held[name] = new(false);
        }
    }

    public void Release(string name) => _held[name].Set();

    /// <summary>Waits until this many more files have begun.</summary>
    public async Task WaitForStartsAsync(int count)
    {
        for (var i = 0; i < count; i++)
        {
            Assert.True(await _startSignal.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken), "No decoding began.");
        }
    }

    public DecodedSound Decode(Stream file, SoundDecodeOptions? options, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(file, leaveOpen: true);
        var parts = reader.ReadToEnd().Split(' ');
        var (name, frames) = (parts[0], int.Parse(parts[1], CultureInfo.InvariantCulture));
        lock (_gate)
        {
            MostAtOnce = Math.Max(MostAtOnce, ++_running);
        }

        Options[name] = options;
        Threads.Add(Thread.CurrentThread);
        Started.Enqueue(name);
        _startSignal.Release();
        try
        {
            if (_held.TryGetValue(name, out var held))
            {
                held.Wait(Hangs ? CancellationToken.None : cancellationToken);
            }

            if (Failures.TryGetValue(name, out var failure))
            {
                throw new SoundDecodeException(failure, $"Failure of {name}.");
            }

            return new(TestAudio.ConstantClip(frames, 0.5f), options?.Measure == false ? null : Analysis(frames), []);
        }
        finally
        {
            lock (_gate)
            {
                _running--;
            }
        }
    }

    /// <summary>Lets every held file finish, so that no thread outlives its test.</summary>
    public void Dispose()
    {
        foreach (var held in _held.Values)
        {
            held.Set();
        }
    }
}
