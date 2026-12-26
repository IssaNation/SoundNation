using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Profiles;
using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.Profiles;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The profiles: which there are, which one is on, and what is in the selected one.
/// </summary>
internal sealed partial class ProfilesPageViewModel : PageViewModel
{
    private readonly AppServices _services;
    private readonly ProfileControl _profiles;
    private readonly ProgramIcons _icons = new();

    // A profile that is not among them has just been made, here or on the Mixer page.
    private HashSet<string> _known;
    private bool _isRefreshing;

    public ProfilesPageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        _profiles = services.Profiles;
        _known = [.. _profiles.All.Select(profile => profile.Id)];
        Parts =
        [
            new(ProfilePart.Volumes, Texts.Profiles_Volumes, Texts.Profiles_VolumesHint, SetOwn),
            new(ProfilePart.Voice, Texts.Profiles_Voice, Texts.Profiles_VoiceHint, SetOwn),
            new(ProfilePart.Changer, Texts.Profiles_Changer, Texts.Profiles_ChangerHint, SetOwn),
            new(ProfilePart.Microphone, Texts.Profiles_Microphone, Texts.Profiles_MicrophoneHint, SetOwn),
            new(ProfilePart.Board, Texts.Profiles_Board, Texts.Profiles_BoardHint, SetOwn),
        ];
    }

    /// <summary>Gets "Everyday" and the profiles. A row stays the same one while its profile exists.</summary>
    public ObservableCollection<ProfileRow> Rows { get; } = [new(null)];

    /// <summary>Gets a value indicating whether there is no profile yet.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(About))]
    public partial bool IsEmpty { get; private set; } = true;

    /// <summary>Gets what a profile is, for the title. While there is none, the page says that itself.</summary>
    public string? About => IsEmpty ? null : Texts.Profiles_About;

    /// <summary>Gets why a profile is on that the user did not choose, or <see langword="null"/>.</summary>
    [ObservableProperty]
    public partial string? Reason { get; private set; }

    /// <summary>Gets or sets the row whose profile is shown below. The list sets <see langword="null"/> while its rows change.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProfile))]
    public partial ProfileRow? Selected { get; set; }

    /// <summary>Gets a value indicating whether a profile is selected, and not "Everyday".</summary>
    public bool HasProfile => Selected is { IsEveryday: false };

    /// <summary>Gets a value indicating whether the user can choose the selected one: it is not on, or only because of its game.</summary>
    [ObservableProperty]
    public partial bool CanUse { get; private set; }

    /// <summary>Gets the text on the button that chooses it.</summary>
    public string UseText => IsOnForGame ? Texts.Profiles_KeepOn : Texts.Outputs_Use;

    /// <summary>Gets the name of that button.</summary>
    public string UseName => (IsOnForGame ? Texts.Profiles_KeepOnNamed : Texts.Outputs_UseNamed).With(Selected?.Name);

    /// <summary>Gets the name of the button for what else can be done with it.</summary>
    public string MoreName => Texts.Outputs_MoreFor.With(Selected?.Name);

    /// <summary>Gets the games that turn the selected one on.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<ProgramRow> Games { get; private set; } = [];

    /// <summary>Gets the switches for what it keeps for itself.</summary>
    public IReadOnlyList<ProfilePartRow> Parts { get; }

    /// <summary>Gets the devices it can switch the output to, after "As usual".</summary>
    [ObservableProperty]
    public partial IReadOnlyList<DeviceChoice> Devices { get; private set; } = [];

    /// <summary>Gets or sets the one it switches to. The list sets <see langword="null"/> while its lines change.</summary>
    [ObservableProperty]
    public partial DeviceChoice? Device { get; set; }

    /// <summary>Gets why it does not switch to the device, or <see langword="null"/> if it does.</summary>
    [ObservableProperty]
    public partial string? DeviceProblem { get; private set; }

    // Whether the selected one is on, but not because the user chose it.
    private bool IsOnForGame => _profiles.IsOnForGame && _profiles.Active?.Id == Selected?.Id;

    private ProfileSettings? Profile => _services.Settings.Current.Profiles.Find(Selected?.Id);

    /// <inheritdoc/>
    public override void OnNavigatedTo()
    {
        _profiles.Changed += OnChanged;
        _services.Devices.Changed += OnChanged;
        OnChanged(this, EventArgs.Empty);
        _ = _services.Devices.Load();
    }

    /// <inheritdoc/>
    public override void OnNavigatedFrom()
    {
        _profiles.Changed -= OnChanged;
        _services.Devices.Changed -= OnChanged;
    }

    /// <summary>
    /// Makes a profile, after asking for its game or else for its name. It is selected then.
    /// </summary>
    /// <returns>Whether there is one more.</returns>
    public async Task<bool> CreateAsync()
    {
        var picker = new ProgramPickerViewModel(_services, _icons, profile: null);
        switch (await _services.Dialogs.ShowAsync(ProgramPicker.CreateDialog(picker)))
        {
            case FAContentDialogResult.Primary when picker.Chosen is { } program:
                _profiles.Create(_profiles.FindFreeName(program.Name), program.ToProgram());
                return true;
            case FAContentDialogResult.Secondary when await AskNameAsync(null) is { } name:
                _profiles.Create(name);
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// Asks for another name for the selected profile.
    /// </summary>
    public async Task RenameAsync()
    {
        if (Profile is { } profile && await AskNameAsync(profile) is { } name)
        {
            _profiles.Rename(profile.Id, name);
        }
    }

    /// <summary>
    /// Deletes the selected profile after a question. The one after it is selected then, or else the one before.
    /// </summary>
    /// <returns>Whether it was deleted.</returns>
    public async Task<bool> DeleteAsync()
    {
        if (Profile is not { } profile)
        {
            return false;
        }

        // If it is on, the user wants to know what goes on in its place.
        var next = _profiles.Chosen?.Id == profile.Id ? null : _profiles.Chosen;
        var text = _profiles.Active?.Id == profile.Id ? Texts.Profiles_DeleteTextOn.With(ProfileTexts.NameOf(next)) : Texts.Profiles_DeleteText;
        if (!await _services.Dialogs.ConfirmAsync(Texts.Common_DeleteNamed.With(ProfileTexts.NameOf(profile)), text, Texts.Common_Delete))
        {
            return false;
        }

        _profiles.Delete(profile.Id);
        return true;
    }

    /// <summary>
    /// Takes a game out of the selected profile.
    /// </summary>
    public void RemoveGame(ProgramRow game)
    {
        ArgumentNullException.ThrowIfNull(game);
        if (Profile is { } profile)
        {
            _profiles.SetPrograms(profile.Id, profile.Programs.Remove(game.Key));
        }
    }

    [RelayCommand]
    private void Use() => _profiles.Choose(Selected?.Id);

    [RelayCommand]
    private async Task AddGameAsync()
    {
        if (Profile is not { Id: var id })
        {
            return;
        }

        var picker = new ProgramPickerViewModel(_services, _icons, id);
        if (await _services.Dialogs.ShowAsync(ProgramPicker.CreateDialog(picker)) == FAContentDialogResult.Primary
            && picker.Chosen is { } program)
        {
            _profiles.AddProgram(id, program.ToProgram());
        }
    }

    partial void OnSelectedChanged(ProfileRow? value)
    {
        if (!_isRefreshing && value is not null)
        {
            ShowSelected();
        }
    }

    partial void OnDeviceChanged(DeviceChoice? value)
    {
        // One that is not connected can only be the one that is chosen already.
        if (!_isRefreshing && value is { IsMissing: false } && Profile is { } profile)
        {
            _profiles.SetPlayOn(profile.Id, value.Device is { } device ? new() { DeviceId = device.Id, Name = device.Name } : null);
        }
    }

    private void SetOwn(ProfilePart part, bool isOwn)
    {
        if (Profile is { } profile)
        {
            _profiles.SetOwn(profile.Id, part, isOwn);
        }
    }

    private Task<string?> AskNameAsync(ProfileSettings? renamed) => NameDialog.AskAsync(
        _services.Dialogs,
        renamed is null ? Texts.Profiles_New : Texts.Profiles_Rename,
        renamed?.Name,
        name => _profiles.IsTaken(name, renamed?.Id),
        Texts.Profiles_NameTaken);

    private void OnChanged(object? sender, EventArgs e)
    {
        _isRefreshing = true;
        var profiles = _profiles.All;
        var before = Selected;
        var place = before is null ? 0 : Rows.IndexOf(before);
        foreach (var gone in Rows.Where(row => !row.IsEveryday && !profiles.Any(profile => profile.Id == row.Id)).ToList())
        {
            Rows.Remove(gone);
        }

        // New ones come last, and nothing sorts them.
        foreach (var profile in profiles.Where(profile => !Rows.Any(row => row.Id == profile.Id)))
        {
            Rows.Add(new(profile.Id));
        }

        foreach (var row in Rows)
        {
            var profile = profiles.FirstOrDefault(profile => profile.Id == row.Id);
            row.Refresh(profile, CreateGames(profile), isOn: row.Id == _profiles.Active?.Id, _icons);
        }

        var made = profiles.LastOrDefault(profile => !_known.Contains(profile.Id));
        _known = [.. profiles.Select(profile => profile.Id)];
        Selected = made is not null ? Rows.First(row => row.Id == made.Id)
            : before is null ? Rows.First(row => row.Id == _profiles.Active?.Id)
            : Rows.Contains(before) ? before
            : Rows[Math.Min(place, Rows.Count - 1)];
        IsEmpty = profiles.IsEmpty;
        Reason = _profiles.IsOnForGame ? Texts.Profiles_ForGameLong.With(ProfileTexts.NameOf(_profiles.Active), ProfileTexts.NameOf(_profiles.Chosen)) : null;
        ShowSelected();
    }

    private void ShowSelected()
    {
        _isRefreshing = true;
        var profile = Profile;
        CanUse = _profiles.Active?.Id != profile?.Id || IsOnForGame;
        var games = CreateGames(profile);
        if (!games.Select(game => (game.Key, game.Path)).SequenceEqual(Games.Select(game => (game.Key, game.Path))))
        {
            Games = games;
        }

        if (profile is not null)
        {
            foreach (var part in Parts)
            {
                part.Refresh(profile);
            }

            ShowDevices(profile);
        }

        OnPropertyChanged(nameof(UseText));
        OnPropertyChanged(nameof(UseName));
        OnPropertyChanged(nameof(MoreName));
        _isRefreshing = false;
    }

    private void ShowDevices(ProfileSettings profile)
    {
        var names = _services.DeviceNames;
        List<DeviceChoice> choices =
        [
            new(null, Texts.Profiles_AsUsual, null),
            .. _services.Devices.Outputs.Select(device => new DeviceChoice(device.Id, names.Of(device.Id, device.Name), device)),
        ];
        var isForOthers = false;
        if (profile.PlayOn is { DeviceId: { Length: > 0 } id } chosen && !choices.Exists(IsChosen))
        {
            // Connected all the same, if it has become the one that others hear.
            var name = names.Of(id, chosen.Name) ?? Texts.Device_Unknown;
            var connected = _services.Devices.Playback.FirstOrDefault(device => string.Equals(device.Id, id, StringComparison.OrdinalIgnoreCase));
            choices.Add(new(id, connected is null && _services.Devices.IsLoaded ? Texts.Device_Absent.With(name) : name, connected));
            isForOthers = connected is not null;
        }

        if (!choices.SequenceEqual(Devices))
        {
            Devices = choices;
        }

        Device = choices.Find(IsChosen) ?? choices[0];
        DeviceProblem = isForOthers ? Texts.Profiles_PlayOnForOthers : _services.Devices.IsLoaded && Device.IsMissing ? Texts.Profiles_PlayOnMissing : null;

        bool IsChosen(DeviceChoice choice) => string.Equals(choice.Id, profile.PlayOn?.DeviceId, StringComparison.OrdinalIgnoreCase);
    }

    private List<ProgramRow> CreateGames(ProfileSettings? profile)
    {
        List<ProgramRow> games = [];
        foreach (var key in profile?.Programs ?? [])
        {
            // The mixer knows where it is now. What the user chose can be from before an update.
            var (known, app) = (_services.Settings.Current.Profiles.Programs.GetValueOrDefault(key), _services.Mixer.State.Apps.FirstOrDefault(app => app.Key == key));
            games.Add(new(key, app?.Name ?? known?.Name, app?.ExecutablePath ?? known?.Path, _icons));
        }

        return games;
    }
}
