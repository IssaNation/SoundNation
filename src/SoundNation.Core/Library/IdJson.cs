using System.Text.Json;

namespace SoundNation.Core.Library;

/// <summary>
/// Reads the IDs of sounds and boards without failing on a value that is not one.
/// </summary>
internal static class IdJson
{
    public static Guid Read(ref Utf8JsonReader reader)
    {
        if (reader.TokenType == JsonTokenType.String)
        {
            return Guid.TryParse(reader.GetString(), out var value) ? value : Guid.Empty;
        }

        // Moves past an object or an array; does nothing for a single token. Skip would throw whenever the
        // file is read in several blocks. The serializer has the whole value in memory before it calls a
        // converter, so TrySkip does not fail.
        if (!reader.TrySkip())
        {
            throw new JsonException();
        }

        return Guid.Empty;
    }
}
