using System.Text.Json;
using System.Text.Json.Nodes;
using SoundNation.Core.Library;

namespace SoundNation.Core.Tests.Library;

public class LibraryJsonTests
{
    [Fact]
    public void Version1RoundTripsWithEveryUnknownKey()
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Library", "TestData", "library-v1.json"));

        var (document, repairs) = LibraryRepair.Apply(Read(json));
        var written = JsonSerializer.Serialize(document, LibraryJson.Context.LibraryDocument);

        Assert.Equal(0, repairs);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(written)), written);
        Assert.Contains("Tröt", written, StringComparison.Ordinal);

        // Zero and off are values, not "not set".
        var sound = Assert.Single(document.Sounds);
        Assert.Equal(0, sound.VolumeDb);
        Assert.False(sound.Normalize);
        Assert.Equal(0, sound.Analysis!.TruePeakDbtp);
    }

    [Fact]
    public void HandEditsAreAccepted()
    {
        var document = Read("""
            {
              // a comment
              "schemaVersion": 1,
              "sounds": [ { "id": 7, "name": "A", "volumeDb": "-3.5" }, { "id": "x", "name": "B" }, ],
              "boards": [],
            }
            """);

        Assert.Equal(-3.5, document.Sounds[0].VolumeDb);
        Assert.All(document.Sounds, sound => Assert.True(sound.Id.IsEmpty));
    }

    [Fact]
    public void NamesFromAnywhereCanBeWritten()
    {
        // Windows allows file names with half a surrogate pair, which UTF-8 cannot hold.
        var name = LibraryNames.ForFile("a\uD83D.mp3");

        var written = JsonSerializer.Serialize(new() { Sounds = [new() { Name = name! }] }, LibraryJson.Context.LibraryDocument);

        Assert.Equal("a\uFFFD.mp3", Read(written).Sounds[0].Name);
    }

    private static LibraryDocument Read(string json) => JsonSerializer.Deserialize(json, LibraryJson.Context.LibraryDocument)!;
}
