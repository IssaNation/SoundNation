# The sound pack format

A sound pack is one file with the extension `.snpack`. It holds sounds with their names, pictures and settings, so that one person can give them to another. SoundNation makes packs with **Export as a pack** and reads them with **Import a pack**. The format is open: other programs may read and write it. This page describes version 1.

## The file

A pack is a ZIP file with these files in it:

| File | Content |
| --- | --- |
| `pack.json` | What is in the pack, as UTF-8 JSON. |
| `Media/<sha256><extension>` | The sound files, complete and unchanged. The name is the SHA-256 of the content in 64 lower-case hexadecimal digits, and the extension the file had, in lower case. |
| `Images/<sha256>.png` | The pictures: PNG files of at most 256 x 256 pixels. |

Two sounds that use the same file name the same one. Any other file in the ZIP file is ignored, and names are exact: `Pack.json` or `media/...` is another file.

The ZIP file must be a plain one: no ZIP64, not split, no comment at its end, no encryption, and only the methods "stored" and "deflate". SoundNation stores everything but `pack.json` without compressing it, and gives every file the date 1 January 1980.

## pack.json

```json
{
  "format": "soundnation-pack",
  "version": 1,
  "name": "Horns",
  "author": "Someone",
  "license": "CC0",
  "description": "Loud ones.",
  "sounds": [
    {
      "name": "Airhorn",
      "media": {
        "sha256": "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef",
        "extension": ".mp3",
        "byteLength": 48211
      },
      "volumeDb": -3,
      "normalize": false,
      "color": "red",
      "emoji": "🎺",
      "image": {
        "sha256": "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210"
      },
      "play": {
        "mode": "Overlap",
        "loop": false,
        "audience": "Everyone",
        "stopOthers": false,
        "muteMicrophone": false
      },
      "trim": {
        "start": 0.5,
        "end": 2.25,
        "fadeIn": 0,
        "fadeOut": 0.2
      }
    }
  ]
}
```

| Key | Meaning |
| --- | --- |
| `format` | Always `soundnation-pack`. |
| `version` | `1`. A pack with a higher number is not read. |
| `name` | The name of the board an import makes. |
| `author`, `license`, `description` | What the maker wrote about the pack. Optional, plain text, only shown. |
| `sounds` | The sounds, in the order of the board. |
| `sounds[].media` | The sound's file. Required. `extension` is one of `.wav`, `.mp3`, `.ogg`, `.oga`, `.opus`, `.flac`, `.m4a`, `.aac`, `.mp4`, `.wma` and `.webm`. `byteLength` is the length of the file. |
| The other keys of a sound | Optional. They mean the same as in the library file, see [library-format.md](library-format.md#libraryjson). |

Reading is strict where a mistake could hide something: a key that appears twice, a comment or a trailing comma makes the pack unreadable. Keys that are not in the tables above are ignored. An unknown `mode` is read as `Stop`, an unknown `audience` as `Me`, and an unknown `color` as none. Values out of range are brought into it, and texts are cleaned like those of the library.

## What a pack does not hold

An export leaves out what is private or of no use to someone else: hotkeys, favorites, IDs, dates, the name the sound file had, and settings of the app. It does hold the complete sound files. So their tags are in it (a title, an artist, perhaps a comment), and for a trimmed sound the parts that were cut off.

## What an import refuses

A pack can come from a stranger, so SoundNation checks it before and while it unpacks it. It refuses a pack

- larger than 2 GB, with more than 2,500 files in the ZIP file, or with a ZIP directory over 1 MB
- whose `pack.json` is larger than 4 MB or names no sounds or more than 1,000
- with two files of the same name, in whatever case
- that unpacks to more than 2 GB or holds more than 10 hours of sound
- with a sound SoundNation would not import as a file either: it is too long, damaged or in an unknown format
- with a file that is missing or whose length or hash differs from what `pack.json` says
- with a picture that is no PNG file, is larger than 256 x 256 pixels or 1 MB, or cannot be decoded

What a file in the ZIP file says about its own length is never trusted: the bytes are counted while they are unpacked. No name from a pack becomes the name of a file. Pictures are decoded and written again, so that only their pixels get into the library. No link is opened, and nothing but the files above is read.

An import adds everything or nothing. All files are stored, checked and decoded first; then one change to the library adds a new board with new sounds. A sound the library has already is added once more, but its file is not stored twice.

## Changing the format

- A new optional key that an older version may ignore needs no new version.
- Anything an older version would read wrongly needs a higher `version`, which older versions refuse with a message to update.
- Never carry a key that is not known into the library or out of it.
