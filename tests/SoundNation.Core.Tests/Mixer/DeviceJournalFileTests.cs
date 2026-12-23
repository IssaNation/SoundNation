using SoundNation.Core.Mixer;

namespace SoundNation.Core.Tests.Mixer;

/// <summary>What is not the same as in <see cref="JournalFileTests"/>.</summary>
public sealed class DeviceJournalFileTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    private string DevicesPath => _directory.Combine("mixer-devices.json");

    public void Dispose() => _directory.Dispose();

    [Fact]
    public void WhatIsSavedIsReadAgain()
    {
        var entry = new DeviceEntry { Program = @"C:\a.exe", App = "A", IsToPutBack = true, Multimedia = new("", "{0.0.0.00000000}.{a}") { Last = "b" }, Communications = new("c", "") };
        using (var file = new DeviceJournalFile(DevicesPath))
        {
            file.Save(new() { Programs = [entry] });
        }

        using var next = new DeviceJournalFile(DevicesPath);
        Assert.Equal(entry, Assert.Single(next.Load().Programs));

        next.Save(new());
        Assert.Equal([DevicesPath], Directory.GetFiles(_directory.Path));
        Assert.DoesNotContain("a.exe", File.ReadAllText(DevicesPath), StringComparison.Ordinal);
    }

    [Fact]
    public void WhatComesFromTheSaveBeforeIsNeverPutBackByItself()
    {
        var pending = new DeviceEntry { Program = @"C:\a.exe", IsToPutBack = true, Multimedia = new("", "x") };
        var other = new DeviceEntry { Program = @"C:\b.exe", Multimedia = new("", "x") };
        using (var file = new DeviceJournalFile(DevicesPath))
        {
            // The user keeps the device of the first one.
            file.Save(new() { Programs = [pending, other] });
            file.Save(new() { Programs = [other] });
        }

        File.WriteAllText(DevicesPath, "");
        using (var journal = new DeviceJournal(new DeviceJournalFile(DevicesPath), _ => false))
        {
            Assert.True(journal.TryLoad());
            Assert.Equal([pending with { IsToPutBack = false }, other], journal.Entries);
            Assert.True(journal.TrySave());
        }

        using var next = new DeviceJournal(new DeviceJournalFile(DevicesPath), _ => false);
        Assert.True(next.TryLoad());
        Assert.DoesNotContain(next.Entries, entry => entry.IsToPutBack);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{ \"programs\": [{}] }")]
    [InlineData("{ \"programs\": [null, { \"program\": \"C:\\\\a.exe\" }] }")]
    public void AFileOfWhichNothingMakesSenseIsReplacedByTheSaveBefore(string damaged)
    {
        var entry = new DeviceEntry { Program = @"C:\a.exe", Multimedia = new("", "x") };
        using var file = new DeviceJournalFile(DevicesPath);
        file.Save(new() { Programs = [entry] });
        file.Save(new() { Programs = [entry] });
        File.WriteAllText(DevicesPath, damaged);
        Assert.Equal(entry, Assert.Single(file.Load().Programs));
    }

    [Fact]
    public void WhatMakesNoSenseIsLeftOut()
    {
        File.WriteAllText(
            DevicesPath,
            """
            { "schemaVersion": 1, "programs": [
              null,
              { "program": "C:\\a.exe", "console": { "before": null, "now": "x" }, "multimedia": { "before": "", "now": "x" } },
              { "program": "C:\\A.EXE", "console": { "before": "", "now": "x" } },
              { "program": "C:\\b.exe" },
              { "program": null, "console": { "before": "", "now": "x" } } ] }
            """);
        using var file = new DeviceJournalFile(DevicesPath);
        Assert.Equal(new() { Program = @"C:\a.exe", Multimedia = new("", "x") }, Assert.Single(file.Load().Programs));
    }
}
