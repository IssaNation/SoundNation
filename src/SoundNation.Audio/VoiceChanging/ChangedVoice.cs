namespace SoundNation.Audio.VoiceChanging;

/// <summary>
/// A voice to speak with, and how it is used.
/// </summary>
/// <param name="Model">The full path of the voice: a file that RVC made (.pth).</param>
/// <param name="Index">The full path of the index that belongs to it (.index), or <see langword="null"/>.</param>
public sealed record ChangedVoice(string Model, string? Index = null)
{
    /// <summary>Gets how much higher the voice gets, in semitones.</summary>
    public double Pitch { get; init; }

    /// <summary>Gets how much the sound of the mouth and throat is moved up, in semitones, without the pitch.</summary>
    public double Formant { get; init; }

    /// <summary>Gets how much of the pronunciation comes from the index: from 0 to 1.</summary>
    public double IndexRate { get; init; }

    /// <summary>Gets whether the voice is as loud as what was said, at 0, or as loud as it was trained, at 1.</summary>
    public double VolumeRate { get; init; } = 1;

    /// <summary>
    /// Gets a value indicating whether going from another voice to this one changes only settings, which is done at once.
    /// </summary>
    internal bool HasTheFilesOf(ChangedVoice? other) => Model == other?.Model && Index == other.Index;
}
