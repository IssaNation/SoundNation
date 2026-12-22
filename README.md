# SoundNation

SoundNation is a free, open-source audio app for Windows that is being built as a soundboard and a sound mixer in one program. It will need no account and no internet connection.

**Status: pre-alpha.** Nothing has been released yet and there is no download. The soundboard works when you build it from source. The mixer and the voice changer do not exist yet.

## What it will do

What works today is named as such. The rest is planned.

- **Soundboard (partly built).** Play sound clips into your microphone feed, so people in Discord or a game hear them, and into your own headphones at the same time. This works, with boards, favorites, search, pictures, global hotkeys, several play modes, trimming with fades and a guided setup. Boards can be given to others as sound packs, in an [open format](docs/pack-format.md). A few [starter sounds](tools/starter-pack/README.md) are included.
- **Mixer (planned).** Balance game, chat and media audio, set the volume of each app, switch output devices, and clean up your microphone with a noise gate, compressor, EQ and noise suppression.
- **Voice changer (planned, later).** A voice changer that runs on your own PC, with no online service. It comes after the soundboard and the mixer.

## Principles

- No account.
- Works offline.
- No telemetry, no analytics and no crash upload.
- The only network call is an optional update check. You can turn it off.
- It never changes your Windows audio devices without asking you first.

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

The plan and its milestones are in [docs/PLAN.md](docs/PLAN.md). Milestones M0 to M4 are done: the foundations, the audio engine with the sound library, the app window, hotkeys with play modes, and the rest of the everyday functions, such as trimming, sound packs, backups and updates. Next is M5, the first public beta.

## Contributing

Contributions are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) before you start. Every commit needs a `Signed-off-by` line under the Developer Certificate of Origin. There is no contributor license agreement.

Everyone taking part follows the [Code of Conduct](CODE_OF_CONDUCT.md). For help, see [SUPPORT.md](SUPPORT.md). To report a security problem, follow [SECURITY.md](SECURITY.md) and do not open a public issue.

## License

SoundNation is free software. You can redistribute it and modify it under the terms of the GNU General Public License, version 3 or (at your option) any later version (`GPL-3.0-or-later`). The full text is in [LICENSE](LICENSE). The components that SoundNation includes, with their licences, are listed in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and, for the installer and updater programs, in [THIRD-PARTY-NOTICES-Velopack.txt](THIRD-PARTY-NOTICES-Velopack.txt).

The name "SoundNation" and its logo are not covered by that license. See [TRADEMARKS.md](TRADEMARKS.md).

Copyright the SoundNation contributors.
