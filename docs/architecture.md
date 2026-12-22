# Architecture

This page explains how SoundNation is put together. It summarizes sections 3 and 5 of the [plan](PLAN.md), which has the reasons behind each choice.

**Much of this is planned, not built.** Milestones M0 and M1 built the first slices: the audio engine, the hotkey listener, the updater, the data folders, and the window with its tray icon. They are tested on their own, and the window does not use the audio engine or the hotkeys yet. The mixer, the change journal and the voice changer do not exist yet. Each section says which parts are built.

## Projects and layers

Built: the projects and the references between them.

| Project | Purpose | May depend on |
|---|---|---|
| `src/SoundNation.Core` | Everything without UI or Windows APIs. Built: settings, the data folders (`Paths`), the sound library and boards (`Library`), hotkey chords and matching (`Hotkeys`), and the update policy (`Updates`). Planned: the sound-pack format. | No other SoundNation project |
| `src/SoundNation.Audio` | The audio engine, built on NAudio with WASAPI in shared mode. Built: the device list and the engine (two outputs, mixing, limiter, drift correction, device reconnect, the voice bus, glitch counters), decoding sound files with loudness measurement, and importing sounds into the library, keeping them in memory and playing them (`Library`). | Core |
| `src/SoundNation.Platform.Windows` | Win32 interop. Built: single instance, the Raw Input hotkey listener (`Input`) and a check for Windows shutting down. Planned: start with Windows and the per-app volume (session) mixer. | Core |
| `src/SoundNation.App` | The Avalonia user interface: views and view models, the tray icon, settings, and the updater on Velopack (`Updates`). | Platform.Windows, Audio, Core |
| `tools/SoundNation.Lab` | A console program for diagnostics and hardware checks: devices, audio engine checks, sound files and libraries, and a hotkey monitor. See its [README](../tools/SoundNation.Lab/README.md). | Not used by any project in `src` |
| `tests/*` | Automated tests. | Not used by any project in `src` |

```text
                SoundNation.App
               │       │       │
               ▼       │       ▼
Platform.Windows       │       Audio
               │       │       │
               ▼       ▼       ▼
               SoundNation.Core
```

The rules:

- Core depends on no other SoundNation project. It has no UI code and calls no Windows APIs, so it can be tested anywhere.
- Audio and Platform.Windows depend only on Core. They do not depend on each other or on the UI.
- Only the App project uses Avalonia. Keeping the other layers free of UI code means the UI could be replaced without rewriting the engine.

## Audio signal flow

Mostly built. The engine in `src/SoundNation.Audio` has both outputs, the microphone and sounds channels with their sends, a limiter on each output, drift correction, device reconnect, the voice bus with a swappable source and the glitch counters; [its README](../src/SoundNation.Audio/README.md) describes it. Importing sounds, measuring their loudness, keeping them decoded in memory and playing them by their ID are built too. Planned: showing the glitch count in Settings. The app does not run the engine yet; the Lab does.

```text
Hotkey thread (Raw Input) ─┐
UI (Avalonia) ─────────────┼─ commands ─► audio engine (real-time threads, 48 kHz)
                           │
  Microphone ─► voice bus ─┤   voice bus source is exactly one of: raw mic / voice changer (Stage 2) / none
  Sounds ─────► sound bus ─┤
                           ├─► "others" mix ─► limiter ─► virtual cable ─► Discord / game
                           └─► "me" mix ─────► limiter ─► your headphones
```

- The "others" mix goes to a virtual audio cable such as VB-CABLE. In Discord or the game, you pick the cable's output ("CABLE Output") as your microphone.
- The "me" mix goes to your headphones, so you hear your sounds too.
- The engine mixes at 48 kHz, 32-bit float, stereo. Windows converts to each device's own format.
- Sounds are decoded once, converted to 48 kHz stereo, measured for loudness, and kept in memory. WAV, Ogg Vorbis and Opus files are read by managed code, MP3, AAC (M4A) and FLAC by Windows (Media Foundation). Built in `SoundFileDecoder`.
- `SoundImporter` copies files into the library and `SoundCache` keeps the decoded sounds in memory, up to a budget (1 GB by default) and outside the garbage-collected heap. Decoding runs on up to two background threads with a lower priority than the rest of the app; a sound the user plays goes first. Nothing decoded is stored on disk, so sounds are decoded again after each start. A file that hangs its decoder is given up after two minutes, so it cannot stop the other sounds from loading for good, nor the app from closing.
- `LibrarySoundPlayer` connects the two: it takes a sound's ID, gets the decoded sound from the cache, works out its gain and plays it on the engine. A sound that still has to be loaded starts by itself only if that takes no more than half a second; one that came later would surprise.
- A limiter on each output (ceiling -1 dBFS) stops clipping when sounds overlap.
- Each output device runs on its own clock and its own audio thread. Audio that passes from one device to another, such as microphone to cable, goes through a short bounded queue per output with drift correction. Two devices that run at slightly different speeds then never build up delay or drop out.
- The device buffer is set explicitly: 40 ms by default, with a 50 ms microphone queue. Both are provisional. They come from M0 runs on virtual devices only, and stay provisional until the hand check with a real headset, microphone and game ([manual-checks.md](manual-checks.md), check 1a) has been run.
- The engine opens only the devices it is given. It never falls back to a default device and never changes a device's volume or mute, or Windows' default devices.
- Each device opens, closes and recovers on its own. Devices are remembered by ID and reopened when they come back, for example when a wireless headset is turned off and on again; the other devices play on meanwhile. An outage is shown as the device's state and is not counted as a glitch.
- The cable's far end is refused as the microphone, because others would hear themselves in a loop. The check compares the names of the two Windows devices, so it is a heuristic, and one pair can be allowed. While Windows cannot say, others hear no voice and the microphone's status says why.
- Me stays closed on the device that others hear, because everything meant for you alone would reach the call.
- The others output decides whether the voice may be heard at the moment it plays it: from the mute, level and send as they are then, and from the time each piece of audio was recorded. Speech from while it was closed, or older than about half a second (plus a voice changer's declared delay), is dropped, whatever held it up on the way.
- The voice bus source can be an external one, which Stage 2's voice changer will use. Its audio comes in numbered sessions: a mute, unmute or switch begins a new one, and everything from an older one is dropped. Audio that is older than the source's declared delay allows is not played either.
- The engine counts audio glitches (underruns, microphone queue problems, capture overruns and gaps, and gaps and dropped excess in an external voice). Showing the count in Settings is planned.

## Channels with sends

Engine channels partly built: the microphone and sounds channels exist. The changed voice comes in Stage 2, and app channels in M6.

The whole app uses one model: everything is a channel with a fader, a mute and a level meter.

- **Engine channels** carry audio through SoundNation's own engine: the microphone, the sounds and, in Stage 2, the changed voice. Each engine channel has its own level and two sends: one to what you hear ("me") and one to what others hear ("others"). Each send has its own level.
- **App channels** (Game, Chat, Media, Other) are groups of apps in the mixer. Their audio does not pass through SoundNation's engine. SoundNation sets each app's volume, mute and output device through Windows' per-app audio sessions, and each app keeps playing straight to your device, so there is no added delay.

## Real-time rules for audio threads

Built into the engine. These rules apply to all audio code from the first line written. The engine's [README](../src/SoundNation.Audio/README.md) explains how each one is met, and the unit tests check that the audio-thread code allocates nothing.

The threads that fill audio buffers must never wait. If a buffer is late, you hear a click or a gap. .NET briefly pauses threads during garbage collection, so the engine is built to avoid causing one and uses a buffer of about 40 to 50 ms. The app runs at "above normal" priority, because a busy game could otherwise stretch such a pause to seconds. Code that runs on an audio thread:

- **does not allocate memory.** Buffers are created in advance and reused. No new class instances, boxing, LINQ, closures, string formatting or growing collections on the audio path.
- **takes no locks.** What the UI and the hotkey thread want, such as playing or pausing a sound or a new level, is written to plain fields that the audio thread reads at its next block and ramps to. Audio between threads goes through lock-free queues. The audio thread publishes its meters and counters the same way.
- **does not log.** It updates counters, such as the glitch counter, and another thread reads and logs them.
- **does not await or block.** No `async`, no file or network access, and no waiting on other threads.

The rules cover our own code. NAudio, which calls it, may once grow a buffer on the capture thread; that is accepted.

## Changes to Windows audio are journaled and reversible

Planned (milestone M6).

SoundNation must never leave the PC silent or on the wrong device.

- Every change SoundNation makes to Windows' own audio state is written to a journal before it is made. That covers an app's volume, an app's output device, the default device and any mute.
- The journal is replayed to put things back on quit, on the next start after a crash, and on uninstall. A value is put back only if it is still the one SoundNation wrote, so changes you made yourself are kept.
- A "Restore Windows audio" button does this on demand, and a "What SoundNation changed" view shows the journal.
- A muted microphone is never unmuted automatically.
- Anything that moves audio, such as switching the default device or sending an app to another device, happens only when you ask for it.
- Each recovery path is tested by killing the app, not assumed to work.

## Where user data lives

Built: the folders (`Core/Paths`), the settings file (`Core/Settings`) and the library with its boards (`Core/Library`). The app does not open the library yet (M2).

| What | Where |
|---|---|
| Settings | `%APPDATA%\SoundNation\settings.json` |
| Sound library and boards | `%LOCALAPPDATA%\SoundNation\Library` |
| Logs | `%LOCALAPPDATA%\SoundNation\Logs` |
| Everything, in the portable copy | a `data` folder beside `SoundNation.exe` |

The program decides which case applies from files on disk:

- **Installed:** Velopack's `Update.exe` is one folder up and its manifest `sq.version` is beside `SoundNation.exe`. Data goes to the profile folders above, and this is the only copy that checks for updates.
- **Portable:** a file named `portable` sits beside `SoundNation.exe`. All data goes to the `data` folder beside it. There is no updater, and nothing is written to the profile folders.
- **Unpackaged:** anything else, such as a build folder. Data goes to the profile folders, with no updater.

- User data is kept outside the program's install folder. Updates and uninstall never delete your library. A `portable` file inside an install is ignored for this reason.
- The install folder must never be one of these folders or contain them, because an uninstall removes the whole install folder.
- Settings files carry a version number and are written atomically, so a crash during a save cannot leave a half-written file. A file without a version number is read as the oldest version, so every migration runs on it.
- Settings degrade one value at a time. A value stored by name that this build does not know, such as an update mode added by a newer build, reads as its safe default (update mode Off, the build's own update channel), and the rest of the file is kept. So are keys this build does not know, in every section, when it saves.
- A file that cannot be read at all is kept aside as `settings.json.unreadable-<UTC time>`, never replacing an earlier copy. The settings are then reset to the defaults with update checks off, and the reset is saved at once, so a broken file never turns network checks back on. Every reset is noted in the updater's log, whether it is found at startup or later in the run, when the updater or the Settings page reads the file again.
- One settings store is opened on the file, in `Program`. The Settings page and the updater both save through it. Each change is applied to the stored document under the store's lock, so neither overwrites the other's change.
- The library is one file, `library.json`, with the sounds and boards, and a `Media` folder with a copy of every imported sound file, named by its content. [library-format.md](library-format.md) describes both.
- `SoundLibrary` keeps the library in memory and is the only one that changes it. A lock file makes any second copy open it read-only. So does a library that only a newer version may change.
- Each save of the library keeps the one before as `library.json.bak`, which is used when `library.json` is missing or unreadable.
- Removing a sound does not delete its media file. Unused files are deleted when the library is next opened, only if the previous copy does not use them either and nothing about the load was unusual.

## Startup, window and tray

Built.

`Program.Main` runs in this order:

1. The updater hook. When the installer starts the program to install, update or uninstall, Velopack does its work and exits here. Copies that are not installed skip it.
2. The data folders and the settings. They are read before the UI starts, because low-impact mode (drawing on the CPU instead of the GPU) can only be chosen then.
3. Single instance. The first copy owns a mutex for the user's session; another copy's handle on it never holds the slot, and a copy that crashed frees it. A second copy asks the first to show its window, and exits. If the first copy does not answer because it is exiting, the second copy tries once more to claim the slot and starts normally if it gets it. A copy that may not open the mutex, for example while a copy started as administrator runs, treats the slot as taken. The first copy stops taking these requests as soon as its window has closed for good.
4. The updater: an update downloaded earlier, but not installed because the app did not quit normally, is installed now, before any window opens. Then the background checks start.
5. Avalonia and the window. After the window closes, a downloaded update is installed once the program has exited.

The window has a tray icon (Open and Quit). With "close to tray" on, closing the window hides it; a hidden window draws nothing. `--minimized` starts with only the tray icon. The window asks Windows for the Mica backdrop and uses a solid background where Mica is not available, as in low-impact mode.

## Hotkeys

Built in Core and Platform.Windows, and tried out with `SoundNation.Lab hotkeys`. The app does not use them yet (M3).

- A dedicated thread reads keyboard input, and mouse buttons only while a mouse hotkey is bound, through Raw Input. Keys still reach the game; nothing is loaded into it.
- A key is identified by its scan code, so a hotkey means the same physical key on every keyboard layout.
- Only modifier keys and keys bound to an action are tracked. Nothing records or logs other keys.
- A held hotkey is released if its key-up may have been lost (a focus change, the lock screen, a device change), after checking the real key state.
- A hotkey can optionally be reserved through Windows (`RegisterHotKey`), so the game does not also get it. Windows reports a reserved press only by its virtual key, so only keys whose virtual key is their own in every layout can be reserved: F1 to F24, the keypad keys other than Enter, Pause, and the media and volume keys. Any other hotkey is watched only.

## Updates

Built. Updates come from this repository's GitHub Releases through [Velopack](https://velopack.io). There is no update server. [releasing.md](releasing.md) has the details.

- Three modes: Off, Notify (the default) and Automatic. The first-run question that sets the mode is planned.
- The first check runs 60 seconds after start, then at most once every 24 hours. Checks run in the background and failures only go to the log.
- SoundNation never restarts itself to install an update. A downloaded update is installed after you quit, or at the next start if the app did not quit normally.
- The policy (`Core/Updates`) has no Velopack types; the Velopack code is in `App/Updates`.

## Later: the voice changer

Planned (Stage 2). The voice changer runs as a separate helper process. SoundNation sends it microphone audio and gets the changed voice back, and the changed voice becomes the source of the voice bus. The helper never opens audio devices itself, so every sound still goes through SoundNation's limiter and mute. Section 6 of the [plan](PLAN.md) has the details.
