using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Updates;

/// <summary>
/// The update choices, stored in the settings file under <c>updates</c>. Immutable like
/// <see cref="Settings.AppSettings"/>: change it with a <see langword="with"/> expression.
/// </summary>
public sealed record UpdateSettings
{
    /// <summary>
    /// Gets what SoundNation does about updates, or <see langword="null"/> while the user has not been
    /// asked. Until then nothing is checked, as with <see cref="UpdateMode.Off"/>. A stored value that
    /// this build does not know reads as Off, not as "not asked".
    /// </summary>
    public UpdateMode? Mode { get; init; }

    /// <summary>
    /// Gets the chosen channel, or <see langword="null"/> to follow the running build: a pre-release
    /// build follows <see cref="UpdateChannel.Beta"/>, any other build <see cref="UpdateChannel.Stable"/>.
    /// </summary>
    [JsonConverter(typeof(Settings.LenientEnumConverter<UpdateChannel>.Optional))]
    public UpdateChannel? Channel { get; init; }

    /// <summary>
    /// Gets when the last update check was attempted, successful or not, or <see langword="null"/> if never.
    /// </summary>
    public DateTimeOffset? LastCheckUtc { get; init; }

    /// <summary>
    /// Gets the version whose line in the main window the user closed, so that it is not shown again, or
    /// <see langword="null"/>.
    /// </summary>
    public string? HiddenVersion { get; init; }

    /// <summary>
    /// Gets the keys under <c>updates</c> this build does not know, kept so that saving does not
    /// delete settings written by a newer build.
    /// </summary>
    /// <remarks>Internal setter for the same reason as <see cref="Settings.AppSettings.UnknownKeys"/>.</remarks>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }

    /// <summary>
    /// Gets the channel to use: <see cref="Channel"/> when chosen, otherwise the running build's own channel.
    /// </summary>
    /// <param name="runningVersion">The running version, for example "0.2.0" or "0.2.0-beta.1".</param>
    /// <returns>The channel.</returns>
    public UpdateChannel EffectiveChannel(string runningVersion) => Channel ?? ChannelOf(runningVersion);

    /// <summary>
    /// Gets the channel a version belongs to: a pre-release suffix (anything after a '-', before any
    /// build metadata) means <see cref="UpdateChannel.Beta"/>.
    /// </summary>
    /// <param name="version">A semantic version, for example "0.2.0-beta.1".</param>
    /// <returns>The channel.</returns>
    public static UpdateChannel ChannelOf(string version)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        var plus = version.IndexOf('+', StringComparison.Ordinal);
        var withoutMetadata = plus >= 0 ? version[..plus] : version;
        return withoutMetadata.Contains('-', StringComparison.Ordinal) ? UpdateChannel.Beta : UpdateChannel.Stable;
    }
}
