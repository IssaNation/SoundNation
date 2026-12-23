using SoundNation.Core.VoiceChanging;
using SoundNation.Core.VoiceChanging.Fetching;

namespace SoundNation.Core.Tests.VoiceChanging.Fetching;

public sealed class EngineListTests
{
    // PRIVACY.md names them.
    private static readonly string[] Hosts = ["download.pytorch.org", "files.pythonhosted.org", "huggingface.co", "raw.githubusercontent.com", "www.python.org"];

    [Fact]
    public void TheEngineHasAllThatTheVoiceChangerNeeds()
    {
        var list = EngineList.Current;

        // Python comes in an archive, everything else that is asked for is a file of its own.
        Assert.Equal([@"runtime\python.exe"], EngineFolder.RequiredFiles.Except(list.Parts.Select(part => part.File?.Replace('/', '\\')).OfType<string>()));
        Assert.Single(list.Parts, part => part is { Name: "Python", Folder: "runtime" });
        Assert.All(list.Parts, part => Assert.True(part.Folder is null ? part is { File: not null, Unpacked: 0 } : part is { File: null, Unpacked: > 0 }));
        Assert.All(list.Parts, part => Assert.False(string.IsNullOrWhiteSpace(part.License)));
        Assert.InRange(list.LongestPath, 100, 170);
        Assert.InRange(list.DownloadBytes, 3_000_000_000, 5_000_000_000);
        Assert.InRange(list.InstalledBytes, list.DownloadBytes, 7_000_000_000);
    }

    [Fact]
    public void EverythingIsKnownToTheLastByte()
    {
        var voices = VoiceCatalog.Current.Voices.SelectMany(voice => new[] { voice.Model, voice.Index });
        var files = EngineList.Current.Parts.Select(part => part.Remote).Concat(voices).ToArray();

        Assert.All(files, file =>
        {
            var url = new Uri(file.Url);
            Assert.Equal("https", url.Scheme);
            Assert.Contains(url.Host, Hosts);
            Assert.True(file.Size > 0);
            Assert.Matches("^[0-9a-f]{64}$", file.Sha256);
        });

        // A part is known by its hash.
        Assert.Distinct(files.Select(file => file.Sha256));
    }

    [Fact]
    public void TheVoicesSayWhereTheyAreFrom()
    {
        var catalog = VoiceCatalog.Current;

        Assert.Equal(10, catalog.Voices.Length);
        Assert.Distinct(catalog.Voices.Select(voice => voice.Name));
        Assert.Contains("{0}", catalog.Origin, StringComparison.Ordinal);
        Assert.Contains("VCTK", catalog.Origin, StringComparison.Ordinal);
        Assert.Contains("Apache-2.0", catalog.License, StringComparison.Ordinal);
        Assert.Contains("CC BY 4.0", catalog.License, StringComparison.Ordinal);
        Assert.All(catalog.Voices, voice => Assert.InRange(voice.Model.Size, VoiceFinder.MinModelBytes, VoiceFinder.MaxModelBytes));
    }
}
