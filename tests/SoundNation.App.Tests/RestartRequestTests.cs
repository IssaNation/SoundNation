using System.ComponentModel;
using System.Diagnostics;
using SoundNation.App.Shell;

namespace SoundNation.App.Tests;

public sealed class RestartRequestTests
{
    private readonly List<ProcessStartInfo> _started = [];

    [Fact]
    public void NothingStartsUnlessItWasAskedFor()
    {
        using (new RestartRequest([], _started.Add))
        {
        }

        Assert.Empty(_started);
    }

    [Fact]
    public void NothingStartsWhenTheRequestIsTakenBack()
    {
        using (var request = new RestartRequest([], _started.Add))
        {
            request.Request();
            request.Cancel();
        }

        Assert.Empty(_started);
    }

    [Fact]
    public void TheProgramStartsAgainOnceWithItsArgumentsAndAWindow()
    {
        var request = new RestartRequest(["--Minimized", "--theme=dark", "a b\""], _started.Add);
        request.Request();
        Assert.True(request.IsRequested);
        Assert.Empty(_started);

        request.Dispose();
        request.Dispose();

        var start = Assert.Single(_started);
        Assert.Equal(Environment.ProcessPath, start.FileName);
        Assert.Equal(["--theme=dark", "a b\""], start.ArgumentList);
        Assert.False(start.UseShellExecute);
    }

    [Fact]
    public void AProgramThatCannotStartAgainStillEndsWell()
    {
        var request = new RestartRequest([], _ => throw new Win32Exception(5));
        request.Request();

        request.Dispose();
    }
}
