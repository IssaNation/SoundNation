using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Mixer;
using SoundNation.Core.Outputs;
using SoundNation.Core.Settings;

namespace SoundNation.Core.Profiles;

/// <summary>
/// The user's profiles and which one is on, stored in the settings file under <c>profiles</c>.
/// </summary>
/// <remarks>
/// <para>The app always runs with the ordinary settings. While a profile is on, they hold its values for the parts it keeps for itself, and
/// <see cref="Usual"/> holds what is there otherwise. So whatever changes a volume or an effect need not know of profiles, and a crash
/// loses nothing. Only <see cref="ProfileSwitch"/> changes this.</para>
/// <para>Without a profile, "Everyday" is on. It has no entry.</para>
/// </remarks>
public sealed record ProfilesSettings
{
    /// <summary>Gets the ID of the profile the user chose by hand last, or <see langword="null"/> for "Everyday".</summary>
    public string? Chosen { get; init; }

    /// <summary>Gets the ID of the profile whose parts the ordinary settings hold now, or <see langword="null"/> for "Everyday".</summary>
    public string? Active { get; init; }

    /// <summary>Gets what "Everyday" has for the parts that the active profile keeps for itself. The other parts are <see langword="null"/>.</summary>
    public ProfileParts Usual
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the switch of the output that a profile made and that is still to be taken back, or <see langword="null"/>.</summary>
    public ProfileOutput? Output { get; init; }

    /// <summary>Gets the profiles, in the order they were made. An entry without an ID, or with one that is taken, is a mistake in the file and left out.</summary>
    [JsonConverter(typeof(LenientListConverter<ProfileSettings>))]
    public ImmutableArray<ProfileSettings> Items
    {
        get;
        init => field = value.IsDefaultOrEmpty ? [] : [.. value.Where(profile => !string.IsNullOrWhiteSpace(profile?.Id)).DistinctBy(profile => profile.Id)];
    } = [];

    /// <summary>Gets how to show the programs of the profiles while they do not run, by their keys. One can be missing.</summary>
    public ImmutableDictionary<string, ProfileProgram> Programs
    {
        get;
        init => field = value ?? ImmutableDictionary<string, ProfileProgram>.Empty;
    } = ImmutableDictionary<string, ProfileProgram>.Empty;

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>
    /// Finds a profile.
    /// </summary>
    /// <param name="id">Its ID.</param>
    /// <returns>The profile, or <see langword="null"/> if there is none, which means "Everyday".</returns>
    public ProfileSettings? Find(string? id) => id is null ? null : Items.FirstOrDefault(profile => profile.Id == id);

    /// <summary>
    /// Finds the profile of a program.
    /// </summary>
    /// <param name="program">The key of the program; see <see cref="ProfileSettings.Programs"/>.</param>
    /// <returns>The profile, or <see langword="null"/> if there is none.</returns>
    public ProfileSettings? FindByProgram(string program) =>
        Items.FirstOrDefault(profile => profile.Programs.Contains(program, StringComparer.OrdinalIgnoreCase));
}

/// <summary>
/// One profile.
/// </summary>
public sealed record ProfileSettings
{
    /// <summary>Gets the ID, which never changes.</summary>
    public string Id
    {
        get;
        init => field = value ?? "";
    } = "";

    /// <summary>Gets the name the user gave it.</summary>
    public string? Name { get; init; }

    /// <summary>Gets the programs that turn it on, by the key that the mixer knows them by too: the lower-case file name.</summary>
    [JsonConverter(typeof(LenientListConverter<string>))]
    public ImmutableArray<string> Programs
    {
        get;
        init => field = value.IsDefaultOrEmpty ? [] : [.. value.Where(program => !string.IsNullOrWhiteSpace(program))];
    } = [];

    /// <summary>Gets whether it keeps the volumes for itself.</summary>
    public bool? OwnVolumes { get; init; }

    /// <summary>Gets whether it keeps the effects on the voice for itself.</summary>
    public bool? OwnVoice { get; init; }

    /// <summary>Gets whether it keeps for itself whether the voice changer is on, and with which voice.</summary>
    public bool? OwnChanger { get; init; }

    /// <summary>Gets whether it keeps the choice of the microphone for itself.</summary>
    public bool? OwnMicrophone { get; init; }

    /// <summary>Gets whether it keeps the open board for itself.</summary>
    public bool? OwnBoard { get; init; }

    /// <summary>
    /// Gets what it had for its parts when it was on last. A part that was never on is <see langword="null"/> and begins with what
    /// "Everyday" has. One that it no longer keeps for itself stays here, so that it can come back.
    /// </summary>
    public ProfileParts Parts
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the device to switch the output to, or <see langword="null"/> to leave it as it is.</summary>
    public AudioDeviceChoice? PlayOn { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>
    /// Tells whether it keeps a part for itself.
    /// </summary>
    /// <param name="part">The part.</param>
    public bool Keeps(ProfilePart part) => part switch
    {
        ProfilePart.Volumes => OwnVolumes,
        ProfilePart.Voice => OwnVoice,
        ProfilePart.Changer => OwnChanger,
        ProfilePart.Microphone => OwnMicrophone,
        ProfilePart.Board => OwnBoard,
        _ => null,
    }
    ?? false;

    internal ProfileSettings With(ProfilePart part, bool isOwn) => part switch
    {
        ProfilePart.Volumes => this with { OwnVolumes = isOwn },
        ProfilePart.Voice => this with { OwnVoice = isOwn },
        ProfilePart.Changer => this with { OwnChanger = isOwn },
        ProfilePart.Microphone => this with { OwnMicrophone = isOwn },
        ProfilePart.Board => this with { OwnBoard = isOwn },
        _ => this,
    };
}

/// <summary>
/// How to show a program.
/// </summary>
public sealed record ProfileProgram
{
    /// <summary>Gets its name for the user.</summary>
    public string? Name { get; init; }

    /// <summary>Gets where it was when the user chose it, for its icon.</summary>
    public string? Path { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}

/// <summary>A part of the settings that a profile can keep for itself.</summary>
public enum ProfilePart
{
    /// <summary>The faders and mutes of the mixer, those of single apps, the balance, and how loud the sounds are. Never the microphone.</summary>
    Volumes,

    /// <summary>The effects on the voice.</summary>
    Voice,

    /// <summary>Whether the voice changer is on, and with which voice. Never how a voice is used, nor anything about the engine.</summary>
    Changer,

    /// <summary>Which microphone is used. Never whether it is on, muted or how loud.</summary>
    Microphone,

    /// <summary>The board that is open on the Soundboard page.</summary>
    Board,
}

/// <summary>
/// Values for the parts of the settings that a profile can keep for itself. A part that is <see langword="null"/> is not here.
/// </summary>
public sealed record ProfileParts
{
    /// <summary>The value of <see cref="Board"/> that means all sounds.</summary>
    public const string AllSounds = "all";

    /// <summary>Gets the volumes.</summary>
    public ProfileVolumes? Volumes { get; init; }

    /// <summary>Gets the effects on the voice. The user's own presets are never here.</summary>
    public VoiceSettings? Voice { get; init; }

    /// <summary>Gets the voice changer. Only whether it is on and which voice are ever here.</summary>
    public VoiceChangerSettings? Changer { get; init; }

    /// <summary>Gets the microphone. One without an ID means none.</summary>
    public AudioDeviceChoice? Microphone { get; init; }

    /// <summary>Gets the open board, as <see cref="WindowSettings.LastBoard"/> has it, or <see cref="AllSounds"/>.</summary>
    public string? Board { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}

/// <summary>
/// The volumes of a profile, or those of "Everyday" while a profile is on.
/// </summary>
public sealed record ProfileVolumes
{
    /// <summary>
    /// Gets the faders, the balance, and the levels and mutes of single apps. In a profile, an app that is not here follows "Everyday". The
    /// channel an app is in, and whether it is left alone, are the same in all profiles and never here.
    /// </summary>
    public MixerSettings Mixer
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets how loud the sounds are, as <see cref="ChannelSettings.Level"/>. Whether they are muted, and whether others hear them, is never here.</summary>
    public double? Sounds
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <summary>Gets how much of the sounds the user hears, as <see cref="ChannelSettings.Me"/>.</summary>
    public double? SoundsForMe
    {
        get;
        init => field = SettingValue.FiniteOrNull(value);
    }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}

/// <summary>
/// What profiles have switched of the output, to take it back. It is saved before Windows is asked, so it says what may have happened.
/// </summary>
/// <remarks>
/// For each part of the sound it has the devices where that part may be because of a profile. There are more than one only until it is known
/// how a switch ended. On any other device, the user has put it there.
/// </remarks>
public sealed record ProfileOutput
{
    /// <summary>Gets the ID of the device Windows played to before.</summary>
    public string? Before { get; init; }

    /// <summary>Gets the ID of the device of the profile that switched last.</summary>
    public string? To { get; init; }

    /// <summary>Gets the IDs of the devices where Windows' main output may be because of a profile.</summary>
    [JsonConverter(typeof(LenientListConverter<string>))]
    public ImmutableArray<string> Main
    {
        get;
        init => field = Clean(value);
    } = [];

    /// <summary>Gets the IDs of the devices where calls may be because of a profile.</summary>
    [JsonConverter(typeof(LenientListConverter<string>))]
    public ImmutableArray<string> Calls
    {
        get;
        init => field = Clean(value);
    } = [];

    /// <summary>Gets the IDs of the devices where the user may hear SoundNation because of a profile.</summary>
    [JsonConverter(typeof(LenientListConverter<string>))]
    public ImmutableArray<string> Hearing
    {
        get;
        init => field = Clean(value);
    } = [];

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>
    /// Finds what is still to be taken back, once it is known where the sound is.
    /// </summary>
    /// <param name="now">What Windows plays to now.</param>
    /// <param name="hearing">The ID of the device the user hears SoundNation on, or <see langword="null"/> for none.</param>
    /// <param name="isConnected">
    /// Tells whether a device is connected, for a look while the profile stays on: sound that is on none of its devices while one is gone may
    /// come back to that. Without it, sound that is elsewhere is where the user wants it.
    /// </param>
    /// <returns>The new note, or <see langword="null"/> if nothing is.</returns>
    public ProfileOutput? Keep(OutputDefaults now, string? hearing, Func<string, bool>? isConnected = null)
    {
        ArgumentNullException.ThrowIfNull(now);

        if (!Has(Main, now.Main) && !(now.Main is not null && OutputSwitch.IsSame(now.Main, Before)) && !Main.Any(IsGone))
        {
            // The user has chosen another output, and what else a profile did counts no more.
            return null;
        }

        return (this with { Main = Find(Main, now.Main, now.Console), Calls = Find(Calls, now.Communications), Hearing = Find(Hearing, hearing) }).OrNothing();

        bool IsGone(string device) => isConnected?.Invoke(device) == false;

        ImmutableArray<string> Find(ImmutableArray<string> devices, params string?[] used)
        {
            var found = devices.RemoveAll(device => !used.Contains(device, StringComparer.OrdinalIgnoreCase));
            return found.IsEmpty ? devices.RemoveAll(device => !IsGone(device)) : found;
        }
    }

    /// <summary>
    /// Finds what is still to be taken back after the user has moved a part of the sound away from the devices of profiles. That part is theirs
    /// from then on, also if they put it back there.
    /// </summary>
    /// <param name="calls">The ID of the device for calls, if the user has chosen it, or <see langword="null"/>.</param>
    /// <param name="hearing">The ID of the device the user hears SoundNation on, or <see langword="null"/> for none.</param>
    /// <returns>The new note, or <see langword="null"/> if nothing is.</returns>
    public ProfileOutput? LetGo(string? calls, string? hearing) =>
        (this with { Calls = calls is null || Has(Calls, calls) ? Calls : [], Hearing = Has(Hearing, hearing) ? Hearing : [] }).OrNothing();

    /// <inheritdoc/>
    public bool Equals(ProfileOutput? other) => other is not null
        && OutputSwitch.IsSame(Before, other.Before)
        && OutputSwitch.IsSame(To, other.To)
        && Main.SequenceEqual(other.Main, StringComparer.OrdinalIgnoreCase)
        && Calls.SequenceEqual(other.Calls, StringComparer.OrdinalIgnoreCase)
        && Hearing.SequenceEqual(other.Hearing, StringComparer.OrdinalIgnoreCase)
        && Equals(UnknownKeys, other.UnknownKeys);

    /// <inheritdoc/>
    public override int GetHashCode() => HashCode.Combine(Main.Length, Calls.Length, Hearing.Length);

    internal static bool Has(ImmutableArray<string> devices, string? device) => device is not null && devices.Contains(device, StringComparer.OrdinalIgnoreCase);

    private ProfileOutput? OrNothing() => this is { Main.IsEmpty: true, Calls.IsEmpty: true, Hearing.IsEmpty: true } ? null : this;

    private static ImmutableArray<string> Clean(ImmutableArray<string> devices) =>
        devices.IsDefaultOrEmpty ? [] : [.. devices.Where(device => !string.IsNullOrWhiteSpace(device)).Distinct(StringComparer.OrdinalIgnoreCase)];
}
