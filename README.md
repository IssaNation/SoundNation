# SoundNation

SoundNation is a free, open-source soundboard and app volume mixer for Windows. It needs no account and no internet connection. It also has a voice changer, for PCs with an NVIDIA graphics card.

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/images/soundboard-light.png">
  <img src="docs/images/soundboard-dark.png" alt="The soundboard: thirteen colored tiles with emojis, two of them playing, and a bar below with pause, progress, Stop all and the volumes for you and for others.">
</picture>

**Status: the first beta is being prepared.** Once it is published, the installer and a portable zip are on the [releases page](https://github.com/IssaNation/SoundNation/releases). Until then you can [build it from source](#building-from-source).

## What it does

- **Soundboard.** Play sound clips into your microphone feed, so people in Discord or a game hear them, and into your own headphones at the same time. There are boards, favorites, search, pictures, global hotkeys, several play modes, trimming with fades and a guided setup. Boards can be given to others as sound packs, in an [open format](docs/pack-format.md). A few [starter sounds](tools/starter-pack/README.md) are included.
- **Mixer.** Faders and meters for your games, voice chats, media and other apps, a balance between game and chat, a level for each app, and one button that mutes everything. It has hotkeys and a small version at the tray icon. One more hotkey switches between your headset and your speakers, and an app can play on a device of its own. Your apps get their own volume back when you quit; devices stay as you chose them.
- **Voice effects.** Take the noise out of your microphone and make your voice fuller and more even, with noise suppression, a noise gate, an equalizer and a compressor. Start from a preset or make your own. "Only for me" lets you hear yourself with the effects while others hear nothing.
- **Profiles for games.** Volumes, voice effects, voice changer, microphone, sound board and output of its own for each game. They come by themselves with the game and go when it ends. What you change while you play is remembered for that game.
- **Voice changer.** Speak with another voice, changed on your own PC with no online service. Others get the changed voice or nothing, never your real one by accident. You need an NVIDIA graphics card (GTX 10 series or later, with 4 GB of memory). SoundNation downloads the free engine [RVC](https://github.com/RVC-Project/Retrieval-based-Voice-Conversion-WebUI) for you when you ask for it, about 3.8 GB, and has ten free voices to choose from. You can also use voices and an engine that you have.

## Principles

- No account.
- Works offline.
- No telemetry, no analytics and no crash upload.
- It uses the network for two things only: an optional update check, which you can turn off, and downloading the voice changer's engine and voices when you press the button for it.
- It never changes your Windows audio devices without asking you first.
- Light on your PC: in the tray it takes less than 1% of one processor core. [docs/performance.md](docs/performance.md) has the measurements.
- Sound files and pictures, which may come from strangers, are read in a [separate process with next to no rights](docs/architecture.md#files-from-strangers).

[PRIVACY.md](PRIVACY.md) explains what this means in detail.

## Requirements

- Windows 11. Windows 10 22H2 is supported on a best-effort basis.
- To send sound to other apps, such as Discord or a game, you need a virtual audio cable such as [VB-CABLE](https://vb-audio.com/Cable/). VB-CABLE is separate donationware made by VB-Audio. It is not part of SoundNation and is not bundled with it.

## Building from source

You need Windows and the .NET 10 SDK. From the repository folder:

```powershell
dotnet build SoundNation.slnx
dotnet test SoundNation.slnx --filter "Category!=Hardware"
dotnet run --project src\SoundNation.App
```

[docs/building.md](docs/building.md) covers prerequisites, native publishing and troubleshooting. [docs/architecture.md](docs/architecture.md) explains how the code is organized.

## Roadmap

The plan and its milestones are in [docs/PLAN.md](docs/PLAN.md). The soundboard is built (milestones M0 to M5). So are the mixer for apps (M6), switching devices (M7), the voice effects (M8) and profiles for games (M9). So is the voice changer (M11 and M12), with its engine and free voices from within the app (M13). Next comes trying it all in real games and calls, and polishing it (Stage 3).

## Contributing

Contributions are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) before you start. Every commit needs a `Signed-off-by` line under the Developer Certificate of Origin. There is no contributor license agreement.

Everyone taking part follows the [Code of Conduct](CODE_OF_CONDUCT.md). For help, see [SUPPORT.md](SUPPORT.md). To report a security problem, follow [SECURITY.md](SECURITY.md) and do not open a public issue.

## License

SoundNation is free software. You can redistribute it and modify it under the terms of the GNU General Public License, version 3 or (at your option) any later version (`GPL-3.0-or-later`). The full text is in [LICENSE](LICENSE). The components that SoundNation includes, with their licences, are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and, for the installer and updater programs, in [THIRD-PARTY-NOTICES-Velopack.txt](THIRD-PARTY-NOTICES-Velopack.txt).

The name "SoundNation" and its logo are not covered by that license. See [TRADEMARKS.md](TRADEMARKS.md).

Copyright the SoundNation contributors.
