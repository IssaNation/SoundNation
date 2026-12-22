using System.Diagnostics;

namespace SoundNation.Platform.Windows.Tests;

public sealed class ProcessPriorityTests
{
    [Fact]
    public void RaisingPutsTheProcessAboveNormal()
    {
        using var process = Process.GetCurrentProcess();
        var before = process.PriorityClass;
        try
        {
            Assert.True(ProcessPriority.Raise());

            process.Refresh();
            Assert.Equal(ProcessPriorityClass.AboveNormal, process.PriorityClass);
        }
        finally
        {
            process.PriorityClass = before;
        }
    }
}
