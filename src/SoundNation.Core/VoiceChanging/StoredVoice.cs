namespace SoundNation.Core.VoiceChanging;

/// <summary>
/// A voice in the folder of voices.
/// </summary>
/// <param name="Id">Its ID, which never changes.</param>
/// <param name="Name">Its name for the user.</param>
/// <param name="Model">The full path of the voice: a file that RVC made (.pth).</param>
/// <param name="Index">The full path of the index that belongs to it (.index), or <see langword="null"/>.</param>
/// <param name="Tuning">How it is used unless the user changes something.</param>
public sealed record StoredVoice(string Id, string Name, string Model, string? Index, VoiceTuning Tuning)
{
    /// <summary>Gets where it is from, in the user's words, or <see langword="null"/>.</summary>
    public string? Origin { get; init; }

    /// <summary>Gets its license, or <see langword="null"/>.</summary>
    public string? License { get; init; }

    /// <summary>Gets how much space it takes on the disk.</summary>
    public long Bytes { get; init; }
}
