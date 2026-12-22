using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using SoundNation.App.Services;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;

namespace SoundNation.App.ViewModels.Pages;

/// <summary>
/// One app in the mixer. It stays the same object as long as the app has sound, whichever channel it is in.
/// </summary>
internal sealed partial class MixerAppViewModel : ViewModelBase
{
    // This much quieter than the faders say, or a quarter of what they say, and a user would wonder why.
    private const int Surprise = 10;

    private static readonly HashSet<string> Browsers =
        ["arc.exe", "brave.exe", "chrome.exe", "chromium.exe", "firefox.exe", "librewolf.exe", "msedge.exe", "opera.exe", "vivaldi.exe", "waterfox.exe", "zen.exe"];

    private readonly IMixer _mixer;
    private readonly ProgramIcons _icons;
    private string? _iconPath;

    public MixerAppViewModel(IMixer mixer, ProgramIcons icons, MixerApp app)
    {
        (_mixer, _icons, App) = (mixer, icons, app);
        Refresh(app);
    }

    /// <summary>Gets the app as it is now.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(
        nameof(Name),
        nameof(MuteName),
        nameof(Level),
        nameof(IsMuted),
        nameof(IsLeftAlone),
        nameof(CanChange),
        nameof(IsActive),
        nameof(HasOwnLevel),
        nameof(OwnLevelText),
        nameof(HasMuteMark),
        nameof(IsOutside))]
    public partial MixerApp App { get; private set; }

    public string Name => App.Name;

    public string MuteName => Texts.Mixer_MuteNamed.With(Name);

    public bool IsSystemSounds => App.Key == MixerApp.SystemSoundsKey;

    /// <summary>Gets a value indicating whether to say that all tabs are one app.</summary>
    public bool IsBrowser => Browsers.Contains(App.Key);

    /// <summary>Gets a value indicating whether it plays something now.</summary>
    public bool IsActive => App.IsActive;

    /// <summary>Gets or sets its own level. 1 is 100 %.</summary>
    public double Level
    {
        get => App.Mix.Percent / 100.0;
        set
        {
            var percent = (int)Math.Round(value * 100);
            if (percent != App.Mix.Percent)
            {
                _mixer.SetApp(App.Key, App.Mix with { Percent = percent });
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether it alone is muted.</summary>
    public bool IsMuted
    {
        get => App.Mix.IsMuted;
        set
        {
            if (value != IsMuted)
            {
                _mixer.SetApp(App.Key, App.Mix with { IsMuted = value });
            }
        }
    }

    /// <summary>Gets or sets a value indicating whether SoundNation does not change it.</summary>
    public bool IsLeftAlone
    {
        get => App.IsLeftAlone;
        set
        {
            if (value != IsLeftAlone)
            {
                _mixer.SetLeftAlone(App.Key, value);
            }
        }
    }

    public bool CanChange => !IsLeftAlone;

    // The marks beside its name. While it is left alone, the others mean nothing.

    /// <summary>Gets a value indicating whether to show its own level, which is not 100 %.</summary>
    public bool HasOwnLevel => CanChange && !IsMuted && App.Mix.Percent != 100;

    public string OwnLevelText => Texts.Level_Percent.With(App.Mix.Percent);

    /// <summary>Gets a value indicating whether to show that it is muted.</summary>
    public bool HasMuteMark => CanChange && IsMuted;

    /// <summary>Gets a value indicating whether to show that something else than SoundNation changed it.</summary>
    public bool IsOutside => CanChange && App.Sessions.Any(session => session.IsOutside);

    /// <summary>Gets what the marks say, or <see langword="null"/> without any.</summary>
    [ObservableProperty]
    public partial string? StateText { get; private set; }

    /// <summary>Gets what Windows has for it, with a line for each device.</summary>
    [ObservableProperty]
    public partial string? WindowsText { get; private set; }

    /// <summary>Gets its icon, or <see langword="null"/> while there is none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NeedsSymbol))]
    public partial Bitmap? Icon { get; private set; }

    /// <summary>Gets a value indicating whether a plain symbol is in place of the icon.</summary>
    public bool NeedsSymbol => Icon is null && !IsSystemSounds;

    /// <summary>Gets or sets how loud it is now.</summary>
    [ObservableProperty]
    public partial double Peak { get; set; }

    /// <summary>
    /// Shows how the app is now. The balance and the channel's fader are part of that.
    /// </summary>
    /// <param name="app">The app.</param>
    public void Refresh(MixerApp app)
    {
        ArgumentNullException.ThrowIfNull(app);

        App = app;

        // Whole sentences, one after another.
        IEnumerable<string?> marks =
        [
            IsLeftAlone ? Texts.Mixer_StateLeftAlone : null,
            HasMuteMark ? Texts.Mixer_StateMuted : null,
            HasOwnLevel ? Texts.Mixer_StateLevel.With(App.Mix.Percent) : null,
            IsOutside ? Texts.Mixer_StateOutside : null,
        ];
        var sentences = marks.OfType<string>().ToList();
        StateText = sentences.Count > 0 ? string.Join(' ', sentences) : null;
        WindowsText = string.Join('\n', app.Sessions.Select(Describe).Distinct());
        if (app.ExecutablePath is { } path && path != _iconPath)
        {
            _iconPath = path;
            _ = LoadIconAsync(path);
        }
    }

    private string Describe(MixerSession session)
    {
        var (device, (percent, isMuted), isOutside, _) = session;
        if (isOutside)
        {
            return isMuted ? Texts.Mixer_WindowsMutedOutside.With(device) : Texts.Mixer_WindowsOutside.With(device, percent);
        }

        // Where SoundNation changed nothing, what Windows has now is also what it had before.
        var state = _mixer.State;
        var change = state.Changes.FirstOrDefault(change => change.AppName == Name && change.DeviceName == device && change.Now == session.Level);
        var before = change?.Before ?? session.Level;
        if (isMuted)
        {
            return before.IsMuted ? Texts.Mixer_WindowsMutedBefore.With(device) : Texts.Mixer_WindowsMuted.With(device);
        }

        var balance = App.Channel switch
        {
            MixerChannel.Game => 100 - Math.Max(0, state.Balance),
            MixerChannel.Chat => 100 + Math.Min(0, state.Balance),
            _ => 100,
        };
        var faders = App.Mix.Percent * state[App.Channel].Percent * balance / 10_000;
        return CanChange && before.Percent < 100 && percent < faders - Math.Min(Surprise, faders / 4)
            ? Texts.Mixer_WindowsBefore.With(device, percent, before.Percent)
            : Texts.Mixer_Windows.With(device, percent);
    }

    private async Task LoadIconAsync(string path)
    {
        var icon = await _icons.GetAsync(path);
        if (path == _iconPath)
        {
            Icon = icon;
        }
    }
}
