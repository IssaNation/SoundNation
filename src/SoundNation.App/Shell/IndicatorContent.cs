using SoundNation.App.Services;
using SoundNation.App.VoiceChanging;
using SoundNation.Core.Localization;
using SoundNation.Core.Mixer;
using SoundNation.Core.Settings;

namespace SoundNation.App.Shell;

/// <summary>
/// What the indicator shows after a hotkey: the thing that changed, and how it is now.
/// </summary>
/// <param name="Name">What it is.</param>
/// <param name="Value">How it is, in words.</param>
/// <param name="From">Where the filled part of the bar begins, from 0 to 1.</param>
/// <param name="To">Where it ends.</param>
internal sealed record IndicatorContent(string Name, string Value, double From = 0, double To = 0)
{
    /// <summary>Gets a value indicating whether there is a bar.</summary>
    public bool HasBar { get; init; }

    /// <summary>Gets a value indicating whether the bar has a middle.</summary>
    public bool IsBalance { get; init; }

    /// <summary>Gets a value indicating whether the bar stands for something that is silent now.</summary>
    public bool IsMuted { get; init; }

    /// <summary>
    /// Describes what a hotkey changed.
    /// </summary>
    /// <param name="action">What the hotkey is for.</param>
    /// <param name="services">The services, after the change.</param>
    /// <returns>The content, or <see langword="null"/> for a hotkey that changes no volume, balance, mute or voice.</returns>
    public static IndicatorContent? For(HotkeyAction action, AppServices services)
    {
        ArgumentNullException.ThrowIfNull(services);

        var audio = services.Audio;
        return action switch
        {
            HotkeyAction.MuteMicrophone => new(Texts.Page_Microphone, audio.Microphone.Muted ? Texts.Level_Muted : Texts.Common_On),
            HotkeyAction.HearYourself => new(Texts.Common_HearYourself, audio.Microphone.Me > 0 ? Texts.Common_On : Texts.Common_Off),
            HotkeyAction.MuteEverything => new(
                Texts.Mixer_MuteAll,
                services.Mixer.State is { IsAllMuted: true, Problem: not MixerProblem.None } ? Texts.Indicator_AllOnNotApps
                    : services.Mixer.State.IsAllMuted ? Texts.Common_On
                    : audio is { IsMicrophoneOn: true, Microphone.Muted: true } ? Texts.Indicator_AllOffMicrophoneMuted
                    : Texts.Common_Off),
            HotkeyAction.VoiceChanger => new(Texts.Indicator_ChangedVoice, DescribeChanger(services)),
            HotkeyAction.GameLouder or HotkeyAction.GameQuieter => ForChannel(MixerChannel.Game, services.Mixer.State),
            HotkeyAction.ChatLouder or HotkeyAction.ChatQuieter => ForChannel(MixerChannel.Chat, services.Mixer.State),
            HotkeyAction.MediaLouder or HotkeyAction.MediaQuieter => ForChannel(MixerChannel.Media, services.Mixer.State),
            HotkeyAction.OtherLouder or HotkeyAction.OtherQuieter => ForChannel(MixerChannel.Other, services.Mixer.State),
            HotkeyAction.BalanceToGame or HotkeyAction.BalanceToChat => ForBalance(services.Mixer.State),
            _ => null,
        };
    }

    /// <summary>
    /// Gets the balance in words.
    /// </summary>
    /// <param name="balance">-100 to 100.</param>
    public static string DescribeBalance(int balance) => balance switch
    {
        0 => Texts.Indicator_BalanceMiddle,
        < 0 => Texts.Indicator_BalanceGame.With(-balance),
        _ => Texts.Indicator_BalanceChat.With(balance),
    };

    /// <summary>
    /// Gets the name of a channel.
    /// </summary>
    public static string NameOf(MixerChannel channel) => channel switch
    {
        MixerChannel.Game => Texts.Mixer_Game,
        MixerChannel.Chat => Texts.Mixer_Chat,
        MixerChannel.Media => Texts.Mixer_Media,
        _ => Texts.Mixer_Other,
    };

    private static string DescribeChanger(AppServices services) =>
        !services.VoiceChanging.IsOn ? Texts.Common_Off
        : !services.Audio.IsMicrophoneOn ? Texts.Indicator_OnMicrophoneOff
        : services.VoiceChanging.State == VoiceChangingState.Ready ? Texts.Common_On
        : services.VoiceChanging.State.NeedsUser() ? Texts.Indicator_NotWorking
        : Texts.Indicator_Loading;

    private static IndicatorContent ForChannel(MixerChannel channel, MixerState state)
    {
        if (state.Problem != MixerProblem.None)
        {
            return new(NameOf(channel), Texts.Indicator_NotWorking);
        }

        var mix = state[channel];
        var isMuted = mix.IsMuted || state.IsAllMuted;
        return new(NameOf(channel), isMuted ? Texts.Level_Muted : Texts.Level_Percent.With(mix.Percent), 0, mix.Percent / 100.0) { HasBar = true, IsMuted = isMuted };
    }

    private static IndicatorContent ForBalance(MixerState state)
    {
        if (state.Problem != MixerProblem.None)
        {
            return new(Texts.Indicator_Balance, Texts.Indicator_NotWorking);
        }

        var place = (state.Balance + 100) / 200.0;
        return new(Texts.Indicator_Balance, DescribeBalance(state.Balance), Math.Min(place, 0.5), Math.Max(place, 0.5)) { HasBar = true, IsBalance = true };
    }
}
