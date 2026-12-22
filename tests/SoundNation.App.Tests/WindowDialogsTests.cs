using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Services;
using SoundNation.App.Soundboard;
using SoundNation.App.Views;

namespace SoundNation.App.Tests;

/// <summary>
/// The Enter key in dialogs, which act when it is released.
/// </summary>
public sealed class WindowDialogsTests
{
    [AvaloniaFact]
    public async Task TheEnterThatOpenedADialogDoesNotAnswerIt()
    {
        using var app = new TestApp();
        var window = app.ShowWindow();
        Down(window, Key.Enter);
        var dialog = PackDialogs.CreateNote("Title", "Text");
        var answers = 0;
        dialog.CloseButtonClick += (_, _) => answers++;
        var asking = new WindowDialogs(() => window).ShowAsync(dialog);
        SoundboardDriver.Settle();
        Up(window, Key.Enter);
        Assert.Equal(0, answers);

        Down(window, Key.Enter);
        Up(window, Key.Enter);
        await TestApp.WaitUntilAsync(() => asking.IsCompleted);
        Assert.Equal(1, answers);
        window.Close();
    }

    [AvaloniaFact]
    public async Task EnterInTheDescriptionOfAPackStartsALine()
    {
        using var app = new TestApp();
        await app.StartAsync();
        var sounds = await app.AddSoundsAsync("A");
        var export = await app.Services.Session.PrepareExportAsync(sounds);
        var window = app.ShowWindow();
        var form = new PackForm("Fun");
        Down(window, Key.Enter);
        var dialog = PackDialogs.CreateExport(export, form);
        var answers = 0;
        dialog.PrimaryButtonClick += (_, _) => answers++;
        var asking = new WindowDialogs(() => window).ShowAsync(dialog);
        SoundboardDriver.Settle();
        var boxes = form.GetLogicalDescendants().OfType<TextBox>().ToList();
        Assert.True(boxes[0].IsFocused);
        Up(window, Key.Enter);
        Assert.Equal(0, answers);

        boxes[3].Focus();
        Down(window, Key.Enter);
        Up(window, Key.Enter);
        Assert.Equal(0, answers);
        Assert.Equal(Environment.NewLine, boxes[3].Text);

        boxes[1].Focus();
        Down(window, Key.Enter);
        Up(window, Key.Enter);
        await TestApp.WaitUntilAsync(() => asking.IsCompleted);
        Assert.Equal(1, answers);
        Assert.Equal(FAContentDialogResult.Primary, await asking);
        window.Close();
    }

    private static void Down(MainWindow window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
        SoundboardDriver.Settle();
    }

    private static void Up(MainWindow window, Key key)
    {
        window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
        SoundboardDriver.Settle();
    }
}
