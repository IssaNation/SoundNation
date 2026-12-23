using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Services;
using SoundNation.App.VoiceChanging;
using SoundNation.Core.Localization;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.App.ViewModels.Pages;

/// <content>
/// Getting the engine and free voices from the internet.
/// </content>
internal sealed partial class VoiceChangerCardViewModel
{
    /// <summary>Gets what is needed, and what SoundNation can do about it.</summary>
    public static string NeedsText => Texts.VoiceChanger_Needs.With(FileSize.Describe(EngineList.Current.DownloadBytes), FileSize.Describe(EngineList.Current.InstalledBytes));

    /// <summary>Gets a value indicating whether the engine is being fetched or was begun. What the user is looking for meanwhile comes first.</summary>
    public bool HasFetch => Fetch != FetchState.None && (_search is null || Fetch == FetchState.Running);

    /// <summary>Gets how it is with that, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? FetchText { get; private set; }

    /// <summary>Gets how much of the present step is done, in words, or <see langword="null"/> if nothing counts it.</summary>
    [ObservableProperty]
    public partial string? FetchAmount { get; private set; }

    /// <summary>Gets the same from 0 to 1.</summary>
    [ObservableProperty]
    public partial double Fetched { get; private set; }

    /// <summary>Gets a value indicating whether the engine is being fetched now.</summary>
    public bool IsFetching => HasFetch && Fetch == FetchState.Running;

    /// <summary>Gets a value indicating whether something goes on, so that there is a bar.</summary>
    public bool HasFetchBar => HasFetch && Fetch is FetchState.Running or FetchState.Deleting;

    /// <summary>Gets a value indicating whether nobody knows how long that takes.</summary>
    public bool IsFetchEndless => Fetch == FetchState.Deleting || (IsFetching && Fetching.Progress.Step == InstallStep.Finishing);

    /// <summary>Gets a value indicating whether the user can stop it or go on with it.</summary>
    public bool CanPauseOrContinue => HasFetch && Fetch != FetchState.Deleting;

    /// <summary>Gets the words for that.</summary>
    public string PauseOrContinueText => Fetch switch
    {
        FetchState.Paused => Texts.Engine_Continue,
        FetchState.Failed => Texts.Common_TryAgain,
        _ => Texts.Engine_Pause,
    };

    /// <summary>Gets a value indicating whether something was begun and does not go on by itself.</summary>
    public bool IsFetchStopped => HasFetch && Fetch is FetchState.Paused or FetchState.Failed;

    /// <summary>Gets a value indicating whether to offer to choose the engine's folder.</summary>
    public bool CanChooseEngine => NeedsEngine || (HasFetch && Fetch == FetchState.Paused);

    /// <summary>Gets a value indicating whether there is any of these buttons.</summary>
    public bool CanDecide => NeedsEngine || CanPauseOrContinue;

    /// <summary>Gets a value indicating whether to offer to fetch the engine again.</summary>
    [ObservableProperty]
    public partial bool CanGetAgain { get; private set; }

    /// <summary>Gets a value indicating whether there are free voices to get.</summary>
    public bool HasFreeVoices => _services.VoiceFetching is not null;

    /// <summary>Gets a value indicating whether to point to them, because there is no voice yet.</summary>
    public bool OffersFreeVoices => HasFreeVoices && !HasVoices;

    private IEngineFetching Fetching => _services.EngineFetching;

    // While there is an engine, what is left of another one is of no interest here.
    private FetchState Fetch => Changer.State == VoiceChangingState.NoEngine || Fetching.State == FetchState.Deleting ? Fetching.State : FetchState.None;

    [RelayCommand]
    private async Task GetEngineAsync()
    {
        var offer = await SearchAsync(Texts.Engine_Looking, () => Fetching.LookAsync(null));
        if (FetchTexts.Describe(offer.Card) is { } note)
        {
            await SayAsync(note.Title, note.Text);
            return;
        }

        var form = new EngineForm(
            offer,
            EngineList.Current,
            _services.Dialogs,
            async () => await PickAsync(VoicePick.Place) is { } folder ? await Fetching.LookAsync(folder) : null);
        if (await _services.Dialogs.ShowAsync(form.Dialog) == FAContentDialogResult.Primary)
        {
            Fetching.Start(form.Home);
        }
    }

    // One button for all of it, so that the focus stays on it.
    [RelayCommand]
    private void PauseOrContinue()
    {
        if (Fetch == FetchState.Running)
        {
            Fetching.Pause();
        }
        else
        {
            Fetching.Continue();
        }
    }

    [RelayCommand]
    private async Task DeleteFetchedAsync()
    {
        if (await _services.Dialogs.ConfirmAsync(Texts.Engine_DeleteTitle, Texts.Engine_DeleteText.With(FileSize.Describe(Fetching.Progress.Done)), Texts.Common_Delete))
        {
            await DeleteEngineAsync();
        }
    }

    [RelayCommand]
    private async Task GetEngineAgainAsync()
    {
        if (await _services.Dialogs.ConfirmAsync(
                Texts.Engine_GetAgainTitle,
                WithWarning(Texts.Engine_GetAgainText.With(FileSize.Describe(EngineList.Current.DownloadBytes))),
                Texts.Common_Delete)
            && await DeleteEngineAsync())
        {
            await GetEngineAsync();
        }
    }

    [RelayCommand]
    private async Task GetFreeVoicesAsync()
    {
        if (_services.VoiceFetching is not { } fetching)
        {
            return;
        }

        var form = new FreeVoicesForm(fetching.Catalog, name => IsTaken(name, except: null), _services.Dialogs);
        if (await _services.Dialogs.ShowAsync(form.Dialog) == FAContentDialogResult.Primary)
        {
            var voices = form.Chosen;
            await AddAsync(voices.Length, (progress, cancellation) => fetching.AddAsync(voices, progress, cancellation));
        }
    }

    private async Task<bool> DeleteEngineAsync()
    {
        var isGone = await Fetching.DeleteAsync();
        if (!isGone)
        {
            _services.Notices.Show(Texts.Engine_NotDeleted);
        }

        return isGone;
    }

    private void RefreshFetch()
    {
        var progress = Fetching.Progress;
        FetchText = !HasFetch ? null : Fetch switch
        {
            FetchState.Paused => Texts.Engine_Paused.With(FileSize.Describe(progress.Done), FileSize.Describe(progress.Total)),
            FetchState.Failed => FetchTexts.Describe(Fetching.Problem),
            FetchState.Deleting => Texts.Engine_Deleting,
            _ => progress.Step switch
            {
                InstallStep.Unpacking => Texts.Engine_Unpacking,
                InstallStep.Finishing => Texts.Engine_Finishing,
                _ => Texts.Engine_Downloading,
            },
        };
        FetchAmount = IsFetching ? FetchTexts.Describe(progress, Fetching.TimeLeft) : null;
        Fetched = IsFetching && progress.Total > 0 ? (double)progress.Done / progress.Total : 0;
        OnPropertyChanged(nameof(HasFetch));
        OnPropertyChanged(nameof(IsFetching));
        OnPropertyChanged(nameof(HasFetchBar));
        OnPropertyChanged(nameof(IsFetchEndless));
        OnPropertyChanged(nameof(CanPauseOrContinue));
        OnPropertyChanged(nameof(PauseOrContinueText));
        OnPropertyChanged(nameof(IsFetchStopped));
        OnPropertyChanged(nameof(CanChooseEngine));
        OnPropertyChanged(nameof(CanDecide));
        OnPropertyChanged(nameof(OffersFreeVoices));
    }
}
