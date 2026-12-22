# Library format

This page describes how SoundNation stores the sound library, and the rules for changing the format. The code is in `src/SoundNation.Core/Library` and `src/SoundNation.Core/Storage`.

Close SoundNation before you edit any of these files. The library is kept in memory while the program runs, so an edit made in the meantime is overwritten by the next save.

## Files

The library folder is `%LOCALAPPDATA%\SoundNation\Library`, or `data\Library` beside the program in the portable copy.

| File | What it is |
|---|---|
| `library.json` | The sounds and boards |
| `library.json.bak` | The save before the last one. Used when `library.json` is missing or unreadable |
| `library.json.unreadable-<UTC time>` | A file that could not be read, kept for you to repair. An unreadable `.bak` is kept the same way, and so is a copy of a file that could be read but lost sounds or their files |
| `library.json.<id>.tmp` | A save in progress. One left by a save that was killed is deleted when the library is next opened |
| `library.lock` | Exists while SoundNation has the library open, so that a second copy only reads it |
| `Media\<sha256><extension>` | The imported sound files, each named by the SHA-256 of its content |

SoundNation copies every sound you import, so moving or deleting the original does not matter. The same file imported twice is stored once. No file here holds a path from your PC.

## library.json

```json
{
  "schemaVersion": 1,
  "sounds": [
    {
      "id": "3f2b8c1e-9a4d-4e57-b0c2-6d1f7a9e2b44",
      "name": "Air horn",
      "media": {
        "sha256": "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08",
        "extension": ".mp3",
        "byteLength": 121669,
        "originalFileName": "airhorn.mp3"
      },
      "analysis": {
        "version": 1,
        "frameCount": 242677,
        "sourceSampleRate": 44100,
        "sourceChannels": 2,
        "sourceFormat": "MP3",
        "integratedLufs": -9.8,
        "truePeakDbtp": -0.3,
        "audibleStartFrame": 0,
        "audibleEndFrame": 241900
      },
      "volumeDb": -3,
      "normalize": false,
      "addedUtc": "2026-12-21T10:15:00+00:00"
    }
  ],
  "boards": [
    {
      "id": "c0a8e7d2-5b1f-4a3e-9d6c-2f4b8e1a7c90",
      "name": "Main",
      "items": [
        { "sound": "3f2b8c1e-9a4d-4e57-b0c2-6d1f7a9e2b44" }
      ]
    }
  ]
}
```

| Key | Meaning |
|---|---|
| `schemaVersion` | The version of this format, 1 |
| `minimumWriterVersion` | Written only by newer versions, when an older one must not save the file |
| `sounds` | The sounds, in the order they were added |
| `sounds[].media.originalFileName` | The name of the imported file without its folder, for display only |
| `sounds[].analysis` | What was measured when the sound was decoded. Left out when it has to be measured |
| `sounds[].volumeDb` | The sound's own volume, from -60 (silent) to 12. 0 plays it as it is |
| `sounds[].normalize` | Whether to even out the loudness. Left out to follow the settings |
| `boards` | The boards, in the order of their tabs. Each lists a sound at most once |

Whether a file is missing or damaged is worked out while the program runs and is never stored.

## Reading

- Comments, trailing commas and numbers in quotes are accepted. Keys SoundNation does not know are kept at every level.
- Values that break the rules are repaired, and the repaired library is saved: an ID that is missing, invalid or used twice gets a new one; a board loses sounds that do not exist and repeats; names lose control characters and are limited to 200 characters; volumes are brought into range; the hash and extension of a `media` entry become lower case, and an entry that then names no possible library file is dropped, so the sound shows as missing.
- When a repair drops a `media` entry or finds no `sounds` list, a copy of the file as it was is kept as `.unreadable-`. The same happens when `library.json` was missing and `.bak` took its place, because the sounds of the last save are then lost.
- A file that is not valid JSON, or has the same key twice in one object, is moved aside, and `.bak` takes its place. If that is unreadable too, it is also kept and the library starts empty.
- A file that only newer versions may change, or one over 64 MB, is never moved, replaced or saved.

The library opens read-only, with sounds playable where it could be read, when a newer version wrote it, another copy has it open, its folder cannot be written to, or it is too large.

## Saving

A save writes a temporary file, flushes it to the disk, renames `library.json` to `library.json.bak`, and renames the temporary file to `library.json`. A crash at any point leaves at least one complete file. Changes are saved 300 ms after the last one, and at most 2 seconds after the first.

## When media files are deleted

Removing a sound changes only `library.json`. The files in `Media` are looked at once, each time the library is opened. A file is deleted when neither `library.json` nor `library.json.bak` names its hash, whatever the extension, and only if all of this is true:

- `library.json` was read normally and nothing in it had to be repaired
- this version knows the schema version, and the library is not read-only
- `library.json.bak` is absent, or could be read without repairs
- every sound in both files has a `media` entry, because a sound without one may belong to one of the stored files
- the file of every sound in both files is there, because a sound whose file is missing may have the wrong hash
- no `.unreadable-` file is in the library folder, because repairing it by hand would need its sounds

Only files with a name SoundNation gives are ever deleted. If you delete both `library.json` and its `.bak` to start over, the files of the old library are deleted at a later start.

An import that fails deletes the file it had just added, unless another sound or import uses it. When a file that is being imported is already in `Media` but damaged, the good copy replaces it.

## Changing the format

1. Adding a key that older versions can ignore needs no new version. They keep it. If zero or `false` is a choice, make the property nullable, because a missing key must mean "not set".
2. Raise `schemaVersion` when older data has to be converted, and add one step per version in `LibraryRepair`. **Also raise it for any new reference to a media file**, and add that reference to `LibrarySnapshot.Uses` and `SoundLibrary.FindUsedMediaAsync`. Older versions delete unused media, and a higher version stops them.
3. Raise `minimumWriterVersion` as well when a save by an older version would damage the library: a key changed its type or meaning, or `MediaFormats` got a new extension. Older versions then open the library read-only, also after going back to an earlier release. `minimumWriterVersion` itself must stay a number at the top level, because older versions read it even from a file they cannot read otherwise.
4. Keep `tests/SoundNation.Core.Tests/Library/TestData/library-v<N>.json` for every version, with a test that it is read correctly.
