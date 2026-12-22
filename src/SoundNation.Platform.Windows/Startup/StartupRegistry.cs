using Microsoft.Win32;

namespace SoundNation.Platform.Windows.Startup;

/// <summary>
/// The registry of the current user.
/// </summary>
public sealed class StartupRegistry : IStartupRegistry
{
    private const string WindowsRoot = @"Software\Microsoft\Windows\CurrentVersion";

    private readonly string _runKey;
    private readonly string _approvalKey;

    /// <summary>
    /// Uses the keys that Windows reads.
    /// </summary>
    public StartupRegistry()
        : this(WindowsRoot)
    {
    }

    /// <summary>
    /// Uses the same keys below another one. For tests, which must not touch the real ones.
    /// </summary>
    internal StartupRegistry(string root)
    {
        _runKey = root + @"\Run";
        _approvalKey = root + @"\Explorer\StartupApproved\Run";
    }

    /// <inheritdoc/>
    public string? ReadCommand(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(_runKey);
        return key?.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    /// <inheritdoc/>
    public void WriteCommand(string name, string command)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_runKey);
        key.SetValue(name, command, RegistryValueKind.String);
    }

    /// <inheritdoc/>
    public void DeleteCommand(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(_runKey, writable: true);
        key?.DeleteValue(name, throwOnMissingValue: false);
    }

    /// <inheritdoc/>
    public byte[]? ReadApproval(string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(_approvalKey);
        return key?.GetValue(name) as byte[];
    }
}
