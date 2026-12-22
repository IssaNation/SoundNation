using SoundNation.Platform.Windows.Startup;

namespace SoundNation.App.Tests;

/// <summary>
/// The registry entry for starting with Windows, in memory: no test may touch the real one.
/// </summary>
internal sealed class FakeStartupRegistry : IStartupRegistry
{
    /// <summary>Gets or sets the command line of the app.</summary>
    public string? Command { get; set; }

    /// <summary>Gets or sets what Windows notes about it.</summary>
    public byte[]? Approval { get; set; }

    /// <summary>Gets or sets what reading throws, if anything.</summary>
    public Exception? ReadFailure { get; set; }

    /// <summary>Gets or sets what writing throws, if anything.</summary>
    public Exception? WriteFailure { get; set; }

    public string? ReadCommand(string name) => ReadFailure is null ? Command : throw ReadFailure;

    public void WriteCommand(string name, string command) => Command = WriteFailure is null ? command : throw WriteFailure;

    public void DeleteCommand(string name) => Command = WriteFailure is null ? null : throw WriteFailure;

    public byte[]? ReadApproval(string name) => ReadFailure is null ? Approval : throw ReadFailure;
}
