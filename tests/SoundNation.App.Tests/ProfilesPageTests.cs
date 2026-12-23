using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Profiles;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.App.Views.Pages;
using SoundNation.Audio;
using SoundNation.Core.Mixer;
using SoundNation.Core.Profiles;

namespace SoundNation.App.Tests;

/// <summary>
/// The page for the profiles, its dialogs, and what the other pages show of a profile.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class ProfilesPageTests
{
    private static readonly RunningProgram Ring = Program("eldenring.exe", "Elden Ring", "notepad.exe", isGame: true);

    private static readonly RunningProgram Notes = Program("notes.exe", "Notes", "regedit.exe");

    [AvaloniaFact]
    public async Task ANewProfileGetsTheProgramAndItsNameAndIsSelected()
    {
        using var app = await StartAsync(Ring, Notes);
        var window = Show(app);
        var page = Page(window);
        Assert.True(page.IsEmpty);
        Assert.False(Find<ListBox>(window, "ProfileList").IsEffectivelyVisible);
        app.Dialogs.Window = window;

        await OpenPickerAsync(window, "NewProfileButton", count: 2);
        var dialog = Dialog(window)!;
        Assert.False(dialog.IsPrimaryButtonEnabled);
        Assert.Equal("Elden Ring", NameOf(Focused(window)));

        // Enter chooses the program, and Enter again takes it.
        Press(window, Key.Enter);
        Assert.True(dialog.IsPrimaryButtonEnabled);
        Assert.NotNull(Dialog(window));
        Press(window, Key.Enter);
        await TestApp.WaitUntilAsync(() => Dialog(window) is null);
        SoundboardDriver.Settle();

        var profile = Assert.Single(app.Services.Profiles.All);
        Assert.Equal(("Elden Ring", "eldenring.exe", true), (profile.Name, Assert.Single(profile.Programs), profile.Keeps(ProfilePart.Volumes)));
        Assert.Null(app.Services.Profiles.Active);
        Assert.False(page.IsEmpty);
        Assert.Equal("Elden Ring", page.Selected!.Name);
        Assert.Equal("Elden Ring", Assert.Single(page.Games).Name);
        Assert.Equal("Elden Ring", NameOf(Assert.IsType<ListBoxItem>(Focused(window))));
        window.Close();
    }

    [AvaloniaFact]
    public async Task AGameKeepsItsNameWhileItDoesNotRun()
    {
        using var app = await StartAsync();
        app.Services.Profiles.Create("Ring", Ring);
        var id = app.Services.Profiles.All[0].Id;
        app.Services.Profiles.AddProgram(id, Notes);

        // As after the next start: nothing is known but the settings.
        var page = new ProfilesPageViewModel(app.Services);
        page.OnNavigatedTo();
        page.Selected = page.Rows[1];
        Assert.Equal([(Ring.Name, Ring.Path), (Notes.Name, Notes.Path)], page.Games.Select(game => (game.Name, game.Path)));

        page.RemoveGame(page.Games[0]);
        Assert.Equal([Notes.Name], page.Games.Select(game => game.Name));
        page.OnNavigatedFrom();
    }

    [AvaloniaFact]
    public async Task AProfileWithoutAGameNeedsANameOfItsOwn()
    {
        using var app = await StartAsync();
        var window = Show(app);
        var answers = new Queue<Func<FAContentDialog, FAContentDialogResult>>(
        [
            dialog =>
            {
                Assert.True(((ProgramPicker)dialog.Content!).NoGameButton.IsVisible);
                return FAContentDialogResult.Secondary;
            },
            dialog =>
            {
                var box = ((Panel)dialog.Content!).Children.OfType<TextBox>().Single();
                Assert.False(dialog.IsPrimaryButtonEnabled);
                box.Text = " everyday ";
                Dispatcher.UIThread.RunJobs();
                Assert.False(dialog.IsPrimaryButtonEnabled);
                box.Text = " Music ";
                Dispatcher.UIThread.RunJobs();
                Assert.True(dialog.IsPrimaryButtonEnabled);
                return FAContentDialogResult.Primary;
            },
        ]);
        app.Dialogs.OnShow = dialog => answers.Dequeue()(dialog);

        Assert.True(await Page(window).CreateAsync());

        var profile = Assert.Single(app.Services.Profiles.All);
        Assert.Equal("Music", profile.Name);
        Assert.Empty(profile.Programs);
        Assert.Equal("Without a game", Page(window).Selected!.About);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheProgramsAreReadInTheBackgroundAndLeaveOutWhatAlwaysRuns()
    {
        using var app = await StartAsync();
        using var hold = new ManualResetEventSlim();
        var thread = Environment.CurrentManagedThreadId;
        app.FindPrograms = () =>
        {
            Assert.NotEqual(thread, Environment.CurrentManagedThreadId);
            hold.Wait(TimeSpan.FromSeconds(20));
            return [Ring, Program("explorer.exe", "Explorer", "explorer.exe"), Program("soundnation.exe", "SoundNation", "explorer.exe"), Program("applicationframehost.exe", "Host", "explorer.exe"), Notes];
        };
        var id = app.Services.Profiles.Create("Notes", "notes.exe");
        var forNew = new ProgramPickerViewModel(app.Services, new(), profile: null);
        var forIt = new ProgramPickerViewModel(app.Services, new(), id);

        var (first, second) = (forNew.FindAsync(), forIt.FindAsync());
        Assert.Equal("Looking for programs that are open...", forNew.Message);
        Assert.False(forNew.HasPrograms);
        hold.Set();
        await Task.WhenAll(first, second);

        Assert.Null(forNew.Message);
        Assert.Equal([("eldenring.exe", null), ("notes.exe", "Belongs to the profile Notes and moves here")], forNew.Programs.Select(row => (row.Key, row.Note)));
        Assert.Equal(["eldenring.exe"], forIt.Programs.Select(row => row.Key));

        app.FindPrograms = () => [];
        var none = new ProgramPickerViewModel(app.Services, new(), profile: null);
        await none.FindAsync();
        Assert.Equal("No program was found. Start the game first, or choose its file.", none.Message);
    }

    [AvaloniaFact]
    public async Task AFileIsChosenOnlyIfAProfileCanHaveIt()
    {
        using var app = await StartAsync(Notes);
        var id = app.Services.Profiles.Create("Mine", "mine.exe");
        var picker = new ProgramPickerViewModel(app.Services, new(), id);
        await picker.FindAsync();

        await picker.UseFileAsync(@"C:\Games\Read me.txt");
        Assert.Equal("This is not a program. Choose a file that ends in .exe.", picker.Problem);
        await picker.UseFileAsync(@"C:\Games\SoundNation.exe");
        Assert.EndsWith("runs all the time, so it cannot turn a profile on.", picker.Problem);
        await picker.UseFileAsync(@"C:\Games\MINE.exe");
        Assert.Equal("This profile has it already.", picker.Problem);
        Assert.Null(picker.Chosen);

        await picker.UseFileAsync(@"C:\Games\Some Game.EXE");
        Assert.Null(picker.Problem);
        Assert.Equal("some game.exe", picker.Chosen!.Key);
        Assert.Equal(["some game.exe", "notes.exe"], picker.Programs.Select(row => row.Key));

        // One that is in the list is chosen there.
        await picker.UseFileAsync(@"C:\Else\notes.exe");
        Assert.Same(picker.Programs[1], picker.Chosen);
        Assert.Equal(2, picker.Programs.Count);
    }

    [AvaloniaFact]
    public async Task AGameMovesFromAnotherProfileAndCanBeRemoved()
    {
        using var app = await StartAsync(Ring);
        var profiles = app.Services.Profiles;
        var (first, second) = (profiles.Create("First", "eldenring.exe"), profiles.Create("Second", "other.exe"));
        var window = Show(app);
        var page = Page(window);
        page.Selected = page.Rows[2];
        SoundboardDriver.Settle();
        app.Dialogs.Window = window;

        await OpenPickerAsync(window, "AddGameButton", count: 1);
        Assert.Equal("Belongs to the profile First and moves here", AutomationProperties.GetHelpText(Focused(window)!));
        Press(window, Key.Enter);
        Press(window, Key.Enter);
        await TestApp.WaitUntilAsync(() => Dialog(window) is null);
        SoundboardDriver.Settle();

        Assert.Empty(profiles.All.Single(profile => profile.Id == first).Programs);
        Assert.Equal(["other.exe", "eldenring.exe"], profiles.All.Single(profile => profile.Id == second).Programs);
        Assert.Equal(["other.exe", "Elden Ring"], page.Games.Select(game => game.Name));
        Assert.Equal("Without a game", page.Rows[1].About);
        Assert.Equal("other.exe, Elden Ring", page.Rows[2].About);

        var remove = window.GetVisualDescendants().OfType<Button>().Single(button => AutomationProperties.GetName(button) == "Remove other.exe");
        remove.Focus(NavigationMethod.Tab);
        Press(window, Key.Enter);
        Assert.Equal(["eldenring.exe"], profiles.All.Single(profile => profile.Id == second).Programs);
        Assert.Equal("AddGameButton", Focused(window)?.Name);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ThePageTurnsAProfileOnAndChangesItsParts()
    {
        using var app = await StartAsync();
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game", "game.exe");
        var window = Show(app);
        var page = Page(window);
        Assert.True(page.Selected!.IsEveryday);
        Assert.False(page.HasProfile);
        Assert.False(page.CanUse);

        page.Selected = page.Rows[1];
        SoundboardDriver.Settle();
        Assert.Equal([true, false, false, false, false], page.Parts.Select(part => part.IsOwn));
        page.UseCommand.Execute(null);
        Assert.Equal(id, profiles.Active?.Id);
        Assert.Equal([null, "On now"], page.Rows.Select(row => row.StateText));
        Assert.False(page.CanUse);

        // What it keeps begins as it is now, so nothing changes at once.
        var (audio, mixer) = (app.Settings.Current.Audio, app.Settings.Current.Mixer);
        var switches = Find<ItemsControl>(window, "PartList").GetVisualDescendants().OfType<ToggleSwitch>().ToList();
        Assert.Equal(["Volumes", "Voice effects", "Voice changer", "Microphone", "Sound board"], switches.Select(AutomationProperties.GetName));
        switches[1].IsChecked = true;
        switches[2].IsChecked = true;
        switches[3].IsChecked = true;
        switches[4].IsChecked = true;
        Assert.All(Enum.GetValues<ProfilePart>(), part => Assert.True(profiles.IsOwn(part)));
        Assert.Equal((audio, mixer), (app.Settings.Current.Audio, app.Settings.Current.Mixer));

        // Another row shows its own switches, and changes none.
        var saved = app.Settings.Current;
        page.Selected = page.Rows[0];
        page.Selected = page.Rows[1];
        SoundboardDriver.Settle();
        Assert.Same(saved, app.Settings.Current);
        Assert.All(page.Parts, part => Assert.True(part.IsOwn));
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheDeviceIsChosenByTheUsersNameAndStaysWhenItIsNotConnected()
    {
        using var app = await StartAsync();
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game");
        profiles.Choose(id);
        app.Services.DeviceNames.Set(SetupBench.Speakers.Id, "Big speakers");
        var window = Show(app);
        await app.Services.Devices.Load();
        var page = Page(window);
        Assert.Equal("As usual", page.Device!.Name);
        Assert.Equal(["As usual", "Headphones (USB Audio)", "Big speakers"], page.Devices.Select(choice => choice.Name));

        page.Device = page.Devices[2];
        Assert.Equal((SetupBench.Speakers.Id, SetupBench.Speakers.Name), (profiles.Active!.PlayOn?.DeviceId, profiles.Active.PlayOn?.Name));
        Assert.Null(page.DeviceProblem);

        app.Catalog.Devices = [SetupBench.Headphones, SetupBench.Microphone];
        await app.Services.Devices.Load();
        SoundboardDriver.Settle();
        Assert.Equal("Big speakers (not connected)", page.Device!.Name);
        var problem = Find<TextBlock>(window, "DeviceProblemText");
        Assert.True(problem.IsEffectivelyVisible);
        Assert.StartsWith("It is not connected.", problem.Text);
        Assert.Equal(SetupBench.Speakers.Id, profiles.Active!.PlayOn?.DeviceId);

        // It is back, and others hear it now.
        app.Catalog.Devices = [SetupBench.Headphones, SetupBench.Speakers, SetupBench.Microphone];
        app.Services.Audio.SelectDevice(EndpointRole.Others, SetupBench.Speakers);
        await app.Services.Devices.Load();
        SoundboardDriver.Settle();
        Assert.Equal("Big speakers", page.Device!.Name);
        Assert.StartsWith("Others hear what plays on this device.", problem.Text);

        page.Device = page.Devices[0];
        Assert.Null(profiles.Active!.PlayOn);
        Assert.Null(page.DeviceProblem);
        window.Close();
    }

    [AvaloniaFact]
    public async Task DeletingAsksAndGoesToWhatIsNear()
    {
        using var app = await StartAsync();
        var profiles = app.Services.Profiles;
        profiles.Create("One");
        profiles.Choose(profiles.Create("Two"));
        profiles.Create("Three");
        var window = Show(app);
        var page = Page(window);
        Assert.Equal("Two", page.Selected!.Name);

        Delete(window);
        Assert.Equal("Delete Two?", app.Dialogs.Shown[^1]);
        Assert.Equal(3, profiles.All.Length);

        app.Dialogs.Confirms = true;
        Delete(window);
        Assert.Equal(["One", "Three"], profiles.All.Select(profile => profile.Name));
        Assert.Null(profiles.Active);
        Assert.Equal("Three", page.Selected!.Name);
        Assert.Equal("Three", NameOf(Focused(window)));

        Delete(window);
        Assert.Equal("One", NameOf(Focused(window)));
        Delete(window);
        Assert.True(page.IsEmpty);
        Assert.Equal("NewProfileButton", Focused(window)?.Name);
        window.Close();
    }

    [AvaloniaFact]
    public async Task AProfileGetsAnotherName()
    {
        using var app = await StartAsync();
        var profiles = app.Services.Profiles;
        profiles.Create("Other");
        profiles.Choose(profiles.Create("Game"));
        var window = Show(app);
        app.Dialogs.OnShow = dialog =>
        {
            var box = ((Panel)dialog.Content!).Children.OfType<TextBox>().Single();
            Assert.Equal("Game", box.Text);
            Assert.True(dialog.IsPrimaryButtonEnabled);
            box.Text = "other";
            Dispatcher.UIThread.RunJobs();
            Assert.False(dialog.IsPrimaryButtonEnabled);
            box.Text = "Evening";
            Dispatcher.UIThread.RunJobs();
            return FAContentDialogResult.Primary;
        };

        await Page(window).RenameAsync();

        Assert.Equal("Evening", profiles.Active!.Name);
        Assert.Equal("Evening", Page(window).Selected!.Name);
        window.Close();
    }

    [AvaloniaFact]
    public async Task WhatAGameTurnedOnSaysSoEverywhereUntilTheUserChooses()
    {
        using var app = await StartAsync();
        var profiles = app.Services.Profiles;
        var (game, _) = (profiles.Create("Game", "game.exe"), profiles.Create("Music"));
        using var driver = new MixerDriver(app);
        var choice = driver.Page.Profile;
        Assert.Null(choice.Reason);
        Assert.Equal("Everyday", choice.Chosen!.Name);

        app.StartGame(game);
        Assert.Equal("Game", choice.Chosen!.Name);
        Assert.True(driver.Find<TextBlock>("ProfileReason").IsEffectivelyVisible);
        Assert.Null(profiles.Chosen);
        app.Services.NavigateTo(AppPage.Profiles);
        SoundboardDriver.Settle();
        Assert.Equal("Game is on because its game is running. When the game ends, Everyday is on again. You can still choose another one now.", Page(driver.Window).Reason);
        Assert.Equal("Game", Page(driver.Window).Selected!.Name);

        // It is on, and stays on after the game if the user wants that.
        var keep = Find<Button>(driver.Window, "UseButton");
        Assert.Equal(("Keep on after the game", "Keep Game on after the game"), (keep.Content, NameOf(keep)));
        Assert.True(keep.IsEffectivelyVisible);
        keep.Command!.Execute(null);
        SoundboardDriver.Settle();
        Assert.Equal(("Game", "Game"), (profiles.Active?.Name, profiles.Chosen?.Name));
        Assert.Null(Page(driver.Window).Reason);
        Assert.False(keep.IsEffectivelyVisible);
        profiles.Choose(null);
        app.StartGame(game);
        SoundboardDriver.Settle();

        app.Services.NavigateTo(AppPage.Mixer);
        SoundboardDriver.Settle();
        driver.Find<ComboBox>("ProfileBox").SelectedIndex = 2;
        SoundboardDriver.Settle();
        Assert.Equal(("Music", "Music"), (profiles.Active?.Name, profiles.Chosen?.Name));
        Assert.Null(choice.Reason);
    }

    [AvaloniaTheory]
    [InlineData(1280)]
    [InlineData(640)]
    public async Task TheMixersListFollowsTheProfilesAndChangesNothingItself(double width)
    {
        using var app = await StartAsync();
        var profiles = app.Services.Profiles;
        using var driver = new MixerDriver(app, width);
        var box = driver.Find<ComboBox>("ProfileBox");
        Assert.False(box.IsEffectivelyVisible);

        var id = profiles.Create("Game", "game.exe");
        SoundboardDriver.Settle();
        Assert.True(box.IsEffectivelyVisible);
        Assert.Equal((0, null), (box.SelectedIndex, profiles.Active));
        app.StartGame(id);
        profiles.Rename(id, "Another");
        SoundboardDriver.Settle();
        Assert.Equal((1, "Another"), (box.SelectedIndex, ((ProfileChoice)box.SelectedItem!).Name));

        // The list has other lines now, and that chose nothing.
        Assert.Null(profiles.Chosen);

        // Tab goes to it where it is: before the buttons, or below them.
        var mute = driver.Find<ToggleButton>("MuteAllButton");
        (width > 1000 ? (Control)box : mute).Focus(NavigationMethod.Tab);
        List<string?> order = [driver.Focused?.Name];
        driver.Press(Key.Tab);
        order.Add(driver.Focused?.Name);
        driver.Press(Key.Tab);
        order.Add(driver.Focused?.Name);
        Assert.Equal(width > 1000 ? ["ProfileBox", "MuteAllButton", "MoreButton"] : ["MuteAllButton", "MoreButton", "ProfileBox"], order);

        profiles.Delete(id);
        SoundboardDriver.Settle();
        Assert.False(box.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task AGameInTheMixerGetsAProfileFromItsCard()
    {
        using var app = await StartAsync();
        app.Services.Profiles.Create("Elden Ring");
        app.Mixer.State = MixerState.Empty with
        {
            Apps = [FakeMixer.App("eldenring.exe", "Elden Ring", MixerChannel.Game), FakeMixer.App("spotify.exe", "Spotify", MixerChannel.Media)],
        };
        using var driver = new MixerDriver(app);
        driver.Open("Spotify");
        Assert.False(driver.Find<Button>("MakeProfileButton").IsVisible);
        driver.Press(Key.Escape);
        driver.Open("Elden Ring");

        driver.Click(driver.Find<Button>("MakeProfileButton"));

        await TestApp.WaitUntilAsync(() => ((MainWindowViewModel)driver.Window.DataContext!).Page == AppPage.Profiles);
        SoundboardDriver.Settle();
        var page = Page(driver.Window);
        Assert.Equal("Elden Ring (2)", page.Selected!.Name);
        Assert.Equal("Elden Ring", Assert.Single(page.Games).Name);
        Assert.Equal("Elden Ring (2)", NameOf(Focused(driver.Window)));

        // It has one now.
        app.Services.NavigateTo(AppPage.Mixer);
        SoundboardDriver.Settle();
        Assert.False(driver.Page.Channels[0].Apps[0].CanMakeProfile);
    }

    [AvaloniaFact]
    public async Task OtherPagesSayWhatIsOnlyForTheProfile()
    {
        using var app = await StartAsync();
        var profiles = app.Services.Profiles;
        var id = profiles.Create("Game");
        profiles.Choose(id);
        await app.Services.Devices.Load();
        var window = app.ShowWindow();
        foreach (var (page, count) in new[] { (AppPage.Microphone, 2), (AppPage.Devices, 1) })
        {
            app.Services.NavigateTo(page);
            SoundboardDriver.Settle();
            Assert.Empty(Notes());
            profiles.SetOwn(id, ProfilePart.Voice, isOwn: true);
            profiles.SetOwn(id, ProfilePart.Microphone, isOwn: true);
            SoundboardDriver.Settle();
            Assert.Equal(count, Notes().Length);
            Assert.All(Notes(), note => Assert.Equal("What you change here is only for the profile Game, which is on now.", note));

            profiles.Choose(null);
            SoundboardDriver.Settle();
            Assert.Empty(Notes());
            profiles.Choose(id);
            profiles.SetOwn(id, ProfilePart.Voice, isOwn: false);
            profiles.SetOwn(id, ProfilePart.Microphone, isOwn: false);
            SoundboardDriver.Settle();
        }

        window.Close();

        string?[] Notes() => [.. window.GetVisualDescendants().OfType<TextBlock>().Where(text => text is { Name: "ProfileNote", IsEffectivelyVisible: true }).Select(text => text.Text)];
    }

    public static TheoryData<string, string> Pictures => new MatrixTheoryData<string, string>(
        ["empty", "everyday", "some", "game", "missing", "no game", "many", "pick", "pick none", "pick searching", "pick problem", "notes"],
        ["dark", "light", "contrast", PseudoLanguage.Theme]);

    [AvaloniaTheory]
    [MemberData(nameof(Pictures))]
    public async Task ItCanBeDrawn(string state, string theme)
    {
        using var language = PseudoLanguage.For(theme);
        using var hold = new ManualResetEventSlim(state != "pick searching");
        using var app = await StartAsync();
        app.FindPrograms = () =>
        {
            hold.Wait(TimeSpan.FromSeconds(60));
            return state == "pick none" ? [] : [Ring, Program("cs2.exe", "Counter-Strike 2", "regedit.exe", isGame: true), Notes, .. Enumerable.Range(1, 5).Select(number => Program($"p{number}.exe", $"Program {number}", "explorer.exe"))];
        };
        app.Names.AddRange(["Elden Ring", "Counter-Strike 2", "Notes", .. Enumerable.Range(1, 5).Select(number => $"Program {number}")]);
        app.Mixer.State = MixerState.Empty with
        {
            Apps = [FakeMixer.App("eldenring.exe", "Elden Ring", MixerChannel.Game) with { ExecutablePath = Ring.Path }],
        };
        var profiles = app.Services.Profiles;
        if (state is not ("empty" or "pick none"))
        {
            profiles.Choose(profiles.Create("Music in the evening"));
            var ring = profiles.Create("Elden Ring", "eldenring.exe", "nightreign.exe");
            profiles.Create("Shooters", "cs2.exe", "valorant-win64-shipping.exe", "r5apex_dx12.exe", "fortniteclient-win64-shipping.exe", "overwatch.exe", "helldivers2.exe");
            if (state != "no game")
            {
                app.StartGame(ring);
            }

            if (state is not ("no game" or "game"))
            {
                profiles.Choose(state == "everyday" ? null : ring);
            }

            if (state == "missing")
            {
                profiles.SetPlayOn(ring, new() { DeviceId = "{tv}", Name = "Television (High Definition Audio Device)" });
            }
            else if (state == "many")
            {
                Enumerable.Range(1, 9).ToList().ForEach(number => profiles.Create($"Profile {number}"));
            }
            else if (state == "notes")
            {
                profiles.SetOwn(ring, ProfilePart.Voice, isOwn: true);
                profiles.SetOwn(ring, ProfilePart.Microphone, isOwn: true);
            }
        }

        await app.Services.Devices.Load();
        var window = app.ShowWindow(PlayerBarTests.Themes.Named(theme));
        app.Services.NavigateTo(state == "notes" ? AppPage.Microphone : AppPage.Profiles);
        SoundboardDriver.Settle();
        if (state.StartsWith("pick", StringComparison.Ordinal))
        {
            app.Dialogs.Window = window;
            Find<Button>(window, "NewProfileButton").Focus(NavigationMethod.Tab);
            Press(window, Key.Enter);
            await TestApp.WaitUntilAsync(() => Dialog(window) is { IsLoaded: true });
            var picker = (ProgramPickerViewModel)((Control)Dialog(window)!.Content!).DataContext!;
            await TestApp.WaitUntilAsync(() => state is "pick none" or "pick searching" || picker.Programs is { Count: 8 } programs && programs.All(row => row.Icon is not null));
            if (state == "pick problem")
            {
                await picker.UseFileAsync(@"C:\Games\Read me.txt");
            }
            else if (state == "pick")
            {
                picker.Chosen = picker.Programs[0];
            }
        }

        foreach (var (width, height) in new[] { (1280, 1300), (640, 480) })
        {
            (window.Width, window.Height) = (width, height);
            SoundboardDriver.Settle();
            using (var picture = TestApp.Capture(window))
            {
                PlayerBarTests.Themes.Keep(picture, $"profiles-{state.Replace(' ', '-')}-{theme}-{width}");
            }

            if (width == 640 && Dialog(window) is null)
            {
                var scroll = window.GetVisualDescendants().OfType<UserControl>().First(control => control is ProfilesPage or MicrophonePage).GetVisualDescendants().OfType<ScrollViewer>().First();
                scroll.Offset = new(0, 400);
                SoundboardDriver.Settle();
                using var lower = TestApp.Capture(window);
                PlayerBarTests.Themes.Keep(lower, $"profiles-{state.Replace(' ', '-')}-{theme}-{width}-lower");
            }
        }

        hold.Set();
        window.Close();
    }

    private static RunningProgram Program(string key, string name, string file, bool isGame = false) =>
        new(key, name, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), file), isGame);

    private static async Task<TestApp> StartAsync(params RunningProgram[] programs)
    {
        var app = new TestApp(SetupBench.Done) { FindPrograms = () => programs };
        app.Catalog.Devices = [SetupBench.Headphones, SetupBench.Speakers, SetupBench.CableInput, SetupBench.Microphone];
        await app.StartAsync();
        return app;
    }

    private static MainWindow Show(TestApp app)
    {
        var window = app.ShowWindow();
        app.Services.NavigateTo(AppPage.Profiles);
        SoundboardDriver.Settle();
        return window;
    }

    private static ProfilesPageViewModel Page(MainWindow window) => (ProfilesPageViewModel)((MainWindowViewModel)window.DataContext!).CurrentPage;

    private static T Find<T>(Window window, string name)
        where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static FAContentDialog? Dialog(Window window) => window.GetVisualDescendants().OfType<FAContentDialog>().SingleOrDefault();

    private static Control? Focused(Window window) => window.FocusManager!.GetFocusedElement() as Control;

    private static string? NameOf(Control? control) => control is null ? null : ControlAutomationPeer.CreatePeerForElement(control).GetName();

    private static async Task OpenPickerAsync(Window window, string button, int count)
    {
        Find<Button>(window, button).Focus(NavigationMethod.Tab);
        Press(window, Key.Enter);
        await TestApp.WaitUntilAsync(() => Focused(window) is ListBoxItem { DataContext: ProgramRow });
        Assert.Equal(count, Find<ListBox>(window, "ProgramList").ItemCount);
    }

    private static void Delete(MainWindow window)
    {
        Find<Button>(window, "MoreButton").Focus(NavigationMethod.Tab);
        Press(window, Key.Enter);
        Press(window, Key.Down);
        Assert.Equal("Delete", (Focused(window) as MenuItem)?.Header);
        Press(window, Key.Enter);
    }

    private static void Press(Window window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        SoundboardDriver.Settle();
        window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
        SoundboardDriver.Settle();
    }
}
