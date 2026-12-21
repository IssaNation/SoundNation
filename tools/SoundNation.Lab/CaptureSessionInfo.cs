using NAudio.CoreAudioApi.Interfaces;

namespace SoundNation.Lab;

/// <summary>One audio session on a capture endpoint: a program that has opened it for recording.</summary>
internal readonly record struct CaptureSessionInfo(uint ProcessId, string ProcessName, AudioSessionState State, bool IsSystemSounds)
{
    public bool IsActive => State == AudioSessionState.AudioSessionStateActive;

    public override string ToString() =>
        $"PID {ProcessId} ({(IsSystemSounds ? "system sounds" : ProcessName)}) {(IsActive ? "active" : State == AudioSessionState.AudioSessionStateInactive ? "inactive" : "expired")}";
}
