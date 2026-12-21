namespace SoundNation.Core.Updates;

/// <summary>
/// A release the update source offers in place of the running version.
/// </summary>
/// <param name="Version">The release's version, for example "0.2.0".</param>
/// <param name="IsDowngrade">
/// <see langword="true"/> when the release is older than the running version. That happens when the
/// running release was withdrawn from the update source, or after switching from the beta to the
/// stable channel; installing it rolls the program back.
/// </param>
public sealed record AvailableUpdate(string Version, bool IsDowngrade);
