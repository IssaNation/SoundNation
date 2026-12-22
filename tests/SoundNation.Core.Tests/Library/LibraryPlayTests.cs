using SoundNation.Core.Hotkeys;
using SoundNation.Core.Library;

namespace SoundNation.Core.Tests.Library;

/// <summary>
/// How sounds play and which hotkeys they have, in the library file.
/// </summary>
public sealed class LibraryPlayTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly CancellationToken _cancellationToken = TestContext.Current.CancellationToken;

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task PlaySettingsAndHotkeysAreThereAfterReopening()
    {
        var play = new SoundPlaySettings { Mode = PlayMode.Hold, Loop = true, Audience = SoundAudience.Others, StopOthers = true, MuteMicrophone = true };
        SoundId id;
        await using (var library = await OpenAsync())
        {
            using var stored = await library.Media.StoreAsync(CreateFile(), _cancellationToken);
            id = library.AddSound(stored).Id;
            Assert.True(library.SetSoundPlay(id, play));
            Assert.True(library.SetSoundHotkey(id, HotkeySetting.For(Chord.Parse("Ctrl+Numpad1"), reserved: true)));
            Assert.False(library.SetSoundHotkey(SoundId.New(), null));
        }

        await using var reopened = await OpenAsync();
        Assert.Equal(0, reopened.OpenReport.Repairs);
        Assert.True(reopened.Snapshot.TryGetSound(id, out var loaded));
        Assert.Equal(play, loaded.EffectivePlay);
        Assert.Equal((Chord.Parse("Ctrl+Numpad1"), true), (loaded.Hotkey!.Chord, loaded.Hotkey.Reserved));

        // As it was in the beginning, nothing of it is in the file.
        reopened.SetSoundPlay(id, new());
        reopened.SetSoundHotkey(id, null);
        Assert.True(reopened.Snapshot.TryGetSound(id, out var plain));
        Assert.Equal((null, null), (plain.Play, plain.Hotkey));
        Assert.Equal(SoundPlaySettings.Default, plain.EffectivePlay);
    }

    [Fact]
    public async Task WhatThisBuildCannotReadCountsAsTheDefaultAndIsKept()
    {
        Directory.CreateDirectory(_directory.Combine("Library"));
        await File.WriteAllTextAsync(
            Path.Combine(_directory.Combine("Library"), "library.json"),
            """
            {
              "schemaVersion": 1,
              "sounds": [{
                "id": "3f2b8c1e-9a4d-4e57-b0c2-6d1f7a9e2b44", "name": "Horn",
                "play": { "mode": "Backwards", "audience": "Family", "loop": true, "fade": 3 },
                "hotkey": { "keys": "Ctrl+Hyper", "tap": 2 }
              }],
              "boards": []
            }
            """,
            _cancellationToken);

        await using (var library = await OpenAsync())
        {
            var sound = Assert.Single(library.Snapshot.Sounds);
            Assert.Equal((PlayMode.Stop, true), (sound.EffectivePlay.Mode, sound.EffectivePlay.Loop));

            // Others must not hear it by mistake.
            Assert.Equal(SoundAudience.Me, sound.EffectivePlay.Audience);
            Assert.True(sound.Hotkey!.Chord.IsEmpty);
            library.RenameSound(sound.Id, "Air horn");
        }

        var saved = await File.ReadAllTextAsync(Path.Combine(_directory.Combine("Library"), "library.json"), _cancellationToken);
        Assert.Contains("\"fade\": 3", saved, StringComparison.Ordinal);
        Assert.Contains("Ctrl+Hyper", saved, StringComparison.Ordinal);
        Assert.Contains("\"tap\": 2", saved, StringComparison.Ordinal);
    }

    [Fact]
    public void AMouseButtonIsNeverReserved()
    {
        Assert.False(HotkeySetting.For(Chord.Parse("Mouse4"), reserved: true)!.Reserved);
        Assert.Null(HotkeySetting.For(default));
    }

    private Task<SoundLibrary> OpenAsync() => SoundLibrary.OpenAsync(_directory.Combine("Library"), cancellationToken: _cancellationToken);

    private string CreateFile()
    {
        var path = _directory.Combine("horn.wav");
        File.WriteAllBytes(path, [1, 2, 3]);
        return path;
    }
}
