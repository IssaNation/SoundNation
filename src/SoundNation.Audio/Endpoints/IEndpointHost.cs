namespace SoundNation.Audio.Endpoints;

/// <summary>
/// What an <see cref="EndpointController"/> needs from the engine.
/// </summary>
internal interface IEndpointHost
{
    /// <summary>Opens and starts a stream. It blocks, on a pool thread, and the result may never be used.</summary>
    /// <param name="role">Which device.</param>
    /// <param name="description">The device.</param>
    /// <param name="target">What was asked for.</param>
    /// <param name="isWanted">Whether anyone still waits for the device. Asked again before each step, because a driver can take its time.</param>
    /// <param name="onStopped">To be called when the stream ends by itself.</param>
    /// <exception cref="OperationCanceledException">Nobody waited for it any more. It was not started.</exception>
    IEndpointStream Open(EndpointRole role, EndpointDescription description, EndpointTarget target, Func<bool> isWanted, Action<Exception?> onStopped);

    /// <summary>Takes note that <see cref="EndpointController.MayFeed"/> has a new answer.</summary>
    void OnFeedbackChecked();

    /// <summary>Puts a new stream to use.</summary>
    void Publish(EndpointRole role, IEndpointStream stream);

    /// <summary>Takes a stream out of use, just before it is closed. Nothing is connected to it afterwards.</summary>
    void Retire(EndpointRole role, IEndpointStream stream);

    /// <summary>Adds a closed stream's counters to the totals.</summary>
    /// <param name="role">Which device.</param>
    /// <param name="stream">The stream.</param>
    /// <param name="abandoned">Whether closing it failed or took too long, so that its thread may still be running.</param>
    void Closed(EndpointRole role, IEndpointStream stream, bool abandoned);

    /// <summary>Takes note of a change.</summary>
    void OnStatusChanged(in EndpointStatus status, EndpointChange change);
}
