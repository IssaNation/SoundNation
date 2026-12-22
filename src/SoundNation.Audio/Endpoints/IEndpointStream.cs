namespace SoundNation.Audio.Endpoints;

/// <summary>
/// One opening of one of the engine's devices, with everything that belongs to it. A reopened device gets
/// a new one, so nothing left over from an old stream can reach it.
/// </summary>
internal interface IEndpointStream : IDisposable
{
    /// <summary>Gets the device as it was when it was opened.</summary>
    EndpointDescription Description { get; }
}
