using SoundNation.Core.Library;

namespace SoundNation.Core.Tests.Library;

/// <summary>
/// Which part of a sound plays, in the library file.
/// </summary>
public sealed class LibraryTrimTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task ATrimIsThereAfterReopeningAndLeavesNothingWhenItIsTakenBack()
    {
        var trim = new SoundTrim { Start = 1.25, End = 3.5, FadeIn = 0.05, FadeOut = 0.5 };
        SoundId id;
        await using (var library = await OpenAsync())
        {
            var file = _directory.Combine("horn.wav");
            await File.WriteAllBytesAsync(file, [1, 2, 3], _cancellationToken);
            using var stored = await library.Media.StoreAsync(file, _cancellationToken);
            id = library.AddSound(stored).Id;
            Assert.True(library.SetSoundTrim(id, trim));
            Assert.False(library.SetSoundTrim(SoundId.New(), trim));
        }

        await using var reopened = await OpenAsync();
        Assert.Equal(0, reopened.OpenReport.Repairs);
        Assert.Equal(trim, Assert.Single(reopened.Snapshot.Sounds).Trim);

        reopened.SetSoundTrim(id, new());
        Assert.Null(Assert.Single(reopened.Snapshot.Sounds).Trim);
    }

    [Theory]
    [InlineData("""{ "start": -1, "end": 2, "fadeIn": -3 }""", 0d, 2d)]
    [InlineData("""{ "start": 5, "end": 5 }""", 5d, null)]
    [InlineData("""{ "start": 5, "end": 2, "fadeOut": 1 }""", 5d, null)]
    public async Task TimesThatCannotBeAreRepaired(string trim, double start, double? end)
    {
        Directory.CreateDirectory(_directory.Combine("Library"));
        await File.WriteAllTextAsync(
            Path.Combine(_directory.Combine("Library"), "library.json"),
            $$"""
            {
              "schemaVersion": 1,
              "sounds": [{ "id": "3f2b8c1e-9a4d-4e57-b0c2-6d1f7a9e2b44", "name": "Horn", "trim": {{trim}} }],
              "boards": []
            }
            """,
            _cancellationToken);

        await using var library = await OpenAsync();

        var read = Assert.Single(library.Snapshot.Sounds).Trim!;
        Assert.Equal((start, end, 0d), (read.Start, read.End, read.FadeIn));
        Assert.Equal(1, library.OpenReport.Repairs);
    }

    [Theory]
    [InlineData(1, 3.0, 0.5, 0.25, 1, 3, 0.5, 0.25)]
    [InlineData(1, null, 0, 0, 1, 10, 0, 0)]
    [InlineData(1, 99.0, 0, 0, 1, 10, 0, 0)]

    // Nothing of it is in the sound.
    [InlineData(10, null, 0, 0, 0, 10, 0, 0)]
    [InlineData(12, 15.0, 1, 0, 0, 10, 1, 0)]

    // Fades that are too long keep their proportion.
    [InlineData(2, 5.0, 4, 2, 2, 5, 2, 1)]
    [InlineData(0, null, 30, 0, 0, 10, 10, 0)]

    // Not numbers, or the wrong way round.
    [InlineData(double.NaN, double.PositiveInfinity, double.NaN, -1, 0, 10, 0, 0)]
    [InlineData(4, 2.0, 0, 0, 4, 10, 0, 0)]
    public void ATrimIsLimitedToTheSound(
        double start, double? end, double fadeIn, double fadeOut, double fitStart, double fitEnd, double fitFadeIn, double fitFadeOut) =>
        Assert.Equal(
            new() { Start = fitStart, End = fitEnd, FadeIn = fitFadeIn, FadeOut = fitFadeOut },
            new SoundTrim { Start = start, End = end, FadeIn = fadeIn, FadeOut = fadeOut }.FitTo(10));

    private Task<SoundLibrary> OpenAsync() => SoundLibrary.OpenAsync(_directory.Combine("Library"), cancellationToken: _cancellationToken);
}
