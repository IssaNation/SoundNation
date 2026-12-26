# SoundNation plan

Status: **approved by the owner on 2026-12-20, including the mixer (section 5). Milestones M0 to M4 are done. M5 is built; its release is still to be published. M6, the first part of the mixer, is done. M7 is done: the owner has switched the output of a real PC with it on 2026-12-25. M8 is built; listening to it with a real voice is still to be done ([checks 15 and 16](manual-checks.md)). M9 is built. M11 to M13, the voice changer and the download of its engine and voices, are built; using it in a real call is still to be done ([checks 19 and 20](manual-checks.md)). The plan of Stage 2 is in section 6.** M1's run across devices with different sample rates is still open: it needs a person with such devices ([check 1c](manual-checks.md)). Reviewed by Astra 6.3 (high) on 2026-12-20; its findings are folded in. Last updated 2026-12-23.

Owner's steer (2026-12-20): where a simpler design is much easier to build and maintain, it wins over the last bit of performance. Performance targets cover the soundboard and its UI only; the voice changer's speed, memory and delay are that module's own design question in Stage 2.

SoundNation is a free, open-source audio app for Windows: a soundboard and a sound mixer in one small program, with no account, no telemetry and no internet needed. The soundboard plays sounds into your microphone feed (so teammates hear them) and into your own headphones. The mixer balances game, chat and media, sets per-app volume, switches devices and cleans up the mic. Stage 2 adds the local voice changer from the Gaming-Voice-Changer project.

## 1. What the research found

Six research agents (Opus 5.5 xhigh) studied the installed Voicemod, competing soundboards, UI stacks (with measured prototypes), audio design, distribution and the voice changer project. The full reports are not in the repo; the facts that drive the plan are here.

**Voicemod, the baseline to beat** (measured on this PC, minimized, idle):

| | Voicemod V3 | SoundNation target (idle in tray) |
|---|---|---|
| Memory (private) | about 700 MB across 4 processes | under 150 MB in one process, excluding loaded sounds |
| Threads | about 200 | under 80 |
| CPU | about 3.5% of one core | under 0.5% of one core |
| Disk | about 453 MB | under 150 MB installed |
| GPU memory | GPU driver loaded | about 50 MB; none in low-impact mode |
| Network | account, analytics, crash upload, a port open on all interfaces | one optional update check, and the voice changer's downloads on request |

Voicemod's UI is a web app inside an embedded Chromium, which is where most of that cost comes from. Its users' main complaints are the account and paywall, play limits, slowdowns, and its audio driver changing or breaking their devices.

**Competitors.** Soundpad (paid) cannot play two sounds at once. Voicemod and Voice.ai need accounts. Open-source options are either abandoned (Soundux, EXP, JN Soundboard) or heavy (Onion Board, Python). The gap is a small, polished, trustworthy app that has every play mode, mic passthrough and an open sound-pack format.

**UI stack prototypes** (a window with 60 icon buttons, built and measured here):

| Stack | Start | Private memory | Threads | GPU memory | Download |
|---|---|---|---|---|---|
| Avalonia 12, compiled to native code, software rendering | 0.11–0.14 s | 30 MB | 9 | 0 | 15 MB, 4 files |
| Avalonia 12, GPU rendering | 0.24–0.33 s | 103 MB | 63 | 45–51 MB | same |
| WinUI 3 (Microsoft's native Windows 11 toolkit), native code | 0.21–0.28 s | 93 MB | 35 | 40 MB | 25 MB, 236 files |
| WPF with Fluent theme | 0.6–1.0 s | 92–104 MB | 20 | 21–27 MB | 63 MB |
| WebView2 (what Tauri uses) | 0.34–0.59 s | 166 MB, 7 processes | 188 | 28 MB | — |

Most of a UI toolkit's memory is the GPU driver, not the toolkit. Avalonia can draw on the CPU instead, which costs nothing on the graphics card a game is using.

## 2. Decisions and recommendations

Each one is a recommendation until approved. The owner's decisions are recorded in section 10.

| Topic | Recommendation | Why |
|---|---|---|
| Language and UI | **C# on .NET 10 with Avalonia 12 and FluentAvalonia** (Windows 11 style controls) | One language for the whole app, modern Fluent look, UI tests run without a desktop, builds with `dotnet` alone. It is also the easiest of the candidates to build and test, so the steer above does not change this choice. Runner-up: WinUI 3, the most authentic Windows 11 look, with more packaging pitfalls and no desktop-free UI tests. The core, audio and Windows layers are kept UI-independent so the UI can be swapped. |
| Native compilation | Compile ahead of time to a native exe as long as it stays cheap. If a library we want doesn't support it, ship the normal .NET build instead | Native compilation gives a faster start and a smaller download, but restricts which libraries and coding patterns can be used. The normal build costs roughly 50 MB more download and a slower start, which is an acceptable trade. |
| Rendering | GPU rendering by default (the toolkit's standard, best-tested path). A "low-impact mode" setting switches to drawing on the CPU. Drawing stops while the app is in the tray | The standard path allows smooth animation and puts no limits on the design. It costs about 70 MB more memory and about 50 MB of GPU memory, which is small beside a game. |
| Audio engine | A mixer in C# on WASAPI (the Windows audio API) in shared mode, built from NAudio 3.4's ready-made parts (device players, mixer, resampler, decoders) with our own code only where NAudio has none (limiter, loudness, drift correction). **No native core** | One language, simple builds, the least code to write. .NET briefly pauses its threads during garbage collection, so the audio threads avoid allocating memory and the buffer is sized generously (about 40–50 ms, not noticeable for a soundboard). Milestone 0 checks this beside a real game; if it glitches, the fix is a larger buffer. |
| Getting sound into the mic | Use an existing virtual audio cable. Detect VB-CABLE (already installed here) or any other loopback cable; if none, the setup wizard links to the official VB-CABLE download | Writing our own audio driver needs a paid certificate and Microsoft's hardware program, and a buggy driver can crash Windows. VB-CABLE is Microsoft-signed, free, and what Stage 2 already uses. It is not bundled (it is closed source). |
| Windows default devices | Never changed without an explicit opt-in | Voicemod's most damaging complaint. The wizard tells you to pick "CABLE Output" as the mic in Discord or the game. |
| Hotkeys | Raw Input: SoundNation watches keys and mouse buttons without taking them away from the game. Optional per-hotkey mode that reserves a combo through Windows, where the game allows it | Works with single keys, numpad and mouse buttons, and nothing is loaded into the game. Only keys bound to an action are acted on; no keystroke is ever logged. |
| Updates | Velopack, reading GitHub Releases directly. Modes: Off / Notify / Automatic, asked at first run, Notify pre-selected. Also a portable zip with no updater | Per-user install without admin rights, small delta updates, no server. A running copy is never restarted. An update downloaded in Automatic mode is installed when you quit; if the app ended without quitting (a crash, or Windows shutting down), it is installed when the app next starts, before any window opens, and then the new version starts. Never blocks offline use. |
| Code signing | Ship early betas unsigned with checksums and GitHub build attestations, then apply to SignPath Foundation (free signing for open source). The signing step is built and tested in the pipeline from milestone 0 with a test certificate | SignPath requires an existing public release, a reputation review, two-factor login and manual approval per release, so acceptance is not guaranteed. Until signed, SmartScreen warns on first run, and PCs with Windows Smart App Control turned on can block the app outright. Contingency if SignPath declines: a paid certificate (Certum open-source, about €49 a year, or Azure Artifact Signing at about $10 a month where available). |
| License | **GPL-3.0-or-later**, contributions under DCO sign-off | Anyone who distributes a modified version must publish its source under the same license, so a closed-source rebrand is not allowed. It does not stop someone selling or repackaging it with the source. OBS, Audacity and VLC use GPL. MIT is the alternative if you prefer maximum reuse. The name is covered separately by a short trademark policy. |
| Privacy | No telemetry, no crash upload, no account. Logs stay on disk. By itself it makes only the update check, which can be turned off. The voice changer's engine and voices are downloaded when the user asks for them | The "open source gold standard" you asked for, written into `PRIVACY.md`. |
| User data | Settings, sounds and logs live outside the install folder | Updates and uninstall never delete your library. |
| Supported Windows | Windows 11. Windows 10 22H2 is best effort | .NET 10 no longer lists Windows 10 22H2 as supported. |

## 3. How it works

```text
Hotkey thread (Raw Input) ─┐
UI (Avalonia) ─────────────┼─ commands ─► audio engine (real-time threads, 48 kHz)
                           │
  Microphone ─► voice bus ─┤   voice bus source is exactly one of: raw mic / voice changer (Stage 2) / none
  Sounds ─────► sound bus ─┤
                           ├─► "others" mix ─► limiter ─► virtual cable ─► Discord / game
                           └─► "me" mix ─────► limiter ─► your headphones
```

- The engine is built as channels with sends: the mic, the sounds and later the changed voice are each a channel with its own level, sent to what you hear and to what others hear. The mixer (section 5) uses the same model.
- Separate volumes for what you hear and what others hear, each with a level meter.
- Sounds are decoded once at import, converted to 48 kHz, measured for loudness, and held in memory (about 1 MB per 2.7 seconds of stereo). The app warns on very long files; streaming them from disk is added later only if people need it.
- A limiter on each output stops clipping when sounds overlap.
- Each output runs on its own device clock. Audio that crosses from one device to another (mic to cable, mic to headphones, voice changer to cable) goes through a short bounded queue with drift correction, so two devices that run at slightly different speeds never build up delay or drop out.
- Devices are remembered by ID and reopened automatically when a wireless headset powers off and on.
- The engine counts audio glitches and shows the count in Settings, so problems are visible, not guessed.

Repository layout:

```text
src/SoundNation.App               Avalonia UI: views and view models
src/SoundNation.Core              no UI: library, boards, settings, pack format, hotkey mapping
src/SoundNation.Audio             the audio engine: devices, mixer, decoders, loudness
src/SoundNation.Platform.Windows  Raw Input hotkeys, tray, single instance, autostart, updater hooks
tests/                            unit tests, headless UI tests, end-to-end tests on a real desktop
docs/                             architecture, building, privacy, pack format, this plan
.github/                          CI, release pipeline, issue and PR templates
```

## 4. Stage 1: the soundboard

Each milestone ends with working software, passing tests and a short demo for you.

**M0. Foundations and quick checks.** Repo scaffolding (solution, license, README, CI, contributor docs). Four short checks of things that would be expensive to discover late:

1. UI: an Avalonia + FluentAvalonia window with tray icon and Windows 11 backdrop, published the way we will ship it. This also settles whether native compilation stays (one FluentAvalonia navigation feature is known not to survive it).
2. Audio: a small NAudio prototype playing to the cable and headphones at once with mic passthrough, with buffer sizes set explicitly (NAudio's default is 200 ms, too long). Run for 30 minutes beside a real game and listen and count glitches. This settles the buffer size.
3. Hotkeys: Raw Input firing while a fullscreen game has focus, including a game run as administrator, a high-polling-rate mouse, and fast repeated presses (no lost key releases).
4. Updates: install, update and roll back through Velopack from a GitHub pre-release, with a test-signed build, and confirm that a running copy is never restarted, and that an update already downloaded (Automatic mode) is installed when the app next starts, before any window opens, and then the new version starts.

Carried over from the M0 review, to be designed in the milestone named:

- M1: each output and the microphone open and close on their own, so a missing cable or a headset that is switched off stops only that device. The M0 prototype opens all devices or none.
- M1: refuse the cable's far end as the microphone, or start it muted. With the default send it would feed the cable back into itself.
- M2 and M3: the audio threads report back when a sound ends, is rejected or an output fails. The now-playing bar and the play modes need this.
- M3: only keys that Windows cannot confuse with another key can be reserved (function keys, the keypad digits and operators, Pause, media keys). The hotkey editor says so and greys out the option for other keys.
- M3: warn about Ctrl or Alt with a character key on keyboard layouts that have AltGr, where typing a character such as @ would fire the hotkey.
- M4: ask the update question again after the settings file was reset, and tell the user when a second copy cannot reach a copy that runs as administrator.
- M5, before the first public beta: decode sound files in a separate worker process with a memory and time limit, so a crafted or damaged file cannot take down the app or a live call. Done, for pictures too; see [Files from strangers](architecture.md#files-from-strangers).

**M1. Audio engine and library.** Import (WAV, MP3, OGG, Opus, FLAC, M4A/AAC), loudness measurement, sound cache, mixer with both outputs, per-sound volume, pause and resume, mic passthrough, limiter, device selection and hot-plug, drift correction between devices, glitch counters, settings storage with versioning and atomic writes, recovery when a sound file has moved or gone missing. The voice bus's external-source interface for Stage 2 is defined here (see section 6). Tested with automated loopback through VB-CABLE on this PC, including a multi-hour run across devices with different sample rates.

**M2. The app window.** The window shell with the final navigation (Mixer, Soundboard, Microphone, Devices, Settings; pages that come later are hidden until built). Single instance (a second launch brings the first window forward); boards as tabs; a resizable tile grid with name, color, emoji or image per tile; drag-and-drop import of files and folders; instant search; favorites; drag to reorder; tile editor; "me" and "others" volume sliders with meters; now-playing bar; settings pages; light and dark following Windows; tray icon and close-to-tray; first-run setup wizard that finds the cable and proves the route with a test tone.

**M3. Hotkeys and play behavior.** A hotkey per sound (keyboard, numpad, mouse side buttons), conflict warnings, global hotkey on/off. Play modes per sound: play/stop, play/pause, restart, overlap, loop, hold-to-play. Options: stop other sounds, mute mic while playing, play to me / others / both. A global "one sound at a time" switch. System hotkeys: stop all, mute mic, toggle hearing yourself. Preview a sound without sending it to the mic.

**M4. Staples.** Auto-update with the three modes; start with Windows and start minimized; trim and fade editor with waveform; export and import a board as one pack file (open, documented format; sounds and images only, never voice models); automatic settings backups; local logs and a "copy diagnostics" button; keyboard navigation and screen-reader labels; text ready for translation.

**M5. First public beta (0.1).** Release pipeline: tag, build on GitHub, checksums, attestations, draft release that a person publishes. README with screenshots, privacy statement, build instructions, third-party notices. A small starter pack of public-domain (CC0) sounds. A short performance report measured on this PC against the targets in section 1, in three states: idle in tray, mic passthrough running, sounds playing. The report is in [performance.md](performance.md).

**After 0.1, toward 1.0** (ordered by value): importers for Soundpad, Resanance and Soundux boards; compact mode and an always-on-top overlay; showing which apps are listening to the cable; a local control API (off by default, this PC only) for Stream Deck and scripts; record a new sound from the mic; offline text-to-speech; MIDI triggers; winget package; signed builds.

**Not in the soundboard milestones:** our own audio driver (an open question for the mixer, see section 5); pressing a game's push-to-talk key automatically (some anti-cheat systems flag simulated key presses; revisit in Stage 3 with warnings); downloading sounds from websites; any online sound library.

## 5. The mixer

Added on 2026-12-20 at the owner's request: SoundNation should be the one audio app you need, with a virtual sound mixer like SteelSeries Sonar. Reviewed by Astra 6.3 (high); its corrections are folded in. **Decided by the owner: build level 1, test level 2 on this PC, then choose between levels 1, 2 and 3 with the measurements.**

### What Sonar is

Four more research agents studied the Sonar installed here, tested Windows' audio interfaces with prototypes on this PC, and surveyed the alternatives.

- Sonar is two Microsoft-certified pieces: a kernel driver that creates the Game, Chat, Media, Aux, Microphone and Stream devices, and an effects plug-in that Windows loads into its own audio service. The plug-in applies the EQ and, as far as its files show, passes each channel on to your headset (inferred, not observed running).
- It assigns apps to channels through an undocumented Windows interface, the same one behind Settings > Sound > Volume mixer. Sonar's own notes list Discord and Teams as unreliable with it.
- SteelSeries GG on this PC, with Sonar switched off: 12 processes, 688 MB of memory, a 1.26 GB install, and usage analytics. Sonar has never been set up here, so its own delay and CPU use could not be measured.

### Three levels

| Level | What you get | How | Cost and risk |
|---|---|---|---|
| **1. App mixer** | Channels (Game, Chat, Media, Other) as groups of apps, each with a fader, mute and live meter. Drag an app from one channel to another. A Game/Chat balance slider. Per-app volume. Mute everything. Send an app to a different device. Headset/speakers hotkey with a fallback order. Mic chain: gain, noise gate, compressor, EQ, noise suppression. Profiles per game. | Windows' documented per-app volume interfaces, plus two undocumented interfaces for per-app device and default device that EarTrumpet, SoundSwitch and Sonar itself have used for years | Lowest. No added delay, because apps keep playing straight to your devices. What it cannot do: EQ on game audio, or a full separate mix of app audio for a stream. Limits set by Windows: all tabs of a browser are one app; apps are grouped by best guess (some games use several processes); Discord and Teams often need their device picked inside the app; Windows' own "reduce other sounds during calls" setting changes the balance independently. |
| **2. Virtual channels** | Everything in level 1, plus real "SoundNation Game / Chat / Media" devices you can pick in any app, EQ and effects per channel, and a separate mix for a stream or recording | Virtual playback devices from a driver that is already Microsoft-signed. FxSound's driver is open source (FxSound's code under AGPL-3.0, the Microsoft sample code it builds on under a Microsoft licence), signed for x64 and ARM64, and playback-only. Another open-source project reports installing two independent copies and renaming them, and FxSound's owner approved that project's redistribution. SoundNation captures each device and plays it to your headphones. A stream or recording output still needs a cable (VB-CABLE). | Anything routed through a channel is delayed by tens of milliseconds. It is not yet measured for this driver: the other project reports about 35 ms; our own test of a different capture method here gave 56–83 ms. Channels are stereo, so discrete surround and Dolby Atmos-style object audio are lost. Apps on a channel go silent if SoundNation is not running, so a separate watchdog has to restore them. Installing the driver needs admin rights. Device names keep an "(FxSound Audio Enhancer)" suffix, and renaming is something Microsoft documents as not available to ordinary apps, so treat names as experimental. We depend on someone else's driver; it has a known open defect in its readiness for Windows' memory-integrity protection (it does load with that protection on), and Microsoft has not yet said how drivers signed this way are treated after 2027. Before bundling: FxSound's confirmation for this project, and a legal check that its two licences can be redistributed together. |
| **3. Our own driver** | Everything in level 2 with our own device names, our own virtual mic (VB-CABLE no longer needed) and full control. An effects plug-in of our own, as Sonar has, might cut the delay; that is unproven, and the plug-in is a separate decision from the driver. | A kernel driver and effects plug-in that we write and Microsoft certifies | Microsoft's hardware program requires a verified organization and an extended-validation certificate (about $360 a year and up). From the second half of 2027 new production drivers must pass Microsoft's lab test suite. Optimistic estimate: 4–8 months and $2–5k in the first year, not counting the work itself or re-certifying each later release. A driver bug can crash Windows. It needs a maintainer with kernel-driver experience. This is a project of its own size. |

One approach is ruled out by test, not by preference: capturing each app's audio without any virtual device. Windows returns silence for voice-chat streams (0 of 13 test beeps came through) and captures apps after their volume is applied, so it cannot work as a mixer. It does work for building a stream mix from apps that play normally.

**Recommendation:** build level 1 as a core part of the product. Early on, with your OK, test level 2 on this PC: first with VB-CABLE as a spare channel, then with the FxSound driver, measuring real delay and behavior with several channels, under game load, across sleep, unplugging and a forced crash. Then choose between stopping at level 1, shipping level 2 as an option, or going to level 3, with numbers in hand. Level 3 is open; whether it is worth its cost is your call, and it needs an organization Microsoft can verify.

### One model for the whole app

Everything is a channel with a fader, a mute and a meter:

- **App channels** (Game, Chat, Media, Other) hold apps.
- **Engine channels** are the microphone, the sounds and, in Stage 2, the changed voice. Each has two sends: what you hear and what others hear.

Navigation: Mixer (home), Soundboard, Microphone, Devices, Settings. A tray flyout gives the output device, the Game/Chat balance, the channels and mic mute without opening the window.

### Rules for a central audio app

- **Never leave the PC silent.** Every change SoundNation makes to Windows' own audio state (an app's volume, an app's device, the default device, a mute) is written to a journal first. It is put back on quit, on the next start after a crash, and on uninstall, and only where the value is still the one SoundNation wrote, so your own later changes are kept. A "Restore Windows audio" button does it on demand, and a "What SoundNation changed" view shows the journal. A muted microphone is never unmuted automatically. Each of these recovery paths is tested by killing the app, not assumed. **Changed while building M7:** the default device and the device of an app stay when SoundNation quits. (The owner was told on 2026-12-25 and did not object.) Both are choices the user makes, Windows keeps them by itself, and headphones that change back at every quit would be a nuisance. An app's device is still in the notes, for Restore and for the uninstall; the default device is not.
- **A watchdog before any routing to a virtual device.** For level 2, a small separate process watches the app; if the app dies it restarts the audio engine or moves the affected apps back to a real device. Apps that pinned a device themselves may need reopening, and the app says so.
- **Opt-in for anything that moves audio.** Default-device switching and per-app routing happen only when you ask.
- **Coexist.** Sonar, Voicemod, Wave Link and similar apps are detected. SoundNation shows what they manage and does not fight them.
- **Stay cheap.** Meters are read only while a window is showing them (20 meters at 20 times a second cost about 0.6% of one core).

### Milestones

These run after the first soundboard beta (M5) and before the voice changer.

**M6. App mixer.** The Mixer page; channels with automatic sorting of known apps (Discord to Chat, browsers and players to Media, the fullscreen game to Game); faders, mutes and meters; the Game/Chat balance slider; mute everything; hotkeys for channel volume, balance and mic mute, with an on-screen indicator; the tray flyout; the change journal and "Restore Windows audio".

**M7. Devices.** Hotkey to switch output device; fallback order when a headset disconnects; send an app to a device by dragging it; your own nicknames for devices; detection of other audio apps.

**M8. Microphone.** Gain, noise gate, compressor, EQ and limiter; noise suppression with RNNoise (open source); hear myself; presets. Added while building it: "Only for me", to try the effects without being heard by others.

**M9. Profiles.** Channel layout, levels, devices, mic preset and sound board saved per game and switched when the game comes to the front. **Decided while building it:** a profile stays on until its game ends, because volumes that jump with every Alt+Tab would be a nuisance. The channel an app is in is the same in all profiles: it says what the app is, and somebody who sorts an app while playing wants it sorted afterwards too. The levels of channels and apps are per profile. The output is a choice in the profile and not remembered from what was done in the game, so that a headset that went empty once does not move the sound of every later game. A profile changes how loud something is, never who hears it.

**M10. Virtual channels (only if level 2 or 3 is chosen).** Driver install helper, channel devices with EQ, a stream mix output, the watchdog.

Not planned: RGB or hardware settings, surround virtualization, hosting third-party audio plug-ins, cloud features, anything that injects code into other apps.

## 6. Stage 2: the voice changer

The Gaming-Voice-Changer project is the RVC engine (a 7.8 GB download, about 15 GB unpacked, MIT licensed) plus about 1,200 lines of your own Python that patch its window. The plan:

- **A slim helper process.** A small Python program built from the project's existing headless renderer (`tools/rt_render.py`) runs the conversion with no window. SoundNation starts it, sends microphone audio through shared memory and gets converted audio back. SoundNation stays the only mixer, so sounds and voice go through one limiter and the voice is never doubled.
- **A strict contract between the two.** Every block of audio carries a version, a timestamp and a session number. SoundNation keeps a short bounded buffer, drops blocks that arrive too late, silences the voice the moment the helper stalls, and resets the helper's internal audio history on mute or voice switch so old speech can't leak out afterwards. This interface is defined in Stage 1 (M1).
- **No second route to the cable.** The helper never opens the audio devices itself, because that would bypass the shared limiter and the mute. If shared memory proves unreliable, only the transport changes (a named pipe), not the design.
- **Carried over from your project:** presets (same file format, importable as they are), the locked reference preset, converted voice / raw mic toggle, cable mute with its no-leak behavior, cue sounds, device and sample-rate checks, the CUDA Graph switch. The 84 existing tests become test cases for the new code.
- **Installed on demand.** The engine is downloaded only when you turn the voice changer on, from the official source, with size and SHA256 checks and its license shown first. The updater never touches it. The helper runs only while the voice changer is on.
- **If the engine crashes:** silence on the voice bus plus an alert by default, so a real voice is never leaked by surprise. Sounds keep working. Falling back to the raw mic is an opt-in.
- **Never in the public repo or installer:** the engine, any voice model, your `ex02` and `ears-*` voices (their training data is non-commercial only), your recordings. Users add their own model files; an optional catalog offers only freely licensed voices, with the license shown before download.
- **Voice model files are treated as untrusted.** The index file format the engine loads can run code if a file is malicious. Catalog voices are checked against pinned SHA256 values; a model you import yourself needs an explicit confirmation of where it came from; models are never accepted inside sound packs; the helper runs with reduced privileges and only SoundNation can talk to it.
- **Timing.** The voice bus of Stage 1 fixed its delay from the first block of a session plus 20 ms, so a source whose processing time varies more than that caused gaps (found in the M1 engine review). Solved in M11: the source declares its whole delay, and every block is played exactly that long after it was recorded.

Stage 1 is built so this slots in: the voice bus with a swappable source and the shared hotkey manager come from M1 and M3. The engine downloader and helper supervision are built in Stage 2.

### How it is built (2026-12-23, reviewed by Astra before it was built)

Where this differs from the list above, this is what counts.

- **Pipes instead of shared memory.** The helper gets two unnamed pipes when it starts, and nobody else can open them. The voice needs 200 KB a second each way and comes in pieces of 200 ms or more, so shared memory would save nothing and needs far more code. The app starts it with the class that starts the sound decoder today (`Platform.Windows/Workers`), so it ends with the app, however that ends.
- **The helper is one Python file** that comes with SoundNation and runs in the engine's own Python. It is made from `tools/rt_render.py`. It loads the engine, warms up, gets a voice, and then turns each piece of voice into another. It opens no audio device, no window and no network connection. The parts that follow RVC's own window keep RVC's MIT notice.
- **The app counts, not the helper.** The app collects 10 ms blocks until it has a full piece, and keeps the session, number and time of each. The helper only sees the samples, the number of the piece, and whether it begins anew. Then it clears all it remembers: the last seconds of the microphone, the pitch, and what it kept for the crossfade.
- **The delay** at the default settings is about 0.55 seconds: 0.25 to collect a piece, up to 0.1 for the computing, 0.15 to 0.16 that the crossfade holds back, and the devices. It is fixed, so the voice never speeds up, slows down or stutters because one piece took longer. Pieces of 60 ms work too on the PC this was measured on and bring it to about 0.3 seconds, for more work of the graphics card. It is the switch "Shorter delay" of the app, with pieces of 100 ms.
- **When something goes wrong** the voice is silent and the app says why: the engine, the graphics card, its memory, no answer in time, or something about the voice or its index. A voice that cannot be used leaves the helper running for the next one. The real voice is never heard in its place, unless the user has asked for exactly that. The app starts a helper that was ready again by itself, as said below.
- **An engine that is there already can be used where it is.** Nobody has to download 7.8 GB a second time. The app only reads it, apart from the one permission below.
- **Voices** are folders with a model, an optional index and a small file with the name, the origin, the license and the settings. The presets of Gaming-Voice-Changer can be imported. A voice says whether it may be passed on; none is ever put into a sound pack or a backup.
- **A model file can hold a program.** What the engine itself has for reading models and indexes has had holes through which such a program could run, also in the mode that should take only numbers. So the helper reads both kinds of file with code of its own. It takes numbers, names and lists from them, checks every size, and refuses everything else. These readers have tests with damaged and hostile files, but **nobody else has checked them yet**: the services for a second opinion refuse such a review. It has to be found before the voice changer is published in the app.
- **And if one got through,** it would be in a cage: an **AppContainer**, which Windows has for apps from its store. A process in there opens no network connection, not even to this PC itself. It can read Windows, the engine's folder and nothing of the user's, and can write only into a folder of its own that nobody reads. It gets the voice as two open files from the app. The graphics card works with that, and the times and the sound are the same. If a PC does not allow such a process, there is no voice changer on it; it is never started without the cage. It may make code while it runs, which Python needs and the sound decoder may not.
- **The cage needs two things,** both without admin rights. Windows has to know it: one small folder and one entry in the user's registry, which uninstalling removes. And the engine's folder has to be opened to it for reading: one permission more on that folder, 3 seconds for 35,000 files, no difference for other programs. For an engine that SoundNation downloads this goes unnoticed. For one that is there already the app asks first, because it changes the permissions of the user's own folder. Tried before and not enough: a process with no rights at all (connections still open), and a limit on its network traffic (it then cannot end cleanly).
- **It writes nothing to the disk,** so the engine's folder stays as it is. The engine's Python has a compiler (numba) that wants to keep its results there and otherwise takes 10 seconds at every start. The helper needs none of what it compiles and leaves it out.
- **Measured the same day** (RTX 4080 SUPER, no game running, a voice of the VCTK corpus, through the app's own voice bus at the speed of real time): 7 seconds from the start to a voice that is ready, half a second to change the voice, 16 ms to compute a piece of 0.25 seconds and 21 at most, no gap. The graphics card is busy about 6 % of the time with pieces of 0.25 seconds, 15 % with 0.1 and 25 % with 0.06. It takes 0.8 GB of the card's memory (what the driver itself needs comes on top) and up to 3.7 GB of the PC's. It is the same sound as from the engine's own window: the difference to it is no larger than between two runs of that. Still to measure: beside a game.

### In the app (M12, designed on 2026-12-23)

- **One switch.** On the Microphone page the voice changer is on or off, and a hotkey does the same. While it is on, others get the changed voice or nothing: also while it loads, after it failed, and when the engine or the voice is gone. The microphone's own switch, its mute, its level and the effects work as before. Noise suppression and the gate come before the voice changer, the tone after it.
- **Turning it off keeps it loaded for 10 minutes,** so that a hotkey can go back and forth at once. Then the engine ends and gives its memory back. "Keep it ready" keeps it for good. While the microphone is off, nothing is loaded.
- **When the engine ends by itself** after the voice was heard, the user gets the tone for "muted" and it starts again by itself, three times within ten minutes at most. Until then the user is silent.
- **The engine.** The user chooses a folder. The app looks for an engine in it and up to two folders deeper, so the folder of Gaming-Voice-Changer will do. It says what the one permission is for and asks. Choosing another engine, "Remove" and uninstalling SoundNation take the permission back.
- **The voices** are copied into a folder of the app's own (`%LOCALAPPDATA%\SoundNation\Voices`), each with a small file about it. So nothing breaks when the original is moved, and the engine's process gets them from the app as open files. The app says before it copies one that voices can hold programs, what protects against that, and that one needs the right to use a voice; and it asks where it is from.
- **How a voice is used** (pitch, how much of the index, formant, loudness) belongs to the voice, not to a profile. Which voice, and whether it is on, can be a part of a profile.
- **A real voice is never a surprise.** When a profile goes on or off by itself, for example because a game crashed, and the changed voice would become the real one, the microphone is muted and the app says so. Not when the user chose the profile by hand. The same when the engine or the voice in use is removed.
- **A shorter delay is a switch:** 0.1 seconds for a piece instead of 0.25, which brings the whole delay from 0.55 to about 0.35 seconds and the graphics card's work from 6 to 15 %.

### Getting the engine and voices (M13, designed on 2026-12-23)

- **Not the package that RVC offers, but the parts of it that are needed.** RVC's own package for Windows is a 7.8 GB download, 15 GB unpacked, and needs 23 GB while it is unpacked. It also comes in two versions for NVIDIA cards, an old and a new one. Most of it is for training, for its own window and for other tasks. What the helper uses are Python, PyTorch, 29 small Python packages, 19 files of RVC, and the weights of two models: **3.8 GB to download and 5.6 GB on the disk** (Windows and the app count in larger units and say 3.5 and 5.2 GB). This was tried the same day: it runs in the cage, needs 13 instead of 14 ms for a piece of voice, starts sooner, and sounds the same (correlation 0.997 with the same random numbers; the package has an older PyTorch).
- **Each part comes from where its makers publish it:** python.org, pytorch.org, PyPI, RVC's repository on GitHub, and RVC's page on Hugging Face. SoundNation has a list of them with the address, the size and the SHA256 of each. The files of RVC and the weights are the same, byte for byte, as in RVC's package. SoundNation passes none of it on.
- **One engine for all NVIDIA cards from the GTX 10 series to the RTX 50 series** with 4 GB of memory or more. SoundNation asks the driver first. Without such a card, or with a driver that is too old, it says so instead of downloading 3.8 GB for nothing.
- **Nothing is unpacked before it is checked.** Each file is downloaded into a folder of its own, checked for size and SHA256, unpacked, and deleted. A download that broke off goes on where it was, also after a restart of SoundNation, but never by itself: the user presses "Continue". The engine is put together beside its final place and moved there once it is complete, so there is never half an engine.
- **The space on the disk is checked first,** at the start and whenever it goes on. About 9 GB are needed at the peak, of which 1 GB is spare. The user can choose another drive; it has to be one in this PC with NTFS, because the cage needs its permissions.
- **Before it starts,** a window says what is downloaded, from where, under which licenses, how much, and where it goes.
- **Removing it deletes it,** because SoundNation made it, and uninstalling SoundNation does too. An engine that the user brought stays as it is, as before. A folder is only deleted if a file in it says that it is SoundNation's, and only what SoundNation puts there.
- **Free voices:** seven women and three men of the VCTK corpus, as models that somebody trained for RVC and published on Hugging Face under Apache-2.0, about 200 MB each. The list says what the corpus says about each speaker (where the accent is from) and names both sources. They are checked like the engine, go into the folder of voices like any other, and keep their license.

### Milestones

**M11. A changed voice in the Lab.** Built on 2026-12-23. The helper, the pipes, the transport for the voice bus, the fixed delay, and a stand-in for the engine that needs no graphics card, for the automatic tests. A command of the Lab sends a recording through the real helper at the speed of real time and measures delay, gaps and memory. Nothing in the app yet.

**M12. The voice changer in the app.** Built on 2026-12-23, and tried that day as the finished program with a real engine and a real voice, on devices that make no sound. First the cage. Then finding an engine on this PC, voices and presets, a card on the Microphone page (voice, pitch, how much of the index, on or off), a hotkey between changed and real voice with a sound for each, what is shown while it loads or fails, and the voice as a part of a profile.

**M13. Getting the engine and voices.** Built on 2026-12-23, and tried that day as the finished program: the real download, stopped, quit and killed in the middle, a free voice, the changed voice, and removing it. The download with its licenses, the check of size and SHA256, going on after an interruption, enough space on the disk, unpacking, and removing it again. The free voices made from the VCTK corpus as a small catalog, with both attributions: the models are under Apache-2.0, the recordings they were made from under CC BY 4.0.

Not in these milestones: training voices, engines for AMD and Intel graphics cards, and changing the voice of a recording.

## 7. Stage 3: playtest and polish

- Real sessions in Overwatch and Discord: hotkeys in fullscreen, what teammates actually hear, latency, behavior when the headset disconnects, sleep and resume.
- An 8-hour soak test and a performance run beside a game, measured against the budget.
- Anti-cheat check on the games you play, documented in an FAQ.
- A design pass on every screen (spacing, motion, empty states, error messages), accessibility check with Microsoft's Accessibility Insights, and a bug hunt by independent reviewer agents.
- Release 1.0: signed if SignPath has accepted the project, winget submission.

### What came out of the owner's first try (2026-12-25)

- **The output is chosen on the Mixer page,** from all connected devices, without making a list first. The Devices page has one box for it at the top. Before, it had two sections that looked as if they did the same: "Your outputs" (the whole PC) and "You hear" (SoundNation alone).
- **SoundNation's own sounds** can be "Same as your output", which is what the setup chooses if it fits, or have a device of their own.
- **A device can be put out of use** without taking it off the list: "Stop using" goes back to the device from before.
- **"Follow this order"** is grey with fewer than two devices.
- **Explanations are behind a question mark,** on every page. In sight stays what is wrong, what somebody has to do now, and the setup's own words. That a device works is no longer said below its box.

## 8. How the work is run

- **Opus agents** do the implementation, one bounded task each, with tests. Independent agents review each piece and try to break it before it merges.
- **Astra 6.3 (high)** reviews this plan, reviews the design at each milestone, and produces images: the app icon, and mockups of the main window before M2 starts so you can pick a look.
- I coordinate, make the architecture calls, check results myself and report at each milestone with what was verified and what was not.
- Work happens on a branch per milestone with a pull request into `main`; CI must pass.

## 9. Risks

| Risk | What we do about it |
|---|---|
| Audio glitches from .NET memory management on a loaded PC | Checked in M0 beside a real game; audio threads avoid allocating; a generous buffer; glitch counters in Settings. A native audio core is possible later behind the same interface, but is not planned |
| Avalonia looks less native than WinUI | Mockups and an M0 prototype for you to judge before the UI is built; the UI layer is swappable |
| Hotkeys don't reach games that run as administrator | Detect it and tell the user. Running SoundNation as administrator is not recommended (it breaks drag-and-drop and widens risk) |
| VB-CABLE is outside our control, and already-used cables carry other audio | Support any loopback cable; the wizard tests the route with a tone and asks you to confirm it |
| Unsigned betas trigger SmartScreen, and Smart App Control can block them | Checksums, attestations, clear README; SignPath application after the first releases; paid certificate as contingency |
| A part of the engine disappears from where it is published, or changes | Every part is pinned by size and SHA256, so a changed one is refused. Before each release a script asks for all of them. Whoever has the engine already is not affected |
| A malicious voice model file | Read by code of our own that takes only numbers, integrity checks, provenance confirmation, restricted helper process, models kept out of sound packs |
| The mixer leaves audio wrong after a crash (an app stuck quiet or on the wrong device) | The change journal, restore on next start, the "Restore Windows audio" button |
| Windows changes the undocumented per-app device interface (it has changed twice before) | The feature turns itself off when the interface is not the known one, and links to Windows' own setting instead |
| Being blamed for every audio problem on the PC | The "What SoundNation changed" view, glitch counters, copy-diagnostics |
| A newer open-source rival (Onion Board) moves fast | Compete on footprint, polish and trust, not feature count |

## 10. Decisions made by the owner (2026-12-20)

1. **UI stack:** Avalonia 12 with FluentAvalonia.
2. **License:** GPL-3.0-or-later, contributions under DCO sign-off.
3. **Virtual mic:** using VB-CABLE or another existing loopback cable is fine. A driver of our own is not ruled out; it is judged on its merits.
4. **Git:** work is committed and pushed as it goes, on a branch and pull request per milestone, merged when CI and reviews pass.
5. **Scope:** the Stage 1 list in section 4 stands as written.

6. **Mixer:** level 1 is built as a core part of the app. Level 2 is tested on this PC, and the choice between levels 1, 2 and 3 is made with those measurements.
7. **Order:** soundboard beta, then the mixer, then the voice changer.
8. **Level 3:** IssaNation is incorporated, so it could hold the certificate. The owner will come back to this later, if the app proves worth it.
