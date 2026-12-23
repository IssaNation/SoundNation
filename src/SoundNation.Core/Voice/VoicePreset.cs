namespace SoundNation.Core.Voice;

/// <summary>
/// A named set of effects to choose, one that comes with SoundNation or one of the user's own.
/// </summary>
/// <param name="Id">What the settings refer to it by. It never changes.</param>
/// <param name="Name">The name to show.</param>
/// <param name="Effects">Its values.</param>
/// <param name="IsOwn">Whether the user made it, and can change and delete it.</param>
public sealed record VoicePreset(string Id, string Name, VoiceEffects Effects, bool IsOwn);
