# Changelog

All notable changes to SoundNation are recorded in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html). Before version 1.0.0, any release may include breaking changes, as Semantic Versioning allows for 0.x versions.

## [Unreleased]

The first public version. It is a soundboard with a volume mixer for your apps, effects that clean up your voice, a voice changer, and profiles for games.

### Added

- **Play sounds to others and to yourself.** Sounds go to your headphones and, through a virtual audio cable such as VB-CABLE, together with your microphone into Discord or a game. Each side has its own volume. A guided setup finds the devices and proves with a test tone that others hear you.
- **Your sounds:** WAV, MP3, Ogg Vorbis, Opus, FLAC and AAC, by dropping files or folders. Boards, favorites, search, and a color with an emoji or picture for each sound. All sounds are brought to about the same loudness if you like.
- **Starter sounds** to begin with, made for SoundNation and free to use (CC0).
- **Hotkeys** that work in games, with keys, key combinations and mouse buttons. A sound can stop, pause, restart, overlap or play only while the key is held, repeat, stop the others, or mute your microphone meanwhile.
- **Trim and fades** with a waveform. The file itself is never changed.
- **Sound packs:** give a board to others as one file, in an open format.
- **Mixer:** faders, meters and mutes for games, voice chats, media and other apps, sorted by itself. A balance between game and chat, a level for each app, and "Mute everything". Hotkeys for all of it, with a small bar on the screen that shows the change, and a small mixer at the tray icon. Your apps get their own volume back when you quit, and after a crash with the next start.
- **Output devices:** choose where your PC plays at the top of the Mixer page, switch between your headset and your speakers with a hotkey or at the tray icon, and go back with one click. If you turn it on, SoundNation moves the sound to the next device of your order when one is unplugged. Give devices names of your own, and send a single app to another device. These choices are made in Windows itself, so they stay when you quit.
- **Voice effects** for your microphone: noise suppression that takes out keyboards and fans, a noise gate, a cut for deep rumbling, an equalizer, a compressor and gain. There are five presets, and you can save your own. "Only for me" lets you hear yourself with the effects while others hear nothing. All of it runs on your PC.
- **Voice changer** for voices of RVC. SoundNation downloads the engine for you (3.5 GB), after it has said what comes from where and under which licenses. You can stop the download and go on another day. An engine that you have already works too. Choose one of ten free voices or add your own, and set the pitch, accent and size. While it is on, others hear the changed voice or nothing, also while it loads and when something fails. A hotkey goes back and forth, with a tone that only you hear. All of it runs on your PC, and the engine is shut off from the internet and from your files.
- **Profiles for games:** a game can have its own volumes, voice effects, voice changer, microphone, sound board and output. Its profile goes on when the game comes to the front and off when the game ends. What you change meanwhile is remembered for that game, and everything else stays as it is every day. A profile never unmutes your microphone, and if your real voice would come back by itself, you are muted first.
- **Backups** of your boards and settings, made by themselves and kept on your PC.
- **Updates** only if you allow them: off, tell me, or automatic. A running SoundNation is never restarted.
- Start with Windows, a tray icon, light, dark and high contrast looks, a mode that leaves the graphics card alone, full use with the keyboard, and support for screen readers.
- No account, no telemetry, and everything works offline.

### Known limits

- The program files are not signed yet, so Windows warns the first time you start the installer.
- Windows 11 is supported. Windows 10 22H2 may work.
- To let others hear you, you need a virtual audio cable, which is not part of SoundNation.
- The voice changer needs an NVIDIA graphics card, from the GTX 10 series on and with 4 GB of memory or more, and 9 GB of free space while its engine is downloaded, of which 5.2 GB stay in use. The changed voice comes about half a second late.

[Unreleased]: https://github.com/IssaNation/SoundNation/commits/main
