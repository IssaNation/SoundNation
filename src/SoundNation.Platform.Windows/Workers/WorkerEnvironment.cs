using System.Text;

namespace SoundNation.Platform.Windows.Workers;

/// <summary>
/// The environment variables of a worker. The user's own can hold passwords and keys, so it gets only those that say where
/// Windows and .NET are.
/// </summary>
internal static class WorkerEnvironment
{
    // Windows wants to see this one to start a process in a container, and gives that the container's own folder in its place.
    private const string ContainerFolder = "LOCALAPPDATA";

    // In the order that Windows wants, which is by name.
    private static readonly string[] Names =
    [
        "CommonProgramFiles",
        "DOTNET_ROOT",
        "DOTNET_ROOT_X64",
        ContainerFolder,
        "NUMBER_OF_PROCESSORS",
        "OS",
        "PROCESSOR_ARCHITECTURE",
        "ProgramData",
        "ProgramFiles",
        "SystemDrive",
        "SystemRoot",
        "windir",
    ];

    /// <summary>
    /// Makes the block of variables as Windows takes it: each ends with a zero, and so does the block.
    /// </summary>
    /// <param name="inContainer">Whether it is for a process in a <see cref="WorkerContainer"/>.</param>
    public static string Create(bool inContainer = false)
    {
        var block = new StringBuilder();
        foreach (var name in Names)
        {
            if ((inContainer || name != ContainerFolder) && Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
            {
                block.Append(name).Append('=').Append(value).Append('\0');
            }
        }

        return block.Append('\0').ToString();
    }
}
