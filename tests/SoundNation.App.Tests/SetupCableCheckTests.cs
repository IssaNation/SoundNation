using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.Audio;

namespace SoundNation.App.Tests;

/// <summary>
/// The test of the cable as the user sees it: what it may listen to, and what each result means.
/// </summary>
public sealed class SetupCableCheckTests
{
    [AvaloniaFact]
    public async Task AHeadsetIsListenedToOnlyAfterTheUserPickedItsOtherEnd()
    {
        using var bench = new SetupBench();
        await bench.ShowAsync(AppPage.Devices);
        var check = ((DevicesPageViewModel)bench.Page).Check;

        check.Refresh(SetupBench.HeadsetOut);
        Assert.True(check.NeedsEnd);
        Assert.False(check.End.HasDevice);
        Assert.False(check.StartCommand.CanExecute(null));
        Assert.Null(check.EndName);

        check.End.Chosen = check.End.Choices.Single(choice => choice.Id == SetupBench.CableOutput.Id);
        Assert.Contains(SetupBench.HeadsetOut.Name, check.ToneText, StringComparison.Ordinal);
        check.StartCommand.Execute(null);
        Assert.Equal(SetupBench.CableOutput, bench.Checks[0].ChosenEnd);

        // It is not recommended for Discord before anybody knows that it is a cable, and not a real microphone.
        Assert.Null(check.EndName);
        Assert.Equal($"The recording end of {SetupBench.HeadsetOut.Name}", check.EndNameOrDescription);

        // The pick was for that device only.
        check.Refresh(SetupBench.Speakers);
        Assert.True(bench.Checks[0].Token.IsCancellationRequested);
        Assert.False(check.End.HasDevice);
        Assert.False(check.IsRunning);

        check.Refresh(SetupBench.CableInput);
        Assert.False(check.NeedsEnd);
        Assert.Equal(SetupBench.CableOutput.Name, check.EndName);
    }

    [AvaloniaTheory]
    [InlineData(CableRouteOutcome.Heard, EndpointProblem.None, "It works.")]
    [InlineData(CableRouteOutcome.Silent, EndpointProblem.None, "The tone did not arrive.")]
    [InlineData(CableRouteOutcome.OtherEndNotFound, EndpointProblem.None, "The other end of this device was not found.")]
    [InlineData(CableRouteOutcome.CouldNotRecord, EndpointProblem.AccessDenied, "Windows does not let SoundNation listen")]
    [InlineData(CableRouteOutcome.CouldNotRecord, EndpointProblem.InUseExclusive, "Another program uses CABLE Output")]
    [InlineData(CableRouteOutcome.CouldNotRecord, EndpointProblem.None, "SoundNation could not listen to CABLE Output")]
    [InlineData(CableRouteOutcome.OthersNotRunning, EndpointProblem.InUseExclusive, "Another program uses CABLE Input")]
    [InlineData(CableRouteOutcome.OthersNotRunning, EndpointProblem.NotSelected, "CABLE Input (VB-Audio Virtual Cable) is not ready.")]
    [InlineData(CableRouteOutcome.DevicesChanged, EndpointProblem.Lost, "A device changed during the test")]
    public async Task EveryResultIsSaidInWords(CableRouteOutcome outcome, EndpointProblem problem, string text)
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Devices);
        var check = ((DevicesPageViewModel)bench.Page).Check;

        bench.Press("StartCheckButton");
        Assert.True(check.IsRunning);
        bench.EndCheck(outcome, problem);

        Assert.StartsWith(text, check.Text, StringComparison.Ordinal);
        Assert.Equal(outcome == CableRouteOutcome.Heard, check.IsHeard);
        Assert.Equal(outcome != CableRouteOutcome.Heard, check.IsFailed);
        Assert.Equal(problem == EndpointProblem.AccessDenied, check.IsAccessDenied);
        Assert.True(check.StartCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task AResultThatComesAfterCancellingIsForgotten()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Devices);
        var check = ((DevicesPageViewModel)bench.Page).Check;
        var late = new TaskCompletionSource<CableRouteResult>();
        check.Run = (_, _, _, _) => late.Task;
        check.StartCommand.Execute(null);

        check.Cancel();
        late.SetResult(new(CableRouteOutcome.Heard));
        Dispatcher.UIThread.RunJobs();

        Assert.False(check.IsRunning);
        Assert.Null(check.Text);
        Assert.False(check.IsHeard);
    }

    [AvaloniaFact]
    public async Task ATestThatNoCableCouldPassIsNotRun()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Devices);
        bench.App.Services.Audio.SetSend(EngineChannel.Sounds, AudioOutputs.Others, 0);

        bench.Press("StartCheckButton");

        Assert.Empty(bench.Checks);
        Assert.StartsWith(
            "Your sounds are turned down for others", ((DevicesPageViewModel)bench.Page).Check.Text, StringComparison.Ordinal);
    }

    [AvaloniaTheory]
    [InlineData("another page")]
    [InlineData("hidden")]
    [InlineData("minimised")]
    [InlineData("another device")]
    public async Task OnTheDevicesPageItEndsWith(string ending)
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Devices);
        bench.Press("StartCheckButton");

        switch (ending)
        {
            case "another page":
                bench.App.Services.NavigateTo(AppPage.Soundboard);
                break;
            case "hidden":
                bench.Window.Hide();
                break;
            case "minimised":
                bench.Window.WindowState = WindowState.Minimized;
                break;
            case "another device":
                var others = ((DevicesPageViewModel)bench.Page).Others;
                others.Chosen = others.Choices.Single(choice => choice.Id == SetupBench.Speakers.Id);
                break;
        }

        Assert.True(bench.Checks[0].Token.IsCancellationRequested);
    }
}
