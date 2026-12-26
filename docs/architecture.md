# Architecture

This page explains how SoundNation is put together. It summarizes sections 3 and 5 of the [plan](PLAN.md), which has the reasons behind each choice.

**Much of this is planned, not built.** Milestones M0 to M3 built the audio engine, the sound library, hotkeys and play modes, the updater, the data folders, and the app window with its soundboard, microphone, device, hotkey, settings and setup pages. Milestone M6 added the mixer for other apps: its page, the small one at the tray icon, its hotkeys and its change journal. M7 added switching the output device, following an order of devices, the user's own names for devices, and the output device of each app. M11 and M12 added the voice changer, with an engine that is on the PC already. Each section says which parts are built.

## Projects and layers

Built: the projects and the references between them.

| Project | Purpose | May depend on |
|---|---|---|
| `src/SoundNation.Core` | Everything without UI or Windows APIs. Built: settings, the data folders (`Paths`), the sound library and boards (`Library`), hotkey chords and matching (`Hotkeys`), sound packs (`Packs`), backups (`Backups`), what the mixer writes and its journal (`Mixer`), when to switch the output device (`Outputs`), profiles for games (`Profiles`), the voices of the voice changer and the download of its engine (`VoiceChanging`), the update policy (`Updates`) and the log file (`Diagnostics`). | No other SoundNation project |
| `src/SoundNation.Audio` | The audio engine, built on NAudio with WASAPI in shared mode. Built: the device list and the engine (two outputs, mixing, limiter, drift correction, device reconnect, the voice bus, glitch counters), decoding sound files with loudness measurement, and importing sounds into the library, keeping them in memory and playing them (`Library`), the volume of other apps in Windows (`Sessions`), and Windows' default output device (`Outputs`). Also the voice changer's side in the app (`VoiceChanging`). | Core |
| `src/SoundNation.VoiceHelper` | One Python file, the process that changes a voice. It runs in the Python of the RVC engine, not in ours, and is no .NET project. | The engine |
| `src/SoundNation.Platform.Windows` | Win32 interop. Built: single instance, the Raw Input hotkey listener (`Input`), start with Windows (`Startup`), the fenced-in process that decodes files or changes a voice (`Workers`), the icons of programs (`Shell`), what the driver of an NVIDIA graphics card says about it (`Graphics`), which programs run and which one is in front, and a check for Windows shutting down. | Core |
| `src/SoundNation.App` | The Avalonia user interface: views and view models, the services that run the engine and the library (`Services`), the tray icon, settings, the log and the diagnostics (`Diagnostics`), and the updater on Velopack (`Updates`). | Platform.Windows, Audio, Core |
| `tools/SoundNation.Lab` | A console program for diagnostics and hardware checks: devices, audio engine checks, sound files and libraries, the mixer, the default output device, the voice changer, and a hotkey monitor. See its [README](../tools/SoundNation.Lab/README.md). | Not used by any project in `src` |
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

Mostly built. The engine in `src/SoundNation.Audio` has both outputs, the microphone and sounds channels with their sends, a limiter on each output, drift correction, device reconnect, the voice bus with a swappable source, the voice effects and the glitch counters; [its README](../src/SoundNation.Audio/README.md) describes it. Importing sounds, measuring their loudness, keeping them decoded in memory and playing them by their ID are built too. The app runs the engine since M2; [The app around the engine](#the-app-around-the-engine) describes how.

```text
Hotkey thread (Raw Input) ─┐
UI (Avalonia) ─────────────┼─ commands ─► audio engine (real-time threads, 48 kHz)
                           │
  Microphone ─► voice bus ─┤   voice bus source is exactly one of: raw mic / voice changer / none
  Sounds ─────► sound bus ─┤
                           ├─► "others" mix ─► limiter ─► virtual cable ─► Discord / game
                           └─► "me" mix ─────► limiter ─► your headphones
```

- The "others" mix goes to a virtual audio cable such as VB-CABLE. In Discord or the game, you pick the cable's output ("CABLE Output") as your microphone.
- The "me" mix goes to your headphones, so you hear your sounds too.
- The engine mixes at 48 kHz, 32-bit float, stereo. Windows converts to each device's own format.
- Sounds are decoded once, converted to 48 kHz stereo, measured for loudness, and kept in memory. WAV, Ogg Vorbis and Opus files are read by managed code, MP3, AAC (M4A) and FLAC by Windows (Media Foundation). Built in `SoundFileDecoder`, which runs in [a process of its own](#files-from-strangers).
- `SoundImporter` copies files into the library and `SoundCache` keeps the decoded sounds in memory, up to a budget (1 GB by default) and outside the garbage-collected heap. Decoding runs on up to two background threads with a lower priority than the rest of the app; a sound the user plays goes first. Nothing decoded is stored on disk, so sounds are decoded again after each start. A file that hangs its decoder is given up after two minutes and its process ended, so it cannot stop the other sounds from loading for good, nor the app from closing.
- `LibrarySoundPlayer` connects the two: it takes a sound's ID, gets the decoded sound from the cache, works out its gain and plays it on the engine. A sound that still has to be loaded starts by itself only if that takes no more than half a second; one that came later would surprise.
- A sound can play only a part of its file, with a fade in and out. The file is never changed: the part is worked out in whole frames when the sound starts, and the voice plays only that. Its loudness stays that of the whole file.
- A limiter on each output (ceiling -1 dBFS) stops clipping when sounds overlap.
- Each output device runs on its own clock and its own audio thread. Audio that passes from one device to another, such as microphone to cable, goes through a short bounded queue per output with drift correction. Two devices that run at slightly different speeds then never build up delay or drop out.
- The device buffer is set explicitly: 40 ms by default, with a 50 ms microphone queue. Both are provisional. They come from M0 runs on virtual devices only, and stay provisional until the hand check with a real headset, microphone and game ([manual-checks.md](manual-checks.md), check 1a) has been run.
- The engine opens only the devices it is given. It never falls back to a default device and never changes a device's volume or mute, or Windows' default devices.
- Each device opens, closes and recovers on its own. Devices are remembered by ID and reopened when they come back, for example when a wireless headset is turned off and on again; the other devices play on meanwhile. An outage is shown as the device's state and is not counted as a glitch.
- The cable's far end is refused as the microphone, because others would hear themselves in a loop. The check compares the names of the two Windows devices, so it is a heuristic, and one pair can be allowed. While Windows cannot say, others hear no voice and the microphone's status says why.
- Me stays closed on the device that others hear, because everything meant for you alone would reach the call.
- The others output decides whether the voice may be heard at the moment it plays it: from the mute, level and send as they are then, and from the time each piece of audio was recorded. Speech from while it was closed, or older than about half a second (plus a voice changer's declared delay), is dropped, whatever held it up on the way.
- The voice bus source can be an external one, which the voice changer is. Its audio comes in numbered sessions: a mute, unmute or switch begins a new one, and everything from an older one is dropped. Audio that is older than the source's declared delay allows is not played either.
- The voice effects run inside the voice bus: gain, low cut, noise suppression and gate before a voice changer, and equalizer, compressor and limiter after it. With all of them off, the voice stays exactly as it was. They begin anew with every session, so nothing said while muted can come out of them later. Noise suppression delays the voice by 20 to 30 ms.
- The engine counts audio glitches (underruns, microphone queue problems, capture overruns and gaps, and gaps and dropped excess in an external voice). Settings shows the count.

## Files from strangers

Built. The app never decodes a sound file or a picture itself. It starts its own program again with `--decode-worker`, and that process gets one file after the other. A file that crashes a decoder or hangs it costs that file and not the app or a call, and one that takes it over is kept inside.

- **The fences** are in `Platform.Windows/Workers`. A job object ends the process with the app, however that ends, lets it start no other process, limits its memory (512 MB for sounds, 1.5 GB for pictures) and keeps it from the clipboard and other windows. Its token has no privileges, low integrity, and only the rights that every user of the PC has: it can read Windows' own files and others that are open to everybody, but not the user's profile folder. It gets none of the user's environment variables. Windows also refuses it memory that is both written and run.
- The program itself is in the profile folder when it is installed. So the first thread may still read it while it loads, and gives that right back before the process gets any file.
- A build that is not native reads and compiles its own code while it runs. There the process can read what the user can, but not change it.
- **What it gets and gives.** It gets a read-only handle to each file, never its name, and sends back samples, or the pixels of a small picture. The app checks the size and kind of every answer, counts and corrects the samples, makes the PNG file it stores from the pixels, and writes the messages itself. See [SoundNation.Audio](../src/SoundNation.Audio/README.md).
- **Its life.** It starts when it is needed and ends after 10 seconds without work, or at once when the user cancels, the time is up, or the app quits. There are at most two for sounds, and another for pictures.
- **What remains.** A process is used for several files, because starting one for each would make a sound that is not in memory start later. So one that was taken over could read and change what it decodes until it ends. It cannot reach the files on the disk with that.
- Some security software or a policy may keep such a process from starting. Then the app starts one that can read what the user can, but still change nothing, also when the app itself runs as administrator. `app.log` has a line about it. No file can cause this, because it is decided before the process gets one. If no process starts at all, files cannot be read.

## Channels with sends

Built, except for the changed voice, which comes in Stage 2, and an output device for each app.

The whole app uses one model: everything is a channel with a fader, a mute and a level meter.

- **Engine channels** carry audio through SoundNation's own engine: the microphone, the sounds and, in Stage 2, the changed voice. Each engine channel has its own level and two sends: one to what you hear ("me") and one to what others hear ("others"). Each send has its own level.
- **App channels** (Game, Chat, Media, Other) are groups of apps in the mixer. Their audio does not pass through SoundNation's engine. SoundNation sets each app's volume and mute through Windows' per-app audio sessions, and each app keeps playing straight to your device, so there is no added delay. See [Mixer](#mixer).

## Real-time rules for audio threads

Built into the engine. These rules apply to all audio code from the first line written. The engine's [README](../src/SoundNation.Audio/README.md) explains how each one is met, and the unit tests check that the audio-thread code allocates nothing.

The threads that fill audio buffers must never wait. If a buffer is late, you hear a click or a gap. .NET briefly pauses threads during garbage collection, so the engine is built to avoid causing one and uses a buffer of about 40 to 50 ms. The app runs at "above normal" priority, because a busy game could otherwise stretch such a pause to seconds. Code that runs on an audio thread:

- **does not allocate memory.** Buffers are created in advance and reused. No new class instances, boxing, LINQ, closures, string formatting or growing collections on the audio path.
- **takes no locks.** What the UI and the hotkey thread want, such as playing or pausing a sound or a new level, is written to plain fields that the audio thread reads at its next block and ramps to. Audio between threads goes through lock-free queues. The audio thread publishes its meters and counters the same way.
- **does not log.** It updates counters, such as the glitch counter, and another thread reads and logs them.
- **does not await or block.** No `async`, no file or network access, and no waiting on other threads.

The rules cover our own code. NAudio, which calls it, may once grow a buffer on the capture thread; that is accepted.

## Changes to Windows audio are journaled and reversible

Built for the volume, the mute and the output device of apps. What comes later has to keep the same rules. Windows' default device is the exception: it is the user's own choice, as if made in Windows' settings, so it stays when SoundNation quits and is not in a journal. See [The output device](#the-output-device).

SoundNation must never leave the PC silent or on the wrong device.

- Every other change SoundNation makes to Windows' own audio state is written to a journal before it is made.
- Things are put back on quit, on the next start after a crash, on uninstall, and when the user asks for it (`IMixer.RestoreAsync`). Only the device of an app stays on a quit and a start, because the user chose it to stay. A value is put back only if it is still the one SoundNation wrote, so changes you made yourself are kept.
- A muted microphone is never unmuted automatically.
- Anything that moves audio, such as switching the default device or sending an app to another device, happens only when you ask for it, or have turned on that it follows your order.
- Each recovery path is tested by killing the app, not assumed to work.

## Mixer

Built. It sets the volume and mute that Windows keeps for each program on each device (an audio session), and [the device that a program plays on](#the-device-of-an-app). No device's own volume is touched.

- **`SessionMixer`** (Core) decides what to write. It knows no Windows, thread or timer, so its tests can stop it at every step.
- **`MixerThread`** (Core) is the one thread that runs it and owns every COM object. Windows' callbacks and the UI only leave work for it.
- **`WindowsSessions`** (Audio) finds the sessions of all playback devices, with its own COM interfaces: NAudio hides who made a change.
- **`MixerControl`** (App) is the `IMixer` that pages, tray and hotkeys use. It saves the faders and sorts games by the window in front.

What Windows gets is the original volume times the levels of the app, its channel and the balance. The original is what was there without SoundNation. Volume and mute are separate values with these rules:

- A value is written only after the user moved something here that affects it, or when its session appears and the saved levels ask for it. With all faders at 100 % nothing is ever written.
- A change by anybody else becomes the new original, and the value is left alone until the user moves something here again that affects it. Only in the first second of a session is a change the program's own, setting the volume it has saved. The levels then apply to that.
- An app with "leave alone" is never written, also by "Mute everything".
- Left out are SoundNation's own processes, recording sessions, and the playback devices that feed a microphone (`KnownCables`, and the device chosen for others). What plays there is what other people hear.

**The journal**, `mixer-journal.json`, has for each session and value the original and the range of what SoundNation wrote. The range is on the disk before Windows gets a value outside it, and shrinks to the last value 6 seconds after the last change. If the processes of one program that run at the same time had different values, it has the original of each. If a session appears with a note and its value is in the range, the original is taken from the note; if not, somebody changed it, and the value stays. So a start after a crash needs no repair of its own. While the journal cannot be read or written, nothing is changed in Windows. A write that Windows refuses is tried again each second.

Windows makes this harder in two ways, both measured:

- It remembers a session's values about 5 seconds after the last change, or when the program ends. So a note stays for 6 seconds after its value was put back, also past a quit, where it stays in the file with the time. A later start drops it.
- An ended program can only be reached through an object that is still held. So its values are put back at once when it ends. If another process of the same program still runs, the values of that one are written again last, because Windows remembers only one.

**Meters:** Windows gives the level of an app before its volume and mute (measured), so `SessionMixer` multiplies it by the volume. A meter shows what you hear.

**Quitting** puts all volumes and mutes back in a step of its own that needs no UI thread. **Uninstalling** does so from the journal (`MixerRecovery`), for at most five seconds, and never stops the uninstall.

What cannot be put right about volumes:

- A program that ended after SoundNation crashed keeps the changed volume until both run again. If SoundNation is uninstalled before that, it stays, and is set in Windows' volume mixer.
- A program that starts within 5 seconds after SoundNation quit can get the changed volume, because Windows has not stored the original yet. The same goes for a power cut in these seconds. SoundNation puts it right only if it starts again within 6 seconds.
- A volume that the user sets after a crash and that lies within the noted range looks like SoundNation's own.

`SOUNDNATION_MIXER_ONLY`, a list of program file names with `;` between them, limits the mixer to these programs. Set it when you try a build, so that your own programs are left alone. `SoundNation.Lab mixer try` checks all of this in Windows on a silent process of its own.

### The device of an app

Windows keeps a device for each program file and each of its three kinds of sound, also while neither the program nor SoundNation runs. Its own volume mixer changes it through an interface that is not documented (`WindowsAppDevices`). Where a Windows does not have it, the app says so and opens Windows' volume mixer instead.

**Windows owns the truth.** `DeviceMixer` (Core, on the mixer's thread) writes only when the user chooses a device or wants the old one back. Nothing is enforced, so a choice made in Windows always stays. Nobody tells when it changes, so Windows is asked again when an app's card or the list of changes opens.

**The notes**, `mixer-devices.json`, have for each program the device from before SoundNation's first change and the one it chose. These are the rules:

- Per program, all three values are read before the first is written. If one cannot be read, nothing is written for that program and its note is not touched. So an app of several programs can be changed in part, and its card then says that Windows did not take the choice.
- The note is on the disk before Windows is told. Afterwards Windows is asked what it has; only that is shown.
- The first original stays through any number of choices. A note goes when Windows has the original again, when it has a device that SoundNation did not choose, when the user keeps the device, or when the program is gone from the PC. Keeping counts only once that is on the disk; if it cannot be saved, everything stays as it was and the user is told.
- **Restore** gives each program its original. If that cannot be done now, because the program has no sound or the old device is not connected, the note is marked and it is done as soon as it can be. A newer choice ends that, but not one of which Windows took nothing. If the mark cannot be saved, the user is told that it may be forgotten.
- What is asked for after Restore happens after it. So the devices go back at once, and only the volumes wait until the faders are saved.
- If the file is damaged, the save before it is used. The user may have decided otherwise since, so nothing in it is put back by itself. It is only listed, and Restore can be pressed again. A file with entries of which none makes sense is damaged too, also for the volumes.
- An uninstall does the same for programs that have sound at that moment. For the others the chosen device stays.

Measured, and the reason for some of the code:

- Windows knows a program only by a process that has or had a session. A choice for one process reaches all processes of the file at once.
- It takes only a device that is connected.
- While the device that a program has is not connected, the interface says that it has the default, and Windows goes back to the device later. So "the default" is believed only if Windows has nothing stored for the program in the registry, which is only read.
- A stream that follows the default moves within a second. An app that chooses its device itself stays, which is found by looking two seconds later.

A device that feeds a microphone is never offered, and neither is the one that others hear. Both are checked again on the mixer's thread, because the list on the screen can be old. A program that is updated into another folder is a new program for Windows and for the notes.

## Where user data lives

Built: the folders (`Core/Paths`), the settings file (`Core/Settings`) and the library with its boards (`Core/Library`).

| What | Where |
|---|---|
| Settings | `%APPDATA%\SoundNation\settings.json` |
| Sound library and boards | `%LOCALAPPDATA%\SoundNation\Library` |
| Backups of the settings file and the library file | `%LOCALAPPDATA%\SoundNation\Backups` |
| What the mixer changed in Windows | `%LOCALAPPDATA%\SoundNation\mixer-journal.json` for volumes and `mixer-devices.json` for devices, never in a backup |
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
- A file that cannot be read at all is kept aside as `settings.json.unreadable-<UTC time>`, never replacing an earlier copy. The settings are then reset to the defaults, and the reset is saved at once. The answer about updates is gone with them, so nothing is checked until the user has been asked again. If it is found later in the run, or the file was deleted, the next change saves all again that the app runs with, in one write, except for that answer. But a file that somebody has put there meanwhile, such as from a backup, is kept, and only the change is made in it. It is told by its content: it is not what the app has written since the reset. Every reset is noted in `app.log`, whether it is found at startup or later in the run, when the updater or the Settings page reads the file again.
- One settings store is opened on the file, in `Program`. The Settings page and the updater both save through it. Each change is applied to the stored document under the store's lock, so neither overwrites the other's change.
- The library is one file, `library.json`, with the sounds and boards, and a `Media` folder with a copy of every imported sound file, named by its content. [library-format.md](library-format.md) describes both.
- `SoundLibrary` keeps the library in memory and is the only one that changes it. A lock file makes any second copy open it read-only. So does a library that only a newer version may change.
- Each save of the library keeps the one before as `library.json.bak`, which is used when `library.json` is missing or unreadable.
- Removing a sound does not delete its media file. Unused files are deleted when the library is next opened, only if neither the previous copy nor a backup uses them and nothing about the load was unusual.
- `BackupStore` copies `library.json` and `settings.json`, not the sounds, into one ZIP file per backup. It makes and restores backups only at a start, when nothing else has the files. A restore the user asks for is noted down in `restore.json`, and the app quits and starts again. Interrupted at any point, the next start does it again and ends the same. The present state is backed up first. Restored settings come with the microphone off and muted, without an allowed feedback pair, and with the update choices as they were before. [library-format.md](library-format.md#backups) has the files.
- A sound pack is a ZIP file with sounds to give to others; [pack-format.md](pack-format.md) describes it and what an import refuses. `PackImport` checks, stores and decodes everything first and then adds a board with all sounds in one change, or nothing.

## Startup, window and tray

Built.

`Program.Main` runs in this order:

1. The updater hook. When the installer starts the program to install, update or uninstall, Velopack does its work and exits here. Copies that are not installed skip it, and so does the process that decodes files.
2. The process that decodes files for the app ends here, once its work is done. It touches no user data and shows nothing. See [Files from strangers](#files-from-strangers).
3. Single instance. The first copy owns a mutex for the user's session; another copy's handle on it never holds the slot, and a copy that crashed frees it. A second copy asks the first to show its window, and exits. If the first copy does not answer because it is exiting, the second copy waits up to eight seconds for the slot, one more than quitting may take, and starts normally if it gets it. A copy that may not open the mutex, for example while a copy started as administrator runs, treats the slot as taken. A copy that gets neither an answer nor the slot says so in a Windows message box. The first copy stops taking these requests as soon as its window has closed for good. The slot is that of one Windows session. A user can be signed in twice, so the copy with the slot also keeps `settings.lock` open, and one that finds it taken says so and exits: two copies would save over each other, and one could bring back a microphone the other turned off.
4. The log, `app.log`, which only the copy with the slot writes. From here on an unhandled exception is written to it before the process ends.
5. Backups. A backup is made or restored, before anything has read the settings or opened the library.
6. The settings. They are read before the UI starts, because low-impact mode (drawing on the CPU instead of the GPU) can only be chosen then, and after the slot is won, because a copy that was still quitting may have just saved that the microphone is muted.
7. The updater: an update downloaded earlier, but not installed because the app did not quit normally, is installed now, before any window opens. Only after a restore it waits until the app quits, because this start has to say what became of the restore. Then the coordinator of the updates starts.
8. Avalonia, the services and the window. The window shows at once; the library opens and the audio devices start in the background, also with `--minimized`. After the window closes, a downloaded update is installed once the program has exited. If a backup is to be restored, the program starts itself again instead, as the very last thing.

The tray icon's menu has Open, Open the mixer, Mute microphone, Hotkeys, Stop all sounds and Quit. A left click opens the small mixer (`FlyoutWindow`) at the mouse pointer. It is made at the first click, goes away when it loses the focus, and follows the services only while it is shown. The click on the icon that is to close it takes the focus first, so a click right after that does not open it again. With "close to tray" on, closing the window hides it; a hidden window draws nothing. `--minimized` starts with only the tray icon.

"Start with Windows" (`Platform.Windows/Startup`) is an entry in the `Run` key of the current user, named after the product. An installed copy enters the launcher that Velopack keeps in the install folder, because an update replaces the program's own folder; other copies enter their own program. The page shows what the registry says and stores nothing itself, except whether to start hidden. An entry that starts another copy is named, and only changed when the user turns the switch on. Windows' own switch for startup programs is read and never written. While SoundNation runs as administrator the switch is disabled: the entry could belong to another account. The uninstall hook removes the entry only if it is exactly this install's.

The window asks Windows for the Mica backdrop and uses a solid background where Mica is not available, as in low-impact mode. It opens with the size it had last, but never larger than the screen, and always in the middle of it. It shows the mixer or the soundboard, whichever was shown last, and the soundboard the first time.

The look is called Harbor. `Themes/Harbor.axaml` has the accent and the app's own brushes for dark, light and Windows' contrast themes, and `Themes/FluentColors.axaml` the colours that FluentAvalonia's controls are drawn with. Pages use brushes from there and never a colour, so a contrast theme shows the user's own colours everywhere.

## The output device

Built. The user chooses the output from all connected devices, on the Mixer page or the Devices page. For quick switches there is a list of their own on the Devices page, the favorite first: a hotkey goes through it, and the small mixer at the tray icon shows it.

**Windows owns the truth.** It keeps its default device, also after SoundNation has ended. SoundNation keeps no copy that it would enforce: it shows what Windows has, and changes it only when the user asks, has turned on "Follow this order", or has given a [profile](#profiles) a device. It never sets it again because somebody else changed it.

- **`OutputSwitch`**, **`OutputFollower`** and **`OutputWatch`** (Core) decide what to switch and when, and tell what somebody chose in Windows from what Windows did by itself. They know no Windows and no timer, so each case is a small test.
- **`WindowsOutput`** (Audio) reads the defaults and changes them through `IPolicyConfig`. Windows does not document it, but its own settings and many programs use it. If it is missing or refuses, the user is told once and the rest works. With `SOUNDNATION_MIXER_ONLY` set, whatever its value, it changes nothing.
- **`OutputControl`** (App) does it: in the background, one switch at a time, and a newer wish takes the place of one that waits. It reads back what Windows has, and does not try twice. Windows has three defaults and can move only some of them. If the main one, for multimedia, moved, it is a switch, and either way the user is told that not all sound moved.

**The way back.** After a switch by the user or the order, the settings note the device Windows had before SoundNation switched, and the one it switched to (`OutputTaken`). "Stop using" and "Go back to" use it, so a device can be put out of use without choosing another one or taking it off the list. From one switch to the next the first device stays the one to go back to. The note counts only while Windows still has the device SoundNation switched to: whoever chooses another one in Windows makes that the new start. A profile has a note of its own.

**What SoundNation itself plays for the user** ("You hear", on the page "SoundNation's sounds") is one of two things. "Same as your output" (`meFollowsOutput`) goes wherever Windows goes, also when somebody chooses a device in Windows or a headset is unplugged. A device of its own stays where it is, whatever happens to the output. The setup chooses the first if the user hears everything on the device they pick. In settings where neither was chosen, it goes along with a switch if it was on the device that is left. In all cases a device that others hear is never taken.

A switch moves the default for console and multimedia. Windows' default for calls goes along only if it was on the device that is left, and "You hear" as above. If "You hear" moves while the user hears their own microphone, that is turned off, because on speakers it would howl. One save has both, so a crash cannot bring it back on the speakers. A device that others hear, such as a virtual cable, is never switched to. That is looked at again right before Windows is told, and before "You hear" moves.

If calls have a device of their own and it goes, Windows uses the main one for them until it is back. A switch then leaves the device for calls alone, until it is back or somebody chooses another one. SoundNation knows this only from what it saw itself, and stores nothing of it.

The hotkey goes on from the default that Windows has at that moment. If Windows does not say, nothing is switched. A device chosen on a page after the press counts more than the press.

**Following the order** compares the devices once they have been quiet for two seconds. If the device in use goes, the first connected one of the order is next. If one comes that is higher up, it is next, unless the user has chosen a device outside of the order. Anything else, a switch by hand too, stays as it is until a device comes or goes again. The first look after the start only remembers.

What the user does counts more than the order:

- A switch by hand counts from the moment it is asked for. While it waits or runs the order does nothing, and what came or went before it is settled. If Windows refuses it, the order has its say again after another two seconds.
- A choice made in Windows during the two seconds stays. It is told from what Windows does by itself: the connected devices are the same as before, and the device that is left is still connected. If the order wants the same device, the switch is made all the same, because "You hear" has to go along. A switch of the order that has begun, but of which Windows was not told yet, is given up too, also when the order is turned off.

If Windows does not give the list of devices, for example while its audio service starts again, nothing is known to have gone. The list is read again at the next press of the hotkey, when a page that shows devices or the small mixer is opened, and, while the order is followed, up to five times with a longer pause each time.

**The user's names for devices** (`DeviceNames`) are only for showing. Everything that recognizes a device uses its ID or Windows' name. Windows' name is also shown where the user has to find the device in another program: in the setup, in the cable check and as the microphone to choose in Discord.

## Profiles

Built. A profile holds settings of its own for one or more games. Without one, "Everyday" is on.

**The settings are always the ones in use.** While a profile is on, the ordinary settings hold its values for the parts it keeps for itself (volumes, voice effects, which microphone, the open board), and what "Everyday" has for them is put aside. So nothing else has to know of profiles: the engine, the mixer, the soundboard and the cache follow the settings, as always. A switch is one save. **`ProfileSwitch`** (Core) makes it. It changes how loud something is, never who hears it:

- Somebody who had no microphone, or was not heard because theirs was not connected, is muted when a switch gives them another one, in the same save. They may not know that they would be heard. A message says so. While the setup tries devices, and at the start, nobody knows whether they were heard, so they are muted then too.
- While a sound plays that asks for a silent microphone, a switch never makes the microphone heard: neither when it turns the sounds up, nor when it turns them down. The microphone is back when the sound is over. A sound that begins where nobody hears it changes nothing about that, also if it is the same one again. So each time a sound is started has a number of its own (`LibrarySoundPlayer.GetStart`), from before it is loaded until it is over.

**`ProfileControl`** (App) decides which one is on. **`ProgramWatcher`** (Platform.Windows) tells it who is in front and whether a process still runs. Windows is only asked to tell of another window in front while a profile has a program, or the mixer looks for games.

- The window of a profile's program that is in front, and still is one second later, makes that process *the game*, and its profile goes on. The size of the window does not matter.
- It stays the game until the process has ended, which is looked at every five seconds, or until another profile's program takes its place in the same way. The profile that the user chose last comes back then, or at once that of another game if it is in front.
- A choice by hand counts more than the processes that are the game or about to be it. They do not turn their profile on again until they have ended, or the user chooses that profile.
- What the user changes in the profiles counts at once: a game whose profile was deleted, or that was taken out of it, is no longer the game.
- While the setup is not done or tries devices, nothing goes on or off by itself.
- Quitting switches nothing. The next start does, before anything uses the settings: if the profile that is on is not the one the user chose, and none of its programs runs, the chosen one is back.

**The output of a profile.** `OutputControl` switches to it and back, with the same rules as for a switch by hand. `ProfileOutputStep` (Core) finds what to do.

- What it is about to change is noted in the settings, and the note is on the disk before Windows is asked: the device before, and for the main output, calls and "You hear" each the devices where they may be because of a profile. If it cannot be saved, nothing is switched. So the way back is known also after a crash at any moment.
- Whenever something is still to be saved, no matter by what, that is waited for and all is looked at once more, also on the way back. If the file still has a microphone that is heard while it is silent now, because somebody has put another file there, that is saved again first. From the last look until Windows is asked nothing waits, so what counts then is what the user has done by then.
- After each switch, and at a start, the note is compared with where the sound is. Whatever an earlier switch left behind goes along with the next one, and all of it goes back. A device that a part of the sound has left is no longer noted for it: if the user puts it there, it stays. The same goes for calls and "You hear" when the user takes them away from a profile's device while the profile is on.
- Going back takes only what went along, and only from the devices of profiles. If one profile follows another, the first device stays the one to come back to.
- "Only for me" ends muted before the switch. A mute is on the disk before Windows is asked, also on the way back: after a crash the microphone would be live again, and the user on another device. If it cannot be saved, the output stays where it is, a message says so once, and the next change of the devices is the next chance.
- While the setup tries devices, the switch waits for its end, and is found again then.
- As soon as the user chooses an output, here or in Windows, the note is gone and their choice stays, also if a profile's switch is on its way at that moment. If they choose another device only for calls, those stay there. For the order of devices, a profile's switch counts as one by hand.
- If Windows refuses, or does only a part, the note says what is left to take back. If it does not say what it has, the list of the devices is read and Windows is asked once more. If it is still silent then, the note stays as it is. Nothing is tried again by itself: the next profile that goes on or off, or the next start, takes it back.
- If the profile's device is not connected, nothing is switched, also not when it comes later. If the device before is gone at the end, the sound stays where it is.

What it cannot do:

- A program whose path Windows does not give, such as some that protect themselves, turns nothing on. Nor does an app from the store that Windows shows in a window of its own `ApplicationFrameHost.exe`.
- A launcher with the same file name as its game keeps the profile on until it ends.

The log says each time what was switched and why. It has profiles by their number and never the name of one, of a program or of a device.

## The app around the engine

Built. `App.axaml.cs` is the only place that chooses implementations. It makes one `AppServices`, which every page's view model gets; there is no container and no message bus. The services belong to the UI thread, and none of them waits there.

- **`SoundSession`** opens the library in the background and keeps it with its cache, player and importer. The library's events come on any thread and can overtake each other, so they only ask for one new look at its current state.
- **`Playback`** plays, stops and pauses sounds, and says in a short notice why one did not play. A click on a tile and a hotkey do the same: what a press does to a sound that already plays, who hears it, whether it repeats, and what it stops or mutes, are settings of the sound. Listening to a sound alone is apart from that and never reaches others.
- **`SoundEditor`** is the dialog that changes one sound. Nothing reaches the library before Save, and then only what was changed. Its tab "Trim" loads the sound when it is first shown and draws it from peaks that are measured on the thread pool and not stored. "Listen" plays the sound as it is in the dialog, for the user alone, and ends with the dialog.
- **`HotkeyService`** keeps the hotkey listener in step with the settings and the library, and does what a hotkey is for. See [Hotkeys](#hotkeys).
- **`AudioControl`** is the only code that changes the engine's devices, voice source, levels, mutes and the effects on the voice. It follows the settings. While a sound plays that asks for it, it keeps the microphone silent without changing the user's own mute. Sliders reach the engine at once and are saved half a second after they rest.
- **`MixerControl`** changes the volume of other apps. See [Mixer](#mixer).
- **`OutputControl`** switches Windows' default device and what the user hears SoundNation on. See [The output device](#the-output-device).
- **`ProfileControl`** turns profiles on and off, by hand and with their games. See [Profiles](#profiles).
- **`LivePoll`** is the one timer behind progress and meters. It stops while the window is hidden or minimised, and when nothing can move.
- **`DeviceLists`**, **`SoundPictures`**, **`Notices`** and **`IDialogs`** are what the pages share besides.

**The mixer page** (`MixerPageViewModel`) shows the state of an `IMixer` and tells it what the user does. It keeps nothing of its own and saves nothing. Its strips for the microphone and the sounds go through `AudioControl`, as everywhere in the app. It measures the apps only while the page is shown and the window can be seen. With room there are strips beside each other, and otherwise rows; both show the same view models. The icons of the apps are read in the background, once for each program, and stay in memory.

The microphone has rules without exceptions, each with a test:

- A mute, and turning the microphone off, reach the engine at once, before anything is saved and whatever the engine still waits for. A configuration that was on its way cannot turn the microphone on again.
- Off closes the device. A mute alone keeps it open.
- A new engine is not muted, so levels and mutes are set before it starts, and it always starts without a voice.
- No device is opened before the user has done the setup or chosen a device by hand. A microphone that is being tried in the setup is muted.
- If the settings could not be read, or the last mute or "off" could not be saved, the microphone starts silent and the user is told. `MicrophoneGuard` remembers a change that could not be saved in a small file, `microphone-silenced`, beside the settings or, if that folder takes no file, in the library's folder. The file can only silence the microphone, and is deleted once the settings are saved. Where neither folder takes the file either, the app cannot keep this promise, and the line at the top says so.

**"Only for me"** on the Microphone page lets the user hear their voice with its effects while others are sent nothing. `AudioControl` puts it on top of all else each time it tells the engine something, and in one step with it, so no slider, hotkey, setting or sound can undo it. Nothing of it is saved. There are three ways out:

- The user ends it, with its switch or by leaving the page or the window: what was before comes back.
- The user uses a mute, whichever it is: the microphone is then muted, even if the same press would otherwise unmute it. Somebody who was muted before and presses the hotkey to be silent must not go live by it. One more press unmutes.
- It ends by itself, because the microphone or the device the user hears stopped or changed, or the output was switched: the microphone is then muted, also in the settings and in the same save as the new device, and a message says so. A device that runs again before anybody looked counts too. The user did not ask for the end, and must not be heard without knowing it.

`OnlyForMeTests` has a test for each of these, and one that does hundreds of such things at random. They look at every call to the engine, not only at the end.

**The setup** (`SetupPageViewModel`, four steps) keeps its choices to itself until its last button saves them all at once. A device is open only while it is tried, as a `Trial`: the headphones for the test sound, the microphone after "Turn on and test", the cable during its test. Another step, Skip, another page, and minimising, hiding or closing the window end that at once. Whether people should hear the user is asked each time and never answered for them; only a yes, together with a device for others, unmutes the microphone at the end. When the setup is run again, the saved devices rest until it is left, also while the window is hidden.

**The test of the cable** (`CableRouteTest`, shown by `CableCheckViewModel` in the setup and on the Devices page) records by itself only from known virtual cables. A headset looks to Windows like a cable, and its other end is a real microphone. See [SoundNation.Audio](../src/SoundNation.Audio/README.md).

Quitting takes at most five seconds, plus two for an update that waits, and needs no UI thread, which is blocked meanwhile. Sounds stop, imports and exports are cancelled, the processes that decode files are ended, and the other apps get their volume back; then the library is saved and closed while the engine closes its devices and the settings are saved. A step that hangs is left behind and noted in the log.

## Texts and languages

Built. Every text the app shows is in one file, `Core/Localization/Texts.resx`. It is in Core because Core and Audio have texts for the user too, and one language should be one file. [CONTRIBUTING.md](../CONTRIBUTING.md#texts-and-languages) says how to add a text or a language.

- MSBuild writes the class `Texts` from the file, with one property for each text. It needs no package and no reflection of ours, and a wrong name does not build, in C# or in XAML.
- A language is a satellite assembly that the SDK makes of `Texts.<language>.resx`, and Native AOT compiles it into the program. `SatelliteResourceLanguages` only keeps out the languages of the packages.
- The language is that of Windows (`CurrentUICulture`), taken once at start. Numbers, dates and sizes follow the region (`CurrentCulture`).
- `TextTests` fails for a literal text in a XAML file, and for a language file whose names or placeholders differ from the English ones. `ScreenCheck` looks at every state that the tests draw. In the `PseudoLanguage` it fails for a text that does not come from the file, is cut without a tooltip, overlaps another, or pushes a button out of the window at 1280 or 640 pixels.

## Keyboard and screen readers

Built. Everything has a way without a mouse, and `KeyboardTests` goes through it.

- **Focus:** when the control with the focus is hidden, disabled or taken away, Avalonia leaves nothing with the focus. `FocusKeeper` then gives it to what is nearest, and after a dialog to what opened it. A page that knows better sets the focus itself.
- **F6** goes from the page to a message, the status strip and the navigation. A message stays while the focus is in it, and Escape takes it away.
- **Hotkeys that write a character** do nothing while the user writes in a text box of the app. With Ctrl and Alt, `TypedCharacters` asks the keyboard layout whether they do. In other programs they always work.
- **What changes by itself** is marked with `LiveText.IsOn` and goes to `ScreenReader.Say`, which raises a UI Automation notification for the window. A text that changes with each key, such as the number of sounds found, also has `LiveText.FollowsTyping` and is said once the user pauses. The same words from two places at once are said once. Avalonia's own live regions reach a screen reader only from a control that it has looked at before, so a message that was hidden until now would stay silent. `Notices.Say` is for what everybody else sees, such as sounds that were added. Progress, meters and sounds that start are not said.
- **Names:** `ScreenCheck` also fails for anything that a screen reader goes to and that has no name. Hide what says nothing with `AutomationProperties.AccessibilityView="Raw"`.

## Log and diagnostics

Built, in `App/Diagnostics`. `app.log` is written in the background, never by an audio thread, and is set aside as `app.log.old` at 512 KB. The user pastes its last lines into bug reports ("Copy diagnostics" in Settings), so no line may have the name of a sound, a file or a device, a path, an address, a device ID or a key. An exception's message can have any of these: write `AppLog.Describe`, its type and code, instead. `SessionLog` writes how the devices, the library and the glitch count change. `DiagnosticsReport` makes the text to copy, and `PersonalData` replaces the user's name, the PC's name and the profile folder in it as a last net. `updates.log`, the updater's own, keeps whole messages and is not copied.

## Hotkeys

Built. The listener is in Core and Platform.Windows, and can be tried out with `SoundNation.Lab hotkeys`; the app's part is in `App/Hotkeys`.

- A dedicated thread reads keyboard input, and mouse buttons only while a mouse hotkey is bound, through Raw Input. Keys still reach the game; nothing is loaded into it.
- A key is identified by its scan code, so a hotkey means the same physical key on every keyboard layout.
- Only modifier keys and keys bound to an action are tracked. Nothing records or logs other keys.
- A held hotkey is released if its key-up may have been lost (a focus change, the lock screen, a device change), after checking the real key state.
- A hotkey can optionally be reserved through Windows (`RegisterHotKey`), so the game does not also get it. Windows reports a reserved press only by its virtual key, so only keys whose virtual key is their own in every layout can be reserved: F1 to F24, the keypad keys other than Enter, Pause, and the media and volume keys. Any other hotkey is watched only.
- A sound's hotkey is stored with the sound, and those of the program (stop all, mute, hear yourself, hotkeys off or on, switch output, and those of the mixer) in the settings. A hotkey belongs to one thing: giving it to another takes it from the first. If a file has one twice, the program's own wins, then the sound that was added first.
- The keyboard is not listened to before there is a hotkey, or the user is choosing one. Turned off, only the hotkey that turns them on again works.
- To choose a hotkey, the user presses it. The listener reports it, and no hotkey works meanwhile. `HotkeyBox` takes the keys and extra mouse buttons from the window for that time, and until the last one is let go, so that they do nothing else. It stops waiting when the user turns to anything else: a click, another window, minimising, another page.
- Windows hides keys from SoundNation while a program that runs as administrator is in front. The Hotkeys page names that program. Reserved hotkeys work there too.
- The mixer's hotkeys change a channel or the balance by 5. While one is held, a timer in `HotkeyService` goes on with it. It stops when the key is let go, when hotkeys change or are turned off, while one is chosen, and as soon as a program is in front whose keys are hidden. It does not start for a reserved hotkey there, because its release would not arrive. Mutes never repeat.
- After a hotkey that changes a volume, the balance, a mute or the output, `Indicator` shows a small bar for a moment on the screen with the window in front. The bar never takes the focus and lets clicks through, also to other programs; `PassiveWindow` has the window styles for that. Nothing is drawn into the game, so a game in exclusive full screen hides it.

## Updates

Built. Updates come from this repository's GitHub Releases through [Velopack](https://velopack.io). There is no update server. [releasing.md](releasing.md) has the details.

- Nothing is checked before the user has answered whether SoundNation may look for updates: `UpdateSettings.Mode` is `null` until then. The last step of the setup asks. If it was skipped, or the settings were reset, the status strip does.
- `UpdateCoordinator` lives as long as the app. It follows a changed mode or channel at once, does scheduled and manual checks and downloads one at a time, drops results that no longer fit the choice, and looks at the choice again before it downloads and before it installs. The window shows its one immutable `UpdateState`.
- The first check runs 60 seconds after start, then at most once every 24 hours. "Check now" and "Download" work in every mode.
- A release that was withdrawn is a downgrade. The app says that the user's version is no longer offered, and says "ready" only while the downloaded package is there.
- SoundNation never restarts itself to install an update. A downloaded update is installed after you quit, or at the next start if the app did not quit normally.
- The policy (`Core/Updates`) has no Velopack types; the Velopack code is in `App/Updates`.

## The voice changer

Built. It runs as a separate helper process: `SoundNation.VoiceHelper/voice_helper.py`, in the Python of the RVC engine, which SoundNation downloads or the user has already. SoundNation sends it microphone audio and gets the changed voice back, and the changed voice becomes the source of the voice bus. The helper never opens audio devices itself, so every sound still goes through SoundNation's limiter and mute. [SoundNation.Audio](../src/SoundNation.Audio/README.md) describes the app's side, and section 6 of the [plan](PLAN.md) has the details and what comes next.

In the app (`App/VoiceChanging`):

- **What is wanted is only in the settings** (`audio.changer`), so the page, the hotkey and a profile change it in the same way. While it is on there, `AudioControl` gives the engine the external source and never the microphone, whether or not there is anything to hear. That does not wait for the voice changer, nor for a device that hangs. So no failure can bring out the real voice.
- `VoiceChangerControl` follows the same settings. It starts the engine's process, tells it the voice and how to use it, keeps it for 10 minutes after it was turned off, and ends it when there is no microphone, engine or voice. A process that was ready and ends by itself is started again, three times within 10 minutes at most. One that never got ready is only tried again when the user wants it.
- When the engine or the voice in use is removed, the changer is off and the microphone muted, in one save.
- When the engine is ready but the voice bus misses parts of the voice, because the graphics card has too much to do, the page says so for as long as it happens and 10 seconds more (`HasGaps`).
- If the settings cannot be saved after the changer was turned on, `MicrophoneGuard` leaves its marker, and the next start is muted instead of with the real voice.
- `EngineCage` opens the engine's folder to the process when the user has agreed, and closes it again when the engine is removed or replaced. Uninstalling does that too (`UpdaterHook`). Quitting waits a few seconds for it. If SoundNation is ended in the middle, the permission stays until the same folder is chosen and removed once more; it is of use to nothing but the engine's own process.
- The voices are folders in `%LOCALAPPDATA%\SoundNation\Voices`. No backup and no sound pack has them.
- `IVoiceChanging` is all that the pages know of it: the card on the Microphone page (`VoiceChangerCardViewModel`), the hotkey, the line at the top, and the bar on the screen. It tells what others get from now on (`VoiceCue`: the changed voice, the real one, or nothing). `AppServices` turns that into a tone that only the user hears, and a message when the voice is lost.

**Getting the engine** (`Core/VoiceChanging/Fetching`, and `EngineFetching` in the app). SoundNation has a list of 56 files (`engine.json`), each with its address at the place where its makers publish it, its size and its SHA256. A second list has free voices (`voices.json`). [tools/voice-engine](../tools/voice-engine/README.md) makes both.

- `FileFetcher` downloads one file. It goes on with one that broke off, asks again after pauses that get longer, gives up on a server that says nothing for 45 seconds, and works out the SHA256 of all of it, also of what was there from an earlier time, before anybody uses it.
- `EngineInstaller` keeps an engine in a folder of its own, its home, with a file that says so (`soundnation-engine.json`) and which parts are done. One part after the other is downloaded, checked, unpacked into `engine.new` and deleted. At the end the folder gets the name `engine`. So there is a complete engine or none, and after a crash or a restart everything goes on with the part it was at. It deletes only what it made, only in a folder with that file, and never goes through a link. A list of the engine's files (`soundnation-engine-files.txt`) tells it which ones the user has put there, such as voices; those go into a folder `Your files` beside it.
- `EnginePlace` says what is wrong with a place before anything is downloaded: another PC's drive, one that has no permissions (not NTFS), a folder that OneDrive synchronizes, a path that gets too long, or too little space.
- The scripts of the engine are compiled once at the end (`EngineCompiler`), because the cage does not let the engine write, and it would do it anew at every start. For this alone its Python runs outside the cage, and cut off from everything on the PC that could change what it does.
- `EngineFetching` runs it in the background for the page, and never begins by itself: what is left of an earlier time waits until the user presses "Continue". A complete engine goes to `VoiceChangerControl` like one that the user has chosen. When the user removes it, the voice changer lets go of it first, which mutes the microphone if it was on, and then the files are deleted. Quitting stops it and waits until nothing is written any more.
- `VoiceFetching` downloads free voices and hands each one to the voice library as soon as it is complete, with its origin and its licenses.

The files of a voice are files from strangers too. So the helper runs in an AppContainer, the cage that Windows has for apps from its store (`WorkerContainer` in `Platform.Windows/Workers`), in the same kind of job as the process that decodes sounds. There it opens no network connection, and reads nothing but Windows and what was opened to the container: the engine's folder and the helper's own file. It gets the files of a voice from the app, already open, and reads them with code of its own that takes nothing but numbers, names and lists. Unlike the process that decodes sounds it may make code while it runs, because Python cannot do without. No such process gets a console: Windows would make one with another process, which the job does not allow, and the program would wait for it for ever. That shows only in the app itself, which has none to share, and not in tests.
