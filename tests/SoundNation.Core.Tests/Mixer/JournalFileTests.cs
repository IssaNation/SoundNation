using System.Collections.Immutable;
using SoundNation.Core.Mixer;

namespace SoundNation.Core.Tests.Mixer;

public sealed class JournalFileTests : IDisposable
{
    private static readonly JournalEntry Entry = new()
    {
        Id = "a",
        Program = @"C:\a.exe",
        App = "A",
        Device = "Speakers",
        ShownVolume = 0.8f,
        Volume = new(0.8f, 0.1f, 0.4f) { PutBack = new(2026, 1, 2, 3, 4, 5, TimeSpan.Zero) },
    };

    private readonly TemporaryDirectory _directory = new();

    private string JournalPath => _directory.Combine("mixer-journal.json");

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void WhatIsSavedIsReadAgain()
    {
        using var file = new JournalFile(JournalPath);
        Assert.Empty(file.Load().Entries);
        file.Save(new() { Entries = [Entry] });

        using var next = new JournalFile(JournalPath);
        Assert.Equal(Entry, Assert.Single(next.Load().Entries));
    }

    [Fact]
    public void WhatEachProcessHadIsReadAgain()
    {
        using var file = new JournalFile(JournalPath);
        file.Save(new() { Entries = [Entry with { Processes = ImmutableDictionary<string, ProcessValues>.Empty.Add("a|1", new(0.25f, IsMuted: true)).Add("a|2", new(7, IsMuted: false)) }] });

        var processes = Assert.Single(file.Load().Entries).Processes;
        Assert.Equal([new("a|1", new(0.25f, IsMuted: true))], processes!);
    }

    [Fact]
    public void OnceEverythingWentBackNoProgramIsNamedAnyMore()
    {
        using var file = new JournalFile(JournalPath);
        var abandoned = $"{JournalPath}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(abandoned, "a.exe");
        Assert.Empty(file.Load().Entries);
        Assert.False(File.Exists(abandoned));

        file.Save(new() { Entries = [Entry] });
        file.Save(new() { Entries = [Entry] });
        Assert.True(File.Exists(JournalPath + ".bak"));
        file.Save(new());
        Assert.Equal([JournalPath], Directory.GetFiles(_directory.Path));

        // If it was interrupted before that.
        File.WriteAllText(JournalPath + ".bak", "a.exe");
        Assert.Empty(file.Load().Entries);
        Assert.Equal([JournalPath], Directory.GetFiles(_directory.Path));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"entries\": [ {")]
    [InlineData("{ \"entries\": null }")]
    [InlineData("{}")]
    [InlineData("{ \"entries\": [{}] }")]
    [InlineData("{ \"entries\": [{ \"id\": \"\", \"volume\": { \"before\": 1, \"low\": 0, \"high\": 0 } }] }")]
    [InlineData("{ \"entries\": [null, { \"id\": \"a\", \"mute\": { \"before\": 7, \"low\": 0, \"high\": 1 } }] }")]
    public void ADamagedFileIsReplacedByTheSaveBefore(string damaged)
    {
        using (var file = new JournalFile(JournalPath))
        {
            file.Save(new() { Entries = [Entry] });
            file.Save(new() { Entries = [Entry, Entry with { Id = "b" }] });
        }

        File.WriteAllText(JournalPath, damaged);
        using var next = new JournalFile(JournalPath);
        Assert.Equal(Entry, Assert.Single(next.Load().Entries));
        next.Save(new());
        Assert.Empty(next.Load().Entries);
    }

    [Fact]
    public void WhatMakesNoSenseIsLeftOut()
    {
        File.WriteAllText(
            JournalPath,
            """
            { "schemaVersion": 1, "entries": [
              null,
              { "id": "a", "volume": { "before": 7, "low": 0, "high": 1 }, "mute": { "before": 0, "low": 1, "high": 1 } },
              { "id": "b", "volume": { "before": 7, "low": 0, "high": 1 } },
              { "id": null, "mute": { "before": 0, "low": 1, "high": 1 } },
              { "id": "a", "mute": { "before": 1, "low": 1, "high": 1 } } ] }
            """);
        using var file = new JournalFile(JournalPath);
        var entry = Assert.Single(file.Load().Entries);
        Assert.Equal(("a", null, new(0, 1, 1)), (entry.Id, entry.Volume, entry.Mute));
    }

    [Fact]
    public void AFileThatIsInUseCannotBeRead()
    {
        using var file = new JournalFile(JournalPath);
        file.Save(new() { Entries = [Entry] });
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows locks files.");
        using var journal = new MixerJournal(new JournalFile(JournalPath), _ => false);
        using (new FileStream(JournalPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(journal.TryLoad());
        }

        Assert.True(journal.TryLoad());
        Assert.Single(journal.Entries);
    }
}
