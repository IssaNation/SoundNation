namespace SoundNation.Audio.Endpoints;

/// <summary>
/// What an <see cref="EndpointStatus"/> change means for the statistics.
/// </summary>
internal enum EndpointChange
{
    /// <summary>Nothing to count.</summary>
    None,

    /// <summary>The device was opened.</summary>
    Opened,

    /// <summary>The device stopped on its own while running.</summary>
    Lost,

    /// <summary>Opening the device failed or took too long.</summary>
    OpenFailed,
}
