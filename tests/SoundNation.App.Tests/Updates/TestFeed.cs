using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Velopack.Locators;

namespace SoundNation.App.Tests.Updates;

/// <summary>
/// A Velopack feed folder in temp, in the format <c>vpk pack</c> writes (<c>releases.win.json</c> beside
/// the packages), with tiny packages that hold only a manifest. Nothing is installed and no
/// installer is ever started.
/// </summary>
internal sealed class TestFeed : IDisposable
{
    public const string PackageId = "IssaNation.SoundNation.UpdateTest";

    private readonly TemporaryDirectory _root = new();
    private readonly JsonArray _assets = [];

    public TestFeed()
    {
        FeedDirectory = Directory.CreateDirectory(_root.Combine("feed")).FullName;
        PackagesDirectory = Directory.CreateDirectory(_root.Combine("packages")).FullName;
        WriteFeed();
    }

    /// <summary>
    /// Gets the feed folder, the value SOUNDNATION_UPDATE_FEED would name.
    /// </summary>
    public string FeedDirectory { get; }

    /// <summary>
    /// Gets the folder an install keeps its downloaded packages in.
    /// </summary>
    public string PackagesDirectory { get; }

    /// <summary>
    /// Adds a full release to the feed.
    /// </summary>
    /// <param name="version">The release's version.</param>
    /// <param name="wrongChecksum">Lists a checksum in the feed that does not match the package.</param>
    public TestFeed WithRelease(string version, bool wrongChecksum = false)
    {
        var fileName = $"{PackageId}-{version}-full.nupkg";
        var path = Path.Combine(FeedDirectory, fileName);
        WritePackage(path, version);

        // vpk also writes SHA1, but Velopack checks SHA256 whenever the feed has it.
        var bytes = File.ReadAllBytes(path);
        var sha256 = Convert.ToHexString(SHA256.HashData(bytes));
        if (wrongChecksum)
        {
            sha256 = new string('0', sha256.Length);
        }

        _assets.Add(new JsonObject
        {
            ["PackageId"] = PackageId,
            ["Version"] = version,
            ["Type"] = "Full",
            ["FileName"] = fileName,
            ["SHA256"] = sha256,
            ["Size"] = bytes.LongLength,
        });
        WriteFeed();
        return this;
    }

    /// <summary>
    /// Gets Velopack's view of an install of <paramref name="installedVersion"/> that keeps its packages in
    /// <see cref="PackagesDirectory"/>.
    /// </summary>
    public TestVelopackLocator Install(string installedVersion) => new(PackageId, installedVersion, PackagesDirectory);

    public void Dispose() => _root.Dispose();

    private static void WritePackage(string path, string version)
    {
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        var manifest = zip.CreateEntry($"{PackageId}.nuspec");
        using (var writer = new StreamWriter(manifest.Open(), new UTF8Encoding(false)))
        {
            writer.Write(
                $"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd">
                  <metadata>
                    <id>{PackageId}</id>
                    <version>{version}</version>
                    <title>SoundNation.UpdateTest</title>
                    <authors>the SoundNation contributors</authors>
                    <description>Test package</description>
                    <channel>win</channel>
                  </metadata>
                </package>
                """);
        }

        var program = zip.CreateEntry("lib/app/SoundNation.exe");
        using var stream = program.Open();
        stream.Write(Encoding.UTF8.GetBytes($"not a program, version {version}"));
    }

    private void WriteFeed() =>
        File.WriteAllText(
            Path.Combine(FeedDirectory, "releases.win.json"),
            new JsonObject { ["Assets"] = _assets.DeepClone() }.ToJsonString(),
            new UTF8Encoding(false));
}
