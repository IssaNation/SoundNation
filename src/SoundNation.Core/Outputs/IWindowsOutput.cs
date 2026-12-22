namespace SoundNation.Core.Outputs;

/// <summary>
/// Where Windows plays to. Windows keeps this itself, also when SoundNation is closed. The calls block for as long as
/// Windows takes, so none belongs on the UI thread.
/// </summary>
public interface IWindowsOutput
{
    /// <summary>
    /// Reads what Windows plays to now.
    /// </summary>
    /// <returns>The devices, or <see langword="null"/> if Windows did not say.</returns>
    OutputDefaults? Read();

    /// <summary>
    /// Asks Windows to play to a device. Only <see cref="Read"/> tells whether it does, or does in part.
    /// </summary>
    /// <param name="id">The device's ID.</param>
    /// <param name="main">Whether to change the device for everything but calls.</param>
    /// <param name="communications">Whether to change the device for calls.</param>
    void Change(string id, bool main, bool communications);
}
