using System.Collections.ObjectModel;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views.Pages;
using SoundNation.Audio;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Settings;

namespace SoundNation.App.Tests;

/// <summary>
/// The user's outputs on the Devices page, and the names of devices.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class OutputsCardTests
{
    [AvaloniaFact]
    public async Task TheOrderIsMadeWithTheKeyboard()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Devices);
        Assert.True(bench.Find<TextBlock>("EmptyText").IsVisible);

        // The virtual cable is not there: others would hear the apps.
        bench.Find<Button>("AddOutputButton").Focus(NavigationMethod.Tab);
        Press(bench, Key.Enter);
        Assert.Equal(["Headphones (USB Audio)", "Speakers (Realtek Audio)", "Headset (Buds Pro)"], MenuEntries(bench));
        Choose(bench, "Speakers (Realtek Audio)");
        Press(bench, Key.Enter);
        Choose(bench, "Headphones (USB Audio)");
        Press(bench, Key.Enter);
        Choose(bench, "Headset (Buds Pro)");
        Assert.Equal(["Speakers (Realtek Audio)", "Headphones (USB Audio)", "Headset (Buds Pro)"], Names(bench));
        Assert.False(bench.Find<Button>("AddOutputButton").IsEffectivelyEnabled);

        More(bench, "Headphones (USB Audio)").Focus(NavigationMethod.Tab);
        Press(bench, Key.Enter);
        Choose(bench, "Move up");
        Assert.Equal(["Headphones (USB Audio)", "Speakers (Realtek Audio)", "Headset (Buds Pro)"], Names(bench));

        // The keyboard stays with the device.
        Assert.Equal("More for Headphones (USB Audio)", NameOf(Focused(bench)));
        Press(bench, Key.Enter);
        Assert.False(Menu(bench).First().IsEnabled);
        Choose(bench, "Remove from the list");
        Assert.Equal(["Speakers (Realtek Audio)", "Headset (Buds Pro)"], Names(bench));
        Assert.NotNull(Focused(bench));
        Assert.Empty(bench.App.WindowsOutput.Changes);
        Assert.Equal([SetupBench.Speakers.Id, SetupBench.HeadsetOut.Id], bench.App.Settings.Current.Outputs.Order.Select(device => device.DeviceId));
    }

    [AvaloniaFact]
    public async Task ItShowsHowEachDeviceIsAndSwitches()
    {
        using var bench = new SetupBench(WithOrder(SetupBench.Headphones, SetupBench.Speakers, SetupBench.HeadsetOut, SetupBench.CableInput));
        bench.App.Catalog.Devices = [.. bench.App.Catalog.Devices.Where(device => device != SetupBench.HeadsetOut)];
        await bench.ShowAsync(AppPage.Devices);
        Assert.Equal(["In use", null, "Not connected", "Left out, because others would hear your apps"], Rows(bench).Select(row => row.StateText));
        Assert.Equal("Use Speakers (Realtek Audio) now", NameOf(Assert.Single(UseButtons(bench))));

        Click(UseButtons(bench).Single());
        await TestApp.WaitUntilAsync(() => Rows(bench)[1].IsInUse);

        Assert.Equal(["Use Headphones (USB Audio) now"], UseButtons(bench).Select(NameOf));
        Assert.Equal(SetupBench.Speakers.Id, bench.App.Settings.Current.Audio.Me!.DeviceId);
        Assert.Equal("Speakers (Realtek Audio)", ((DevicesPageViewModel)bench.Page).Me.Chosen!.Name);
    }

    [AvaloniaFact]
    public async Task TheSwitchAndTheHotkeyAreWhatTheSettingsSay()
    {
        using var bench = new SetupBench(WithOrder(SetupBench.Headphones, SetupBench.Speakers));
        await bench.ShowAsync(AppPage.Devices);
        Assert.False(bench.Find<ToggleSwitch>("FollowSwitch").IsChecked);
        Assert.Equal("There is no hotkey for switching yet.", bench.Find<TextBlock>("HotkeyLine").Text);

        bench.Find<ToggleSwitch>("FollowSwitch").IsChecked = true;
        bench.App.Services.Hotkeys.Set(HotkeyAction.SwitchOutput, HotkeySetting.For(Chord.Parse("F8")));
        Dispatcher.UIThread.RunJobs();
        Assert.True(bench.App.Settings.Current.Outputs.IsFollowed);
        Assert.Equal("The hotkey F8 switches to the next one.", bench.Find<TextBlock>("HotkeyLine").Text);

        bench.Press("OpenHotkeysButton");
        Assert.IsType<HotkeysPageViewModel>(bench.Page);
    }

    [AvaloniaFact]
    public async Task TheOrderCanBeFollowedWithTwoDevicesOrMore()
    {
        using var bench = new SetupBench(WithOrder(SetupBench.Headphones));
        await bench.ShowAsync(AppPage.Devices);
        var follow = bench.Find<ToggleSwitch>("FollowSwitch");
        Assert.False(follow.IsEffectivelyEnabled);

        bench.App.Services.Outputs.Add(SetupBench.Speakers);
        Dispatcher.UIThread.RunJobs();
        Assert.True(follow.IsEffectivelyEnabled);

        // What is on can always be turned off.
        follow.IsChecked = true;
        bench.App.Services.Outputs.Remove(SetupBench.Speakers.Id);
        Dispatcher.UIThread.RunJobs();
        Assert.True(follow.IsEffectivelyEnabled);
        follow.IsChecked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(follow.IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public async Task ADeviceIsPutOutOfUseWithoutLeavingTheList()
    {
        using var bench = new SetupBench(WithOrder(SetupBench.Headphones, SetupBench.Speakers));
        await bench.ShowAsync(AppPage.Devices);

        // Windows chose that one itself, so there is nothing to go back to.
        Assert.Equal("In use", Rows(bench)[0].StateText);
        Assert.DoesNotContain(ButtonsIn(bench), button => button.Content as string == "Stop using");
        Assert.False(bench.Find<Button>("GoBackButton").IsVisible);

        Click(UseButtons(bench).Single());
        await TestApp.WaitUntilAsync(() => Rows(bench)[1].CanStop);
        Assert.Equal("In use instead of Headphones (USB Audio)", Rows(bench)[1].StateText);
        Assert.Equal("Go back to Headphones (USB Audio)", bench.Find<Button>("GoBackButton").Content);
        var stop = ButtonsIn(bench).Single(button => button.Content as string == "Stop using");
        Assert.Equal("Stop using Speakers (Realtek Audio) and go back to Headphones (USB Audio)", NameOf(stop));

        Click(stop);
        await TestApp.WaitUntilAsync(() => Rows(bench)[0].IsInUse && !bench.App.Services.Outputs.IsSwitching);
        Assert.Equal(["Headphones (USB Audio)", "Speakers (Realtek Audio)"], Names(bench));
        Assert.DoesNotContain(Rows(bench), row => row.CanStop);
        Assert.False(bench.Find<Button>("GoBackButton").IsVisible);
    }

    [AvaloniaFact]
    public async Task EveryConnectedOutputCanBeChosenWithoutAList()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Devices);
        var box = bench.Find<ComboBox>("OutputBox");

        // Without the cable: others would hear the apps.
        Assert.Equal(["Headphones (USB Audio)", "Speakers (Realtek Audio)", "Headset (Buds Pro)"], box.Items.Select(item => item!.ToString()));
        Assert.Equal("Headphones (USB Audio)", box.SelectedItem!.ToString());

        box.SelectedIndex = 1;
        await TestApp.WaitUntilAsync(() => bench.App.Services.Outputs is { IsSwitching: false } outputs && outputs.CurrentId == SetupBench.Speakers.Id);
        Assert.Equal((SetupBench.Speakers.Id, true, true), Assert.Single(bench.App.WindowsOutput.Changes));
        Assert.Equal("Speakers (Realtek Audio)", box.SelectedItem!.ToString());

        // If Windows does not take it, the box shows what is so.
        bench.App.WindowsOutput.Refuses = true;
        box.SelectedIndex = 2;
        await TestApp.WaitUntilAsync(() => !bench.App.Services.Outputs.IsSwitching);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Speakers (Realtek Audio)", box.SelectedItem!.ToString());
    }

    [AvaloniaFact]
    public async Task SoundNationsOwnSoundsFollowTheOutputOrHaveTheirOwn()
    {
        using var bench = new SetupBench(SetupBench.Done);
        await bench.ShowAsync(AppPage.Devices);
        var me = ((DevicesPageViewModel)bench.Page).Me;
        Assert.Equal(["None", "Same as your output"], me.Choices.Take(2).Select(choice => choice.Name));

        me.Chosen = me.Choices[1];
        Dispatcher.UIThread.RunJobs();
        Assert.True(bench.App.Settings.Current.Audio.MeFollowsOutput);
        Assert.Equal(("Same as your output", false), (me.Chosen!.Name, me.CanRename));

        bench.Find<ComboBox>("OutputBox").SelectedIndex = 1;
        await TestApp.WaitUntilAsync(() => bench.App.Settings.Current.Audio.Me!.DeviceId == SetupBench.Speakers.Id);
        Assert.Equal("Same as your output", me.Chosen!.Name);

        me.Chosen = me.Choices.Single(choice => choice.Id == SetupBench.Headphones.Id);
        Dispatcher.UIThread.RunJobs();
        Assert.False(bench.App.Settings.Current.Audio.MeFollowsOutput);
        Assert.Equal(("Headphones (USB Audio)", true), (me.Chosen!.Name, me.CanRename));
        Assert.Equal(SetupBench.Speakers.Id, bench.App.Services.Outputs.CurrentId);
    }

    [AvaloniaFact]
    public async Task ItSaysWhereSoundsPlayIfTheyCannotFollowTheOutput()
    {
        using var bench = new SetupBench(SetupBench.Done with { Audio = SetupBench.Done.Audio with { MeFollowsOutput = true } });
        await bench.ShowAsync(AppPage.Devices);
        var me = ((DevicesPageViewModel)bench.Page).Me;
        await TestApp.WaitUntilAsync(() => !me.HasStatus);

        // Others would hear them there.
        bench.App.Catalog.Devices = [.. bench.App.Catalog.Devices.Select(device =>
            device.Direction == AudioDeviceDirection.Render ? device with { IsDefault = device.Id == SetupBench.CableInput.Id } : device)];
        await bench.App.Services.Devices.Load();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(SetupBench.Headphones.Id, bench.App.Settings.Current.Audio.Me!.DeviceId);
        Assert.Equal(("Same as your output", true, "You hear sounds on Headphones (USB Audio)."), (me.Chosen!.Name, me.HasStatus, me.Status!.Text));
    }

    [AvaloniaTheory]
    [InlineData("SteelSeries Sonar - Gaming (SteelSeries Sonar Virtual Audio Device)", "Devices of SteelSeries Sonar are connected. If your output jumps back after a switch, Sonar probably chose it.")]
    [InlineData("Wave Link Game (Elgato Wave:1)", "Devices of Elgato Wave Link are connected. If your output jumps back after a switch, Wave Link probably chose it.")]
    [InlineData("Speakers (Razer Kraken V4)", "Devices of Razer are connected. If your output jumps back after a switch, Razer Synapse probably chose it.")]
    [InlineData("FxSound Speakers (FxSound Audio Enhancer)", "Devices of FxSound are connected. If your output jumps back after a switch, FxSound probably chose it.")]
    [InlineData("Speakers (NVIDIA Broadcast)", null)]
    [InlineData("Voicemeeter Input (VB-Audio Voicemeeter VAIO)", null)]
    [InlineData("Headphones (USB Audio)", null)]
    public void OnlyProgramsThatChooseTheOutputAreNamed(string device, string? expected) =>
        Assert.Equal(expected, OtherAudioApps.Describe([SetupBench.Speakers with { Name = device }]));

    [AvaloniaFact]
    public async Task ADeviceIsRenamedAndHasTheNameEverywhereButInTheTestOfTheCable()
    {
        using var bench = new SetupBench(WithOrder(SetupBench.Headphones));
        await bench.ShowAsync(AppPage.Devices);
        bench.App.Dialogs.Window = bench.Window;
        var page = (DevicesPageViewModel)bench.Page;
        await TestApp.WaitUntilAsync(() => page.Me.Status!.Text == "You hear sounds on Headphones (USB Audio).");

        // The name is written, and Enter saves it.
        await OpenRenameAsync(bench, "Rename Headphones (USB Audio)");
        bench.Window.KeyTextInput("My headset");
        Press(bench, Key.Enter);
        await TestApp.WaitUntilAsync(() => MixerDriver.Dialog(bench.Window) is null);
        Assert.Equal("My headset", page.Me.Chosen!.Name);
        Assert.Equal("You hear sounds on My headset.", page.Me.Status!.Text);
        Assert.Equal(["My headset"], Names(bench));
        Assert.Equal("Headphones (USB Audio)", bench.App.Settings.Current.Audio.Me!.Name);

        // The dialog shows Windows' name, and goes back to it.
        await OpenRenameAsync(bench, "Rename My headset");
        var dialog = MixerDriver.Dialog(bench.Window)!;
        Assert.Contains("Windows calls it Headphones (USB Audio).", dialog.GetVisualDescendants().OfType<TextBlock>().Select(text => text.Text));
        Click(dialog.GetVisualDescendants().OfType<Button>().Single(button => button.IsEffectivelyVisible && button.Content as string == "Use Windows' name"));
        await TestApp.WaitUntilAsync(() => MixerDriver.Dialog(bench.Window) is null);
        Assert.Equal(["Headphones (USB Audio)"], Names(bench));

        // Others choose the end of the cable in another app, which knows only Windows' names.
        bench.App.Services.DeviceNames.Set(SetupBench.CableInput.Id, "Voice chat");
        bench.App.Services.DeviceNames.Set(SetupBench.CableOutput.Id, "The other end");
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Voice chat", page.Others.Chosen!.Name);
        Assert.Equal("CABLE Output (VB-Audio Virtual Cable)", page.Check.EndName);
    }

    [AvaloniaFact]
    public async Task TheSetupSpeaksOfDevicesAsWindowsDoes()
    {
        using var bench = new SetupBench(SetupBench.Done);
        var audio = bench.App.Services.Audio;
        bench.App.Services.DeviceNames.Set(SetupBench.Headphones.Id, "My headset");
        await bench.App.StartAsync();
        await TestApp.WaitUntilAsync(() => audio.GetStatus(EndpointRole.Me).DeviceName == "My headset");
        audio.Trial = SetupBench.Done.Audio;
        Assert.Equal("Headphones (USB Audio)", audio.GetStatus(EndpointRole.Me).DeviceName);

        await bench.ShowAsync(AppPage.Setup);
        Assert.DoesNotContain(bench.Window.GetVisualDescendants().OfType<TextBlock>(), text => text.Text?.Contains("My headset", StringComparison.Ordinal) == true);
    }

    public static TheoryData<string, string> Pictures => new MatrixTheoryData<string, string>(
        ["empty", "order", "switched", "others", "menu", "rename"], ["dark", "light", "contrast", PseudoLanguage.Theme]);

    [AvaloniaTheory]
    [MemberData(nameof(Pictures))]
    public async Task ItCanBeDrawn(string state, string theme)
    {
        using var language = PseudoLanguage.For(theme);
        using var bench = new SetupBench(state == "empty" ? SetupBench.Done : WithOrder(SetupBench.Headphones, SetupBench.Speakers, SetupBench.HeadsetOut, SetupBench.CableInput));
        bench.App.Services.DeviceNames.Set(SetupBench.Headphones.Id, "My headset");
        var sonar = SetupBench.Speakers with { Id = "{sonar}", Name = "SteelSeries Sonar - Gaming (SteelSeries Sonar Virtual Audio Device)" };
        bench.App.Catalog.Devices =
        [
            .. bench.App.Catalog.Devices.Where(device => device != SetupBench.HeadsetOut),
            .. state == "others" ? [sonar] : Array.Empty<AudioDeviceInfo>(),
        ];
        bench.App.Services.Hotkeys.Set(HotkeyAction.SwitchOutput, state == "empty" ? null : HotkeySetting.For(Chord.Parse("Ctrl+F8")));
        await bench.ShowAsync(AppPage.Devices, PlayerBarTests.Themes.Named(theme));
        if (state == "switched")
        {
            bench.App.Services.Outputs.LetSoundsFollow();
            bench.App.Services.Outputs.SwitchTo(SetupBench.Speakers.Id, OutputReason.Page);
            await TestApp.WaitUntilAsync(() => Rows(bench)[1].CanStop);
            SoundboardDriver.Settle();
        }
        else if (state == "menu")
        {
            Click(bench.Window.GetVisualDescendants().OfType<OutputsCard>().Single().GetVisualDescendants().OfType<Button>().First(button => button.Classes.Contains("Subtle")));
        }
        else if (state == "rename")
        {
            bench.App.Dialogs.Window = bench.Window;
            bench.Window.GetVisualDescendants().OfType<Button>().First(button => button is { Name: "RenameButton", IsEffectivelyVisible: true }).Command!.Execute(null);
            await TestApp.WaitUntilAsync(() => MixerDriver.Dialog(bench.Window) is not null);
        }

        using (var picture = TestApp.Capture(bench.Window))
        {
            PlayerBarTests.Themes.Keep(picture, $"outputs-{state}-{theme}");
        }

        if (state is "order" or "others")
        {
            (bench.Window.Width, bench.Window.Height) = (640, 480);
            SoundboardDriver.Settle();
            bench.Window.GetVisualDescendants().OfType<ScrollViewer>().First(viewer => viewer is { IsEffectivelyVisible: true, TemplatedParent: null }).Offset = new(0, 150);
            using var small = TestApp.Draw(bench.Window);
            PlayerBarTests.Themes.Keep(small, $"outputs-{state}-small-{theme}");
        }
    }

    private static AppSettings WithOrder(params AudioDeviceInfo[] devices) => SetupBench.Done with { Outputs = new() { Order = [.. devices.Select(TestApp.Choose)] } };

    private static ObservableCollection<OutputRow> Rows(SetupBench bench) => ((DevicesPageViewModel)bench.Page).Outputs.Rows;

    private static IEnumerable<string> Names(SetupBench bench) => Rows(bench).Select(row => row.Name);

    private static IEnumerable<Button> ButtonsIn(SetupBench bench) =>
        bench.Find<ItemsControl>("Rows").GetVisualDescendants().OfType<Button>().Where(button => button.IsEffectivelyVisible);

    private static List<Button> UseButtons(SetupBench bench) => [.. ButtonsIn(bench).Where(button => button.Content as string == "Use now")];

    private static Button More(SetupBench bench, string device) => ButtonsIn(bench).Single(button => AutomationProperties.GetName(button) == $"More for {device}");

    private static Control? Focused(SetupBench bench) => bench.Window.FocusManager.GetFocusedElement() as Control;

    private static string? NameOf(Control? control) => control is null ? null : ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static List<MenuItem> Menu(SetupBench bench) => [.. bench.Window.GetVisualDescendants().OfType<MenuItem>()];

    private static IEnumerable<string?> MenuEntries(SetupBench bench) => Menu(bench).Select(item => item.Header as string);

    private static void Choose(SetupBench bench, string entry)
    {
        for (var i = 0; (Focused(bench) as MenuItem)?.Header as string != entry; i++)
        {
            Assert.True(i < 20, $"The arrow keys do not reach {entry}.");
            Press(bench, Key.Down);
        }

        Press(bench, Key.Enter);
    }

    private static async Task OpenRenameAsync(SetupBench bench, string button)
    {
        bench.Window.GetVisualDescendants().OfType<Button>().First(control => AutomationProperties.GetName(control) == button).Focus(NavigationMethod.Tab);
        Press(bench, Key.Enter);
        await TestApp.WaitUntilAsync(() => Focused(bench) is TextBox && Focused(bench)!.FindAncestorOfType<FAContentDialog>() is not null);
    }

    private static void Press(SetupBench bench, Key key)
    {
        bench.Window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        bench.Window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
        SoundboardDriver.Settle();
    }

    private static void Click(Button button)
    {
        ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>()!.Invoke();
        SoundboardDriver.Settle();
    }
}
