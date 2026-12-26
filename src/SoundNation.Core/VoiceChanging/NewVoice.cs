namespace SoundNation.Core.VoiceChanging;

/// <summary>
/// A voice that is somewhere on this PC and can be added. Nothing has looked into its files yet.
/// </summary>
/// <param name="Name">What to call it.</param>
/// <param name="Model">The full path of the voice: a file that RVC made (.pth).</param>
/// <param name="Index">The full path of the index that belongs to it (.index), or <see langword="null"/>.</param>
/// <param name="Tuning">How it is to be used.</param>
public sealed record NewVoice(string Name, string Model, string? Index, VoiceTuning Tuning)
{
    /// <summary>Gets where it is from, in the user's words, or <see langword="null"/>.</summary>
    public string? Origin { get; init; }

    /// <summary>Gets its license, or <see langword="null"/>.</summary>
    public string? License { get; init; }

    /// <summary>Gets a value indicating whether somebody gave it this name and these values, and not only a file.</summary>
    public bool IsPreset { get; init; }

    /// <summary>Gets how large its files are together.</summary>
    public long Bytes { get; init; }
}
