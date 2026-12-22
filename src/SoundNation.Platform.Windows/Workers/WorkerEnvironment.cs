using System.Text;

namespace SoundNation.Platform.Windows.Workers;

/// <summary>
/// The environment variables of a worker. The user's own can hold passwords and keys, so it gets only those that say where
/// Windows and .NET are.
/// </summary>
internal static class WorkerEnvironment
{
    // In the order that Windows wants, which is by name.
    private static readonly string[] Names =
    [
        "CommonProgramFiles",
        "DOTNET_ROOT",
        "DOTNET_ROOT_X64",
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
    public static string Create()
    {
        var block = new StringBuilder();
        foreach (var name in Names)
        {
            if (Environment.GetEnvironmentVariable(name) is { Length: > 0 } value)
            {
                block.Append(name).Append('=').Append(value).Append('\0');
            }
        }

        return block.Append('\0').ToString();
    }
}
