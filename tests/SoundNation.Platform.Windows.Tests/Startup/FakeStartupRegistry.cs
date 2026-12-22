using SoundNation.Platform.Windows.Startup;

namespace SoundNation.Platform.Windows.Tests.Startup;

internal sealed class FakeStartupRegistry : IStartupRegistry
{
    public Dictionary<string, string> Commands { get; } = [];

    public Dictionary<string, byte[]> Approvals { get; } = [];

    public string? ReadCommand(string name) => Commands.GetValueOrDefault(name);

    public void WriteCommand(string name, string command) => Commands[name] = command;

    public void DeleteCommand(string name) => Commands.Remove(name);

    public byte[]? ReadApproval(string name) => Approvals.GetValueOrDefault(name);
}
