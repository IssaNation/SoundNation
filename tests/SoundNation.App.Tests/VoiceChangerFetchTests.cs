using System.Net;
using System.Security.Cryptography;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Controls;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views.Pages;
using SoundNation.App.VoiceChanging;
using SoundNation.Core.Localization;
using SoundNation.Core.VoiceChanging.Fetching;
using SoundNation.Platform.Windows.Graphics;

namespace SoundNation.App.Tests;

/// <summary>
/// Getting the voice changer's engine and free voices, on its card and in its dialogs.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class VoiceChangerFetchTests
{
    private const long Gigabyte = 1L << 30;

    private static readonly InstallProgress Some = new(InstallStep.Downloading, 1288490189, EngineList.Current.DownloadBytes);

    public static TheoryData<string> Problems => [.. Enum.GetNames<FetchProblem>()];

    public static TheoryData<string> PlaceProblems => [.. Enum.GetNames<PlaceProblem>()];

    // Each time anew: some of these tests run in another language.
    private static string AllBytes => FileSize.Describe(EngineList.Current.DownloadBytes);

    [AvaloniaFact]
    public async Task ItSaysHowMuchItWouldDownloadAndStartsAfterTheWindow()
    {
        using var app = await StartAsync();
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var installed = FileSize.Describe(EngineList.Current.InstalledBytes);
        Assert.Equal(Texts.VoiceChanger_Needs.With(AllBytes, installed), page.Find<TextBlock>("NeedsText").Text);
        Assert.Contains("accent", page.Find<Button>("GetEngineButton").Classes);

        // Cancel.
        page.Press("GetEngineButton");
        Assert.Equal([Texts.Engine_FormTitle], app.Dialogs.Shown);
        Assert.Equal(["Look"], app.Fetching.Calls);
        Assert.True(page.ViewModel.Changer.NeedsEngine);

        List<string?> texts = [];
        app.Dialogs.OnShow = dialog =>
        {
            texts = TextsOf(dialog);
            Assert.True(dialog.IsPrimaryButtonEnabled);
            return FAContentDialogResult.Primary;
        };
        page.Press("GetEngineButton");
        Assert.Equal($"Start {FakeEngineFetching.UsualHome}", app.Fetching.Calls[^1]);
        Assert.Contains(Texts.Engine_FormSize.With(AllBytes, installed), texts);
        Assert.Contains(Texts.Engine_FormSpace.With("8.0 GB", "120.0 GB"), texts);
        Assert.Contains(Texts.Engine_FormPlace.With(FakeEngineFetching.UsualHome), texts);
        Assert.Contains(Texts.Engine_Rules, texts);
        Assert.Contains(Texts.Engine_Servers, texts);
        Assert.Equal(["ChangerSwitch", "FetchBar", "PauseOrContinueButton", "AddVoiceButton"], page.Shown());
    }

    [AvaloniaTheory]
    [InlineData(NvidiaCheck.Suitable)]
    [InlineData(NvidiaCheck.None)]
    [InlineData(NvidiaCheck.TooSmall)]
    [InlineData(NvidiaCheck.OldDriver)]
    [InlineData(NvidiaCheck.Unknown)]
    public async Task WithoutAGraphicsCardForItNothingIsDownloaded(NvidiaCheck check)
    {
        using var app = await StartAsync();
        var card = CardOf(app);
        app.Fetching.Look = folder => Task.FromResult(FakeEngineFetching.Offer(folder, card: check));
        string? told = null;
        app.Dialogs.OnShow = dialog =>
        {
            told = (dialog.Content as TextBlock)?.Text;
            return FAContentDialogResult.Primary;
        };

        await card.GetEngineCommand.ExecuteAsync(null);

        var note = FetchTexts.Describe(check);
        Assert.Equal([note?.Title ?? Texts.Engine_FormTitle], app.Dialogs.Shown);
        Assert.Equal(note?.Text, told);
        Assert.Equal(check is NvidiaCheck.Suitable or NvidiaCheck.Unknown, note is null);
        Assert.Equal(note is null ? 2 : 1, app.Fetching.Calls.Count);
        if (check is NvidiaCheck.None or NvidiaCheck.TooSmall)
        {
            Assert.Contains("GTX 10", told, StringComparison.Ordinal);
            Assert.Contains("4 GB", told, StringComparison.Ordinal);
        }
    }

    [AvaloniaFact]
    public async Task WhileItLooksThereIsARing()
    {
        using var app = await StartAsync();
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var looking = new TaskCompletionSource<EngineOffer>();
        app.Fetching.Look = _ => looking.Task;

        page.Press("GetEngineButton");
        Assert.Equal(["ChangerSwitch", "BusyRing"], page.Shown());
        Assert.Equal(Texts.Engine_Looking, page.Find<TextBlock>("StatusText").Text);

        looking.SetResult(FakeEngineFetching.Offer(null));
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("GetEngineButton", page.Shown());
    }

    [AvaloniaTheory]
    [MemberData(nameof(PlaceProblems))]
    public async Task AFolderThatDoesNotDoSaysWhyAndIsNotUsed(string name)
    {
        var problem = Enum.Parse<PlaceProblem>(name);
        using var app = await StartAsync();
        var (card, picks) = (CardOf(app), new Queue<string?>([@"D:\Engines", null]));
        card.Pick = pick => Task.FromResult(pick == VoicePick.Place ? picks.Dequeue() : throw new InvalidOperationException());
        app.Fetching.Look = folder => Task.FromResult(folder is null
            ? FakeEngineFetching.Offer(null, free: null)
            : FakeEngineFetching.Offer(folder, problem, free: Gigabyte));
        app.Dialogs.OnShow = dialog =>
        {
            Assert.Contains(Texts.Engine_FormSpaceUnknown.With("8.0 GB"), TextsOf(dialog));
            var change = ChangeButtonIn(ContentOf(dialog));
            Assert.Equal(Texts.Engine_ChangeName, AutomationProperties.GetName(change));

            // The second time the user picks nothing, and it stays.
            for (var i = 0; i < 2; i++)
            {
                Press(change);
                Assert.Contains(Texts.Engine_FormSpace.With("8.0 GB", "1.0 GB"), TextsOf(dialog));
                Assert.Contains(Texts.Engine_FormPlace.With(@"D:\Engines\SoundNation voice engine"), TextsOf(dialog));
                Assert.Equal(problem == PlaceProblem.None, dialog.IsPrimaryButtonEnabled);
                Assert.Equal(problem != PlaceProblem.None, TextsOf(dialog).Contains(FetchTexts.Describe(problem) ?? ""));
            }

            return dialog.IsPrimaryButtonEnabled ? FAContentDialogResult.Primary : FAContentDialogResult.None;
        };

        await card.GetEngineCommand.ExecuteAsync(null);

        Assert.Equal(["Look", @"Look D:\Engines"], app.Fetching.Calls.Take(2));
        Assert.Equal(problem == PlaceProblem.None ? [@"Start D:\Engines\SoundNation voice engine"] : [], app.Fetching.Calls.Skip(2));
        Assert.Empty(picks);
    }

    [AvaloniaFact]
    public void WhileAnotherFolderIsLookedAtNothingCanBeStarted()
    {
        var looking = new TaskCompletionSource<EngineOffer?>();
        var asked = 0;
        var form = new EngineForm(FakeEngineFetching.Offer(null), EngineList.Current, new FakeDialogs(), () =>
        {
            asked++;
            return looking.Task;
        });
        Assert.True(form.Dialog.IsPrimaryButtonEnabled);

        Press(ChangeButtonIn(form));
        Press(ChangeButtonIn(form));
        Assert.Equal((1, false), (asked, form.Dialog.IsPrimaryButtonEnabled));

        looking.SetResult(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((FakeEngineFetching.UsualHome, true), (form.Home, form.Dialog.IsPrimaryButtonEnabled));
    }

    // What it says follows the list. When that has something from elsewhere one day, the form has to say so.
    [AvaloniaFact]
    public void TheFormNamesEverySourceWithItsLicensesAndLinks()
    {
        var (list, dialogs) = (EngineList.Current, new FakeDialogs());
        Assert.Equal(["github.com", "huggingface.co", "pypi.org", "python.org", "pytorch.org"], list.Parts.Select(EngineForm.SiteOf).Distinct().Order(StringComparer.Ordinal));
        var form = new EngineForm(FakeEngineFetching.Offer(null), list, dialogs, () => Task.FromResult<EngineOffer?>(null));
        var sources = (Control)form.GetLogicalDescendants().OfType<Expander>().Single().Content!;
        var texts = sources.GetLogicalDescendants().OfType<TextBlock>().Select(block => block.Text!).ToList();

        Assert.Contains($"Python {VersionOf("Python")}. License: PSF-2.0.", texts);
        Assert.Contains($"PyTorch {VersionOf("PyTorch")}, torchaudio {VersionOf("torchaudio")}. License: BSD-2-Clause, BSD-3-Clause.", texts);
        Assert.Contains($"RVC {VersionOf("RVC")}. License: MIT.", texts);
        Assert.Contains(Texts.Engine_Cuda, texts);
        var packages = list.Parts.Where(part => EngineForm.SiteOf(part) == "pypi.org").ToList();
        var line = Assert.Single(texts, text => text.Contains("small packages", StringComparison.Ordinal));
        Assert.StartsWith($"{packages.Count} ", line, StringComparison.Ordinal);
        Assert.All(packages, part => Assert.Contains(part.License, line, StringComparison.Ordinal));

        foreach (var link in sources.GetLogicalDescendants().OfType<HyperlinkButton>())
        {
            Press(link);
        }

        Assert.Equal(
            [
                "https://pytorch.org/", "https://docs.nvidia.com/cuda/eula/index.html", "https://python.org/",
                "https://github.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI", "https://huggingface.co/lj1995/VoiceConversionWebUI", "https://pypi.org/",
            ],
            dialogs.Opened.Select(uri => uri.AbsoluteUri));

        string VersionOf(string name) => list.Parts.First(part => part.Name == name).Version;
    }

    [AvaloniaFact]
    public async Task EnterInTheFormDoesWhatHasTheFocusAndStartsNothing()
    {
        using var app = await StartAsync();
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        app.Dialogs.Window = page.Window;
        var picked = 0;
        page.ViewModel.Changer.Pick = _ =>
        {
            picked++;
            return Task.FromResult<string?>(null);
        };
        var getting = page.ViewModel.Changer.GetEngineCommand.ExecuteAsync(null);
        var dialog = await WaitForDialogAsync(page.Window);
        var button = ChangeButtonIn(ContentOf(dialog));

        Assert.True(button.Focus(NavigationMethod.Tab));
        page.Key(Key.Enter);
        SoundboardDriver.Settle();

        Assert.Equal(1, picked);
        Assert.False(getting.IsCompleted);
        Assert.True(button.IsFocused);

        // The part that opens, and a link in it.
        var expander = dialog.GetVisualDescendants().OfType<Expander>().Single(expander => expander.Name == "SourcesExpander");
        Assert.True(expander.GetVisualDescendants().OfType<ToggleButton>().First().Focus(NavigationMethod.Tab));
        page.Key(Key.Enter);
        SoundboardDriver.Settle();
        Assert.True(expander.IsExpanded);
        Assert.True(expander.GetVisualDescendants().OfType<HyperlinkButton>().First().Focus(NavigationMethod.Tab));
        page.Key(Key.Enter);
        SoundboardDriver.Settle();
        Assert.Single(app.Dialogs.Opened);
        Assert.False(getting.IsCompleted);
        Assert.Equal(["Look"], app.Fetching.Calls);
        dialog.Hide();
        await TestApp.WaitUntilAsync(() => getting.IsCompleted);
    }

    [AvaloniaFact]
    public async Task ItShowsHowFarItIsAndSaysOnlyEachStep()
    {
        using var app = await StartAsync();
        app.Fetching.Show(FetchState.Running, Some with { Done = 0 });
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var said = new List<string>();
        page.Window.AddHandler(LiveText.SaidEvent, (_, e) => said.Add(e.Text));
        var (text, amount, bar) = (page.Find<TextBlock>("FetchText"), page.Find<TextBlock>("FetchAmountText"), page.Find<ProgressBar>("FetchBar"));
        Assert.Equal((Texts.Engine_Downloading, $"0 KB of {AllBytes}"), (text.Text, amount.Text));
        Assert.Equal(Texts.Engine_Progress, AutomationProperties.GetName(bar));
        Assert.True(page.Find<TextBlock>("FetchHint").IsEffectivelyVisible);

        app.Fetching.Show(FetchState.Running, Some, TimeSpan.FromMinutes(4.2));
        SoundboardDriver.Settle();
        Assert.Equal($"1.2 GB of {AllBytes}, about 4 minutes left", amount.Text);
        Assert.Equal((double)Some.Done / Some.Total, bar.Value, 6);
        Assert.Empty(said);

        app.Fetching.Show(FetchState.Running, new(InstallStep.Unpacking, 2 * Gigabyte, 4 * Gigabyte));
        SoundboardDriver.Settle();
        Assert.Equal(("2.0 GB of 4.0 GB", 0.5, false), (amount.Text, bar.Value, bar.IsIndeterminate));

        app.Fetching.Show(FetchState.Running, new(InstallStep.Finishing, 0, 0));
        SoundboardDriver.Settle();
        Assert.True(bar.IsIndeterminate);
        Assert.False(amount.IsEffectivelyVisible);
        Assert.Equal([Texts.Engine_Unpacking, Texts.Engine_Finishing], said);

        // Then the engine is made ready, and the card is as it is with any other.
        app.Changer.Show(VoiceChangingState.PreparingEngine);
        Dispatcher.UIThread.RunJobs();
        Assert.False(bar.IsEffectivelyVisible);
        Assert.Equal(Texts.VoiceChanger_Preparing, page.Find<TextBlock>("StatusText").Text);
    }

    [Theory]
    [InlineData(0, "less than a minute left")]
    [InlineData(0.99, "less than a minute left")]
    [InlineData(1.2, "about 1 minute left")]
    [InlineData(4.4, "about 4 minutes left")]
    [InlineData(19.4, "about 19 minutes left")]
    [InlineData(22, "about 20 minutes left")]
    [InlineData(57, "about 55 minutes left")]
    [InlineData(58, "about 1 hour left")]
    [InlineData(100, "about 2 hours left")]
    [InlineData(1e7, "about 1,000 hours left")]
    public void TheTimeLeftIsToldInRoughWords(double minutes, string expected)
    {
        var left = TimeSpan.FromMinutes(minutes);
        Assert.Equal($"1.2 GB of {AllBytes}, {expected}", FetchTexts.Describe(Some, left));
        Assert.Equal($"1.2 GB of {AllBytes}", FetchTexts.Describe(Some, null));
        Assert.Equal($"1.2 GB of {AllBytes}", FetchTexts.Describe(Some with { Step = InstallStep.Unpacking }, left));
        Assert.Null(FetchTexts.Describe(Some with { Step = InstallStep.Finishing }, left));
    }

    [AvaloniaFact]
    public async Task ItIsPausedContinuedAndDeletedAfterAQuestion()
    {
        using var app = await StartAsync();
        app.Fetching.Show(FetchState.Running, Some);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var button = page.Find<Button>("PauseOrContinueButton");
        Assert.Equal(Texts.Engine_Pause, button.Content);
        Assert.True(button.Focus(NavigationMethod.Tab));

        page.Key(Key.Enter);
        Assert.Equal(["Pause"], app.Fetching.Calls);
        Assert.Equal(["ChangerSwitch", "PauseOrContinueButton", "DeleteFetchedButton", "ChooseEngineButton"], page.Shown());
        Assert.Equal(Texts.Engine_Paused.With("1.2 GB", AllBytes), page.Find<TextBlock>("FetchText").Text);
        Assert.Equal(Texts.Engine_Continue, button.Content);
        Assert.True(button.IsFocused);

        page.Key(Key.Enter);
        Assert.Equal(["Pause", "Continue"], app.Fetching.Calls);
        app.Fetching.Pause();
        Dispatcher.UIThread.RunJobs();
        app.Fetching.Calls.Clear();

        page.Press("DeleteFetchedButton");
        Assert.Equal([Texts.Engine_DeleteTitle], app.Dialogs.Shown);
        Assert.Equal([Texts.Engine_DeleteText.With("1.2 GB")], app.Dialogs.Questions);
        Assert.Empty(app.Fetching.Calls);

        (app.Dialogs.Confirms, app.Fetching.LeavesSomething) = (true, true);
        page.Press("DeleteFetchedButton");
        Assert.Equal(Texts.Engine_NotDeleted, app.Services.Notices.Text);
        Assert.Contains("DeleteFetchedButton", page.Shown());

        app.Fetching.LeavesSomething = false;
        page.Press("DeleteFetchedButton");
        Assert.Equal(["Delete", "Delete"], app.Fetching.Calls);
        Assert.True(page.Find<TextBlock>("NeedsText").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task WhileItDeletesNothingCanBePressed()
    {
        using var app = await StartAsync();
        app.Changer.Show(VoiceChangingState.Off);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);

        app.Fetching.Show(FetchState.Deleting);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["ChangerSwitch", "FetchBar"], page.Shown());
        Assert.True(page.Find<ProgressBar>("FetchBar").IsIndeterminate);
        Assert.Equal(Texts.Engine_Deleting, page.Find<TextBlock>("FetchText").Text);
    }

    [AvaloniaTheory]
    [InlineData(FetchState.Paused, false, true)]
    [InlineData(FetchState.Failed, false, true)]
    [InlineData(FetchState.Paused, true, false)]
    [InlineData(FetchState.None, false, false)]
    internal async Task AnEngineOfTheirOwnTakesThePlaceOfWhatWasBegun(FetchState state, bool isTheSame, bool isDeleted)
    {
        using var app = await StartAsync();
        app.Fetching.Show(state, Some);
        var card = CardOf(app);
        card.Pick = _ => Task.FromResult<string?>(@"D:\RVC");
        card.FindEngine = folder => folder;
        card.FindVoices = _ => [];
        app.Dialogs.Confirms = true;
        app.Changer.Refuses = true;
        await card.ChooseEngineCommand.ExecuteAsync(null);
        Assert.Empty(app.Fetching.Calls);

        app.Changer.Refuses = false;
        app.Fetching.IsOwn = isTheSame;
        await card.ChooseEngineCommand.ExecuteAsync(null);

        Assert.Equal(isDeleted ? ["Delete"] : [], app.Fetching.Calls);
        Assert.Equal(@"D:\RVC", app.Changer.EngineFolder);
        Assert.DoesNotContain(Texts.Engine_DeleteTitle, app.Dialogs.Shown);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Problems))]
    public async Task EveryProblemSaysWhatHelpsAndCanBeTriedAgain(string name)
    {
        var problem = Enum.Parse<FetchProblem>(name);
        using var app = await StartAsync();
        app.Fetching.Show(FetchState.Failed, Some, problem: problem);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);

        Assert.Equal(FetchTexts.Describe(problem), page.Find<TextBlock>("FetchText").Text);
        Assert.Equal(["ChangerSwitch", "PauseOrContinueButton", "DeleteFetchedButton"], page.Shown());
        Assert.Equal(Texts.Common_TryAgain, page.Find<Button>("PauseOrContinueButton").Content);

        page.Press("PauseOrContinueButton");
        Assert.Equal(["Continue"], app.Fetching.Calls);
    }

    [Fact]
    public void NoTwoProblemsAreToldAlike()
    {
        AssertAllDifferent([.. Enum.GetValues<FetchProblem>().Select(FetchTexts.Describe)]);
        AssertAllDifferent([.. Enum.GetValues<PlaceProblem>().Select(FetchTexts.Describe)]);
        AssertAllDifferent([FetchTexts.Describe(NvidiaCheck.None)?.Text, FetchTexts.Describe(NvidiaCheck.TooSmall)?.Text, FetchTexts.Describe(NvidiaCheck.OldDriver)?.Text]);
        Assert.Null(FetchTexts.Describe(PlaceProblem.None));

        static void AssertAllDifferent(List<string?> texts) => Assert.Equal(texts.Count, texts.Distinct().Count());
    }

    [AvaloniaFact]
    public async Task AnEngineThatWasFetchedIsDeletedWhenItIsRemoved()
    {
        using var app = await StartAsync();
        app.Changer.Show(VoiceChangingState.Ready);
        app.Fetching.IsOwn = true;
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        page.Open("ChangerExpander");

        page.Press("RemoveEngineButton");
        var size = FileSize.Describe(EngineList.Current.InstalledBytes);
        Assert.Equal([$"{Texts.Engine_RemoveText.With(size)} {Texts.VoiceChanger_TurnsOff}"], app.Dialogs.Questions);
        Assert.Empty(app.Fetching.Calls);

        app.Dialogs.Confirms = true;
        page.Press("RemoveEngineButton");
        Assert.Equal(["Delete"], app.Fetching.Calls);
        Assert.Null(app.Services.Notices.Text);
        Assert.Contains("GetEngineButton", page.Shown());
    }

    [AvaloniaTheory]
    [InlineData(VoiceChangingProblem.EngineMissing, false)]
    [InlineData(VoiceChangingProblem.EngineMissing, true)]
    [InlineData(VoiceChangingProblem.EngineNotAllowed, false)]
    internal async Task AFetchedEngineThatLacksSomethingIsFetchedAgain(VoiceChangingProblem problem, bool leavesSomething)
    {
        using var app = await StartAsync();
        (app.Fetching.IsOwn, app.Fetching.LeavesSomething) = (true, leavesSomething);
        app.Changer.Show(VoiceChangingState.Failed, problem);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        Assert.DoesNotContain("ChooseAgainButton", page.Shown());
        var expected = problem == VoiceChangingProblem.EngineMissing ? Texts.Engine_OwnMissing : Texts.Engine_OwnNotAllowed;
        Assert.StartsWith(expected, page.Find<TextBlock>("StatusText").Text, StringComparison.Ordinal);

        page.Press("GetAgainButton");
        Assert.Empty(app.Fetching.Calls);
        Assert.Contains(Texts.VoiceChanger_TurnsOff, app.Dialogs.Questions[0], StringComparison.Ordinal);

        app.Dialogs.Confirms = true;
        page.Press("GetAgainButton");
        Assert.Equal(leavesSomething ? ["Delete"] : ["Delete", "Look"], app.Fetching.Calls);
        Assert.Equal(leavesSomething ? null : Texts.Engine_FormTitle, app.Dialogs.Shown.ElementAtOrDefault(2));
        Assert.Equal(leavesSomething ? Texts.Engine_NotDeleted : null, app.Services.Notices.Text);
    }

    [AvaloniaTheory]
    [InlineData(FetchState.None, true, true)]
    [InlineData(FetchState.Failed, false, true)]
    [InlineData(FetchState.Paused, false, false)]
    [InlineData(FetchState.None, false, false)]
    internal async Task OnOtherPagesTheUserHearsHowItEndedUnlessTheyEndedIt(FetchState end, bool isOwn, bool isTold)
    {
        using var app = await StartAsync();
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        app.Services.NavigateTo(AppPage.Soundboard);
        app.Fetching.IsOwn = isOwn;

        // As at the start of the app: nothing has happened.
        app.Fetching.Show(end, Some);
        Assert.Null(app.Services.Notices.Text);

        app.Fetching.Show(FetchState.Running, Some);
        app.Fetching.Show(FetchState.Running, Some);
        Assert.Null(app.Services.Notices.Text);
        app.Fetching.Show(end, Some);
        Assert.Equal(!isTold ? null : isOwn ? Texts.EngineNotice_Ready : Texts.EngineNotice_Failed, app.Services.Notices.Text);
        if (isTold)
        {
            Assert.Equal(Texts.Strip_OpenMicrophone, app.Services.Notices.ActionText);
            app.Services.Notices.ActCommand.Execute(null);
            Assert.Equal(AppPage.Microphone, ((MainWindowViewModel)page.Window.DataContext!).Page);

            // Once.
            app.Fetching.Show(end, Some);
            Assert.Null(app.Services.Notices.Text);
        }
    }

    [AvaloniaFact]
    public async Task FreeVoicesAreOnlyOfferedWhereTheyCanBeFetched()
    {
        using var app = await StartAsync();
        app.Changer.Have();
        using (var page = new MicrophoneDriver<VoiceChangerCard>(app))
        {
            Assert.Equal(["ChangerSwitch", "AddVoiceButton", "ChangerExpander"], page.Shown());
            Assert.Equal((Texts.FreeVoices_Get, false), FirstInMenu(page));
            Assert.Equal(Texts.VoiceChanger_NoVoices, page.ViewModel.Changer.Status);
        }

        using var server = new Server();
        app.Services.VoiceFetching = server.Create(app);
        using (var page = new MicrophoneDriver<VoiceChangerCard>(app))
        {
            Assert.Equal(["ChangerSwitch", "FreeVoicesButton", "AddVoiceButton", "ChangerExpander"], page.Shown());
            Assert.Contains("accent", page.Find<Button>("FreeVoicesButton").Classes);
            Assert.Equal((Texts.FreeVoices_Get, true), FirstInMenu(page));
            Assert.Equal(Texts.FreeVoices_None, page.ViewModel.Changer.Status);

            app.Changer.Have(FakeVoiceChanging.Mia);
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain("FreeVoicesButton", page.Shown());
        }

        static (object? Text, bool IsVisible) FirstInMenu(MicrophoneDriver<VoiceChangerCard> page)
        {
            var button = page.Find<Button>("AddVoiceButton");
            button.Flyout!.ShowAt(button);
            Dispatcher.UIThread.RunJobs();
            var first = ((MenuFlyout)button.Flyout).Items.OfType<MenuItem>().First();
            var result = (first.Header, first.IsVisible);
            button.Flyout.Hide();
            Dispatcher.UIThread.RunJobs();
            return result;
        }
    }

    [AvaloniaFact]
    public async Task FreeVoicesAreChosenAndFetchedWhileTheEngineStillIs()
    {
        using var app = await StartAsync();
        using var server = new Server();
        app.Services.VoiceFetching = server.Create(app);
        app.Changer.Have(FakeVoiceChanging.Mia with { Name = "WOMAN, THERE" });
        app.Changer.Show(VoiceChangingState.NoEngine);
        app.Fetching.Show(FetchState.Running, Some);
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        Assert.Contains("AddVoiceButton", page.Shown());
        app.Dialogs.OnShow = dialog =>
        {
            var choices = ContentOf(dialog).GetLogicalDescendants().OfType<CheckBox>().ToList();
            Assert.Equal(["Woman, here, 2 KB", "Woman, there, already there", "Man, 2 KB"], choices.Select(AutomationProperties.GetName));
            Assert.Equal([(false, true), (true, false), (false, true)], choices.Select(choice => (choice.IsChecked == true, choice.IsEnabled)));
            Assert.Contains("0 voices, 0 KB", TextsOf(dialog));
            Assert.False(dialog.IsPrimaryButtonEnabled);
            choices[0].IsChecked = true;
            Assert.Contains("1 voice, 2 KB", TextsOf(dialog));
            choices[2].IsChecked = true;
            Assert.Contains("2 voices, 4 KB", TextsOf(dialog));
            Assert.True(dialog.IsPrimaryButtonEnabled);
            Assert.Contains(Texts.FreeVoices_People, TextsOf(dialog));
            ContentOf(dialog).GetLogicalDescendants().OfType<HyperlinkButton>().ToList().ForEach(Press);
            return FAContentDialogResult.Primary;
        };

        await page.ViewModel.Changer.GetFreeVoicesCommand.ExecuteAsync(null);

        Assert.Equal(["Man", "WOMAN, THERE", "Woman, here"], app.Changer.Voices.Select(voice => voice.Name));
        Assert.Equal(Texts.VoiceChanger_AddedOther.With(2), app.Services.Notices.Text);
        Assert.Equal(["https://huggingface.co/Nekochu/RVC-VCTK_Voice-sample", "https://doi.org/10.7488/ds/2645"], app.Dialogs.Opened.Select(uri => uri.AbsoluteUri));
        Assert.Equal(FetchState.Running, app.Fetching.State);
    }

    [AvaloniaFact]
    public async Task FetchingVoicesShowsHowFarItIsAndCanBeEnded()
    {
        using var app = await StartAsync();
        using var server = new Server { Holds = true };
        app.Services.VoiceFetching = server.Create(app);
        app.Changer.Have();
        using var page = new MicrophoneDriver<VoiceChangerCard>(app);
        var card = page.ViewModel.Changer;
        app.Dialogs.OnShow = ChooseAll;

        page.Press("FreeVoicesButton");
        Assert.Equal(Texts.VoiceChanger_AddingOther.With(3), page.Find<TextBlock>("AddingText").Text);
        Assert.False(page.Find<Button>("FreeVoicesButton").IsEffectivelyEnabled);

        // It goes on when the engine is removed, and can still be ended.
        app.Changer.Show(VoiceChangingState.NoEngine);
        Dispatcher.UIThread.RunJobs();
        page.Press("CancelAddingButton");
        await TestApp.WaitUntilAsync(() => !card.IsAdding);
        Assert.Equal([Texts.FreeVoices_Title], app.Dialogs.Shown);
        Assert.Null(app.Services.Notices.Text);
    }

    [AvaloniaFact]
    public async Task AVoiceThatCannotBeFetchedIsToldInWords()
    {
        using var app = await StartAsync();
        using var server = new Server { Missing = "man.index" };
        app.Services.VoiceFetching = server.Create(app);
        app.Changer.Have();
        var card = CardOf(app);
        string? told = null;
        app.Dialogs.OnShow = dialog =>
        {
            told = (dialog.Content as TextBlock)?.Text;
            return told is null ? ChooseAll(dialog) : FAContentDialogResult.None;
        };

        await card.GetFreeVoicesCommand.ExecuteAsync(null);

        Assert.Equal([Texts.FreeVoices_Title, Texts.VoiceChanger_NotAddedTitle], app.Dialogs.Shown);
        Assert.Equal(Texts.Fetch_Gone, told);
        Assert.Equal(2, app.Changer.Voices.Length);
        Assert.False(card.IsAdding);
    }

    [AvaloniaFact]
    public void TheFormHasAllVoicesOfTheAppsOwnList()
    {
        var form = new FreeVoicesForm(VoiceCatalog.Current, _ => false, new FakeDialogs());

        Assert.Equal(VoiceCatalog.Current.Voices.Length, form.GetLogicalDescendants().OfType<CheckBox>().Count());
        Assert.Empty(form.Chosen);
    }

    public static TheoryData<string, string, int> StatesAndThemes => new MatrixTheoryData<string, string, int>(
        ["none", "looking", "downloading", "unpacking", "finishing", "paused", "failed", "deleting", "own-missing", "no-voices"],
        ["dark", "light", "contrast", PseudoLanguage.Theme],
        [1280, 640, 360]);

    [AvaloniaTheory]
    [MemberData(nameof(StatesAndThemes))]
    public async Task EveryStateCanBeDrawn(string state, string theme, int width)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = await StartAsync();
        using var server = new Server();
        app.Services.VoiceFetching = server.Create(app);
        switch (state)
        {
            case "looking":
                app.Fetching.Look = _ => new TaskCompletionSource<EngineOffer>().Task;
                break;
            case "downloading":
                app.Fetching.Show(FetchState.Running, Some, TimeSpan.FromSeconds(20));
                break;
            case "unpacking":
                app.Fetching.Show(FetchState.Running, new(InstallStep.Unpacking, 2 * Gigabyte, 4 * Gigabyte));
                break;
            case "finishing":
                app.Fetching.Show(FetchState.Running, new(InstallStep.Finishing, 0, 0));
                break;
            case "paused":
                app.Fetching.Show(FetchState.Paused, Some);
                break;
            case "failed":
                app.Fetching.Show(FetchState.Failed, Some, problem: FetchProblem.Gone);
                break;
            case "deleting":
                app.Fetching.Show(FetchState.Deleting);
                break;
            case "own-missing":
                app.Fetching.IsOwn = true;
                app.Changer.Have();
                app.Changer.Show(VoiceChangingState.Failed, VoiceChangingProblem.EngineMissing);
                break;
            case "no-voices":
                app.Changer.Have();
                break;
        }

        using var page = width == 360 ? null : new MicrophoneDriver<VoiceChangerCard>(app, width, PlayerBarTests.Themes.Named(theme));
        var (window, card) = page is null ? ShowAlone(app, theme) : (page.Window, page.ViewModel.Changer);
        if (state == "looking")
        {
            _ = card.GetEngineCommand.ExecuteAsync(null);
            SoundboardDriver.Settle();
        }

        var name = $"fetch-{state}-{width}-{theme}";
        if (page is not null)
        {
            page.Draw(name);
        }
        else
        {
            PlayerBarTests.Themes.Keep(TestApp.Capture(window), name);
            window.Close();
        }
    }

    public static TheoryData<string, string, int> DialogsAndThemes => new MatrixTheoryData<string, string, int>(
        ["engine", "engine-full", "engine-sources", "old-driver", "delete", "remove", "voices"], ["dark", "light", "contrast", PseudoLanguage.Theme], [1280, 640, 360]);

    [AvaloniaTheory]
    [MemberData(nameof(DialogsAndThemes))]
    public async Task EveryDialogCanBeDrawn(string name, string theme, int width)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = await StartAsync();
        using var page = width == 360 ? null : new MicrophoneDriver<VoiceChangerCard>(app, width, PlayerBarTests.Themes.Named(theme));
        var (window, card) = page is null ? ShowAlone(app, theme) : (page.Window, page.ViewModel.Changer);
        app.Dialogs.Window = window;
        using var client = new HttpClient();
        app.Services.VoiceFetching = new(VoiceCatalog.Current, new(client), app.Directory, app.Changer, _ => { });
        app.Fetching.Look = folder => Task.FromResult(FakeEngineFetching.Offer(
            folder,
            name == "engine-full" ? PlaceProblem.DiskFull : PlaceProblem.None,
            name == "old-driver" ? NvidiaCheck.OldDriver : NvidiaCheck.Suitable,
            free: name == "engine-full" ? 3 * Gigabyte : 120 * Gigabyte));
        switch (name)
        {
            case "delete":
                app.Fetching.Show(FetchState.Paused, Some);
                break;
            case "remove":
                app.Fetching.IsOwn = true;
                app.Changer.Have();
                break;
            case "voices":
                app.Changer.Have(FakeVoiceChanging.Mia with { Name = VoiceCatalog.Current.Voices[2].Name });
                app.Changer.Choose(FakeVoiceChanging.Mia.Id);
                break;
        }

        var showing = name switch
        {
            "delete" => card.DeleteFetchedCommand.ExecuteAsync(null),
            "remove" => card.RemoveEngineCommand.ExecuteAsync(null),
            "voices" => card.GetFreeVoicesCommand.ExecuteAsync(null),
            _ => card.GetEngineCommand.ExecuteAsync(null),
        };
        var dialog = await WaitForDialogAsync(window);
        if (name == "engine-sources")
        {
            dialog.GetVisualDescendants().OfType<Expander>().Single(expander => expander.Name == "SourcesExpander").IsExpanded = true;
            SoundboardDriver.Settle();
        }

        PlayerBarTests.Themes.Keep(TestApp.Capture(window), $"fetch-dialog-{name}-{width}-{theme}");

        // What does not fit can be scrolled to. The check can go to another size and back, which moves it.
        var scroll = ContentOf(dialog).FindAncestorOfType<ScrollViewer>()!;
        var (room, step) = (scroll.Extent.Height - scroll.Viewport.Height, scroll.Viewport.Height * 0.9);
        for (var part = 1; (part - 1) * step < room - 1; part++)
        {
            scroll.Offset = scroll.Offset.WithY(part * step);
            SoundboardDriver.Settle();
            PlayerBarTests.Themes.Keep(TestApp.Capture(window), $"fetch-dialog-{name}-{width}-{theme}-{part + 1}");
        }

        dialog.Hide();
        await TestApp.WaitUntilAsync(() => showing.IsCompleted);
        Assert.DoesNotContain(app.Fetching.Calls, call => call.StartsWith("Start", StringComparison.Ordinal) || call == "Delete");
        if (page is null)
        {
            window.Close();
        }
    }

    // Narrower than the window of the app can be. What fits here does so everywhere.
    private static (Window Window, VoiceChangerCardViewModel Card) ShowAlone(TestApp app, string theme)
    {
        var card = CardOf(app);
        var window = new Window
        {
            Width = 360,
            Height = 640,
            RequestedThemeVariant = PlayerBarTests.Themes.Named(theme),
            Content = new ScrollViewer { Content = new VoiceChangerCard { DataContext = card, Margin = new(16) } },
        };

        // The page has them for its sliders.
        window.DataTemplates.AddRange(new MicrophonePage().DataTemplates);
        window.Show();
        SoundboardDriver.Settle();
        return (window, card);
    }

    private static async Task<TestApp> StartAsync()
    {
        var app = new TestApp();
        await app.StartAsync();
        return app;
    }

    private static VoiceChangerCardViewModel CardOf(TestApp app)
    {
        var card = new VoiceChangerCardViewModel(app.Services);
        card.Open();
        return card;
    }

    private static async Task<FAContentDialog> WaitForDialogAsync(Window window)
    {
        await TestApp.WaitUntilAsync(() => window.GetVisualDescendants().OfType<FAContentDialog>().Any());
        SoundboardDriver.Settle();
        return window.GetVisualDescendants().OfType<FAContentDialog>().Single();
    }

    private static void Press(Button button)
    {
        button.RaiseEvent(new(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    private static FAContentDialogResult ChooseAll(FAContentDialog dialog)
    {
        ContentOf(dialog).GetLogicalDescendants().OfType<CheckBox>().ToList().ForEach(choice => choice.IsChecked = true);
        return FAContentDialogResult.Primary;
    }

    private static Control ContentOf(FAContentDialog dialog) => (Control)dialog.Content!;

    private static Button ChangeButtonIn(Control form) => form.GetLogicalDescendants().OfType<Button>().Single(button => button.Name == "ChangePlaceButton");

    private static List<string?> TextsOf(FAContentDialog dialog) =>
        [.. ContentOf(dialog).GetLogicalDescendants().OfType<TextBlock>().Where(text => text.IsVisible).Select(text => text.Text)];

    // Has three small voices, and gives them without a network.
    private sealed class Server : HttpMessageHandler
    {
        private readonly Dictionary<string, byte[]> _files = [];
        private readonly HttpClient _client;
        private readonly VoiceCatalog _catalog;

        public Server()
        {
            _client = new(this, disposeHandler: false);
            _catalog = new("From here, speaker {0}", "Free", [Add("Woman, here"), Add("Woman, there"), Add("Man")]);
        }

        // A file that is not there any more.
        public string? Missing { get; init; }

        // Whether it never answers.
        public bool Holds { get; init; }

        public VoiceFetching Create(TestApp app) => new(_catalog, new(_client), Path.Combine(app.Directory, "voice downloads"), app.Changer, _ => { });

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(Holds ? Timeout.Infinite : 0, cancellationToken);
            var name = Uri.UnescapeDataString(request.RequestUri!.Segments[^1]);
            return name == Missing ? new(HttpStatusCode.NotFound) : new(HttpStatusCode.OK) { Content = new ByteArrayContent(_files[name]) };
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _client.Dispose();
            }

            base.Dispose(disposing);
        }

        private CatalogVoice Add(string name)
        {
            return new("p1", name, AddFile(".pth"), AddFile(".index"));

            RemoteFile AddFile(string end)
            {
                var (file, content) = (name.ToLowerInvariant() + end, RandomNumberGenerator.GetBytes(1024));
                _files[file] = content;
                return new($"https://example.org/{Uri.EscapeDataString(file)}", content.Length, Convert.ToHexStringLower(SHA256.HashData(content)));
            }
        }
    }
}
