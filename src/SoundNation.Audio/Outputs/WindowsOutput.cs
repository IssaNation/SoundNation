using NAudio.CoreAudioApi;
using SoundNation.Core.Outputs;

namespace SoundNation.Audio.Outputs;

/// <summary>
/// Reads and changes which device Windows plays to by default.
/// </summary>
/// <remarks>
/// While <see cref="Sessions.WindowsSessions.OnlyVariable"/> is set, nothing is ever changed: whoever tries SoundNation out with it does
/// not want the PC's sound to move.
/// </remarks>
public sealed class WindowsOutput : IWindowsOutput
{
    private readonly bool _isReadOnly;
    private readonly Action<string> _log;
    private readonly Action<string, int[]> _setDefault;
    private int _isRefusalLogged;

    /// <param name="only">The value of <see cref="Sessions.WindowsSessions.OnlyVariable"/>. Anything but <see langword="null"/> means that nothing is changed.</param>
    /// <param name="log">Writes a line to the app's log.</param>
    public WindowsOutput(string? only, Action<string> log)
        : this(only, log, (id, roles) => PolicyConfig.SetDefault(id, roles))
    {
    }

    // Tests give their own setter: the real one must not run on a developer's PC.
    internal WindowsOutput(string? only, Action<string> log, Action<string, int[]> setDefault)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(setDefault);

        _isReadOnly = only is not null;
        _log = log;
        _setDefault = setDefault;
    }

    /// <inheritdoc/>
    public OutputDefaults? Read()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            return new(Find(enumerator, Role.Multimedia), Find(enumerator, Role.Communications));
        }
        catch (Exception exception)
        {
            _log($"Windows did not say which output it uses: 0x{exception.HResult:X8}.");
            return null;
        }
    }

    /// <inheritdoc/>
    public void Change(string id, bool main, bool communications)
    {
        ArgumentException.ThrowIfNullOrEmpty(id);

        if (_isReadOnly)
        {
            if (Interlocked.Exchange(ref _isRefusalLogged, 1) == 0)
            {
                _log($"The output stays as it is, because {Sessions.WindowsSessions.OnlyVariable} is set.");
            }

            return;
        }

        try
        {
            // Windows' settings also change the first two together.
            _setDefault(id, [.. main ? [PolicyConfig.Console, PolicyConfig.Multimedia] : (int[])[], .. communications ? [PolicyConfig.Communications] : (int[])[]]);
        }
        catch (Exception exception)
        {
            _log($"Windows did not switch the output: 0x{exception.HResult:X8}.");
        }
    }

    private static string? Find(MMDeviceEnumerator enumerator, Role role)
    {
        if (!enumerator.TryGetDefaultAudioEndpoint(DataFlow.Render, role, out var device))
        {
            return null;
        }

        using (device)
        {
            return device.ID;
        }
    }
}
