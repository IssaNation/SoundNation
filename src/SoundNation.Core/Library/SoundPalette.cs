using System.Collections.Immutable;

namespace SoundNation.Core.Library;

/// <summary>
/// The colours a sound can have. The library stores a name, so each theme can show it in its own shade.
/// </summary>
public static class SoundPalette
{
    /// <summary>
    /// Gets the names, in the order they are offered. The order also decides the automatic colours, so
    /// changing it changes how existing sounds look.
    /// </summary>
    public static ImmutableArray<string> Names { get; } = ["blue", "yellow", "red", "green", "pink", "purple", "orange", "teal"];

    /// <summary>
    /// Gets the colour a sound is shown in: the user's choice, or one that follows from its ID and so
    /// stays the same.
    /// </summary>
    /// <param name="sound">The sound.</param>
    /// <returns>One of <see cref="Names"/>.</returns>
    public static string ColorOf(Sound sound)
    {
        ArgumentNullException.ThrowIfNull(sound);

        // A name this build does not know, from a newer one, counts as no choice.
        if (sound.Color is { } color && Names.Contains(color))
        {
            return color;
        }

        // The last byte of an ID is random.
        Span<byte> id = stackalloc byte[16];
        sound.Id.Value.TryWriteBytes(id);
        return Names[id[^1] % Names.Length];
    }
}
