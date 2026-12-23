using SoundNation.Core.Profiles;
using SoundNation.Platform.Windows.Input;

namespace SoundNation.App.Tests;

/// <summary>
/// The programs that run and the window in front, which a test chooses.
/// </summary>
internal sealed class FakePrograms : IProgramWatcher
{
    private readonly List<ProgramProcess> _running = [];
    private ProgramInFront? _front;
    private long _starts;

    public event EventHandler? ForegroundChanged;

    /// <summary>Gets a value indicating whether somebody listens to which window is in front.</summary>
    public bool IsWatched => ForegroundChanged is not null;

    /// <summary>Gets how often all processes were looked at.</summary>
    public int Snapshots { get; private set; }

    public ProgramInFront? FindInFront() => _front;

    public bool IsRunning(ProgramProcess process) => _running.Contains(process);

    public ProgramProcess? FindRunning(IReadOnlyCollection<string> fileNames)
    {
        Snapshots++;
        return _running.Find(process => fileNames.Contains(Path.GetFileName(process.Path), StringComparer.OrdinalIgnoreCase));
    }

    public IReadOnlyList<RunningProgram> FindWithWindow() => [];

    /// <summary>Starts a program, behind the window in front. Windows can give it the ID of one that has ended.</summary>
    public ProgramProcess Run(string path, uint id)
    {
        _running.RemoveAll(process => process.Id == id);
        var process = new ProgramProcess(id, path, ++_starts);
        _running.Add(process);
        return process;
    }

    /// <summary>Ends a process. If its window is in front, there is none until the test shows another one.</summary>
    public void End(ProgramProcess process)
    {
        _running.Remove(process);
        if (_front?.Process == process)
        {
            Show(null);
        }
    }

    /// <summary>Brings the window of a process to the front, or none.</summary>
    public void Show(ProgramProcess? process, bool fillsScreen = false)
    {
        _front = process is null ? null : new(process, fillsScreen);
        ForegroundChanged?.Invoke(this, EventArgs.Empty);
    }
}
