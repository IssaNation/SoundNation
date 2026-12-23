using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using SoundNation.App.Services;
using SoundNation.Audio;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

public sealed class LivePollTests
{
    private static readonly AppSettings NoDevices = new() { Setup = new() { Completed = true } };

    [AvaloniaFact]
    public async Task ItRunsFastWhileASoundPlaysAndStopsAfterIt()
    {
        using var app = new TestApp(NoDevices);
        await app.StartAsync();
        var poll = Visible(app);
        var voices = -1;
        using var registration = poll.Register(frame => voices = frame.Voices.Length);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, voices);
        Assert.False(poll.IsRunning);

        app.Services.Audio.SelectDevice(EndpointRole.Me, TestApp.Headphones);
        var sound = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Playback.Play(sound);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, voices);
        Assert.True(poll.IsRunning);
        Assert.Equal(LivePoll.PlayingInterval, poll.Interval);

        // The last frame says that it is over.
        app.Services.Audio.SelectDevice(EndpointRole.Me, null);
        app.Engine.StopAllSounds();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0, voices);
        Assert.False(poll.IsRunning);
    }

    [AvaloniaFact]
    public void ItRunsSlowerForTheMetersOfARunningDevice()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        var poll = Visible(app);
        app.Engine.Meters.Microphone.Update(0.5f, 480);
        app.Engine.Meters.Gate.Update(0.25f, 480);
        var peaks = (0f, 0f);

        using var registration = poll.Register(frame => peaks = (frame.Microphone, frame.Gate));
        Dispatcher.UIThread.RunJobs();

        Assert.Equal((0.5f, 0.25f), peaks);
        Assert.True(poll.IsRunning);
        Assert.Equal(LivePoll.MeterInterval, poll.Interval);
    }

    [AvaloniaFact]
    public void ItStopsWhileTheWindowCannotBeSeen()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        var window = app.ShowWindow();
        var poll = app.Services.Poll;
        Assert.True(poll.IsRunning);

        window.WindowState = WindowState.Minimized;
        Dispatcher.UIThread.RunJobs();
        Assert.False(poll.IsRunning);

        // Nothing that happens now wakes it.
        var frames = 0;
        using var registration = poll.Register(_ => frames++);
        poll.Wake();
        app.Services.Audio.SetMicrophoneOn(false);
        Dispatcher.UIThread.RunJobs();
        Assert.False(poll.IsRunning);
        Assert.Equal(0, frames);

        window.WindowState = WindowState.Normal;
        Dispatcher.UIThread.RunJobs();
        Assert.True(poll.IsRunning);

        window.Hide();
        Assert.False(poll.IsRunning);
        window.Close();
    }

    [AvaloniaFact]
    public void ItStopsWhenNobodyIsRegistered()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        var poll = Visible(app);
        var registration = poll.Register(_ => { });
        Dispatcher.UIThread.RunJobs();
        Assert.True(poll.IsRunning);

        registration.Dispose();
        poll.Tick();

        Assert.False(poll.IsRunning);
    }

    [AvaloniaFact]
    public void AHandlerMayEndItsRegistration()
    {
        using var app = new TestApp();
        app.Services.Audio.Start();
        var poll = Visible(app);
        var frames = 0;
        IDisposable? first = null;
        using var other = poll.Register(_ => frames++);
        first = poll.Register(_ => first!.Dispose());

        poll.Tick();
        poll.Tick();

        Assert.Equal(2, frames);
    }

    [AvaloniaFact]
    public async Task ItCanBeWokenOnAnyThread()
    {
        using var app = new TestApp(NoDevices);
        var poll = Visible(app);
        var frames = 0;
        using var registration = poll.Register(_ => frames++);
        Dispatcher.UIThread.RunJobs();
        var before = frames;

        await Task.Run(poll.Wake, TestContext.Current.CancellationToken);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before + 1, frames);
    }

    private static LivePoll Visible(TestApp app)
    {
        app.Services.Poll.IsWindowVisible = true;
        return app.Services.Poll;
    }
}
