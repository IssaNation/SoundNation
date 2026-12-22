using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Backups;
using SoundNation.App.Services;
using SoundNation.App.Soundboard;
using SoundNation.Core.Backups;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The backups on the Settings page: which there are, restoring one, and deleting them.
/// </summary>
internal sealed partial class BackupsCardViewModel : ViewModelBase
{
    private readonly AppServices _services;

    public BackupsCardViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>Gets the backups, the newest first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBackups))]
    [NotifyCanExecuteChangedFor(nameof(DeleteCommand))]
    public partial IReadOnlyList<BackupRow> Backups { get; private set; } = [];

    /// <summary>Gets or sets the backup that is selected.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreCommand))]
    public partial BackupRow? Selected { get; set; }

    /// <summary>Gets what there is to say instead of backups, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Message { get; private set; }

    /// <summary>Gets how much space only the backups need, in words, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? SpaceText { get; private set; }

    /// <summary>Gets a value indicating whether there is a backup.</summary>
    public bool HasBackups => Backups.Count > 0;

    private bool CanRestore => Selected is { Backup.IsReadable: true };

    /// <summary>
    /// Looks at the backups again. The card calls it when it shows.
    /// </summary>
    [RelayCommand]
    public async Task RefreshAsync()
    {
        var library = _services.Session.Library;
        IReadOnlyList<Backup> backups;
        long? bytes = 0;
        try
        {
            (backups, bytes) = await Task.Run(() => (_services.Backups.List(), library is null ? 0 : _services.Backups.MeasureFilesOnlyBackupsNeed(library)));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            (Backups, Selected, SpaceText) = ([], null, null);
            Message = "The backups cannot be listed. SoundNation may not be allowed to read their folder.";
            return;
        }

        var selected = Selected?.Backup.FileName;
        Backups = [.. backups.Select(backup => new BackupRow(backup))];
        Selected = Backups.FirstOrDefault(row => row.Backup.FileName == selected);
        Message = HasBackups ? null : "There is no backup yet. SoundNation makes one at the next start.";
        SpaceText = bytes switch
        {
            null => "A backup cannot be read, so the files of sounds you delete all stay on this PC.",
            > 0 => $"The files of deleted sounds that only backups need take {FileSize.Describe(bytes.Value)}.",
            _ => null,
        };
    }

    [RelayCommand(CanExecute = nameof(CanRestore))]
    private async Task RestoreAsync()
    {
        if (Selected is not { } row)
        {
            return;
        }

        var form = new RestoreForm(row);
        if (await _services.Dialogs.ShowAsync(form.CreateDialog()) != FAContentDialogResult.Primary)
        {
            return;
        }

        RestoreOutcome? problem;
        var parts = form.Parts;
        try
        {
            problem = await Task.Run(() => _services.Backups.RequestRestore(row.Backup, parts));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            problem = RestoreOutcome.Failed;
        }

        if (problem is not { } outcome)
        {
            _services.Restart();
            return;
        }

        await _services.Dialogs.ShowAsync(PackDialogs.CreateNote("The backup cannot be restored", BackupTexts.DescribeProblem(outcome)));
        await RefreshAsync();
    }

    [RelayCommand(CanExecute = nameof(HasBackups))]
    private async Task DeleteAsync()
    {
        var isConfirmed = await _services.Dialogs.ConfirmAsync(
            "Delete all backups?",
            "You cannot go back to an earlier state then. The files of deleted sounds that only backups need go away at one of the next starts of SoundNation.",
            "Delete");
        if (!isConfirmed)
        {
            return;
        }

        try
        {
            await Task.Run(_services.Backups.DeleteAll);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _services.Notices.Show("Not all backups could be deleted. Another program may be using one.");
        }

        await RefreshAsync();
    }
}
