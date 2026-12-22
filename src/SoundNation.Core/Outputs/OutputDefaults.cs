namespace SoundNation.Core.Outputs;

/// <summary>
/// The devices Windows plays to, by their IDs.
/// </summary>
/// <param name="Main">The one for everything but calls, which Windows' settings call the default, or <see langword="null"/> for none.</param>
/// <param name="Communications">The one for calls, or <see langword="null"/> for none.</param>
public sealed record OutputDefaults(string? Main, string? Communications)
{
    /// <summary>Gets the one that Windows calls the console, for games and its own sounds. It is <see cref="Main"/> unless something set it on its own.</summary>
    public string? Console { get; init; } = Main;
}
