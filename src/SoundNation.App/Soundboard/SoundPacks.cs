using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Diagnostics;
using SoundNation.App.Services;
using SoundNation.App.ViewModels;
using SoundNation.Core.Library;
using SoundNation.Core.Packs;

namespace SoundNation.App.Soundboard;

/// <summary>
/// Imports and exports sound packs while the page stays usable, and shows how far it is. One at a time.
/// </summary>
internal sealed partial class SoundPacks : ViewModelBase
{
    private const string ImportFailed = "The pack was not imported";
    private const string ExportFailed = "The pack was not saved";

    private readonly AppServices _services;
    private CancellationTokenSource? _cancellation;
    private bool _isBusy;

    public SoundPacks(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);
        _services = services;
    }

    /// <summary>
    /// Gets or sets how the user picks the file to save a pack to. It gets a name to suggest. The page sets it,
    /// because only a window can ask.
    /// </summary>
    public Func<string, Task<string?>> PickTarget { get; set; } = _ => Task.FromResult<string?>(null);

    /// <summary>Gets a value indicating whether a pack is being read or written.</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>Gets how far it is, in words.</summary>
    [ObservableProperty]
    public partial string Text { get; private set; } = "";

    /// <summary>Gets how many files are done.</summary>
    [ObservableProperty]
    public partial double Completed { get; private set; }

    /// <summary>Gets how many files there are.</summary>
    [ObservableProperty]
    public partial double Total { get; private set; } = 1;

    /// <summary>
    /// Shows what is in a pack and, if the user wants it, adds its sounds on a new board.
    /// </summary>
    /// <param name="path">The pack file.</param>
    /// <returns>The new board, or <see langword="null"/> if nothing was added. The user knows why.</returns>
    public async Task<Board?> ImportAsync(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (_services.Session.EditObstacle is { } obstacle)
        {
            _services.Notices.Show(obstacle);
            return null;
        }

        if (!TryBegin())
        {
            return null;
        }

        try
        {
            // The same open file from the first look to the end, so that what the user agreed to is what is added.
            using var pack = await SoundPack.OpenAsync(path);
            if (await _services.Dialogs.ShowAsync(PackDialogs.CreateImport(pack)) != FAContentDialogResult.Primary)
            {
                return null;
            }

            return await RunAsync(
                PackImport.CountFiles(pack),
                (completed, total) => $"Importing a sound pack: {completed} of {total}",
                (progress, cancellationToken) => _services.Session.ImportPackAsync(pack, progress, cancellationToken));
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (PackException exception)
        {
            _services.Log.Write($"A sound pack was refused: {exception.Message}");
            await _services.Dialogs.ShowAsync(PackDialogs.CreateNote(ImportFailed, PackDialogs.DescribeImport(exception)));
        }
        catch (Exception exception)
        {
            _services.Log.Write($"A sound pack could not be imported: {AppLog.Describe(exception)}.");
            await _services.Dialogs.ShowAsync(PackDialogs.CreateNote(ImportFailed, exception is IOException or UnauthorizedAccessException
                ? "The file could not be read, or there is no room for its sounds on this drive. Nothing was added."
                : "Something went wrong. Nothing was added."));
        }
        finally
        {
            _isBusy = false;
        }

        return null;
    }

    /// <summary>
    /// Asks what to write into a pack and where to save it, and then writes it.
    /// </summary>
    /// <param name="name">The name to begin with.</param>
    /// <param name="sounds">The sounds, in their order.</param>
    public async Task ExportAsync(string name, IReadOnlyList<SoundId> sounds)
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(sounds);

        if (!TryBegin())
        {
            return;
        }

        try
        {
            var export = await _services.Session.PrepareExportAsync(sounds);
            var form = new PackForm(name);
            if (await _services.Dialogs.ShowAsync(PackDialogs.CreateExport(export, form)) != FAContentDialogResult.Primary)
            {
                return;
            }

            var about = form.Info;
            about = string.IsNullOrWhiteSpace(about.Name) ? about with { Name = name } : about;
            if (await PickTarget(SuggestFileName(about.Name!)) is not { } path)
            {
                return;
            }

            await RunAsync(
                export.Sounds.Length,
                (completed, total) => $"Saving a sound pack: {completed} of {total}",
                async (progress, cancellationToken) =>
                {
                    await _services.Session.ExportAsync(export, path, about, progress, cancellationToken);
                    return true;
                });
            _services.Notices.Show($"{Path.GetFileName(path)} was saved.", "Open folder", () => _ = OpenFolderAsync(path));
        }
        catch (OperationCanceledException)
        {
            // Nothing is left of it.
        }
        catch (PackException exception)
        {
            _services.Log.Write($"A sound pack could not be made: {exception.Message}");
            await _services.Dialogs.ShowAsync(PackDialogs.CreateNote(ExportFailed, PackDialogs.DescribeExport(exception)));
        }
        catch (Exception exception)
        {
            _services.Log.Write($"A sound pack could not be saved: {AppLog.Describe(exception)}.");
            await _services.Dialogs.ShowAsync(PackDialogs.CreateNote(ExportFailed, exception is IOException or UnauthorizedAccessException
                ? "It could not be written there. The drive may be full, or SoundNation may not be allowed to write to this folder. Try another one."
                : "Something went wrong."));
        }
        finally
        {
            _isBusy = false;
        }
    }

    /// <summary>
    /// Makes a file name out of a pack's name.
    /// </summary>
    internal static string SuggestFileName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = string.Concat(name.Select(character => invalid.Contains(character) ? ' ' : character)).Trim(' ', '.');
        return (cleaned.Length > 0 ? cleaned : "Sounds") + SoundPack.Extension;
    }

    // Dialogs of two packs at once would only confuse.
    private bool TryBegin()
    {
        if (_isBusy)
        {
            _services.Notices.Show("SoundNation is still busy with another sound pack.");
            return false;
        }

        _isBusy = true;
        return true;
    }

    private async Task<T> RunAsync<T>(int total, Func<int, int, string> describe, Func<IProgress<int>, CancellationToken, Task<T>> work)
    {
        using var cancellation = new CancellationTokenSource();
        _cancellation = cancellation;
        (Completed, Total, Text) = (0, Math.Max(total, 1), describe(0, total));
        IsRunning = true;
        try
        {
            return await work(new Progress<int>(Report), cancellation.Token);
        }
        finally
        {
            _cancellation = null;
            IsRunning = false;
        }

        void Report(int completed)
        {
            // The last ones can come after the end.
            if (_cancellation == cancellation)
            {
                (Completed, Text) = (completed, describe(completed, total));
            }
        }
    }

    private async Task OpenFolderAsync(string path)
    {
        var folder = Path.GetDirectoryName(path)!;
        if (!await _services.Dialogs.OpenAsync(new Uri(folder)))
        {
            _services.Notices.Show($"The folder could not be opened. It is {folder}");
        }
    }

    [RelayCommand]
    private void Cancel() => _cancellation?.Cancel();
}
