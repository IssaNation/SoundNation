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
| `Images\<sha256>.png` | The pictures chosen for sounds, scaled down, each named by the SHA-256 of its content |

Beside the library folder is a folder `Backups`, see [Backups](#backups).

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
      "isFavorite": true,
      "color": "blue",
      "emoji": "📣",
      "image": { "sha256": "5d41402abc4b2a76b9719d911017c592ae3f1e0c5a5d0c0e4c0b0a9f8e7d6c5b" },
      "play": {
        "mode": "Pause",
        "loop": true,
        "audience": "Everyone",
        "stopOthers": false,
        "muteMicrophone": true
      },
      "trim": { "start": 0.2, "end": 4.75, "fadeIn": 0, "fadeOut": 0.5 },
      "hotkey": { "keys": "Ctrl+Numpad1", "reserved": false },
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
| `sounds[].isFavorite` | Whether the sound is a favorite. Left out if not |
| `sounds[].color` | `blue`, `yellow`, `red`, `green`, `pink`, `purple`, `orange` or `teal`. Left out, or a name this version does not know: a colour that follows from the ID |
| `sounds[].emoji` | One emoji (or any other single character) to show for the sound |
| `sounds[].image` | The picture to show for the sound. It goes before the emoji; without both, the first letter of the name is shown |
| `sounds[].play` | How the sound plays when its tile or hotkey is pressed. Left out when all of it is as usual |
| `sounds[].play.mode` | What a press does while the sound plays: `Stop`, `Pause` (the next one goes on), `Restart`, `Overlap` (once more on top) or `Hold` (plays while the hotkey is held). `Stop` if left out or not known to this version |
| `sounds[].play.loop` | Whether the sound repeats until it is stopped |
| `sounds[].play.audience` | Who hears it: `Everyone`, `Me` or `Others`. `Everyone` if left out, `Me` if not known to this version, so that others never hear what was not meant for them |
| `sounds[].play.stopOthers` | Whether all other sounds stop when it starts |
| `sounds[].play.muteMicrophone` | Whether the microphone is silent while others hear the sound |
| `sounds[].trim` | Which part of the file plays. Left out for all of it. The file itself is never changed |
| `sounds[].trim.start`, `.end` | Where the sound starts and ends, in seconds from the start of the file. `end` is left out for the end of the file |
| `sounds[].trim.fadeIn`, `.fadeOut` | How long the sound fades in from its start and out to its end, in seconds |
| `sounds[].hotkey` | The sound's hotkey. Left out if it has none |
| `sounds[].hotkey.keys` | The modifiers and the key, or a mouse button, such as `F6`, `Ctrl+Alt+Numpad1` or `Mouse4`. A key is named after its place on a US keyboard. A text this version cannot read is kept and counts as no hotkey |
| `sounds[].hotkey.reserved` | Whether Windows is asked to keep the key from other programs. Ignored for keys where it cannot |
| `boards` | The boards, in the order of their tabs. Each lists a sound at most once |

Whether a file is missing or damaged is worked out while the program runs and is never stored.

## Reading

- Comments, trailing commas and numbers in quotes are accepted. Keys SoundNation does not know are kept at every level.
- Values that break the rules are repaired, and the repaired library is saved: an ID that is missing, invalid or used twice gets a new one; a board loses sounds that do not exist and repeats; names lose control characters and are limited to 200 characters; volumes are brought into range; an `emoji` is cut to its first character; the hash and extension of a `media` or `image` entry become lower case, and an entry that then names no possible library file is dropped, so the sound shows as missing or without its picture.
- When a repair drops a `media` or `image` entry or finds no `sounds` list, a copy of the file as it was is kept as `.unreadable-`. The same happens when `library.json` was missing and `.bak` took its place, because the sounds of the last save are then lost.
- A file that is not valid JSON, or has the same key twice in one object, is moved aside, and `.bak` takes its place. If that is unreadable too, it is also kept and the library starts empty.
- A file that only newer versions may change, or one over 64 MB, is never moved, replaced or saved.

The library opens read-only, with sounds playable where it could be read, when a newer version wrote it, another copy has it open, its folder cannot be written to, or it is too large.

## Saving

A save writes a temporary file, flushes it to the disk, renames `library.json` to `library.json.bak`, and renames the temporary file to `library.json`. A crash at any point leaves at least one complete file. Changes are saved 300 ms after the last one, and at most 2 seconds after the first. A library that would be larger than the 64 MB that can be read is not saved.

## When media files and pictures are deleted

Removing a sound, or giving it another picture, changes only `library.json`. The files in `Media` and `Images` are looked at once, each time the library is opened. A file is deleted when neither `library.json` nor `library.json.bak` nor a backup names its hash, whatever the extension, and only if all of this is true:

- `library.json` was read normally and nothing in it had to be repaired
- this version knows the schema version, and the library is not read-only
- `library.json.bak` is absent, or could be read without repairs
- every sound in both files has a `media` entry, because a sound without one may belong to one of the stored files
- the file of every sound in both files is there, because a sound whose file is missing may have the wrong hash (for `Images`: also every picture; a missing picture does not keep files in `Media`)
- no `.unreadable-` file is in the library folder, because repairing it by hand would need its sounds
- the folder with the backups can be listed, and every backup in it can be read, without repairs and by this version

Only files with a name SoundNation gives are ever deleted. If you delete both `library.json` and its `.bak` to start over, the files of the old library are deleted at a later start.

So the file of a removed sound goes when the last backup with that sound has gone. **Delete backups...** in the settings deletes all backups at once.

An import or a new picture that fails deletes the file it had just added, unless another sound or import uses it. When a file that is being stored is already there but damaged, the good copy replaces it.

## Backups

The folder `Backups` is beside the library folder. A backup is a ZIP file named by its time in UTC and why it was made, such as `20261222T100000Z-daily.zip`. In it are `library.json` and `settings.json`, byte for byte, and `backup.json` with the version of SoundNation, the reason, the number of sounds and the SHA-256 of both files. The sound files are not in it.

| Reason | When | How many are kept |
|---|---|---|
| `daily` | At the first start of a day, if a file changed since the last backup | 10 |
| `version` | At the first start of another version of SoundNation | 5, together with `restore` |
| `restore` | Before a backup is restored | |

Old backups are deleted only after a new one was written and read back. SoundNation deletes only files with such names. A backup you renamed stays, and still protects the files it names, but is not in the list.

`restore.json` in the same folder says which backup the next start has to restore. It is deleted when that is done, or when it is not possible.

## Changing the format

1. Adding a key that older versions can ignore needs no new version. They keep it. If zero or `false` is a choice, make the property nullable, because a missing key must mean "not set".
2. Raise `schemaVersion` when older data has to be converted, and add one step per version in `LibraryRepair`. **Also raise it for any new reference to a media file**, and add that reference to `LibrarySnapshot.Uses` and `SoundLibrary.FindSoundsWithFilesAsync`. Older versions delete unused media, and a higher version stops them. A new kind of file can have a folder of its own instead, as `Images` has: older versions never look into it.
3. Raise `minimumWriterVersion` as well when a save by an older version would damage the library: a key changed its type or meaning, or `MediaFormats` got a new extension. Older versions then open the library read-only, also after going back to an earlier release. `minimumWriterVersion` itself must stay a number at the top level, because older versions read it even from a file they cannot read otherwise.
4. Keep `tests/SoundNation.Core.Tests/Library/TestData/library-v<N>.json` for every version, with a test that it is read correctly.
