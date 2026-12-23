using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace SoundNation.Core.Settings;

/// <summary>
/// Stores a list, and reads <c>null</c> as an empty one. An immutable array is a value, so without this a <c>null</c> in a file that was
/// edited by hand would make all the settings unreadable.
/// </summary>
/// <remarks>Put it on the property. The array of <typeparamref name="T"/> must be in <see cref="SettingsJsonContext"/>.</remarks>
/// <typeparam name="T">What is in the list.</typeparam>
internal sealed class LenientListConverter<T> : JsonConverter<ImmutableArray<T>>
{
    public override bool HandleNull => true;

    // Two empty ones have to be the same array, or settings with nothing in them would not be equal. Create sees to that, also for null.
    public override ImmutableArray<T> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        ImmutableArray.Create(JsonSerializer.Deserialize(ref reader, InfoIn(options)));

    public override void Write(Utf8JsonWriter writer, ImmutableArray<T> value, JsonSerializerOptions options) =>
        JsonSerializer.Serialize(writer, [.. value], InfoIn(options));

    private static JsonTypeInfo<T[]> InfoIn(JsonSerializerOptions options) => (JsonTypeInfo<T[]>)options.GetTypeInfo(typeof(T[]));
}
