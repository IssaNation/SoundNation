using System.Collections.Immutable;
using SoundNation.Core.Mixer;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Profiles;

/// <summary>
/// Turns profiles on and off, and changes them. Each method gives new settings that belong into one save.
/// </summary>
/// <remarks>
/// <para>They depend on nothing but the settings, because they are applied to those in memory and to those in the file.</para>
/// <para><b>A profile changes how loud something is, never who hears it.</b> None of these methods touches the microphone's level and sends, whether
/// it is on, the device others hear, or whether others hear the sounds. The microphone's mute they can only set: when somebody had no
/// microphone and gets one, since they were silent and may not know that they would be heard. For one that did not work, see
/// <see cref="MuteIfAnother"/>.</para>
/// <para><b>A real voice is never a surprise.</b> A profile can have the voice changer on or off, so a switch can bring the real voice back.
/// Unless the user chose that profile by hand, <see cref="MuteIfReal"/> has to follow the switch.</para>
/// </remarks>
public static class ProfileSwitch
{
    /// <summary>
    /// Turns a profile on.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="id">The profile's ID. <see langword="null"/>, or one that is not known, is "Everyday".</param>
    /// <returns>The new settings.</returns>
    public static AppSettings To(AppSettings settings, string? id)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var profile = settings.Profiles.Find(id);
        return profile?.Id == settings.Profiles.Active ? settings : TakeOut(PutAway(settings), profile?.Id);
    }

    /// <summary>
    /// Turns a profile on because the user chose it. It is also what comes back after a game has ended.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="id">The profile's ID, or <see langword="null"/> for "Everyday".</param>
    /// <returns>The new settings.</returns>
    public static AppSettings Choose(AppSettings settings, string? id)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return To(settings with { Profiles = settings.Profiles with { Chosen = settings.Profiles.Find(id)?.Id } }, id);
    }

    /// <summary>
    /// Adds a profile. Other profiles lose its programs, since a program has one at most.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="profile">The profile, with an ID that is not taken.</param>
    /// <returns>The new settings.</returns>
    public static AppSettings Add(AppSettings settings, ProfileSettings profile)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(profile);
        return With(settings, WithoutPrograms(settings.Profiles.Items, profile.Programs).Add(profile with { Programs = KeysOf(profile.Programs) }));
    }

    /// <summary>
    /// Deletes a profile. If it is on, the one the user chose goes on.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="id">The profile's ID.</param>
    /// <returns>The new settings.</returns>
    public static AppSettings Remove(AppSettings settings, string id)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var profiles = settings.Profiles;
        var chosen = profiles.Chosen == id ? null : profiles.Chosen;
        settings = profiles.Active == id ? To(settings, chosen) : settings;
        settings = settings with { Profiles = settings.Profiles with { Chosen = chosen } };
        return With(settings, settings.Profiles.Items.RemoveAll(profile => profile.Id == id));
    }

    /// <summary>
    /// Changes the name or the output of a profile.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="id">The profile's ID.</param>
    /// <param name="change">Returns the new profile. It must leave the ID and the parts.</param>
    /// <returns>The new settings, or the same ones if there is no such profile.</returns>
    public static AppSettings Change(AppSettings settings, string id, Func<ProfileSettings, ProfileSettings> change)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(change);

        var items = settings.Profiles.Items;
        return settings.Profiles.Find(id) is { } profile && change(profile) is var changed && changed != profile
            ? With(settings, items.Replace(profile, changed))
            : settings;
    }

    /// <summary>
    /// Sets the programs that turn a profile on. Other profiles lose them.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="id">The profile's ID.</param>
    /// <param name="programs">The keys of the programs.</param>
    /// <returns>The new settings, or the same ones if there is no such profile.</returns>
    public static AppSettings SetPrograms(AppSettings settings, string id, ImmutableArray<string> programs)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Profiles.Find(id) is { } profile
            ? With(settings, WithoutPrograms(settings.Profiles.Items, programs, except: id).Replace(profile, profile with { Programs = KeysOf(programs) }))
            : settings;
    }

    /// <summary>
    /// Notes how to show a program that a profile has. It is forgotten when no profile has it any more.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="program">The program.</param>
    /// <returns>The new settings, or the same ones if no profile has it.</returns>
    public static AppSettings Describe(AppSettings settings, RunningProgram program)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(program);

        var key = program.Key.ToLowerInvariant();
        return settings.Profiles.FindByProgram(key) is null
            ? settings
            : settings with { Profiles = settings.Profiles with { Programs = settings.Profiles.Programs.SetItem(key, new() { Name = program.Name, Path = program.Path }) } };
    }

    /// <summary>
    /// Sets whether a profile keeps a part for itself. If it did so before, that comes back.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="id">The profile's ID.</param>
    /// <param name="part">The part.</param>
    /// <param name="isOwn">Whether it keeps it for itself.</param>
    /// <returns>The new settings, or the same ones if there is no such profile.</returns>
    public static AppSettings SetOwn(AppSettings settings, string id, ProfilePart part, bool isOwn)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (settings.Profiles.Find(id) is not { } profile || profile.Keeps(part) == isOwn)
        {
            return settings;
        }

        return settings.Profiles.Active == id
            ? TakeOut(Set(PutAway(settings)), id)
            : Set(settings);

        AppSettings Set(AppSettings before) => Change(before, id, profile => profile.With(part, isOwn));
    }

    /// <summary>
    /// Mutes the microphone if a switch brings another one. Call it when nobody knows that the user was heard with the one before.
    /// </summary>
    /// <param name="before">The settings before the switch.</param>
    /// <param name="after">The settings after it.</param>
    /// <returns>The new settings.</returns>
    public static AppSettings MuteIfAnother(AppSettings before, AppSettings after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var audio = after.Audio;
        return audio.EffectiveVoiceSource == VoiceSourceChoice.None || audio.Microphone is not { } microphone || microphone.DeviceId == before.Audio.Microphone?.DeviceId
            ? after
            : WithMutedMicrophone(after);
    }

    /// <summary>
    /// Mutes the microphone if a switch turns the voice changer off, so that others would hear the real voice. Call it unless the user chose
    /// the profile by hand.
    /// </summary>
    /// <param name="before">The settings before the switch.</param>
    /// <param name="after">The settings after it.</param>
    /// <returns>The new settings.</returns>
    public static AppSettings MuteIfReal(AppSettings before, AppSettings after) => BringsRealVoice(before, after) ? WithMutedMicrophone(after) : after;

    /// <summary>
    /// Tells whether a switch gives others the real voice, or would if the microphone were not muted, where they got the changed one before.
    /// </summary>
    /// <param name="before">The settings before the switch.</param>
    /// <param name="after">The settings after it.</param>
    public static bool BringsRealVoice(AppSettings before, AppSettings after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        return before.Audio.Changer.IsOn && !after.Audio.Changer.IsOn && after.Audio.EffectiveVoiceSource != VoiceSourceChoice.None;
    }

    // Gives "Everyday" back all that the active profile took the place of. That is what Usual says, whatever the profile says by now.
    private static AppSettings PutAway(AppSettings settings)
    {
        var profiles = settings.Profiles;
        var usual = profiles.Usual;
        var profile = profiles.Find(profiles.Active);
        var parts = profile?.Parts ?? new();
        if (usual.Volumes is { } volumes)
        {
            parts = parts with { Volumes = DifferentVolumes(settings, volumes, parts.Volumes) };
            settings = WithVolumes(settings, volumes, isWhole: true);
        }

        if (usual.Voice is { } voice)
        {
            parts = parts with { Voice = VoiceOf(settings) };
            settings = WithVoice(settings, voice);
        }

        if (usual.Changer is { } changer)
        {
            parts = parts with { Changer = ChangerOf(settings) };
            settings = WithChanger(settings, changer);
        }

        if (usual.Microphone is { } microphone)
        {
            parts = parts with { Microphone = MicrophoneOf(settings) };
            settings = WithMicrophone(settings, microphone);
        }

        if (usual.Board is { } board)
        {
            parts = parts with { Board = BoardOf(settings) };
            settings = WithBoard(settings, board);
        }

        settings = settings with { Profiles = profiles with { Active = null, Usual = new() } };
        return profile is null ? settings : Change(settings, profile.Id, profile => profile with { Parts = parts });
    }

    // Only while no profile is on.
    private static AppSettings TakeOut(AppSettings settings, string? id)
    {
        if (settings.Profiles.Find(id) is not { } profile)
        {
            return settings;
        }

        var usual = new ProfileParts();
        if (profile.Keeps(ProfilePart.Volumes))
        {
            usual = usual with { Volumes = VolumesOf(settings) };
            settings = profile.Parts.Volumes is { } volumes ? WithVolumes(settings, volumes, isWhole: false) : settings;
        }

        if (profile.Keeps(ProfilePart.Voice))
        {
            usual = usual with { Voice = VoiceOf(settings) };
            settings = profile.Parts.Voice is { } voice ? WithVoice(settings, voice) : settings;
        }

        if (profile.Keeps(ProfilePart.Changer))
        {
            usual = usual with { Changer = ChangerOf(settings) };
            settings = profile.Parts.Changer is { } changer ? WithChanger(settings, changer) : settings;
        }

        if (profile.Keeps(ProfilePart.Microphone))
        {
            usual = usual with { Microphone = MicrophoneOf(settings) };
            settings = profile.Parts.Microphone is { } microphone ? WithMicrophone(settings, microphone) : settings;
        }

        if (profile.Keeps(ProfilePart.Board))
        {
            usual = usual with { Board = BoardOf(settings) };
            settings = profile.Parts.Board is { } board ? WithBoard(settings, board) : settings;
        }

        return settings with { Profiles = settings.Profiles with { Active = id, Usual = usual } };
    }

    private static AppSettings With(AppSettings settings, ImmutableArray<ProfileSettings> items)
    {
        var profiles = settings.Profiles with { Items = items };
        return settings with { Profiles = profiles with { Programs = profiles.Programs.RemoveRange(profiles.Programs.Keys.Where(key => profiles.FindByProgram(key) is null)) } };
    }

    private static ImmutableArray<string> KeysOf(ImmutableArray<string> programs) => [.. programs.Select(program => program.ToLowerInvariant()).Distinct()];

    private static ImmutableArray<ProfileSettings> WithoutPrograms(ImmutableArray<ProfileSettings> items, ImmutableArray<string> programs, string? except = null)
    {
        return [.. items.Select(item => item.Id != except && item.Programs.Any(IsTaken) ? item with { Programs = item.Programs.RemoveAll(IsTaken) } : item)];

        bool IsTaken(string program) => programs.Contains(program, StringComparer.OrdinalIgnoreCase);
    }

    private static ProfileVolumes VolumesOf(AppSettings settings) => VolumesOf(settings, settings.Mixer.Apps.Keys.Where(key => LevelOf(settings.Mixer, key) != MixerAppSettings.Nothing));

    private static ProfileVolumes VolumesOf(AppSettings settings, IEnumerable<string> apps) => new()
    {
        Mixer = new()
        {
            Game = settings.Mixer.Game,
            Chat = settings.Mixer.Chat,
            Media = settings.Mixer.Media,
            Other = settings.Mixer.Other,
            Balance = settings.Mixer.Balance,
            Apps = apps.Distinct().ToImmutableDictionary(key => key, key => LevelOf(settings.Mixer, key)),
        },
        Sounds = settings.Audio.Channels.Sounds.Level,
        SoundsForMe = settings.Audio.Channels.Sounds.Me,
    };

    // Those of a profile that is on: an app that is as in "Everyday" goes on following that, unless it was once another way in this profile.
    private static ProfileVolumes DifferentVolumes(AppSettings settings, ProfileVolumes usual, ProfileVolumes? before)
    {
        var different = settings.Mixer.Apps.Keys.Concat(usual.Mixer.Apps.Keys).Where(key => settings.Mixer.App(key).Mix != usual.Mixer.App(key).Mix);
        return VolumesOf(settings, different.Concat(before?.Mixer.Apps.Keys ?? []));
    }

    private static MixerAppSettings LevelOf(MixerSettings mixer, string key) => new() { Percent = mixer.App(key).Percent, Muted = mixer.App(key).Muted };

    // The whole of it says something about every app: one that is not there has no level of its own.
    private static AppSettings WithVolumes(AppSettings settings, ProfileVolumes volumes, bool isWhole)
    {
        var mixer = settings.Mixer with
        {
            Game = volumes.Mixer.Game,
            Chat = volumes.Mixer.Chat,
            Media = volumes.Mixer.Media,
            Other = volumes.Mixer.Other,
            Balance = volumes.Mixer.Balance,
        };
        var apps = isWhole ? volumes.Mixer.Apps.Keys.Union(mixer.Apps.Keys) : volumes.Mixer.Apps.Keys;
        var channels = settings.Audio.Channels;
        return settings with
        {
            Mixer = apps.Aggregate(mixer, (mixer, key) => mixer.With(key, app => app with { Percent = volumes.Mixer.App(key).Percent, Muted = volumes.Mixer.App(key).Muted })),
            Audio = settings.Audio with { Channels = channels with { Sounds = channels.Sounds with { Level = volumes.Sounds, Me = volumes.SoundsForMe } } },
        };
    }

    private static VoiceSettings VoiceOf(AppSettings settings) => new() { On = settings.Audio.Voice.On, Preset = settings.Audio.Voice.Preset, Effects = settings.Audio.Voice.Effects };

    private static AppSettings WithVoice(AppSettings settings, VoiceSettings voice) => settings with
    {
        Audio = settings.Audio with { Voice = settings.Audio.Voice with { On = voice.On, Preset = voice.Preset, Effects = voice.Effects } },
    };

    private static VoiceChangerSettings ChangerOf(AppSettings settings) => new() { On = settings.Audio.Changer.On, Voice = settings.Audio.Changer.Voice };

    private static AppSettings WithChanger(AppSettings settings, VoiceChangerSettings changer) => settings with
    {
        Audio = settings.Audio with { Changer = settings.Audio.Changer with { On = changer.On, Voice = changer.Voice } },
    };

    private static AppSettings WithMutedMicrophone(AppSettings settings)
    {
        var channels = settings.Audio.Channels;
        return settings with { Audio = settings.Audio with { Channels = channels with { Microphone = channels.Microphone with { Muted = true } } } };
    }

    private static AudioDeviceChoice MicrophoneOf(AppSettings settings) => settings.Audio.Microphone ?? new();

    private static AppSettings WithMicrophone(AppSettings settings, AudioDeviceChoice microphone)
    {
        var (audio, channels) = (settings.Audio, settings.Audio.Channels);
        var isNew = string.IsNullOrEmpty(audio.Microphone?.DeviceId) && !string.IsNullOrEmpty(microphone.DeviceId);
        return settings with
        {
            Audio = audio with
            {
                Microphone = microphone.DeviceId is null ? null : microphone,
                Channels = isNew ? channels with { Microphone = channels.Microphone with { Muted = true } } : channels,
            },
        };
    }

    private static string BoardOf(AppSettings settings) => settings.Window.LastBoard ?? ProfileParts.AllSounds;

    private static AppSettings WithBoard(AppSettings settings, string board) =>
        settings with { Window = settings.Window with { LastBoard = board == ProfileParts.AllSounds ? null : board } };
}
