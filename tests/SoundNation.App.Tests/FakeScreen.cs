using SoundNation.Platform.Windows.Input;

namespace SoundNation.App.Tests;

/// <summary>
/// The window in front, which a test chooses.
/// </summary>
internal sealed class FakeScreen : IFullScreenWatcher
{
    private string? _program;

    public event EventHandler? ForegroundChanged;

    public bool IsWatching { get; set; }

    public bool IsDisposed { get; private set; }

    public string? FindProgram() => _program;

    public void Show(string program)
    {
        _program = program;
        if (IsWatching)
        {
            ForegroundChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose() => IsDisposed = true;
}
