namespace SoundNation.Core.Packs;

/// <summary>
/// What the user writes about a pack they export. Each text is cleaned, and left out if nothing is left of it.
/// </summary>
public sealed record PackInfo
{
    /// <summary>Gets the name. Whoever imports the pack gets a board with this name.</summary>
    public string? Name { get; init; }

    /// <summary>Gets who made the pack.</summary>
    public string? Author { get; init; }

    /// <summary>Gets the licence of the sounds.</summary>
    public string? License { get; init; }

    /// <summary>Gets the description.</summary>
    public string? Description { get; init; }
}
