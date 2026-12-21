using Velopack.Sources;

namespace SoundNation.App.Updates;

/// <summary>
/// Velopack's HTTP downloader with a short timeout for each small request of an update check (the
/// release list and each feed file). Velopack's default is 30 minutes for every request, and its
/// check takes no cancellation token, so without this an unanswered check would hold a connection
/// open long after SoundNation gave up on it. Package downloads keep the long timeout. The whole
/// check has its own, longer limit (<c>UpdateCoordinator.CheckTimeout</c>).
/// </summary>
internal sealed class ShortTimeoutFileDownloader : HttpClientFileDownloader
{
    /// <summary>
    /// The timeout for check requests, in minutes as Velopack expects: 10 seconds.
    /// </summary>
    public const double CheckRequestTimeoutMinutes = 10.0 / 60.0;

    /// <inheritdoc/>
    public override Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers, double timeout) =>
        base.DownloadBytes(url, headers, Math.Min(timeout, CheckRequestTimeoutMinutes));

    /// <inheritdoc/>
    public override Task<string> DownloadString(string url, IDictionary<string, string>? headers, double timeout) =>
        base.DownloadString(url, headers, Math.Min(timeout, CheckRequestTimeoutMinutes));
}
