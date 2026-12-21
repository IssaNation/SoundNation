using System.Reflection;

namespace SoundNation.Core;

/// <summary>
/// The product name and version of the running build, as stamped into the assembly by the build.
/// </summary>
public sealed class AppInfo
{
    private const int ShortRevisionLength = 7;

    /// <summary>
    /// Creates an <see cref="AppInfo"/> from known values.
    /// </summary>
    /// <param name="productName">The product name, for example "SoundNation".</param>
    /// <param name="version">The version without build metadata, for example "0.0.1".</param>
    /// <param name="sourceRevision">The source control revision the build was made from, if known.</param>
    public AppInfo(string productName, string version, string? sourceRevision)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(productName);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        ProductName = productName;
        Version = version;
        SourceRevision = string.IsNullOrWhiteSpace(sourceRevision) ? null : sourceRevision;
    }

    /// <summary>
    /// Gets the product name.
    /// </summary>
    public string ProductName { get; }

    /// <summary>
    /// Gets the version without build metadata, for example "0.0.1".
    /// </summary>
    public string Version { get; }

    /// <summary>
    /// Gets the source control revision the build was made from, or <see langword="null"/> when the
    /// build had no source control information (for example a build from a source archive).
    /// </summary>
    public string? SourceRevision { get; }

    /// <summary>
    /// Gets the version for display, with a short revision when known, for example "0.0.1 (4dd23af)".
    /// </summary>
    public string DisplayVersion => SourceRevision is null
        ? Version
        : $"{Version} ({SourceRevision[..Math.Min(ShortRevisionLength, SourceRevision.Length)]})";

    /// <summary>
    /// Reads the product name and version from an assembly's attributes.
    /// </summary>
    /// <param name="assembly">The assembly to read, normally the app's entry assembly.</param>
    /// <returns>The product information.</returns>
    public static AppInfo FromAssembly(Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(assembly);

        var name = assembly.GetName();
        var productName = assembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product;
        if (string.IsNullOrWhiteSpace(productName))
        {
            productName = name.Name ?? "Unknown";
        }

        // The SDK writes "<Version>+<commit>" here when the build has source control information.
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (string.IsNullOrWhiteSpace(informational))
        {
            return new AppInfo(productName, name.Version?.ToString(3) ?? "0.0.0", sourceRevision: null);
        }

        var plus = informational.IndexOf('+', StringComparison.Ordinal);
        return plus > 0
            ? new AppInfo(productName, informational[..plus], informational[(plus + 1)..])
            : new AppInfo(productName, informational, sourceRevision: null);
    }

    /// <inheritdoc/>
    public override string ToString() => $"{ProductName} {DisplayVersion}";
}
