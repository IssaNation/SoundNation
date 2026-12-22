using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Backups;
using SoundNation.App.ViewModels;
using SoundNation.App.ViewModels.Pages;
using SoundNation.App.Views;
using SoundNation.App.Views.Pages;
using SoundNation.Core.Backups;
using SoundNation.Core.Library;

namespace SoundNation.App.Tests;

/// <summary>
/// The backups on the Settings page, and what the user hears of a restore at the next start.
/// </summary>
public sealed class BackupTests
{
    private const BackupParts Everything = BackupParts.Library | BackupParts.Settings;

    [AvaloniaFact]
    public async Task ABackupIsRestoredByStartingAgain()
    {
        using var first = new TestApp();
        await FillAsync(first, "Old");
        RunAtStart(first.Directory);

        using (var app = new TestApp(directory: first.Directory))
        {
            await app.StartAsync();
            app.Services.Session.TryEdit(library => library.RemoveSounds([library.Snapshot.Sounds[0].Id]));
            await app.AddSoundsAsync("New", "Newer");
            var restarts = 0;
            app.Services.Restarter = () => restarts++;
            var window = await OpenSettingsAsync(app);
            var card = Card(window);

            var row = Assert.Single(card.Backups);
            Assert.Equal("1 sound", row.What);
            Assert.False(Find<Button>(window, "RestoreButton").IsEffectivelyEnabled);
            Find<ListBox>(window, "BackupList").SelectedIndex = 0;
            Assert.True(Find<Button>(window, "RestoreButton").IsEffectivelyEnabled);

            // The user changes their mind once.
            await card.RestoreCommand.ExecuteAsync(null);
            Assert.Equal(0, restarts);
            Assert.False(File.Exists(Path.Combine(BackupFolder(app), "restore.json")));

            app.Dialogs.OnShow = dialog =>
            {
                Radio(dialog, "Only sounds and boards").IsChecked = true;
                Assert.False(((RestoreForm)dialog.Content!).MicrophoneText.IsVisible);
                return FAContentDialogResult.Primary;
            };
            await card.RestoreCommand.ExecuteAsync(null);
            Assert.Equal(1, restarts);
            Assert.Equal(["Restore this backup?", "Restore this backup?"], app.Dialogs.Shown);
            window.Close();
            app.Quit();
        }

        var report = RunAtStart(first.Directory);
        Assert.Equal((RestoreOutcome.Restored, BackupParts.Library), (report.Restore, report.Parts));

        using var last = new TestApp(directory: first.Directory, backupReport: report);
        await last.StartAsync();
        var sound = Assert.Single(last.Services.Session.Snapshot.Sounds);
        Assert.Equal("Old", sound.Name);
        Assert.Equal(MediaState.Available, last.Services.Session.Library!.GetMediaState(sound.Id));
        using var strip = new StatusStripViewModel(last.Services);
        Assert.Equal("Your sounds and boards are those of the backup again.", strip.Text);
        Assert.False(strip.IsWarning);
        strip.DismissCommand.Execute(null);
        Assert.False(strip.IsVisible);
    }

    [AvaloniaFact]
    public async Task ABackupThatCannotBeRestoredSaysSoAndNothingStartsAgain()
    {
        using var app = new TestApp();
        await FillAsync(app, "A");
        RunAtStart(app.Directory);
        using var again = new TestApp(directory: app.Directory);
        await again.StartAsync();
        again.Services.Restarter = () => Assert.Fail("It must not start again.");
        var card = new BackupsCardViewModel(again.Services);
        await card.RefreshAsync();
        card.Selected = card.Backups[0];
        await File.WriteAllTextAsync(Path.Combine(BackupFolder(app), card.Selected.Backup.FileName), "x", TestContext.Current.CancellationToken);
        again.Dialogs.OnShow = _ => FAContentDialogResult.Primary;

        await card.RestoreCommand.ExecuteAsync(null);

        Assert.Equal(["Restore this backup?", "The backup cannot be restored"], again.Dialogs.Shown);

        // The list was looked at again.
        Assert.Equal("This backup cannot be read", card.Selected.Why);
        Assert.False(card.RestoreCommand.CanExecute(null));
        Assert.Equal("A backup cannot be read, so the files of sounds you delete all stay on this PC.", card.SpaceText);
    }

    [AvaloniaFact]
    public async Task DeletingTheBackupsLetsTheFilesOfDeletedSoundsGo()
    {
        using var first = new TestApp();
        await FillAsync(first, "Gone", "Here");
        RunAtStart(first.Directory);
        using (var app = new TestApp(directory: first.Directory))
        {
            await app.StartAsync();
            var card = new BackupsCardViewModel(app.Services);
            await card.RefreshAsync();
            Assert.Null(card.SpaceText);

            app.Services.Session.TryEdit(library => library.RemoveSounds([library.Snapshot.Sounds.Single(sound => sound.Name == "Gone").Id]));
            await card.RefreshAsync();
            Assert.Equal("The files of deleted sounds that only backups need take 23 KB.", card.SpaceText);

            await card.DeleteCommand.ExecuteAsync(null);
            Assert.True(card.HasBackups);
            app.Dialogs.Confirms = true;
            await card.DeleteCommand.ExecuteAsync(null);

            Assert.False(card.HasBackups);
            Assert.False(card.DeleteCommand.CanExecute(null));
            Assert.Equal("There is no backup yet. SoundNation makes one at the next start.", card.Message);
            Assert.Equal(2, MediaFiles(app));

            // The copy of the save before needs its files too, until the save after that.
            await app.Services.Session.Library!.FlushAsync(TestContext.Current.CancellationToken);
            app.Services.Session.TryEdit(library => library.AddBoard("Fun"));
            app.Quit();
        }

        using var last = new TestApp(directory: first.Directory);
        await last.StartAsync();
        Assert.Equal(1, MediaFiles(last));
    }

    [AvaloniaFact]
    public async Task AFolderThatCannotBeListedIsSaid()
    {
        using var app = new TestApp();
        await app.StartAsync();

        // A file where the folder belongs.
        await File.WriteAllTextAsync(BackupFolder(app), "x", TestContext.Current.CancellationToken);
        var card = new BackupsCardViewModel(app.Services);
        await card.RefreshAsync();

        Assert.StartsWith("The backups cannot be listed.", card.Message, StringComparison.Ordinal);
        Assert.False(card.HasBackups);
    }

    [AvaloniaTheory]
    [InlineData(BackupParts.Library, 0, false)]
    [InlineData(BackupParts.Settings, 0, true)]
    [InlineData(Everything, 3, true)]
    public void TheUserChoosesOnlyWhatTheBackupHas(BackupParts parts, int choices, bool isMicrophoneNamed)
    {
        var form = new RestoreForm(new(new("x.zip", DateTimeOffset.UtcNow, BackupReason.Daily) { IsReadable = true, Parts = parts }));

        Assert.Equal(parts, form.Parts);
        Assert.Equal(choices, form.GetLogicalDescendants().OfType<RadioButton>().Count());
        Assert.Equal(isMicrophoneNamed, form.MicrophoneText.IsVisible);
    }

    [AvaloniaTheory]
    [InlineData(RestoreOutcome.Restored, Everything, "Your sounds, boards and settings are", false, "Open Microphone")]
    [InlineData(RestoreOutcome.Restored, BackupParts.Settings, "Your settings are", false, "Open Microphone")]
    [InlineData(RestoreOutcome.Restored, BackupParts.Library, "Your sounds and boards are", false, null)]
    [InlineData(RestoreOutcome.BackupUnusable, Everything, "The backup was not restored. It is damaged", true, null)]
    [InlineData(RestoreOutcome.PresentStateNotSaved, BackupParts.Settings, "The backup was not restored. What you have now", true, null)]
    [InlineData(RestoreOutcome.Failed, Everything, "The backup was not restored. The files", true, null)]
    public void TheNextStartSaysWhatBecameOfIt(RestoreOutcome outcome, BackupParts parts, string text, bool isWarning, string? action)
    {
        using var app = new TestApp(backupReport: new(outcome, parts));
        using var strip = new StatusStripViewModel(app.Services);

        Assert.StartsWith(text, strip.Text, StringComparison.Ordinal);
        Assert.Equal((isWarning, action), (strip.IsWarning, strip.ActionText));
    }

    private static async Task FillAsync(TestApp app, params string[] names)
    {
        await app.StartAsync();
        await app.AddSoundsAsync(names);
        app.Quit();

        // The app under test keeps its settings in memory.
        Directory.CreateDirectory(app.Services.Paths.SettingsDirectory);
        await File.WriteAllTextAsync(app.Services.Paths.SettingsFilePath, "{}", TestContext.Current.CancellationToken);
    }

    // What Program does before it reads anything.
    private static BackupStartReport RunAtStart(string directory)
    {
        var paths = TestApp.PathsIn(directory);
        return new BackupStore(paths.LibraryDirectory, paths.SettingsFilePath).RunAtStart("1.0.0");
    }

    private static string BackupFolder(TestApp app) => Path.Combine(Path.GetDirectoryName(app.Services.Paths.LibraryDirectory)!, BackupStore.FolderName);

    private static int MediaFiles(TestApp app) => Directory.GetFiles(Path.Combine(app.Services.Paths.LibraryDirectory, "Media")).Length;

    private static async Task<MainWindow> OpenSettingsAsync(TestApp app)
    {
        var window = app.ShowWindow();
        app.Services.NavigateTo(AppPage.Settings);
        Dispatcher.UIThread.RunJobs();
        await TestApp.WaitUntilAsync(() => Card(window).HasBackups);
        SoundboardDriver.Settle();
        return window;
    }

    private static BackupsCardViewModel Card(MainWindow window) =>
        (BackupsCardViewModel)window.GetVisualDescendants().OfType<BackupsCard>().Single().DataContext!;

    private static T Find<T>(MainWindow window, string name)
        where T : Control =>
        window.GetVisualDescendants().OfType<T>().Single(control => control.Name == name);

    private static RadioButton Radio(FAContentDialog dialog, string text) =>
        ((ILogical)dialog.Content!).GetLogicalDescendants().OfType<RadioButton>().Single(button => button.Content as string == text);
}
