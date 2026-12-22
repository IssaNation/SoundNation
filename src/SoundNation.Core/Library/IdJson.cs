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

        // Moves past an object or an array; does nothing for a single token.
        reader.Skip();
        return Guid.Empty;
    }
}
