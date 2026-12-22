using System.Diagnostics;
using System.Globalization;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using NAudio.Wave;

namespace SoundNation.Lab;

/// <summary>
/// The program that <c>mixer try</c> changes: the Lab itself, under another file name, which plays silence on one device.
/// It does what it is told on its standard input and ends when that is closed, so it never outlives the Lab.
/// </summary>
internal static class MixerHelper
{
    /// <summary>The file name of the copy. Windows remembers volumes by it, so it must not be the Lab's own.</summary>
    public const string FileName = "SoundNation.Lab.MixerHelper.exe";

    /// <summary>
    /// Runs as the helper.
    /// </summary>
    /// <param name="args">The ID of the device.</param>
    /// <param name="output">Where the answers go.</param>
    public static int Run(string[] args, TextWriter output)
    {
        using var enumerator = new MMDeviceEnumerator();
        using var device = enumerator.GetDevice(args[0]);
        Stream? stream = null;
        WasapiPlayer? follower = null;
        output.WriteLine("ready");
        while (Console.ReadLine() is { } line)
        {
            var words = line.Split(' ');
            switch (words[0])
            {
                case "open":
                    // What an app would be heard with: the volume at the moment it starts to play.
                    stream = new(device);
                    Tell();
                    break;
                case "follow":
                    output.WriteLine(Follow(words[1..]));
                    break;
                case "get":
                    Tell();
                    break;
                case "set":
                    stream!.Client.SimpleAudioVolume.Volume = float.Parse(words[1], CultureInfo.InvariantCulture);
                    stream.Client.SimpleAudioVolume.Mute = words[2] == "1";
                    Tell();
                    break;
                case "close":
                    stream?.Dispose();
                    stream = null;
                    follower?.Dispose();
                    follower = null;
                    output.WriteLine("closed");
                    break;
            }
        }

        stream?.Dispose();
        follower?.Dispose();
        return LabCommandLine.Success;

        // Plays where Windows wants it to, as most programs do. Not a moment on any other device than these: it is still at rest when it looks.
        string Follow(string[] allowed)
        {
            follower = new WasapiPlayerBuilder().WithDefaultDeviceStreamRouting().WithLatency(50).BuildAsync().GetAwaiter().GetResult();
            follower.Init(new Silence());
            var devices = FindDevices(enumerator, (uint)Environment.ProcessId, isActive: false);
            if (devices.Count == 0 || devices.Exists(id => !allowed.Contains(id, StringComparer.OrdinalIgnoreCase)))
            {
                follower.Dispose();
                follower = null;
                return "refused";
            }

            follower.Play();
            return "playing";
        }

        void Tell()
        {
            var volume = stream!.Client.SimpleAudioVolume;
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{volume.Volume:R} {(volume.Mute ? 1 : 0)}"));
        }
    }

    /// <summary>
    /// Finds the playback devices on which a process has sessions.
    /// </summary>
    /// <param name="enumerator">What knows the devices.</param>
    /// <param name="processId">The process.</param>
    /// <param name="isActive">Whether only those count on which it plays.</param>
    /// <returns>The IDs.</returns>
    public static List<string> FindDevices(MMDeviceEnumerator enumerator, uint processId, bool isActive = true)
    {
        List<string> found = [];
        using var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
        foreach (var device in devices)
        {
            using (device)
            {
                var sessions = device.AudioSessionManager.Sessions;
                for (var i = 0; i < sessions.Count; i++)
                {
                    using var session = sessions[i];
                    if (session.GetProcessID == processId && (!isActive || session.State == AudioSessionState.AudioSessionStateActive) && !found.Contains(device.ID))
                    {
                        found.Add(device.ID);
                    }
                }
            }
        }

        return found;
    }

    private sealed class Silence : IWaveProvider
    {
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

        public int Read(Span<byte> buffer)
        {
            buffer.Clear();
            return buffer.Length;
        }
    }

    private sealed class Stream : IDisposable
    {
        private readonly Thread _filler;
        private volatile bool _isClosing;

        public Stream(MMDevice device)
        {
            Client = device.CreateAudioClient();
            Client.Initialize(
                AudioClientShareMode.Shared,
                AudioClientStreamFlags.AutoConvertPcm | AudioClientStreamFlags.SrcDefaultQuality,
                bufferDuration: 1_000_000,
                periodicity: 0,
                WaveFormat.CreateIeeeFloatWaveFormat(48000, 2),
                Guid.Empty);
            var render = Client.AudioRenderClient;
            var size = Client.BufferSize;
            Fill();
            Client.Start();
            _filler = new(() =>
            {
                while (!_isClosing)
                {
                    Fill();
                    Thread.Sleep(20);
                }
            });
            _filler.Start();

            void Fill()
            {
                var count = size - Client.CurrentPadding;
                if (count > 0)
                {
                    using var lease = render.GetBufferLease(count, 8);
                    lease.Release(count, AudioClientBufferFlags.Silent);
                }
            }
        }

        public AudioClient Client { get; }

        public void Dispose()
        {
            _isClosing = true;
            _filler.Join();
            Client.Stop();
            Client.Dispose();
        }
    }
}

/// <summary>
/// A <see cref="MixerHelper"/> that runs, seen from the Lab.
/// </summary>
internal sealed class MixerHelperProcess : IDisposable
{
    private readonly Process _process;

    /// <param name="program">The copy of the Lab.</param>
    /// <param name="deviceId">The device to play silence on.</param>
    /// <param name="started">Told the process ID before it makes any sound.</param>
    public MixerHelperProcess(string program, string deviceId, Action<uint> started)
    {
        _process = Process.Start(new ProcessStartInfo(program, ["mixer", "helper", deviceId])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            UseShellExecute = false,
        })!;
        started((uint)_process.Id);
        Expect("ready");
    }

    public uint Id => (uint)_process.Id;

    /// <summary>Starts to play.</summary>
    /// <returns>The volume and the mute it had right then.</returns>
    public (float Volume, bool IsMuted) Open() => Ask("open");

    /// <summary>Starts to play where Windows wants it to, and moves with that.</summary>
    /// <param name="allowed">The IDs of the devices where it may play. On any other it does not start.</param>
    public void Follow(params string[] allowed)
    {
        _process.StandardInput.WriteLine($"follow {string.Join(' ', allowed)}");
        Expect("playing");
    }

    /// <summary>Asks what it hears of itself.</summary>
    public (float Volume, bool IsMuted) Get() => Ask("get");

    /// <summary>Has it change its own volume, as a program or Windows' own mixer does.</summary>
    public void Set(float volume, bool isMuted) => Ask(string.Create(CultureInfo.InvariantCulture, $"set {volume:R} {(isMuted ? 1 : 0)}"));

    /// <summary>Stops to play. The process goes on.</summary>
    public void Close()
    {
        _process.StandardInput.WriteLine("close");
        Expect("closed");
    }

    /// <summary>Ends it, at once or by itself.</summary>
    public void End(bool isKilled = false)
    {
        if (isKilled)
        {
            _process.Kill();
        }
        else
        {
            _process.StandardInput.Close();
        }

        _process.WaitForExit();
    }

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            End();
        }

        _process.Dispose();
    }

    private (float Volume, bool IsMuted) Ask(string command)
    {
        _process.StandardInput.WriteLine(command);
        var words = (_process.StandardOutput.ReadLine() ?? throw new InvalidOperationException("The helper has ended.")).Split(' ');
        return (float.Parse(words[0], CultureInfo.InvariantCulture), words[1] == "1");
    }

    private void Expect(string line)
    {
        if (_process.StandardOutput.ReadLine() != line)
        {
            throw new InvalidOperationException("The helper did not start. Does the device work?");
        }
    }
}
