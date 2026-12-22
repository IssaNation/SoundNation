using System.Text.Json;
using System.Text.Json.Serialization;

namespace SoundNation.Core.Settings;

/// <summary>
/// Stores an enum setting by name, and reads it back without failing on a value this build does not
/// know, such as a name a newer build added. Such a value reads as the enum's zero member, so that
/// member must be the safe choice; one unknown value then changes only its own setting instead of
/// making the whole settings file unreadable.
/// </summary>
/// <remarks>
/// <para>Put it on the enum type with <see cref="JsonConverterAttribute"/>. For an optional setting
/// (a nullable property) whose unknown values should mean "not set", put <see cref="Optional"/> on the
/// property instead.</para>
/// <para>Names match whatever their case, because people edit the file by hand. A number, true or
/// false, an object or an array is not a name and reads like an unknown name. No reflection is used,
/// so this works with the source-generated serializer and in Native AOT.</para>
/// </remarks>
/// <typeparam name="TEnum">The enum stored by name.</typeparam>
internal class LenientEnumConverter<TEnum> : JsonConverter<TEnum>
    where TEnum : struct, Enum
{
    private readonly TEnum _unknown;

    private static readonly TEnum[] Values = Enum.GetValues<TEnum>();
    private static readonly string[] Names = Enum.GetNames<TEnum>();

    public LenientEnumConverter()
        : this(default)
    {
    }

    protected LenientEnumConverter(TEnum unknown) => _unknown = unknown;

    public override TEnum Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        TryReadName(ref reader, out var value) ? value : _unknown;

    public override void Write(Utf8JsonWriter writer, TEnum value, JsonSerializerOptions options) =>
        writer.WriteStringValue(NameOf(value));

    private static bool TryReadName(ref Utf8JsonReader reader, out TEnum value)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            var name = reader.GetString();
            for (var i = 0; i < Names.Length; i++)
            {
                if (string.Equals(Names[i], name, StringComparison.OrdinalIgnoreCase))
                {
                    value = Values[i];
                    return true;
                }
            }
        }
        else if (!reader.TrySkip())
        {
            // It moves past an object or an array, and does nothing for a single token. Skip would throw
            // whenever the file is read in several blocks. The serializer has the whole value in memory
            // before it calls a converter, so this does not happen.
            throw new JsonException();
        }

        value = default;
        return false;
    }

    private static string NameOf(TEnum value)
    {
        for (var i = 0; i < Values.Length; i++)
        {
            if (EqualityComparer<TEnum>.Default.Equals(Values[i], value))
            {
                return Names[i];
            }
        }

        // Not a member (a cast number): written as its number, which reads back as unknown.
        return value.ToString();
    }

    /// <summary>
    /// The same for an optional setting: an unknown value reads as <see langword="null"/>, "not set".
    /// </summary>
    internal sealed class Optional : JsonConverter<TEnum?>
    {
        public override TEnum? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType != JsonTokenType.Null && TryReadName(ref reader, out var value) ? value : null;

        public override void Write(Utf8JsonWriter writer, TEnum? value, JsonSerializerOptions options)
        {
            if (value is { } known)
            {
                writer.WriteStringValue(NameOf(known));
            }
            else
            {
                writer.WriteNullValue();
            }
        }
    }
}
