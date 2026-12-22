using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SkiaSharp;
using SoundNation.App.Editor;
using SoundNation.App.Services;
using SoundNation.App.Views;
using SoundNation.Core.Hotkeys;
using SoundNation.Core.Library;

namespace SoundNation.App.Tests;

/// <summary>
/// The dialog that changes one sound, mostly in the window and with the keyboard.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class SoundEditorTests
{
    private const string Family = "\U0001F468\u200D\U0001F469\u200D\U0001F467";

    [AvaloniaFact]
    public async Task NothingChangesBeforeSaveAndEverythingWithIt()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        BoardId first = default, second = default;
        app.Services.Session.TryEdit(library =>
        {
            first = library.AddBoard("First").Id;
            second = library.AddBoard("Second").Id;
            library.AddToBoard(first, id);
        });
        var before = app.Services.Session.Snapshot;
        using var editor = NewEditor(app, id);

        editor.Name = "Horn";
        editor.VolumeDb = -12.5;
        editor.NormalizeIndex = 2;
        editor.ColorIndex = 3;
        editor.Emoji = Family;
        editor.Boards[0].IsOn = false;
        editor.Boards[1].IsOn = true;
        await editor.UsePictureAsync(PictureMakerTests.Open(PictureMakerTests.Encode(600, 600, SKEncodedImageFormat.Png)));
        Assert.True(editor.HasPicture);
        Assert.Same(before, app.Services.Session.Snapshot);

        Assert.True(editor.TrySave());

        var sound = SoundOf(app, id);
        Assert.Equal(("Horn", -12.5, false, "red", Family), (sound.Name, sound.VolumeDb, sound.Normalize, sound.Color, sound.Emoji));
        Assert.Empty(BoardOf(app, first).Items);
        Assert.Equal(id, Assert.Single(BoardOf(app, second).Items).Sound);

        // The picture is kept when the editor lets go of it, because the sound has it now.
        editor.Dispose();
        Assert.NotNull(await app.Services.Session.Library!.Images.ReadAsync(sound.Image!, TestContext.Current.CancellationToken));
    }

    [AvaloniaFact]
    public async Task OnlyWhatTheUserChangedIsWritten()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.TryEdit(library =>
        {
            // A volume below the slider's end, and a colour from a newer build.
            library.SetSoundVolume(id, -45);
            library.SetSoundLook(id, "ultraviolet", null, null);
        });
        using var editor = NewEditor(app, id);
        Assert.Equal("-45 dB", editor.VolumeText.Replace('\u2212', '-'));

        app.Services.Session.TryEdit(library =>
        {
            library.RenameSound(id, "Renamed meanwhile");
            library.SetSoundNormalize(id, false);
        });
        editor.Emoji = "\U0001F4A5";
        Assert.True(editor.TrySave());

        var sound = SoundOf(app, id);
        Assert.Equal(("Renamed meanwhile", -45, false, "ultraviolet", "\U0001F4A5"), (sound.Name, sound.VolumeDb, sound.Normalize, sound.Color, sound.Emoji));
    }

    [AvaloniaFact]
    public async Task SoundsThatOthersPutOnTheBoardMeanwhileStay()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var ids = await app.AddSoundsAsync("Airhorn", "Crickets", "Quack");
        BoardId left = default, joined = default;
        app.Services.Session.TryEdit(library =>
        {
            left = library.AddBoard("Left").Id;
            joined = library.AddBoard("Joined").Id;
            library.AddToBoard(left, ids[0]);
        });
        using var editor = NewEditor(app, ids[0]);
        editor.Boards[0].IsOn = false;
        editor.Boards[1].IsOn = true;

        app.Services.Session.TryEdit(library =>
        {
            library.AddToBoard(left, ids[1]);
            library.AddToBoard(joined, ids[2]);
        });
        Assert.True(editor.TrySave());

        Assert.Equal([ids[1]], BoardOf(app, left).Items.Select(item => item.Sound));
        Assert.Equal([ids[2], ids[0]], BoardOf(app, joined).Items.Select(item => item.Sound));
    }

    [AvaloniaFact]
    public async Task ABoardThatWasDeletedMeanwhileDoesNotStopTheRest()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        BoardId board = default;
        app.Services.Session.TryEdit(library => board = library.AddBoard("Games").Id);
        using var editor = NewEditor(app, id);
        editor.Boards[0].IsOn = true;
        editor.Name = "Horn";
        app.Services.Session.TryEdit(library => library.RemoveBoard(board));

        Assert.True(editor.TrySave());

        Assert.Equal("Horn", SoundOf(app, id).Name);
        Assert.Contains("Games", app.Services.Notices.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task ASoundThatWasDeletedMeanwhileKeepsTheDialogAndItsText()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();
        var editing = Show(app, window, id);
        Find<TextBox>(window, "NameBox").Text = "Typed with care";
        app.Services.Session.TryEdit(library => library.RemoveSounds([id]));

        Press(window, Key.Enter);

        Assert.False(editing.IsCompleted);
        Assert.Equal("Typed with care", Find<TextBox>(window, "NameBox").Text);
        Assert.Contains("deleted meanwhile", Find<TextBlock>(window, "ProblemText").Text, StringComparison.Ordinal);
        await CloseAsync(window, editing);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ALibraryThatCannotBeChangedOpensNoEditor()
    {
        using var other = new TestApp();
        await other.StartAsync();
        var id = (await other.AddSoundsAsync("Airhorn"))[0];
        await other.Services.Session.Library!.FlushAsync(TestContext.Current.CancellationToken);

        // The first copy has the library open, so this one can only read it.
        using var app = new TestApp(directory: other.Directory);
        await app.StartAsync();
        Assert.NotNull(app.Services.Session.EditObstacle);

        await SoundEditor.ShowAsync(app.Services, id);
        Assert.Empty(app.Dialogs.Shown);
        Assert.Equal(app.Services.Session.EditObstacle, app.Services.Notices.Text);

        // Also when it turns out only at Save.
        using var editor = NewEditor(app, id);
        editor.Name = "Horn";
        Assert.False(editor.TrySave());
        Assert.Equal(app.Services.Session.EditObstacle, editor.Problem);
        Assert.Equal("Horn", editor.Name);
        await editor.UsePictureAsync(PictureMakerTests.Open([]));
        Assert.Equal(app.Services.Session.EditObstacle, editor.PictureProblem);
    }

    [AvaloniaTheory]
    [InlineData("\U0001F602", "\U0001F602")]
    [InlineData(" \U0001F602 ", "\U0001F602")]
    [InlineData(Family, Family)]
    [InlineData("\U0001F1E9\U0001F1EA", "\U0001F1E9\U0001F1EA")]
    [InlineData("\U0001F44D\U0001F3FD", "\U0001F44D\U0001F3FD")]
    [InlineData("\u2764\uFE0F", "\u2764\uFE0F")]
    [InlineData("A", "A")]
    [InlineData("\U0001F602\U0001F602", null)]
    [InlineData("ab", null)]
    [InlineData("\u200D", null)]
    [InlineData("\uD83D", null)]
    [InlineData("  ", null)]
    [InlineData(null, null)]
    public void AnEmojiIsExactlyOneCharacterAsPeopleCount(string? text, string? expected) =>
        Assert.Equal(expected, SoundEditorViewModel.OneCharacterOf(text));

    [AvaloniaFact]
    public async Task AnEmojiThatArrivesInPartsIsNeverRefusedOnTheWay()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();
        var editing = Show(app, window, id);
        var box = Find<TextBox>(window, "EmojiBox");
        box.Focus();

        foreach (var rune in Family.EnumerateRunes())
        {
            window.KeyTextInput(rune.ToString());
            Dispatcher.UIThread.RunJobs();
            Assert.False(Find<TextBlock>(window, "EmojiProblemText").IsVisible);
        }

        Assert.Equal(Family, box.Text);

        // A second one is refused with a sentence, and nothing is saved.
        window.KeyTextInput("\U0001F602");
        Press(window, Key.Enter);
        Assert.False(editing.IsCompleted);
        Assert.True(Find<TextBlock>(window, "EmojiProblemText").IsVisible);
        Assert.Null(SoundOf(app, id).Emoji);

        Press(window, Key.Back);
        Press(window, Key.Enter);
        await FinishAsync(editing);
        Assert.Equal(Family, SoundOf(app, id).Emoji);
        window.Close();
    }

    [AvaloniaFact]
    public async Task EnterSavesAndEscapeCancels()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();

        // The name is selected, so typing replaces it.
        var editing = Show(app, window, id);
        Assert.True(Find<TextBox>(window, "NameBox").IsFocused);
        window.KeyTextInput("Horn");
        Press(window, Key.Escape);
        await FinishAsync(editing);
        Assert.Equal("Airhorn", SoundOf(app, id).Name);

        editing = Show(app, window, id);
        window.KeyTextInput("Horn");
        Press(window, Key.Enter);
        await FinishAsync(editing);
        Assert.Equal("Horn", SoundOf(app, id).Name);
        window.Close();
    }

    [AvaloniaFact]
    public async Task EnterAndEscapeInsideAListOrFromBeforeDoNotCloseTheEditor()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();
        var editing = Show(app, window, id);

        // The Enter that opened the editor is released only now.
        window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(editing.IsCompleted);

        EditorIn(window).PageIndex = SoundEditorViewModel.PlayingPage;
        Settle();
        var list = Find<ComboBox>(window, "NormalizeBox");
        list.Focus();
        list.IsDropDownOpen = true;
        Dispatcher.UIThread.RunJobs();
        Press(window, Key.Escape);
        Assert.False(list.IsDropDownOpen);
        Assert.False(editing.IsCompleted);

        // On a button Enter presses that button.
        EditorIn(window).PageIndex = 0;
        Settle();
        var pasted = Find<Button>(window, "PastePictureButton");
        pasted.Focus();
        Press(window, Key.Enter);
        await TestApp.WaitUntilAsync(() => Find<TextBlock>(window, "PictureProblemText").IsVisible);
        Assert.False(editing.IsCompleted);

        await CloseAsync(window, editing);
        window.Close();
    }

    [AvaloniaFact]
    public async Task TheKeyboardReachesEverythingInOrderAndEverythingHasAName()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.TryEdit(library => library.AddBoard("Games"));
        var window = app.ShowWindow();
        var editing = Show(app, window, id);

        Assert.Equal(
            [
                "Name", "Automatic", "Emoji", "Choose a picture", "Paste a picture", "Games", "Delete sound...", "Save", "Cancel",
                "Sound", "Name", "Automatic",
            ],
            Tour(window, 12));

        // The way back is the same: the name, the tabs, and the two buttons of the dialog.
        for (var i = 0; i < 6; i++)
        {
            Press(window, Key.Tab, RawInputModifiers.Shift);
        }

        Assert.True(Find<Button>(window, "DeleteButton").IsFocused);
        Find<TextBox>(window, "EmojiBox").Focus();

        // The colours are one stop, and the arrows go through them.
        Press(window, Key.Tab, RawInputModifiers.Shift);
        Press(window, Key.Right);
        Assert.Equal(1, Find<ListBox>(window, "ColorList").SelectedIndex);

        AssertEverythingHasAName(window);

        // The arrows change the tab, and the Tab key goes on in the other one.
        Press(window, Key.Tab, RawInputModifiers.Shift);
        Press(window, Key.Tab, RawInputModifiers.Shift);
        Press(window, Key.Right);
        Assert.Equal(
            [
                "Playing", "Set hotkey", "When pressed again", "Who hears it", "Repeat until stopped", "Stop all other sounds when it starts",
                "Mute my microphone while others hear it", "Volume in decibels", "Even out loudness", "Listen", "Save", "Cancel", "Playing",
            ],
            Tour(window, 13));
        AssertEverythingHasAName(window);
        await CloseAsync(window, editing);
        window.Close();
    }

    [AvaloniaFact]
    public async Task HowASoundPlaysIsSavedWithItAndWhatOthersChangedStays()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.TryEdit(library => library.SetSoundPlay(id, new() { Loop = true, Audience = SoundAudience.Me }));
        using var editor = NewEditor(app, id);
        Assert.Equal((0, 1, true, false, false), (editor.ModeIndex, editor.AudienceIndex, editor.Loop, editor.StopOthers, editor.MuteMicrophone));
        Assert.Null(editor.LoopHint);

        app.Services.Session.TryEdit(library =>
            library.SetSoundPlay(id, SoundOf(app, id).EffectivePlay with { Audience = SoundAudience.Others, StopOthers = true }));
        editor.ModeIndex = (int)PlayMode.Overlap;
        editor.MuteMicrophone = true;
        Assert.Contains("Stop all", editor.LoopHint, StringComparison.Ordinal);
        Assert.True(editor.TrySave());

        Assert.Equal(
            new() { Mode = PlayMode.Overlap, Loop = true, Audience = SoundAudience.Others, StopOthers = true, MuteMicrophone = true },
            SoundOf(app, id).Play);
    }

    [AvaloniaFact]
    public async Task EachModeIsExplainedInItsOwnWords()
    {
        using var app = new TestApp();
        await app.StartAsync();
        using var editor = NewEditor(app, (await app.AddSoundsAsync("Airhorn"))[0]);
        var texts = Enum.GetValues<PlayMode>().Select(mode =>
        {
            editor.ModeIndex = (int)mode;
            return editor.ModeText;
        });

        Assert.Equal(Enum.GetValues<PlayMode>().Length, texts.Distinct().Count());
    }

    [AvaloniaFact]
    public async Task TheHotkeyIsSavedWithTheSoundAndTakenFromTheOther()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var ids = await app.AddSoundsAsync("Airhorn", "Crickets");
        app.Services.Hotkeys.Set(ids[1], HotkeySetting.For(Chord.Parse("Ctrl+F6")));
        var window = app.ShowWindow();

        // The dialog opens at the hotkey. The key that is chosen neither saves nor closes it.
        var editing = Show(app, window, ids[0], onPlaying: true);
        Press(window, Key.Enter);
        Assert.True(app.Hotkeys.IsCapturing);
        Press(window, Key.Enter);
        Assert.False(editing.IsCompleted);
        app.Hotkeys.Press("Ctrl+F6");
        Settle();
        Assert.False(app.Hotkeys.IsCapturing);
        Assert.Equal("Now used by Crickets. It will be moved here.", EditorIn(window).Hotkey.Note);
        Assert.Null(app.Services.Hotkeys.Get(ids[0]));

        // Escape in the middle of choosing one ends only that.
        await Task.Delay(400, TestContext.Current.CancellationToken);
        Settle();
        Press(window, Key.Space);
        Assert.True(app.Hotkeys.IsCapturing);
        Press(window, Key.Escape);
        Assert.False(app.Hotkeys.IsCapturing);
        Assert.False(editing.IsCompleted);

        await Task.Delay(400, TestContext.Current.CancellationToken);
        Settle();
        Find<Slider>(window, "VolumeSlider").Focus();
        Press(window, Key.Enter);
        await FinishAsync(editing);
        Assert.Equal("Ctrl+F6", app.Services.Hotkeys.Get(ids[0])!.Keys);
        Assert.Null(app.Services.Hotkeys.Get(ids[1]));
        window.Close();
    }

    [AvaloniaFact]
    public async Task CancelKeepsTheHotkeyAndEndsWaitingForOne()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Hotkeys.Set(id, HotkeySetting.For(Chord.Parse("F6")));
        var window = app.ShowWindow();
        var editing = Show(app, window, id, onPlaying: true);
        Click(Find<Button>(window, "ClearButton"));
        Click(Find<Button>(window, "SetButton"));
        Assert.True(app.Hotkeys.IsCapturing);

        await CloseAsync(window, editing);

        Assert.False(app.Hotkeys.IsCapturing);
        Assert.Equal("F6", app.Services.Hotkeys.Get(id)!.Keys);
        window.Close();
    }

    [AvaloniaFact]
    public async Task ListeningTriesTheVolumeForTheUserAloneAndEndsWithTheEditor()
    {
        using var app = new TestApp { SoundLength = TimeSpan.FromSeconds(30) };
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();
        var editing = Show(app, window, id, onPlaying: true);
        var listen = Find<Button>(window, "ListenButton");
        EditorIn(window).VolumeDb = -20;

        Click(listen);
        await TestApp.WaitUntilAsync(() => app.Engine.ActiveVoiceCount == 1);
        Settle();
        var played = Assert.Single(app.Engine.Played);
        Assert.Equal((1, 0), (Math.Sign(played.MeSend), played.OthersSend));
        Assert.Equal("Stop", listen.Content);

        Click(listen);
        Assert.Equal((0, "Listen"), (app.Engine.ActiveVoiceCount, listen.Content));

        // Louder now, and it does not go on when the editor is closed.
        EditorIn(window).VolumeDb = 0;
        Click(listen);
        await TestApp.WaitUntilAsync(() => app.Engine.ActiveVoiceCount == 1);
        Assert.True(app.Engine.Played[1].Gain > app.Engine.Played[0].Gain * 5);
        await CloseAsync(window, editing);
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
        Assert.Equal(0, SoundOf(app, id).VolumeDb);
        window.Close();
    }

    [AvaloniaFact]
    public async Task WhatStopsListeningWhileTheSoundLoadsIsSaidInTheEditor()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Session.Cache!.MemoryBudgetBytes = 1;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(app.Services.Paths.LibraryDirectory, "media")))
        {
            File.Delete(file);
        }

        using var editor = NewEditor(app, id);
        editor.ListenCommand.Execute(null);
        await TestApp.WaitUntilAsync(() => !editor.IsListening);

        Assert.StartsWith("Airhorn", editor.ListenProblem, StringComparison.Ordinal);
        Assert.Equal("Listen", editor.ListenText);
    }

    [AvaloniaFact]
    public async Task ListeningSaysItsOwnProblemAndNoOther()
    {
        using var app = new TestApp(new() { Setup = new() { Completed = true } });
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Playback.Preview(id);
        Assert.NotNull(app.Services.Notices.Text);

        // The same words are at the bottom of the window already.
        using var editor = NewEditor(app, id);
        editor.ListenCommand.Execute(null);
        Assert.StartsWith("No sound can play", editor.ListenProblem, StringComparison.Ordinal);

        app.Services.Notices.Show("Something else.");
        Assert.StartsWith("No sound can play", editor.ListenProblem, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task AModeSaysWhatElseChangesIt()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Settings.Save(settings => settings with { Sounds = settings.Sounds with { OneAtATime = true } });
        app.Services.Hotkeys.Set(id, HotkeySetting.For(Chord.Parse("F6")));
        using var editor = NewEditor(app, id);
        editor.ModeIndex = (int)PlayMode.Overlap;
        Assert.Contains("one sound at a time", editor.ModeText, StringComparison.Ordinal);

        editor.ModeIndex = (int)PlayMode.Hold;
        Assert.DoesNotContain("administrator", editor.ModeText, StringComparison.Ordinal);
        Assert.PropertyChanged(editor, nameof(editor.ModeText), () => editor.Hotkey.IsReserved = true);
        Assert.Contains("administrator", editor.ModeText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task TheDialogKeepsItsSizeWhenTheTabChanges()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();
        var editing = Show(app, window, id);
        var size = window.GetVisualDescendants().OfType<SoundEditorView>().Single().Bounds.Size;

        EditorIn(window).PageIndex = SoundEditorViewModel.PlayingPage;
        Settle();
        Assert.False(Find<TextBox>(window, "NameBox").IsEffectivelyVisible);
        Assert.Equal(size, window.GetVisualDescendants().OfType<SoundEditorView>().Single().Bounds.Size);

        // What stops saving is on the other tab, so that one comes back.
        EditorIn(window).Emoji = "ab";
        Find<Slider>(window, "VolumeSlider").Focus();
        Press(window, Key.Enter);
        Assert.False(editing.IsCompleted);
        Assert.True(Find<TextBox>(window, "EmojiBox").IsFocused);
        EditorIn(window).Emoji = "";
        await CloseAsync(window, editing);
        window.Close();
    }

    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DeletingAsksFirstAndGoingBackKeepsWhatWasTyped(bool confirms)
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        app.Services.Playback.Play(id);
        var window = app.ShowWindow();
        var editing = Show(app, window, id);
        Find<TextBox>(window, "NameBox").Text = "Horn";

        Click(Find<Button>(window, "DeleteButton"));
        await TestApp.WaitUntilAsync(() => window.GetVisualDescendants().OfType<FAContentDialog>().Any(dialog => dialog.Title as string == "Delete Airhorn?"));
        var question = window.GetVisualDescendants().OfType<FAContentDialog>().Single(dialog => dialog.Title as string == "Delete Airhorn?");
        var words = confirms ? "Delete" : "Cancel";
        Click(question.GetVisualDescendants().OfType<Button>().Single(button => button.Content as string == words));

        if (confirms)
        {
            await FinishAsync(editing);
            Assert.Empty(app.Services.Session.Snapshot.Sounds);
            Assert.Equal(0, app.Engine.ActiveVoiceCount);
        }
        else
        {
            await TestApp.WaitUntilAsync(() => window.GetVisualDescendants().OfType<TextBox>().Any(box => box.Name == "NameBox"));
            Assert.Equal("Horn", Find<TextBox>(window, "NameBox").Text);
            Assert.Equal("Airhorn", SoundOf(app, id).Name);
            await CloseAsync(window, editing);
        }

        window.Close();
    }

    [AvaloniaFact]
    public async Task NothingIsSavedWhileTheClipboardStillLooksForThePicture()
    {
        using var app = new TestApp();
        await app.StartAsync();
        using var editor = NewEditor(app, (await app.AddSoundsAsync("Airhorn"))[0]);
        var finding = new TaskCompletionSource<Func<Task<Stream>>>();

        var pasting = editor.UsePictureAsync(finding.Task);
        Assert.True(editor.IsReadingPicture);
        Assert.False(editor.TrySave());

        finding.SetResult(PictureMakerTests.Open(PictureMakerTests.Encode(300, 300, SKEncodedImageFormat.Png)));
        await pasting;
        Assert.True(editor.TrySave());
        Assert.NotNull(editor.Image);
    }

    [AvaloniaFact]
    public async Task ADialogForAHiddenWindowWaitsUntilItIsBack()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var window = app.ShowWindow();
        var dialog = new FAContentDialog { Title = "1 file was not added", CloseButtonText = "Close" };
        window.Hide();

        var showing = new WindowDialogs(() => window).ShowAsync(dialog);
        Settle();
        Assert.False(showing.IsCompleted);
        Assert.Empty(window.GetVisualDescendants().OfType<FAContentDialog>());

        window.Show();
        await TestApp.WaitUntilAsync(() =>
        {
            Settle();
            return window.GetVisualDescendants().OfType<FAContentDialog>().Any();
        });
        dialog.Hide();
        await FinishAsync(showing);
        window.Close();
    }

    [AvaloniaFact]
    public async Task APictureCanBePasted()
    {
        // The headless window has a clipboard of its own; the user's is not touched.
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();
        var editing = Show(app, window, id);
        var data = new DataTransfer();
        data.Add(DataTransferItem.Create(DataFormat.CreateBytesPlatformFormat("PNG"), PictureMakerTests.Encode(700, 700, SKEncodedImageFormat.Png)));
        await window.Clipboard!.SetDataAsync(data);

        Click(Find<Button>(window, "PastePictureButton"));
        await TestApp.WaitUntilAsync(() => Find<Button>(window, "RemovePictureButton").IsEffectivelyVisible);
        Press(window, Key.Enter);
        Assert.False(editing.IsCompleted);
        Find<TextBox>(window, "NameBox").Focus();
        await window.Clipboard.ClearAsync();
        Press(window, Key.Enter);
        await FinishAsync(editing);
        Assert.NotNull(SoundOf(app, id).Image);

        // And taken away again.
        editing = Show(app, window, id);
        Click(Find<Button>(window, "RemovePictureButton"));
        Find<TextBox>(window, "NameBox").Focus();
        Press(window, Key.Enter);
        await FinishAsync(editing);
        Assert.Null(SoundOf(app, id).Image);
        window.Close();
    }

    [AvaloniaFact]
    public async Task APictureCanBeDropped()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var window = app.ShowWindow();
        var editing = Show(app, window, id);
        var words = new DataTransfer();
        words.Add(DataTransferItem.CreateText("https://example.org/picture.png"));
        Drop(words);
        Assert.StartsWith("No picture arrived.", Find<TextBlock>(window, "PictureProblemText").Text, StringComparison.Ordinal);

        var picture = new DataTransfer();
        picture.Add(DataTransferItem.Create(DataFormat.CreateBytesPlatformFormat("PNG"), PictureMakerTests.Encode(700, 700, SKEncodedImageFormat.Png)));
        Drop(picture);
        await TestApp.WaitUntilAsync(() => Find<Button>(window, "RemovePictureButton").IsEffectivelyVisible);
        Assert.False(Find<TextBlock>(window, "PictureProblemText").IsVisible);

        await CloseAsync(window, editing);
        Assert.Null(SoundOf(app, id).Image);
        window.Close();

        void Drop(DataTransfer data)
        {
            var place = Find<Border>(window, "DropTarget").TranslatePoint(new(20, 20), window)!.Value;
            window.DragDrop(place, RawDragEventType.DragEnter, data, DragDropEffects.Copy);
            window.DragDrop(place, RawDragEventType.DragOver, data, DragDropEffects.Copy);
            window.DragDrop(place, RawDragEventType.Drop, data, DragDropEffects.Copy);
            Settle();
        }
    }

    [AvaloniaFact]
    public async Task APictureWithoutAFileIsFoundInADropAndWordsAreNot()
    {
        using var source = new Avalonia.Media.Imaging.Bitmap(new MemoryStream(PictureMakerTests.Encode(1000, 400, SKEncodedImageFormat.Png)));
        var picture = new DataTransfer();
        var item = new DataTransferItem();
        item.SetBitmap(source);
        picture.Add(item);
        var words = new DataTransfer();
        words.Add(DataTransferItem.CreateText("https://example.org/picture.png"));

        var png = await PictureMakerTests.Maker.MakeAsync(PictureTransfer.Find(picture)!, TestContext.Current.CancellationToken);

        using var made = SKBitmap.Decode(png);
        Assert.Equal((256, 102), (made.Width, made.Height));
        Assert.Null(PictureTransfer.Find(words));
    }

    [AvaloniaFact]
    public async Task ABadPictureSaysWhyAndKeepsTheOneBefore()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        using var editor = NewEditor(app, id);
        await editor.UsePictureAsync(PictureMakerTests.Open(PictureMakerTests.Encode(300, 300, SKEncodedImageFormat.Png)));
        var good = editor.Image;

        await editor.UsePictureAsync(PictureMakerTests.Open([1, 2, 3]));

        Assert.Equal(good, editor.Image);
        Assert.Contains("not a picture", editor.PictureProblem, StringComparison.Ordinal);
        Assert.False(editor.IsReadingPicture);
        Assert.True(editor.TrySave());
    }

    [AvaloniaFact]
    public async Task ThePictureChosenLastWinsAndOneThatIsNotSavedIsDeleted()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Airhorn"))[0];
        var editor = NewEditor(app, id);
        var slow = new TaskCompletionSource<Stream>();

        var first = editor.UsePictureAsync(() => slow.Task);
        Assert.True(editor.IsReadingPicture);
        Assert.False(editor.TrySave());
        await editor.UsePictureAsync(PictureMakerTests.Open(PictureMakerTests.Encode(300, 300, SKEncodedImageFormat.Png)));
        slow.SetResult(new MemoryStream(PictureMakerTests.Encode(200, 100, SKEncodedImageFormat.Png)));
        await first;

        var image = editor.Image!;
        using var kept = SKBitmap.Decode(await app.Services.Session.Library!.Images.ReadAsync(image, TestContext.Current.CancellationToken));
        Assert.Equal((256, 256), (kept.Width, kept.Height));

        editor.Dispose();
        Assert.Null(await app.Services.Session.Library!.Images.ReadAsync(image, TestContext.Current.CancellationToken));
    }

    public static TheoryData<string, string> Pictures => new MatrixTheoryData<string, string>(
        ["emoji", "picture", "error", "small", "playing", "capture", "playing-hints", "playing-small"], ["dark", "light", "contrast", PseudoLanguage.Theme]);

    [AvaloniaTheory]
    [MemberData(nameof(Pictures))]
    public async Task ItCanBeDrawn(string state, string theme)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = new TestApp { SoundLength = TimeSpan.FromSeconds(1.5) };
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Drum roll"))[0];
        app.Services.Session.TryEdit(library =>
        {
            foreach (var name in (string[])["Reactions", "Music", "Effects", "A board with a rather long name"])
            {
                library.AddToBoard(library.AddBoard(name).Id, id);
            }

            library.SetSoundLook(id, "blue", "\U0001F941", null);
            library.SetSoundVolume(id, 3);
        });
        var window = app.ShowWindow(PlayerBarTests.Themes.Named(theme));
        (window.Width, window.Height) = state.EndsWith("small", StringComparison.Ordinal) ? (640, 480) : (1280, 800);
        if (state.StartsWith("playing", StringComparison.Ordinal))
        {
            app.Services.Hotkeys.Set(id, HotkeySetting.For(Chord.Parse("Ctrl+Alt+Numpad1")));
        }

        var editing = Show(app, window, id, onPlaying: state.StartsWith("playing", StringComparison.Ordinal) || state == "capture");
        var editor = EditorIn(window);
        editor.Boards[1].IsOn = false;
        if (state == "picture")
        {
            await editor.UsePictureAsync(PictureMakerTests.Open(PictureMakerTests.Encode(640, 480, SKEncodedImageFormat.Png)));
        }
        else if (state == "capture")
        {
            Click(Find<Button>(window, "SetButton"));
        }
        else if (state == "playing-hints")
        {
            var other = (await app.AddSoundsAsync("A sound with quite a long name that has the key already"))[0];
            app.Services.Hotkeys.Set(other, HotkeySetting.For(Chord.Parse("K")));
            Click(Find<Button>(window, "SetButton"));
            app.Hotkeys.Press("K");
            (editor.ModeIndex, editor.Loop, editor.MuteMicrophone) = ((int)PlayMode.Overlap, true, true);
            await app.Engine.StopAsync();
            Click(Find<Button>(window, "ListenButton"));
        }
        else if (state == "error")
        {
            editor.Emoji = "\U0001F941\U0001F602";
            await editor.UsePictureAsync(PictureMakerTests.Open([1, 2, 3]));
            app.Services.Session.TryEdit(library => library.RemoveSounds([id]));
            Press(window, Key.Enter);
        }

        using var picture = TestApp.Capture(window);
        PlayerBarTests.Themes.Keep(picture, $"editor-{state}-{theme}");
        await CloseAsync(window, editing);
        window.Close();
    }

    internal static SoundEditorViewModel NewEditor(TestApp app, SoundId id) => new(app.Services, SoundOf(app, id));

    internal static Sound SoundOf(TestApp app, SoundId id) =>
        app.Services.Session.Snapshot.TryGetSound(id, out var sound) ? sound : throw new InvalidOperationException("The sound is gone.");

    private static Board BoardOf(TestApp app, BoardId id) => app.Services.Session.Snapshot.Boards.Single(board => board.Id == id);

    // With the dialogs of the real app, over the test's window.
    internal static Task Show(TestApp app, MainWindow window, SoundId id, bool onPlaying = false)
    {
        var editing = SoundEditor.ShowAsync(app.Services, id, onPlaying, new WindowDialogs(() => window));
        var first = onPlaying ? "SetButton" : "NameBox";
        for (var i = 0; i < 20 && (window.FocusManager!.GetFocusedElement() as Control)?.Name != first; i++)
        {
            Settle();
        }

        return editing;
    }

    internal static async Task FinishAsync(Task editing)
    {
        await TestApp.WaitUntilAsync(() =>
        {
            Settle();
            return editing.IsCompleted;
        });
        await editing;
    }

    internal static async Task CloseAsync(MainWindow window, Task editing)
    {
        Click(window.GetVisualDescendants().OfType<FAContentDialog>().Single().GetVisualDescendants().OfType<Button>().Single(button => button.Name == "CloseButton"));
        await FinishAsync(editing);
    }

    internal static SoundEditorViewModel EditorIn(MainWindow window) =>
        (SoundEditorViewModel)window.GetVisualDescendants().OfType<SoundEditorView>().Single().DataContext!;

    // The names of what the Tab key comes to, one after the other.
    internal static string[] Tour(MainWindow window, int count)
    {
        var names = new List<string>();
        for (var i = 0; i < count; i++)
        {
            names.Add(ControlAutomationPeer.CreatePeerForElement((Control)window.FocusManager!.GetFocusedElement()!).GetName());
            Press(window, Key.Tab);
        }

        return [.. names];
    }

    internal static void AssertEverythingHasAName(MainWindow window) =>
        Assert.Empty(window.GetVisualDescendants().OfType<FAContentDialog>().Single().GetVisualDescendants().OfType<Control>()
            .Where(control => control.Focusable && control.IsEffectivelyVisible)
            .Where(control => string.IsNullOrWhiteSpace(ControlAutomationPeer.CreatePeerForElement(control).GetName()))
            .Select(control => $"{control.GetType().Name} {control.Name}"));

    internal static void Settle()
    {
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    internal static void Press(MainWindow window, Key key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPress(key, modifiers, PhysicalKey.None, null);
        window.KeyRelease(key, modifiers, PhysicalKey.None, null);
        Settle();
    }

    internal static T Find<T>(MainWindow window, string name)
        where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    internal static void Click(Button button)
    {
        ControlAutomationPeer.CreatePeerForElement(button).GetProvider<IInvokeProvider>()!.Invoke();
        Settle();
    }
}
