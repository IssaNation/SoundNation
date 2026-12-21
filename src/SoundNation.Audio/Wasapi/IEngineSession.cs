using SoundNation.Audio.Mixing;

namespace SoundNation.Audio.Wasapi;

/// <summary>
/// The open devices of one engine run, as <see cref="AudioEngine"/> uses them. <see cref="EngineSession"/>
/// is the real one; tests stand in their own to check starting and stopping without devices.
/// </summary>
internal interface IEngineSession : IDisposable
{
    /// <summary>Sends a command to the audio thread of each output in <paramref name="outputs"/>. Callers serialize.</summary>
    void Send(in EngineCommand command, AudioOutputs outputs);

    AudioEngineStatistics GetStatistics();

    void ResetWindows();
}
