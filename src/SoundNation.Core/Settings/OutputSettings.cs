using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// The devices the user switches between, stored in the settings file under <c>outputs</c>. Which one is used now is only in Windows.
/// </summary>
public sealed record OutputSettings
{
    /// <summary>Gets the devices in the user's order, the favourite first.</summary>
    [JsonConverter(typeof(LenientListConverter<AudioDeviceChoice>))]
    public ImmutableArray<AudioDeviceChoice> Order
    {
        get;

        // A file that was edited by hand can have an empty place.
        init => field = value.IsDefault ? [] : value.RemoveAll(choice => choice is null);
    } = [];

    /// <summary>Gets whether to switch by this order when a device comes or goes.</summary>
    public bool? Followed { get; init; }

    /// <summary>Gets the last switch that can be taken back, if any.</summary>
    public OutputTaken? Taken { get; init; }

    /// <summary>Gets a value indicating whether to switch by this order when a device comes or goes. Only if the user turned it on.</summary>
    [JsonIgnore]
    public bool IsFollowed => Followed ?? false;

    /// <summary>Gets the keys this build does not know, kept so that saving does not delete them.</summary>
    [JsonExtensionData]
    [JsonInclude]
    public IDictionary<string, JsonElement>? UnknownKeys { get; internal set; }
}
