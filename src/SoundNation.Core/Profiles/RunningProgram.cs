namespace SoundNation.Core.Profiles;

/// <summary>
/// A program with a window, which the user can choose for a profile.
/// </summary>
/// <param name="Key">What a profile and the mixer know it by; see <see cref="ProfileSettings.Programs"/>.</param>
/// <param name="Name">Its name for the user.</param>
/// <param name="Path">Where it is, for its icon, or <see langword="null"/>.</param>
/// <param name="IsLikelyGame">Whether it is sorted as a game, or is in no channel by itself and fills a screen.</param>
public sealed record RunningProgram(string Key, string Name, string? Path, bool IsLikelyGame);
