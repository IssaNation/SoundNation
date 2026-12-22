using SoundNation.Audio.Realtime;

namespace SoundNation.Audio.VoiceInput;

/// <summary>
/// What feeds the voice bus, shared by the control side and the capture thread. It lives as long as the
/// engine, across reopened microphones.
/// </summary>
/// <remarks>
/// Change a value first and then begin a new <see cref="Session"/>; read the session first and then the
/// value. <see cref="VoiceSession"/> explains why.
/// </remarks>
internal sealed class VoiceRouting
{
    private int _source = (int)VoiceSource.Microphone;
    private ExternalVoiceLink? _link;

    public VoiceSession Session { get; } = new();

    public VoiceSource Source
    {
        get => (VoiceSource)Volatile.Read(ref _source);
        set => Volatile.Write(ref _source, (int)value);
    }

    /// <summary>Gets or sets the running transport's link, or <see langword="null"/> without one.</summary>
    public ExternalVoiceLink? Link
    {
        get => Volatile.Read(ref _link);
        set => Volatile.Write(ref _link, value);
    }
}
