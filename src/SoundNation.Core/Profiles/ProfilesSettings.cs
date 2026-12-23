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
        ProfilePart.Microphone => OwnMicrophone,
        ProfilePart.Board => OwnBoard,
        _ => null,
    }
    ?? false;

    internal ProfileSettings With(ProfilePart part, bool isOwn) => part switch
    {
        ProfilePart.Volumes => this with { OwnVolumes = isOwn },
        ProfilePart.Voice => this with { OwnVoice = isOwn },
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
/// A switch of the output that a profile made. It is saved before Windows is asked, so it says what may have happened.
/// </summary>
public sealed record ProfileOutput
{
    /// <summary>Gets the ID of the device Windows played to before.</summary>
    public string? Before { get; init; }

    /// <summary>Gets the ID of the device the profile switched to. Once Windows plays to another one, there is nothing to take back.</summary>
    public string? To { get; init; }

    /// <summary>
    /// Gets the IDs of the devices of earlier switches on which a part of the sound still was when this one began. After a crash or a refusal
    /// it may still be there. Once it is known that nothing is, they are gone from here: from then on, the user may choose one of them.
    /// </summary>
    [JsonConverter(typeof(LenientListConverter<string>))]
    public ImmutableArray<string> Left
    {
        get;
        init => field = value.IsDefaultOrEmpty ? [] : [.. value.Where(device => !string.IsNullOrWhiteSpace(device))];
    } = [];

    /// <summary>Gets whether calls went with it. If not, they were on a device of their own and stay there.</summary>
    public bool? Calls { get; init; }

    /// <summary>Gets whether what the user hears of SoundNation went with it.</summary>
    public bool? Hearing { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>Gets all devices on which a part of the sound may be because of a profile.</summary>
    internal IEnumerable<string> Devices => To is null ? Left : Left.Append(To);

    /// <summary>
    /// Finds what is still to be taken back, once it is known where the sound is.
    /// </summary>
    /// <param name="now">What Windows plays to now.</param>
    /// <param name="hearing">The ID of the device the user hears SoundNation on, or <see langword="null"/> for none.</param>
    /// <returns>The new note, or <see langword="null"/> if nothing is.</returns>
    public ProfileOutput? Keep(OutputDefaults now, string? hearing)
    {
        ArgumentNullException.ThrowIfNull(now);

        var used = Devices.Where(IsUsed).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return used.Count == 0 ? null : this with { To = used[^1], Left = [.. used.SkipLast(1)] };

        bool IsUsed(string device) => OutputSwitch.IsSame(device, now.Main)
            || OutputSwitch.IsSame(device, now.Console)
            || (Calls == true && OutputSwitch.IsSame(device, now.Communications))
            || (Hearing == true && OutputSwitch.IsSame(device, hearing));
    }
}
