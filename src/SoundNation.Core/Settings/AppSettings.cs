using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using SoundNation.Core.Mixer;
using SoundNation.Core.Profiles;
using SoundNation.Core.Updates;

namespace SoundNation.Core.Settings;

/// <summary>
/// The user's settings, stored as one JSON document. Instances are immutable snapshots:
/// change a setting with a <see langword="with"/> expression and save the result.
/// </summary>
/// <remarks>
/// When a document is read, a key it does not have gives the type's default (0, false or
/// <see langword="null"/>), not the value a property is initialized to here: the source-generated
/// serializer sets init-only properties in an object initializer, where every one is assigned.
/// </remarks>
public sealed record AppSettings
{
    /// <summary>
    /// The schema version this build reads and writes.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// Gets the schema version of the document. A document written by a newer build keeps its
    /// higher number, so that build does not mistake it for an old document and migrate it again.
    /// A document without the key reads as 0, older than every versioned document, so it is migrated
    /// from the first step. New settings get <see cref="CurrentSchemaVersion"/>.
    /// </summary>
    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    /// <summary>
    /// Gets a value indicating whether the UI draws on the CPU instead of the GPU, so it costs
    /// nothing on the graphics card a game is using. The rendering mode is chosen once, before the
    /// UI starts, so a change takes effect at the next start.
    /// </summary>
    public bool LowImpactMode { get; init; }

    /// <summary>
    /// Gets a value indicating whether closing the main window keeps the app running in the
    /// notification area (system tray) instead of quitting. Off by default: closing the window quits.
    /// </summary>
    public bool CloseToTray { get; init; }

    /// <summary>
    /// Gets a value indicating whether "Start with Windows" starts the app hidden, in the notification area.
    /// <see langword="null"/> means not chosen. Whether it starts with Windows at all is only in the registry.
    /// </summary>
    public bool? StartHidden { get; init; }

    /// <summary>
    /// Gets <see cref="StartHidden"/>, or yes when it was not chosen.
    /// </summary>
    [JsonIgnore]
    public bool EffectiveStartHidden => StartHidden ?? true;

    /// <summary>
    /// Gets the update choices: the mode, the channel and when the last check ran.
    /// </summary>
    public UpdateSettings Updates { get; init; } = new();

    /// <summary>
    /// Gets how sounds are played and kept in memory. A missing section reads as nothing set.
    /// </summary>
    public SoundSettings Sounds
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>Gets the hotkeys of the program itself.</summary>
    public HotkeySettings Hotkeys
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>
    /// Gets the audio devices and levels. A missing section reads as nothing set.
    /// </summary>
    public AudioSettings Audio
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>
    /// Gets the levels of other apps. A missing section reads as nothing set.
    /// </summary>
    public MixerSettings Mixer
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>
    /// Gets the devices to switch between. A missing section reads as nothing set.
    /// </summary>
    public OutputSettings Outputs
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>
    /// Gets what the user chose for single devices, such as a name of their own, by the device's ID in lower case.
    /// </summary>
    public ImmutableDictionary<string, DeviceSettings> Devices
    {
        get;
        init => field = value ?? ImmutableDictionary<string, DeviceSettings>.Empty;
    } = ImmutableDictionary<string, DeviceSettings>.Empty;

    /// <summary>
    /// Gets the profiles for games. While one is on, the other sections hold its values. A missing section reads as no profile.
    /// </summary>
    public ProfilesSettings Profiles
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>
    /// Gets how the main window was left. A missing section reads as nothing set.
    /// </summary>
    public WindowSettings Window
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>
    /// Gets whether the first-run setup was done. A missing section reads as not done.
    /// </summary>
    public SetupSettings Setup
    {
        get;
        init => field = value ?? new();
    } = new();

    /// <summary>
    /// Gets the keys this build does not know, kept so that saving does not delete settings
    /// written by a newer build. A <see langword="with"/> copy keeps them.
    /// </summary>
    /// <remarks>
    /// The setter is internal rather than <see langword="init"/> because System.Text.Json cannot
    /// bind extension data through the init-only path.
    /// </remarks>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
