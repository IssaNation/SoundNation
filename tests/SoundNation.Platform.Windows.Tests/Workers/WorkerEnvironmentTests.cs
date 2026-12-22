using SoundNation.Platform.Windows.Workers;

namespace SoundNation.Platform.Windows.Tests.Workers;

/// <summary>
/// A worker does not learn what is in the user's environment variables.
/// </summary>
public sealed class WorkerEnvironmentTests
{
    [Fact]
    public void OnlyWhatSaysWhereWindowsIsIsPassedOn()
    {
        const string Secret = "SOUNDNATION_TEST_SECRET";
        Environment.SetEnvironmentVariable(Secret, "hidden");
        try
        {
            var block = WorkerEnvironment.Create();

            Assert.EndsWith("\0\0", block, StringComparison.Ordinal);
            var names = block.Split('\0', StringSplitOptions.RemoveEmptyEntries).Select(variable => variable.Split('=')[0]).ToList();
            Assert.Contains("SystemRoot", names);
            Assert.DoesNotContain(Secret, names);
            Assert.DoesNotContain("USERNAME", names, StringComparer.OrdinalIgnoreCase);
            Assert.DoesNotContain("PATH", names, StringComparer.OrdinalIgnoreCase);
            Assert.Equal(names.Order(StringComparer.OrdinalIgnoreCase), names);
        }
        finally
        {
            Environment.SetEnvironmentVariable(Secret, null);
        }
    }
}
