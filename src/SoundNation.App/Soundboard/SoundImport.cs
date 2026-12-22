using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Audio.Library;
using SoundNation.Core.Localization;

namespace SoundNation.App.Soundboard;

/// <summary>
/// Adds files to the library while the page stays usable, shows how far it is, and says at the end what was
/// not added and why.
/// </summary>
/// <remarks>Several can be started. They run one after another, but count and are cancelled as one.</remarks>
internal sealed partial class SoundImport : ViewModelBase
{
    private readonly AppServices _services;
    private readonly List<Run> _runs = [];
    private CancellationTokenSource? _cancellation;

    public SoundImport(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Gets a value indicating whether files are being added.</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>Gets how far it is, in words.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    /// <summary>Gets how many files are done.</summary>
    [ObservableProperty]
    public partial double Completed { get; private set; }

    /// <summary>Gets how many files there are, or 1 while they are still being looked for.</summary>
    [ObservableProperty]
    public partial double Total { get; private set; } = 1;

    /// <summary>
    /// Adds files, and the sounds in folders.
    /// </summary>
    /// <param name="paths">The files and folders. None means that what was dropped on the page was no file.</param>
    /// <param name="tab">The tab they are for.</param>
    /// <param name="isDrop">Whether they were dropped. Another program may take such files away again.</param>
    /// <returns>A task that completes when the user has seen the result.</returns>
    public async Task AddAsync(IReadOnlyList<string> paths, BoardTab tab, bool isDrop = false)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(tab);

        if (_services.Session.EditObstacle is { } obstacle)
        {
            _services.Notices.Show(obstacle);
            return;
        }

        if (paths.Count == 0)
        {
            _services.Notices.Show(Texts.Import_SaveFirst);
            return;
        }

        var run = new Run();
        _runs.Add(run);
        _cancellation ??= new();
        ShowProgress();
        SoundImportReport report;
        try
        {
            var progress = new Progress<SoundImportProgress>(state =>
            {
                (run.Completed, run.Total) = (state.Completed, state.Total);
                ShowProgress();
            });
            report = await _services.Session.ImportAsync(paths, tab.Board, tab.IsFavorites, progress, _cancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception)
        {
            // One bad file never gets here. The library was closed, or something nobody thought of happened.
            _services.Notices.Show(Texts.Import_Failed);
            return;
        }
        finally
        {
            _runs.Remove(run);
            ShowProgress();
        }

        await ShowResultAsync(report, isDrop);
    }

    [RelayCommand]
    private void Cancel()
    {
        // What is added from now on is not part of it.
        _cancellation?.Cancel();
        _cancellation = null;
    }

    private void ShowProgress()
    {
        IsRunning = _runs.Count > 0;
        if (!IsRunning)
        {
            _cancellation = null;
            return;
        }

        var total = _runs.Sum(run => run.Total);
        var completed = _runs.Sum(run => run.Completed);
        Total = Math.Max(total, 1);
        Completed = completed;
        Text = total == 0 ? Texts.Import_Starting : Texts.Import_Progress.With(completed, total);
    }

    private async Task ShowResultAsync(SoundImportReport report, bool isDrop)
    {
        var results = report.Results;
        if (isDrop && results.Count > 0 && results.All(result => result.Outcome == SoundImportOutcome.Missing))
        {
            // Some archive programs take the file away again as soon as it was dropped.
            _services.Notices.Show(Texts.Import_SaveFirst);
            return;
        }

        var failures = results
            .Where(result => result.Outcome is not (SoundImportOutcome.Added or SoundImportOutcome.AlreadyInLibrary or SoundImportOutcome.Cancelled))
            .ToList();
        if (failures.Count > 0 || report.HasMoreFiles)
        {
            await _services.Dialogs.ShowAsync(CreateSummary(report, failures));
            return;
        }

        var added = results.Count(result => result.Outcome == SoundImportOutcome.Added);
        var known = results.Count(result => result.Outcome == SoundImportOutcome.AlreadyInLibrary);
        if (results.Count == 0)
        {
            _services.Notices.Show(Texts.Import_NothingFound);
        }
        else if (known > 0)
        {
            _services.Notices.Show(
                known < results.Count
                    ? TextFormat.Count(known, Texts.Import_SomeKnownOne, Texts.Import_SomeKnownOther)
                    : TextFormat.Count(known, Texts.Import_AllKnownOne, Texts.Import_AllKnownOther));
        }
        else if (added > 0)
        {
            _services.Notices.Say(TextFormat.Count(added, Texts.Import_AddedOne, Texts.Import_AddedOther));
        }
    }

    internal static FAContentDialog CreateSummary(SoundImportReport report, List<SoundImportResult> failures)
    {
        var added = report.Results.Count(result => result.Outcome == SoundImportOutcome.Added);
        var known = report.Results.Count(result => result.Outcome == SoundImportOutcome.AlreadyInLibrary);
        var sentences = new List<string>();
        if (added > 0 || known == 0)
        {
            sentences.Add(added == 0 ? Texts.Import_AddedNone : TextFormat.Count(added, Texts.Import_AddedOne, Texts.Import_AddedOther));
        }

        if (known > 0)
        {
            sentences.Add(TextFormat.Count(known, Texts.Import_SomeKnownOne, Texts.Import_SomeKnownOther));
        }

        if (report.HasMoreFiles)
        {
            sentences.Add(Texts.Import_MoreFiles.With(report.Results.Count));
        }

        var content = new StackPanel { Spacing = 12, Children = { new TextBlock { Text = string.Join(' ', sentences), TextWrapping = TextWrapping.Wrap } } };
        if (failures.Count > 0)
        {
            // A list of its own, because a folder can hold thousands of files, and so that the arrow keys scroll it.
            var list = new ListBox
            {
                ItemsSource = failures.ConvertAll(Describe),
                ItemTemplate = new FuncDataTemplate<string>((line, _) => new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap }),
                MaxHeight = 280,
            };
            AutomationProperties.SetName(list, Texts.Import_FailuresName);
            content.Children.Add(list);
        }

        return new()
        {
            Title = failures.Count == 0 ? Texts.Import_FilesLeft : TextFormat.Count(failures.Count, Texts.Import_NotAddedOne, Texts.Import_NotAddedOther),
            Content = content,
            CloseButtonText = Texts.Common_Close,
            DefaultButton = FAContentDialogButton.Close,
        };
    }

    private static string Describe(SoundImportResult result)
    {
        var reason = result.Message ?? result.Outcome switch
        {
            SoundImportOutcome.Missing => Texts.File_Missing,
            SoundImportOutcome.Unsupported => Texts.Import_Unsupported,
            SoundImportOutcome.Damaged => Texts.Import_Damaged,
            SoundImportOutcome.TooLong => Texts.Import_TooLong,
            SoundImportOutcome.TooLarge => Texts.Import_TooLarge,
            SoundImportOutcome.TimedOut => Texts.Import_TimedOut,
            _ => Texts.File_Unreadable,
        };
        return Texts.Import_FileAndReason.With(Path.GetFileName(result.Path) is { Length: > 0 } name ? name : result.Path, reason);
    }

    private sealed class Run
    {
        public int Completed { get; set; }

        public int Total { get; set; }
    }
}
