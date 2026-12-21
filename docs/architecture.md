# Architecture

This page explains how SoundNation is put together. It summarizes sections 3 and 5 of the [plan](PLAN.md), which has the reasons behind each choice.

**Almost everything here is planned, not built.** At milestone M0 the projects exist and reference each other as shown below. The audio engine, the mixer, the change journal and the data folders do not exist yet. Each section says which parts are built.

## Projects and layers

Built: the projects and the references between them.

| Project | Purpose | May depend on |
|---|---|---|
| `src/SoundNation.Core` | Everything without UI or Windows APIs: the sound library, boards, settings, the sound-pack format and hotkey mapping. | No other SoundNation project |
| `src/SoundNation.Audio` | The audio engine, built on NAudio with WASAPI in shared mode: devices, the mixer, decoders and loudness. | Core |
| `src/SoundNation.Platform.Windows` | Win32 interop: Raw Input hotkeys, single instance, start with Windows, and the per-app volume (session) mixer. | Core |
| `src/SoundNation.App` | The Avalonia user interface: views and view models. | Platform.Windows, Audio, Core |
| `tools/SoundNation.Lab` | A console program for diagnostics. | Not used by any project in `src` |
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

Planned (milestone M1).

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
- Sounds are decoded once when imported, converted to 48 kHz, measured for loudness, and kept in memory.
- A limiter on each output stops clipping when sounds overlap.
- Each output device runs on its own clock. Audio that passes from one device to another, such as microphone to cable, goes through a short bounded queue with drift correction. Two devices that run at slightly different speeds then never build up delay or drop out.
- Devices are remembered by ID and reopened when they come back, for example when a wireless headset is turned off and on again.
- The engine counts audio glitches and shows the count in Settings.

## Channels with sends

Planned (engine channels in M1, app channels in M6).

The whole app uses one model: everything is a channel with a fader, a mute and a level meter.

- **Engine channels** carry audio through SoundNation's own engine: the microphone, the sounds and, in Stage 2, the changed voice. Each engine channel has its own level and two sends: one to what you hear ("me") and one to what others hear ("others"). Each send has its own level.
- **App channels** (Game, Chat, Media, Other) are groups of apps in the mixer. Their audio does not pass through SoundNation's engine. SoundNation sets each app's volume, mute and output device through Windows' per-app audio sessions, and each app keeps playing straight to your device, so there is no added delay.

## Real-time rules for audio threads

Planned. These rules apply to all audio code from the first line written.

The threads that fill audio buffers must never wait. If a buffer is late, you hear a click or a gap. .NET briefly pauses threads during garbage collection, so the engine is built to avoid causing one and uses a buffer of about 40 to 50 ms. Code that runs on an audio thread:

- **does not allocate memory.** Buffers are created in advance and reused. No new class instances, boxing, LINQ, closures, string formatting or growing collections on the audio path.
- **takes no locks.** The UI and the hotkey thread send commands through lock-free queues. The audio thread publishes its state the same way.
- **does not log.** It updates counters, such as the glitch counter, and another thread reads and logs them.
- **does not await or block.** No `async`, no file or network access, and no waiting on other threads.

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

Planned (settings storage in M1).

| What | Where |
|---|---|
| Settings | `%APPDATA%\SoundNation` |
| Sound library, boards and logs | `%LOCALAPPDATA%\SoundNation` |
| Everything, in portable mode | beside the program's `.exe` file |

- User data is kept outside the program's install folder. Updates and uninstall never delete your library.
- The install folder must never be one of these folders or contain them, because an uninstall removes the whole install folder.
- Settings files carry a version number and are written atomically, so a crash during a save cannot leave a half-written file.

## Later: the voice changer

Planned (Stage 2). The voice changer runs as a separate helper process. SoundNation sends it microphone audio and gets the changed voice back, and the changed voice becomes the source of the voice bus. The helper never opens audio devices itself, so every sound still goes through SoundNation's limiter and mute. Section 6 of the [plan](PLAN.md) has the details.
