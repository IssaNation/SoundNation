namespace SoundNation.App.Updates;

/// <summary>
/// Where updates come from: this repository's GitHub Releases for SoundNation itself, or, for a test
/// build only, a folder or web address named by the <see cref="OverrideVariable"/> environment variable.
/// </summary>
/// <param name="Kind">The kind of source.</param>
/// <param name="Location">The repository URL, folder path or web address.</param>
internal sealed record UpdateFeed(UpdateFeedKind Kind, string Location)
{
    /// <summary>
    /// The environment variable that points an installed test build at a test feed: a folder made by
    /// <c>build\pack.ps1</c>, or an http(s) address serving one. SoundNation itself and portable copies
    /// never read it.
    /// </summary>
    public const string OverrideVariable = "SOUNDNATION_UPDATE_FEED";

    /// <summary>
    /// The product name of SoundNation itself. A build with any other product name is a test build,
    /// packed with <c>build\pack.ps1 -PackageId</c>.
    /// </summary>
    public const string ReleaseProductName = "SoundNation";

    /// <summary>
    /// The repository whose GitHub Releases are the update source.
    /// </summary>
    public const string RepositoryUrl = "https://github.com/IssaNation/SoundNation";

    /// <summary>
    /// Gets the GitHub Releases source.
    /// </summary>
    public static UpdateFeed GitHub { get; } = new(UpdateFeedKind.GitHubReleases, RepositoryUrl);

    /// <summary>
    /// Gets a description for logs.
    /// </summary>
    public string Description => Kind switch
    {
        UpdateFeedKind.GitHubReleases => Location,
        UpdateFeedKind.Web => $"test feed {Location}",
        _ => $"test folder {Location}",
    };

    /// <summary>
    /// Chooses where an installed copy gets its updates. SoundNation itself always uses this
    /// repository's GitHub Releases and never reads <see cref="OverrideVariable"/>. A test build uses
    /// only the test feed that variable names, and has no updates without it, so it never reads
    /// this repository's releases.
    /// </summary>
    /// <param name="productName">The running build's product name.</param>
    /// <param name="readVariable">Reads an environment variable; <see cref="Environment.GetEnvironmentVariable(string)"/> outside tests.</param>
    /// <returns>The source, or <see langword="null"/> for a test build without a test feed.</returns>
    public static UpdateFeed? ForProduct(string productName, Func<string, string?> readVariable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productName);
        ArgumentNullException.ThrowIfNull(readVariable);

        if (string.Equals(productName, ReleaseProductName, StringComparison.Ordinal))
        {
            return GitHub;
        }

        var overrideValue = readVariable(OverrideVariable);
        return string.IsNullOrWhiteSpace(overrideValue) ? null : FromOverride(overrideValue);
    }

    /// <summary>
    /// Chooses the source from the value of <see cref="OverrideVariable"/>.
    /// </summary>
    /// <param name="overrideValue">The variable's value, or <see langword="null"/> when it is not set.</param>
    /// <returns>GitHub Releases when the value is empty, otherwise the folder or web address it names.</returns>
    public static UpdateFeed FromOverride(string? overrideValue)
    {
        if (string.IsNullOrWhiteSpace(overrideValue))
        {
            return GitHub;
        }

        var value = overrideValue.Trim();
        if (Uri.TryCreate(value, UriKind.Absolute, out var uri))
        {
            if (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            {
                return new UpdateFeed(UpdateFeedKind.Web, uri.AbsoluteUri);
            }

            if (uri.IsFile)
            {
                return new UpdateFeed(UpdateFeedKind.Folder, Path.GetFullPath(uri.LocalPath));
            }
        }

        return new UpdateFeed(UpdateFeedKind.Folder, Path.GetFullPath(value));
    }
}
