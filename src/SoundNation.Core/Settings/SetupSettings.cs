using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// The first-run setup, stored in the settings file under <c>setup</c>.
/// </summary>
public sealed record SetupSettings
{
    /// <summary>
    /// Gets a value indicating whether the user has finished or skipped the setup. Until then the program
    /// opens no audio device.
    /// </summary>
    public bool Completed { get; init; }

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
