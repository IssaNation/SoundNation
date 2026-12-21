namespace SoundNation.App.Updates;

/// <summary>
/// The kinds of update source.
/// </summary>
internal enum UpdateFeedKind
{
    /// <summary>
    /// This repository's GitHub Releases: the only source a normal install uses.
    /// </summary>
    GitHubReleases,

    /// <summary>
    /// A local folder with a Velopack release feed, for testing.
    /// </summary>
    Folder,

    /// <summary>
    /// An http(s) address serving a Velopack release feed, for testing.
    /// </summary>
    Web,
}
