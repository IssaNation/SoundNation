using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Library;

/// <summary>
/// Identifies a sound in the library. It never changes, whatever the sound is renamed to.
/// </summary>
/// <param name="Value">The random value.</param>
[JsonConverter(typeof(Converter))]
public readonly record struct SoundId(Guid Value)
{
    /// <summary>Gets a value indicating whether this is no sound's ID.</summary>
    public bool IsEmpty => Value == Guid.Empty;

    /// <summary>Creates a new ID.</summary>
    /// <returns>The ID.</returns>
    public static SoundId New() => new(Guid.NewGuid());

    /// <summary>Gets the ID as it is written in the library file.</summary>
    /// <returns>The ID in lower case with dashes.</returns>
    public override string ToString() => Value.ToString("D");

    // Anything that is not an ID reads as empty, which the repair at load replaces with a new one.
    internal sealed class Converter : JsonConverter<SoundId>
    {
        public override SoundId Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            new(IdJson.Read(ref reader));

        public override void Write(Utf8JsonWriter writer, SoundId value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.Value);
    }
}
