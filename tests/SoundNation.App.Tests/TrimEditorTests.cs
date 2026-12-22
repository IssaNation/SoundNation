using System.Globalization;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using SoundNation.App.Editor;
using SoundNation.App.Views;
using SoundNation.Core.Library;
using static SoundNation.App.Tests.SoundEditorTests;

namespace SoundNation.App.Tests;

/// <summary>
/// The tab of the editor where the user chooses which part of a sound plays, and its fades.
/// </summary>
[Collection(PseudoLanguage.Collection)]
public sealed class TrimEditorTests
{
    [AvaloniaTheory]
    [InlineData("1:02.5", 62.5)]
    [InlineData("1:02,5", 62.5)]
    [InlineData(" 0:00.250 ", 0.25)]
    [InlineData("75", 75d)]
    [InlineData(".5", 0.5)]
    [InlineData("1.23456", 1.235)]
    [InlineData("10:00", 600d)]
    [InlineData("", null)]
    [InlineData(null, null)]
    [InlineData("1:", null)]
    [InlineData(":5", null)]
    [InlineData("1:2:3", null)]
    [InlineData("-1", null)]
    [InlineData("1.2.3", null)]
    [InlineData("NaN", null)]
    [InlineData("1e3", null)]
    [InlineData("soon", null)]
    public void ATimeCanBeTypedInTheUsualWays(string? text, double? expected)
    {
        Assert.Equal(expected is not null, TimeText.TryParse(text, out var seconds));
        Assert.Equal(expected ?? 0, seconds);
    }

    [AvaloniaTheory]
    [InlineData(0, "0:00.000")]
    [InlineData(4.75, "0:04.750")]
    [InlineData(59.9996, "1:00.000")]
    [InlineData(754.0125, "12:34.012")]
    public void ATimeIsShownInMinutesAndSeconds(double seconds, string expected) =>
        Assert.Equal(expected, TimeText.Format(seconds).Replace(',', '.'));

    /// <summary>
    /// Types a time as the editor shows it.
    /// </summary>
    /// <param name="culture">The region, one for each of the signs before the thousandths.</param>
    [AvaloniaTheory]
    [InlineData("en-US")]
    [InlineData("de-DE")]
    [InlineData("fa-IR")]
    public void ATimeThatIsShownCanBeTyped(string culture)
    {
        var before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
            Assert.True(TimeText.TryParse(TimeText.Format(62.5), out var seconds));
            Assert.Equal(62.5, seconds);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [AvaloniaFact]
    public async Task ThePartAndItsFadesStayInsideTheSound()
    {
        using var app = NewApp();
        await app.StartAsync();
        using var editor = await OpenAsync(app, (await app.AddSoundsAsync("Drum roll"))[0]);
        var trim = editor.Trim;
        Assert.Equal((0, 4, 0, 0, 4), (trim.Start, trim.End, trim.FadeIn, trim.FadeOut, trim.Length));

        trim.MoveEnd(99);
        Assert.Equal(4, trim.End);
        trim.MoveEnd(2);
        trim.MoveStart(3);
        Assert.Equal((1.95, 2), (trim.Start, trim.End));
        trim.MoveStart(-1);
        trim.MoveEnd(0);
        Assert.Equal((0, 0.05), (trim.Start, trim.End));

        // One fade ends where the other begins.
        trim.MoveEnd(3);
        trim.SetFadeIn(1);
        trim.SetFadeOut(5);
        Assert.Equal((1, 2), (trim.FadeIn, trim.FadeOut));

        // A shorter part shortens both, and a longer one brings them back.
        trim.MoveEnd(1.5);
        Assert.Equal((0.5, 1), (trim.FadeIn, trim.FadeOut));
        trim.MoveEnd(4);
        Assert.Equal((1, 2), (trim.FadeIn, trim.FadeOut));
    }

    [AvaloniaFact]
    public async Task ASoundShorterThanTheShortestPartStaysWhole()
    {
        using var app = new TestApp { SoundLength = TimeSpan.FromSeconds(0.03) };
        await app.StartAsync();
        using var editor = await OpenAsync(app, (await app.AddSoundsAsync("Click"))[0]);

        editor.Trim.MoveStart(0.02);
        editor.Trim.MoveEnd(0.01);

        Assert.Equal((0, 0.03), (editor.Trim.Start, editor.Trim.End));
        Assert.False(editor.Trim.IsChanged);
    }

    [AvaloniaFact]
    public async Task ATrimIsSavedOnlyIfItWasChanged()
    {
        using var app = NewApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Drum roll"))[0];

        // More than there is, as when the file was replaced by a shorter one.
        var tooLong = new SoundTrim { Start = 1, End = 30, FadeOut = 0.5 };
        app.Services.Session.TryEdit(library => library.SetSoundTrim(id, tooLong));
        using (var editor = await OpenAsync(app, id))
        {
            Assert.Equal((1, 4, 0.5), (editor.Trim.Start, editor.Trim.End, editor.Trim.FadeOut));
            editor.Trim.MoveStart(2);
            editor.Trim.MoveStart(1);
            editor.Name = "Drums";
            Assert.True(editor.TrySave());
        }

        Assert.Equal(("Drums", tooLong), (SoundOf(app, id).Name, SoundOf(app, id).Trim));

        using (var editor = await OpenAsync(app, id))
        {
            editor.Trim.MoveStart(1.5);
            Assert.True(editor.TrySave());
        }

        // Up to the end of the file is no end.
        Assert.Equal(new() { Start = 1.5, FadeOut = 0.5 }, SoundOf(app, id).Trim);

        using (var editor = await OpenAsync(app, id))
        {
            editor.Trim.ResetCommand.Execute(null);
            Assert.True(editor.TrySave());
        }

        Assert.Null(SoundOf(app, id).Trim);
    }

    [AvaloniaFact]
    public async Task RemovingSilenceKeepsALittleRoomAndNeverMakesThePartLonger()
    {
        using var app = NewApp();
        await app.StartAsync();
        using var editor = await OpenAsync(app, (await app.AddSoundsAsync("Drum roll"))[0]);
        var trim = editor.Trim;

        trim.RemoveSilenceCommand.Execute(null);
        Assert.InRange(trim.Start, 0.485, 0.495);
        Assert.InRange(trim.End, 3.64, 3.66);
        Assert.Null(trim.Note);
        trim.RemoveSilenceCommand.Execute(null);
        Assert.NotNull(trim.Note);

        trim.MoveStart(1);
        trim.MoveEnd(2);
        Assert.Null(trim.Note);
        trim.RemoveSilenceCommand.Execute(null);
        Assert.Equal((1, 2), (trim.Start, trim.End));

        // A part of nothing but silence is left as it is.
        trim.MoveStart(0);
        trim.MoveEnd(0.3);
        trim.RemoveSilenceCommand.Execute(null);
        Assert.Equal((0, 0.3), (trim.Start, trim.End));
        Assert.NotNull(trim.Note);
    }

    [AvaloniaFact]
    public async Task WhatIsTypedCountsAtOnceAndIsMadeNeatAfterwards()
    {
        using var app = NewApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Drum roll"))[0];
        var window = app.ShowWindow();
        var editing = Show(app, window, id);
        var trim = await ShowTrimAsync(window);

        Type("StartBox", "1");
        Assert.Equal((1, "1", "0:03.000"), (trim.Start, Neat("StartBox"), Neat("LengthBox")));
        Type("LengthBox", "1.5");
        Assert.Equal((2.5, "0:01.000", "0:02.500"), (trim.End, Neat("StartBox"), Neat("EndBox")));
        Type("FadeOutBox", "9");
        Assert.Equal(1.5, trim.FadeOut);
        Type("EndBox", "soon");
        Assert.Null(trim.Problem);
        Assert.Equal("0:01.500", Neat("FadeOutBox"));

        // Neither the Tab key nor saving loses what is wrong.
        Press(window, Key.Tab);
        Assert.NotNull(trim.Problem);
        EditorIn(window).PageIndex = 0;
        Settle();
        Find<TextBox>(window, "NameBox").Focus();
        Press(window, Key.Enter);
        Assert.False(editing.IsCompleted);
        Assert.True(Find<TextBox>(window, "EndBox").IsFocused);
        Assert.Equal("soon", Neat("EndBox"));

        // Enter saves it as soon as it is right.
        Type("EndBox", "0:03");
        Assert.Null(trim.Problem);
        Press(window, Key.Enter);
        await FinishAsync(editing);
        Assert.Equal(new() { Start = 1, End = 3, FadeOut = 1.5 }, SoundOf(app, id).Trim);
        window.Close();

        string Neat(string name) => Find<TextBox>(window, name).Text!.Replace(',', '.');

        void Type(string name, string text)
        {
            var box = Find<TextBox>(window, name);
            box.Focus();
            box.SelectAll();
            window.KeyTextInput(text);
            Settle();
        }
    }

    [AvaloniaFact]
    public async Task TheHandlesFollowTheKeyboardAndAreSlidersWithATime()
    {
        using var app = NewApp();
        await app.StartAsync();
        var window = app.ShowWindow();
        var editing = Show(app, window, (await app.AddSoundsAsync("Drum roll"))[0]);
        var trim = await ShowTrimAsync(window);
        var (start, end) = HandlesIn(window);

        start.Focus();
        Press(window, Key.Right);
        Press(window, Key.Right, RawInputModifiers.Shift);
        Press(window, Key.Right, RawInputModifiers.Control);
        Assert.Equal(1.11, trim.Start);
        Press(window, Key.Left, RawInputModifiers.Shift);
        Press(window, Key.Left);
        Assert.Equal(1, trim.Start);
        Press(window, Key.End);
        Assert.Equal(3.95, trim.Start);
        Press(window, Key.Home);
        Assert.Equal(0, trim.Start);

        end.Focus();
        Press(window, Key.Left, RawInputModifiers.Control);
        Assert.Equal(3, trim.End);
        Press(window, Key.Home);
        Assert.Equal(0.05, trim.End);
        Press(window, Key.End);
        Assert.Equal(4, trim.End);

        var peer = ControlAutomationPeer.CreatePeerForElement(end);
        var changes = new List<AutomationProperty>();
        peer.PropertyChanged += (_, e) => changes.Add(e.Property);
        Assert.Equal((AutomationControlType.Slider, "End"), (peer.GetAutomationControlType(), peer.GetName()));
        Press(window, Key.Left, RawInputModifiers.Shift);
        Assert.Contains(RangeValuePatternIdentifiers.ValueProperty, changes);
        Assert.Contains(ValuePatternIdentifiers.ValueProperty, changes);
        Assert.Equal("0:03.900", peer.GetProvider<IValueProvider>()!.Value!.Replace(',', '.'));
        var range = peer.GetProvider<IRangeValueProvider>()!;
        Assert.Equal((0.05, 3.9, 4), (range.Minimum, range.Value, range.Maximum));
        range.SetValue(2);
        Assert.Equal(2, trim.End);
        peer.GetProvider<IValueProvider>()!.SetValue("0:02.500");
        Assert.Equal(2.5, trim.End);

        await CloseAsync(window, editing);
        window.Close();
    }

    [AvaloniaFact]
    public async Task HandlesAndFadesCanBeDragged()
    {
        using var app = NewApp();
        await app.StartAsync();
        var window = app.ShowWindow();
        var editing = Show(app, window, (await app.AddSoundsAsync("Drum roll"))[0]);
        var trim = await ShowTrimAsync(window);
        var picture = Find<WaveformEditor>(window, "Waveform");

        // The dialog grows into its place.
        await TestApp.WaitUntilAsync(() =>
        {
            Settle();
            var (left, right) = (picture.TranslatePoint(default, window)!.Value, picture.TranslatePoint(new(picture.Bounds.Width, 0), window)!.Value);
            return Math.Abs(right.X - left.X - picture.Bounds.Width) < 0.001;
        });

        Drag(0, 1, isFade: false);
        Assert.Equal(1, trim.Start, 0.01);
        Assert.True(HandlesIn(window).Start.IsFocused);
        Drag(4, 3, isFade: false);
        Assert.Equal(3, trim.End, 0.01);

        // Without a fade its knob is on the handle, which stays where it is.
        Drag(1, 1.5, isFade: true);
        Drag(3, 2, isFade: true);
        Assert.Equal((1, 3, 0.5, 1), (Math.Round(trim.Start, 1), Math.Round(trim.End, 1), Math.Round(trim.FadeIn, 1), Math.Round(trim.FadeOut, 1)));

        // There is nothing to take in the middle.
        Drag(1.5, 2.5, isFade: false);
        Assert.Equal((1, 3), (Math.Round(trim.Start, 1), Math.Round(trim.End, 1)));
        await CloseAsync(window, editing);
        window.Close();

        void Drag(double from, double to, bool isFade)
        {
            var (first, last) = (picture.TranslatePoint(picture.PlaceOf(from, isFade), window)!.Value, picture.TranslatePoint(picture.PlaceOf(to, isFade), window)!.Value);
            window.MouseDown(first, MouseButton.Left);
            window.MouseMove(new((first.X + last.X) / 2, first.Y));
            window.MouseMove(last);
            window.MouseUp(last, MouseButton.Left);
            window.MouseMove(first);
            Settle();
        }
    }

    [AvaloniaFact]
    public async Task ListeningPlaysThePartForTheUserAloneShowsWhereItIsAndEndsWithTheEditor()
    {
        using var app = NewApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Drum roll"))[0];
        var window = app.ShowWindow();
        var editing = Show(app, window, id);
        var trim = await ShowTrimAsync(window);
        var listen = Find<Button>(window, "TrimListenButton");
        trim.MoveStart(1);
        trim.SetFadeOut(0.5);

        Click(listen);
        await TestApp.WaitUntilAsync(() => app.Engine.ActiveVoiceCount == 1);
        Settle();
        var played = Assert.Single(app.Engine.Played);
        Assert.Equal((1, 0), (played.MeSend, played.OthersSend));
        Assert.Equal(new() { Start = 1, FadeOut = 0.5 }, played.Trim);
        Assert.Equal("Stop", listen.Content);

        // The part that plays is the one from when it started.
        trim.MoveStart(2);
        app.Engine.Move(new(1), TimeSpan.FromSeconds(0.25));
        app.Services.Poll.Tick();
        Assert.Equal(1.25, trim.Playhead);

        // The other tab has the same button.
        EditorIn(window).PageIndex = SoundEditorViewModel.PlayingPage;
        Assert.Null(trim.Playhead);
        Settle();
        Assert.Equal("Stop", Find<Button>(window, "ListenButton").Content);
        Click(Find<Button>(window, "ListenButton"));
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
        Click(Find<Button>(window, "ListenButton"));
        await TestApp.WaitUntilAsync(() => app.Engine.ActiveVoiceCount == 1);
        Assert.Equal((2, 0f), (app.Engine.Played[1].Trim!.Start, app.Engine.Played[1].OthersSend));

        EditorIn(window).PageIndex = SoundEditorViewModel.TrimPage;
        Settle();
        app.Services.Poll.Tick();
        Assert.Equal(2, trim.Playhead);
        await CloseAsync(window, editing);
        Assert.Equal(0, app.Engine.ActiveVoiceCount);
        Assert.Null(SoundOf(app, id).Trim);
        window.Close();
    }

    [AvaloniaFact]
    public async Task WithoutItsFileNothingCanBeTrimmedUntilTheFileIsBack()
    {
        using var app = NewApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Drum roll"))[0];
        var before = new SoundTrim { Start = 1 };
        app.Services.Session.TryEdit(library => library.SetSoundTrim(id, before));
        var files = LoseFile(app);
        using var editor = NewEditor(app, id);
        editor.PageIndex = SoundEditorViewModel.TrimPage;
        await TestApp.WaitUntilAsync(() => !editor.Trim.IsLoading);

        Assert.Contains("missing", editor.Trim.LoadProblem, StringComparison.Ordinal);
        Assert.False(editor.Trim.IsReady);
        editor.Name = "Drums";
        Assert.True(editor.TrySave());
        Assert.Equal(before, SoundOf(app, id).Trim);

        foreach (var (path, content) in files)
        {
            await File.WriteAllBytesAsync(path, content, TestContext.Current.CancellationToken);
        }

        editor.PageIndex = 0;
        editor.PageIndex = SoundEditorViewModel.TrimPage;
        await TestApp.WaitUntilAsync(() => editor.Trim.IsReady);
        Assert.Null(editor.Trim.LoadProblem);
        Assert.Equal(1, editor.Trim.Start);
    }

    [AvaloniaFact]
    public async Task TheKeyboardReachesEverythingAndTheDialogKeepsItsSize()
    {
        using var app = NewApp();
        await app.StartAsync();
        var window = app.ShowWindow();
        var editing = Show(app, window, (await app.AddSoundsAsync("Drum roll"))[0]);
        var size = SizeOfEditor();
        EditorIn(window).PageIndex = SoundEditorViewModel.TrimPage;
        Settle();
        Assert.Equal(size, SizeOfEditor());
        var trim = await ShowTrimAsync(window);
        trim.EndField.Text = "soon";
        Assert.False(trim.CheckTimes());
        Settle();
        Assert.Equal(size, SizeOfEditor());
        trim.EndField.Text = "2";

        Tabs(window).ContainerFromIndex(SoundEditorViewModel.TrimPage)!.Focus();
        Assert.Equal(
            [
                "Trim", "Start", "End", "Start time", "End time", "Length", "Fade in", "Fade out", "Listen", "Remove silence", "Reset",
                "Save", "Cancel", "Trim",
            ],
            Tour(window, 14));
        AssertEverythingHasAName(window);
        await CloseAsync(window, editing);
        window.Close();

        Size SizeOfEditor() => window.GetVisualDescendants().OfType<SoundEditorView>().Single().Bounds.Size;
    }

    public static TheoryData<string, string> Pictures => new MatrixTheoryData<string, string>(
        ["trim", "trim-small", "trim-missing", "trim-problem", "trim-focus"], ["dark", "light", "contrast", PseudoLanguage.Theme]);

    [AvaloniaTheory]
    [MemberData(nameof(Pictures))]
    public async Task ItCanBeDrawn(string state, string theme)
    {
        using var language = PseudoLanguage.For(theme);
        using var app = NewApp();
        await app.StartAsync();
        var id = (await app.AddSoundsAsync("Drum roll"))[0];
        if (state != "trim-focus")
        {
            app.Services.Session.TryEdit(library => library.SetSoundTrim(id, new() { Start = 0.8, End = 3.1, FadeIn = 0.15, FadeOut = 0.9 }));
        }

        if (state == "trim-missing")
        {
            LoseFile(app);
        }

        var window = app.ShowWindow(PlayerBarTests.Themes.Named(theme));
        (window.Width, window.Height) = state == "trim-small" ? (640, 480) : (1280, 800);
        var editing = Show(app, window, id);
        var editor = EditorIn(window);
        editor.PageIndex = SoundEditorViewModel.TrimPage;
        await TestApp.WaitUntilAsync(() => editor.Trim.IsReady || editor.Trim.LoadProblem is not null);
        Settle();
        switch (state)
        {
            case "trim-problem":
                await app.Engine.StopAsync(TestContext.Current.CancellationToken);
                Click(Find<Button>(window, "TrimListenButton"));
                editor.Trim.EndField.Text = "soon";
                editor.Trim.Leave(editor.Trim.EndField);
                break;
            case "trim-focus":
                editor.Trim.RemoveSilenceCommand.Execute(null);
                editor.Trim.RemoveSilenceCommand.Execute(null);
                Tabs(window).ContainerFromIndex(SoundEditorViewModel.TrimPage)!.Focus();
                Press(window, Key.Tab);
                Press(window, Key.Tab);
                break;
            case "trim":
                Click(Find<Button>(window, "TrimListenButton"));
                app.Engine.Move(new(1), TimeSpan.FromSeconds(0.7));
                app.Services.Poll.Tick();
                break;
        }

        using var picture = TestApp.Capture(window);
        PlayerBarTests.Themes.Keep(picture, $"editor-{state}-{theme}");
        await CloseAsync(window, editing);
        window.Close();
    }

    // A sound of four seconds: silence, a hit that dies away, and silence again.
    private static TestApp NewApp() => new()
    {
        SoundLength = TimeSpan.FromSeconds(4),
        SoundShape = at => at is < 0.125 or > 0.9 ? 0 : 0.5 * Math.Exp(-(at - 0.125) * 5) * (0.6 + (0.4 * Math.Cos(at * 90))),
    };

    // An editor on the tab, without a window.
    private static async Task<SoundEditorViewModel> OpenAsync(TestApp app, SoundId id)
    {
        var editor = NewEditor(app, id);
        editor.PageIndex = SoundEditorViewModel.TrimPage;
        await TestApp.WaitUntilAsync(() => editor.Trim.IsReady);
        return editor;
    }

    private static async Task<TrimViewModel> ShowTrimAsync(MainWindow window)
    {
        var editor = EditorIn(window);
        editor.PageIndex = SoundEditorViewModel.TrimPage;
        await TestApp.WaitUntilAsync(() => editor.Trim.IsReady);
        Settle();
        return editor.Trim;
    }

    private static (TrimHandle Start, TrimHandle End) HandlesIn(MainWindow window)
    {
        var handles = window.GetVisualDescendants().OfType<TrimHandle>().ToList();
        return (handles.Single(handle => !handle.IsEnd), handles.Single(handle => handle.IsEnd));
    }

    // The page behind the dialog has tabs too.
    private static TabStrip Tabs(MainWindow window) =>
        window.GetVisualDescendants().OfType<SoundEditorView>().Single().GetVisualDescendants().OfType<TabStrip>().Single();

    // Out of memory too, so that it has to be read again.
    private static List<(string Path, byte[] Content)> LoseFile(TestApp app)
    {
        var files = new List<(string, byte[])>();
        app.Services.Session.Cache!.MemoryBudgetBytes = 1;
        foreach (var file in Directory.EnumerateFiles(Path.Combine(app.Services.Paths.LibraryDirectory, "media")))
        {
            files.Add((file, File.ReadAllBytes(file)));
            File.Delete(file);
        }

        return files;
    }
}
