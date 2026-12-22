namespace SoundNation.Audio;

/// <summary>
/// What <see cref="IAudioEngine.PlaySound"/> did.
/// </summary>
/// <param name="Voice">The new voice, or <see cref="VoiceId.None"/> when the sound was refused.</param>
/// <param name="PlayingOn">The outputs the sound started on. An output whose device is missing is left out.</param>
/// <param name="Refusal">Why the sound did not start, or <see cref="PlayRefusal.None"/>.</param>
public readonly record struct PlayResult(VoiceId Voice, AudioOutputs PlayingOn, PlayRefusal Refusal);
