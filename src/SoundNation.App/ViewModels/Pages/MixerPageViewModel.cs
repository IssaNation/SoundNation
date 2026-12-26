using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FluentAvalonia.UI.Controls;
using SoundNation.App.Profiles;
using SoundNation.App.Services;
using SoundNation.App.Views.Pages;
using SoundNation.Audio;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;
using SoundNation.Core.Settings;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// The mixer: the four channels with their apps, the microphone and the sounds.
/// </summary>
internal sealed partial class MixerPageViewModel : PageViewModel
{
    private static readonly Uri WindowsMixer = new("ms-settings:apps-volume");

    private readonly AppServices _services;
    private readonly IMixer _mixer;
    private readonly ProgramIcons _icons = new();
    private readonly Dictionary<string, MixerAppViewModel> _apps = [];
    private readonly MixerStripViewModel _microphone;
    private readonly MixerStripViewModel _sounds;
    private IDisposable? _poll;
    private IDisposable? _meters;

    public MixerPageViewModel(AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        _services = services;
        _mixer = services.Mixer;
        Profile = new(services.Profiles);
        Output = new(services);
        Channels =
        [
            CreateChannel(MixerChannel.Game, Texts.Mixer_GameEmpty),
            CreateChannel(MixerChannel.Chat, Texts.Mixer_ChatEmpty),
            CreateChannel(MixerChannel.Media, Texts.Mixer_MediaEmpty),
            CreateChannel(MixerChannel.Other, Texts.Mixer_OtherEmpty),
        ];

        var audio = services.Audio;
        _microphone = CreateOwn(
            Texts.Page_Microphone, Texts.Common_MuteMicrophone, EngineChannel.Microphone, () => audio.Microphone, AppPage.Microphone, Texts.Mixer_OpenMicrophone);
        _sounds = CreateOwn(
            Texts.Mixer_Sounds, Texts.Mixer_MuteNamed.With(Texts.Mixer_Sounds), EngineChannel.Sounds, () => audio.Sounds, AppPage.Soundboard, Texts.Mixer_OpenSoundboard);
        Own = [_microphone, _sounds];
    }

    /// <summary>Gets the strips of the channels, in their order.</summary>
    public IReadOnlyList<MixerStripViewModel> Channels { get; }

    /// <summary>Gets the list of profiles.</summary>
    public ProfileChoiceViewModel Profile { get; }

    /// <summary>Gets the list of outputs.</summary>
    public OutputPickerViewModel Output { get; }

    /// <summary>Gets the strips of what SoundNation plays itself.</summary>
    public IReadOnlyList<MixerStripViewModel> Own { get; }

    /// <summary>Gets or sets the balance, from -100 (only the game) to 100 (only the chat).</summary>
    public double Balance
    {
        get => _mixer.State.Balance;
        set
        {
            var balance = (int)Math.Round(value);
            if (balance != _mixer.State.Balance)
            {
                _mixer.SetBalance(balance);
            }
        }
    }

    /// <summary>Gets what the balance does, or <see langword="null"/> in the middle.</summary>
    public string? BalanceText => _mixer.State.Balance switch
    {
        0 => null,
        -100 => Texts.Mixer_OnlyGame,
        100 => Texts.Mixer_OnlyChat,
        < 0 and var balance => Texts.Mixer_ChatQuieter.With(-balance),
        var balance => Texts.Mixer_GameQuieter.With(balance),
    };

    /// <summary>Gets or sets a value indicating whether everything is muted.</summary>
    public bool IsAllMuted
    {
        get => _mixer.State.IsAllMuted;
        set
        {
            if (value != IsAllMuted)
            {
                _mixer.SetAllMuted(value);
            }
        }
    }

    /// <summary>Gets what it means that everything is muted, or <see langword="null"/> while it is not.</summary>
    public string? AllMutedText
    {
        get
        {
            if (!IsAllMuted)
            {
                return null;
            }

            // Not everything can be, and the microphone has a mute of its own. Nobody may think that they are not heard when they are.
            var isMicrophoneOn = _services.Audio is { IsMicrophoneOn: true, Microphone.Muted: false };
            List<string> sentences = [!CanMix ? Texts.Mixer_AllMutedNotApps : isMicrophoneOn ? Texts.Mixer_AllMutedNotMicrophone : Texts.Mixer_AllMuted];
            if (isMicrophoneOn)
            {
                sentences.Add(Texts.Mixer_AllMutedMicrophoneOn);
            }

            if (CanMix && _mixer.State.Apps.Any(app => app.IsLeftAlone || app.Sessions.Any(session => session is { IsOutside: true, Level.IsMuted: false })))
            {
                sentences.Add(Texts.Mixer_AllMutedNotAll);
            }

            return string.Join(' ', sentences);
        }
    }

    /// <summary>Gets the devices to drop an app on, while one is dragged that can be sent to another device.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<MixerDropDevice> DropDevices { get; private set; } = [];

    /// <summary>Gets why apps cannot be changed, or <see langword="null"/>.</summary>
    public string? ProblemText => _mixer.State.Problem switch
    {
        MixerProblem.NoAccess => Texts.Mixer_NoAccess,
        MixerProblem.NoJournal => Texts.Mixer_NoJournal,
        _ => null,
    };

    /// <summary>Gets what restoring does, for the question before it.</summary>
    public string RestoreText =>
        _mixer.State.DeviceChanges.Any(change => !change.IsRunning) ? $"{Texts.Mixer_RestoreText} {Texts.MixerDevice_RestoreLater}" : Texts.Mixer_RestoreText;

    /// <summary>Gets a value indicating whether apps can be changed.</summary>
    public bool CanMix => _mixer.State.Problem == MixerProblem.None;

    public override void OnNavigatedTo()
    {
        Profile.Open();
        Output.Open();
        _mixer.Changed += OnChanged;
        _services.Audio.Changed += OnChanged;
        _services.Settings.Changed += OnChanged;
        _services.Devices.Changed += OnChanged;
        _services.Poll.WindowVisibleChanged += OnWindowVisibleChanged;
        _poll = _services.Poll.Register(frame => _microphone.Peak = frame.Microphone);
        OnChanged(this, EventArgs.Empty);
        OnWindowVisibleChanged(this, EventArgs.Empty);
        _ = _services.Devices.Load();
    }

    public override void OnNavigatedFrom()
    {
        Profile.Close();
        Output.Close();
        _mixer.Changed -= OnChanged;
        _services.Audio.Changed -= OnChanged;
        _services.Settings.Changed -= OnChanged;
        _services.Devices.Changed -= OnChanged;
        _services.Poll.WindowVisibleChanged -= OnWindowVisibleChanged;
        _poll?.Dispose();
        _poll = null;
        StopMeters();
    }

    /// <summary>
    /// Puts an app into another channel.
    /// </summary>
    public void Move(MixerAppViewModel app, MixerChannel channel)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (app.App.Channel != channel)
        {
            _mixer.Move(app.App.Key, channel);
        }
    }

    /// <summary>
    /// Shows the devices that an app can be dropped on, or hides them.
    /// </summary>
    /// <param name="app">The app that is dragged, or <see langword="null"/>.</param>
    public void ShowDropDevices(MixerAppViewModel? app) =>
        DropDevices = app is { HasDevices: true, CanChange: true }
            ? [.. app.Devices.Where(device => !device.IsMissing && device != app.Device).Select(device => new MixerDropDevice(device))]
            : [];

    /// <summary>
    /// Sends an app to a device.
    /// </summary>
    public void Send(MixerAppViewModel app, MixerDropDevice device)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(device);
        _mixer.SetDevice(app.App.Key, device.Id);
    }

    private MixerStripViewModel CreateChannel(MixerChannel channel, string emptyText)
    {
        var name = channel switch
        {
            MixerChannel.Game => Texts.Mixer_Game,
            MixerChannel.Chat => Texts.Mixer_Chat,
            MixerChannel.Media => Texts.Mixer_Media,
            _ => Texts.Mixer_Other,
        };
        return new(
            name,
            Texts.Mixer_MuteNamed.With(name),
            () => (_mixer.State[channel].Percent / 100.0, _mixer.State[channel].IsMuted),
            level => _mixer.SetChannel(channel, _mixer.State[channel] with { Percent = (int)Math.Round(level * 100) }),
            isMuted => _mixer.SetChannel(channel, _mixer.State[channel] with { IsMuted = isMuted }))
        {
            Channel = channel,
            EmptyText = emptyText,
        };
    }

    private MixerStripViewModel CreateOwn(string name, string muteName, EngineChannel channel, Func<ChannelMix> read, AppPage page, string linkText)
    {
        var isMicrophone = channel == EngineChannel.Microphone;
        return new(
            name,
            muteName,
            () => (read().Level, read().Muted),
            level => _services.Audio.SetLevel(channel, level),
            isMuted => _services.Audio.SetMuted(channel, isMuted))
        {
            IsMicrophone = isMicrophone,

            // The engine measures no sounds by themselves.
            HasMeter = isMicrophone,

            // As on the Microphone page.
            Maximum = isMicrophone ? 2 : 1,
            LinkText = linkText,
            LinkCommand = new RelayCommand(() => _services.NavigateTo(page)),
        };
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        var state = _mixer.State;
        foreach (var key in _apps.Keys.Except(state.Apps.Select(app => app.Key)).ToList())
        {
            _apps.Remove(key);
        }

        foreach (var app in state.Apps)
        {
            if (_apps.TryGetValue(app.Key, out var known))
            {
                known.Refresh(app);
            }
            else
            {
                _apps.Add(app.Key, new(_services, _icons, OpenWindowsMixerCommand, app));
            }
        }

        foreach (var strip in Channels)
        {
            strip.Refresh(state.IsAllMuted, CanMix, CanMix);
            strip.ShowApps([.. state.Apps.Where(app => app.Channel == strip.Channel).Select(app => _apps[app.Key])]);
        }

        // Its own mute is on while everything is muted, and stays on afterwards.
        var isMicrophoneOn = _services.Audio.IsMicrophoneOn;
        _microphone.Refresh(isAllMuted: false, canMute: isMicrophoneOn, note: isMicrophoneOn ? null : Texts.Mixer_MicrophoneOff);
        _sounds.Refresh(state.IsAllMuted);

        OnPropertyChanged(nameof(Balance));
        OnPropertyChanged(nameof(BalanceText));
        OnPropertyChanged(nameof(IsAllMuted));
        OnPropertyChanged(nameof(AllMutedText));
        OnPropertyChanged(nameof(ProblemText));
        OnPropertyChanged(nameof(CanMix));
        ResetBalanceCommand.NotifyCanExecuteChanged();
    }

    // Nothing is measured for a window that nobody sees.
    private void OnWindowVisibleChanged(object? sender, EventArgs e)
    {
        if (_services.Poll.IsWindowVisible)
        {
            _meters ??= _mixer.WatchMeters(ShowMeters);
        }
        else
        {
            StopMeters();
        }
    }

    private void StopMeters()
    {
        _meters?.Dispose();
        _meters = null;
        foreach (var strip in Channels)
        {
            strip.Peak = 0;
        }

        foreach (var app in _apps.Values)
        {
            app.Peak = 0;
        }
    }

    private void ShowMeters(MixerMeters meters)
    {
        foreach (var strip in Channels)
        {
            strip.Peak = meters.Channels[(int)strip.Channel!];
            foreach (var app in strip.Apps)
            {
                app.Peak = meters.Apps.GetValueOrDefault(app.App.Key);
            }
        }
    }

    private bool CanResetBalance() => CanMix && _mixer.State.Balance != 0;

    [RelayCommand(CanExecute = nameof(CanResetBalance))]
    private void ResetBalance() => _mixer.SetBalance(0);

    [RelayCommand]
    private void OpenWindowsMixer() => _ = _services.Dialogs.OpenAsync(WindowsMixer);

    [RelayCommand]
    private async Task ShowChangesAsync()
    {
        // Somebody can have chosen another device in Windows since.
        await _mixer.LookAtDeviceAsync(null);
        var rows = _mixer.State.Changes.Select(change => new MixerChangeRow(_services.DeviceNames, change)).ToList();
        var devices = _mixer.State.DeviceChanges.Select(change => new MixerDeviceRow(_services, change)).ToList();
        var isClosed = false;
        var answer = await _services.Dialogs.ShowAsync(new()
        {
            Title = Texts.Mixer_ChangesTitle,
            Content = new MixerChanges(rows, devices, KeepAsync),
            PrimaryButtonText = Texts.Mixer_Restore,
            IsPrimaryButtonEnabled = rows.Count + devices.Count > 0,
            CloseButtonText = Texts.Common_Close,
            DefaultButton = FAContentDialogButton.Close,
        });
        isClosed = true;
        if (answer == FAContentDialogResult.Primary)
        {
            await RestoreAsync();
        }

        async Task<bool> KeepAsync(string program)
        {
            var isKept = await _mixer.KeepDeviceAsync(program);
            if (!isKept && isClosed)
            {
                // The dialog cannot say it any more.
                _services.Notices.Show(Texts.MixerDevice_NotKept.With(devices.First(row => row.Program == program).App));
            }

            return isKept;
        }
    }

    [RelayCommand]
    private async Task RestoreAsync()
    {
        if (await _services.Dialogs.ConfirmAsync(Texts.Mixer_RestoreTitle, RestoreText, Texts.Mixer_RestoreConfirm))
        {
            var isDone = await _mixer.RestoreAsync();
            var state = _mixer.State;
            var text = isDone ? Texts.Mixer_Restored
                : state is { Changes.IsEmpty: true, Problem: MixerProblem.None, DeviceChanges.IsEmpty: false } && state.DeviceChanges.All(change => change.IsToPutBack) ? Texts.MixerDevice_RestoredLater
                : Texts.Mixer_RestoreFailed;
            _services.Notices.Show(!state.AreDeviceNotesSaved && state.DeviceChanges.Any(change => change.IsToPutBack) ? $"{Texts.MixerDevice_NotSaved} {text}" : text);
        }
    }
}
