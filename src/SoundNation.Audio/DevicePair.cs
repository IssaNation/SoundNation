namespace SoundNation.Audio;

/// <summary>
/// A microphone and an others output that the user has allowed together although they belong to the same
/// Windows device. It holds for these two devices only; choosing another one brings the check back.
/// </summary>
/// <param name="MicrophoneId">The microphone's <see cref="AudioDeviceInfo.Id"/>.</param>
/// <param name="OthersId">The others output's <see cref="AudioDeviceInfo.Id"/>.</param>
public sealed record DevicePair(string MicrophoneId, string OthersId)
{
    internal bool Is(string microphoneId, string othersId) =>
        string.Equals(MicrophoneId, microphoneId, StringComparison.OrdinalIgnoreCase)
        && string.Equals(OthersId, othersId, StringComparison.OrdinalIgnoreCase);
}
