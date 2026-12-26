# Building SoundNation

This page explains how to build, test, run and publish SoundNation from source. SoundNation is pre-alpha, so what you build is a work in progress.

## Prerequisites

- **Windows 11**, or Windows 10 22H2 on a best-effort basis. SoundNation uses Windows audio and input APIs and is built on Windows only.
- **The .NET 10 SDK**, from <https://dotnet.microsoft.com/download/dotnet/10.0>. `global.json` in the repository root pins the SDK version. Run `dotnet --version` in the repository folder to see which SDK is used.
- **Git.**
- An internet connection the first time you build, so that NuGet can download the packages.

You can use any editor or IDE that supports .NET 10 and `.slnx` solution files.

A normal Debug build does not need the C++ build tools. You only need them to publish a native build (see [Native publish](#native-publish)).

The .NET SDK itself sends usage data to Microsoft by default. That is the SDK's behavior, not SoundNation's. To turn it off, set the environment variable `DOTNET_CLI_TELEMETRY_OPTOUT` to `1`.

Avalonia's build tools would also send a record about each build and the PC to Avalonia, unless the environment variable `AVALONIA_TELEMETRY_OPTOUT` is `1`. No build of SoundNation sends it, and you do not need to set anything: `Directory.Build.targets` replaces the build step that sends it with an empty one, and CI sets the variable as well.

## Get the code

```powershell
git clone https://github.com/IssaNation/SoundNation.git
cd SoundNation
```

## Build

```powershell
dotnet build SoundNation.slnx
```

The solution contains these projects. [architecture.md](architecture.md) explains how they fit together.

| Project | What it is |
|---|---|
| `src\SoundNation.Core` | Core logic, with no UI and no Windows APIs: settings, data folders, hotkey matching, the update policy, what the mixer writes |
| `src\SoundNation.Audio` | The audio engine, built on NAudio, and the volume of other apps |
| `src\SoundNation.Platform.Windows` | Win32 interop: Raw Input hotkeys, single instance and start with Windows |
| `src\SoundNation.App` | The Avalonia user interface, the tray icon and the updater |
| `tools\SoundNation.Lab` | A console program for diagnostics and hardware checks |
| `tests\*` | Automated tests |

## Run

```powershell
dotnet run --project src\SoundNation.App
```

The app understands two switches: `--minimized` starts it with only the tray icon, and `--theme=light` or `--theme=dark` forces a theme instead of following Windows.

A build from source keeps its settings in `%APPDATA%\SoundNation`, the same file as an installed copy. To keep a build's data apart, put an empty file named `portable` beside its `SoundNation.exe`: it then keeps everything in a `data` folder there.

A build from source cannot run beside an installed copy of SoundNation, with or without the `portable` file: only one copy runs at a time. If the installed copy is running, `dotnet run` only brings its window forward and exits. Quit the installed copy first (right-click its tray icon, then **Quit SoundNation**).

The diagnostics console lists its commands with `help`:

```powershell
dotnet run --project tools\SoundNation.Lab -- help
dotnet run --project tools\SoundNation.Lab -- devices
```

`info` and `devices` only read. `audio-check`, `audio-soak` and `hotkeys` open audio devices or watch the keyboard; read [the Lab's README](../tools/SoundNation.Lab/README.md) before you run them.

## Test

Run the tests the way CI runs them:

```powershell
dotnet test SoundNation.slnx --filter "Category!=Hardware"
```

The filter leaves out the tests marked `Category=Hardware`, which use the PC's own audio devices and keyboard input. They need a Windows desktop session (not SSH or a service) on a PC with audio devices, so they fail on CI runners and on most virtual machines. On such a desktop you can run all the tests, the hardware tests included:

```powershell
dotnet test SoundNation.slnx
```

Most hardware tests only list the audio devices, or listen for keyboard input and briefly reserve a test hotkey without pressing anything. The ones that play sound or press keys skip themselves unless you opt in:

- `SOUNDNATION_TEST_RENDER_DEVICE` names a playback device for the audio engine test. It plays a quiet test tone there, so pick a device nobody listens to.
- `SOUNDNATION_ENGINE` and `SOUNDNATION_VOICES` name a folder with the RVC engine and one with a voice for the voice changer test. It makes no sound. It gives the engine's folder one more permission and takes it back at the end, so use a copy if you mind that.
- `SOUNDNATION_INPUT_TESTS=1` runs the tests that send F13 to F24 key presses to a test window. Do not type while they run.

Some checks need a person, a real headset and a real game; [manual-checks.md](manual-checks.md) lists these hand checks.

## Package security advisories

Every restore checks all packages, including the ones they bring in, against the published security advisories. A package with a known advisory gives a warning from `NU1901` (low) to `NU1904` (critical), and `NU1900` means the advisory data could not be read. These warnings do not fail the build, so an advisory for a package that SoundNation cannot update yet does not stop a fix from being built or released. They are followed like this:

- The warnings appear in every build log, CI's included.
- Dependabot keeps the packages up to date with weekly pull requests (`.github/dependabot.yml`).
- The maintainers follow advisories with Dependabot alerts and Dependabot security updates, which open a pull request as soon as an advisory has a fixed version. Both work only while they are turned on in the repository's settings, and an administrator of the repository has to turn them on.

To list the packages with known advisories yourself, for example while those settings are off:

```powershell
dotnet package list --project SoundNation.slnx --vulnerable --include-transitive
```

## Check formatting

The style rules are in `.editorconfig`. Pull requests must pass the check:

```powershell
# fix formatting
dotnet format SoundNation.slnx

# check without changing anything
dotnet format SoundNation.slnx --verify-no-changes
```

## Native publish

SoundNation ships as a native executable, compiled ahead of time (Native AOT). Milestone M0 confirmed that the app, with Avalonia, FluentAvalonia and Velopack, and the Lab both publish this way with no warnings. Trim and AOT warnings are errors, so CI fails on any new one. To produce a native build:

```powershell
dotnet publish src\SoundNation.App -c Release -r win-x64
dotnet publish tools\SoundNation.Lab -c Release -r win-x64
```

The last lines of the output show the publish folder. To build the installer, the update packages and the portable zip, see [releasing.md](releasing.md).

The app's publish folder also holds `LICENSE`, `THIRD-PARTY-NOTICES.txt` and `THIRD-PARTY-NOTICES-Velopack.txt`: the licence texts and notices of SoundNation, of the components it includes, and of the Rust code in the installer and updater programs. Any copy you pass on must keep all three files, and CI fails if one is missing.

Native publishing needs the Microsoft C++ build tools, because the .NET native compiler uses the Microsoft C++ linker. Install **Visual Studio 2022 or later**, or just the **Build Tools for Visual Studio**, with the **Desktop development with C++** workload and its default components. A normal `dotnet build` does not need them.

## Troubleshooting

### `'vswhere.exe' is not recognized` during native publish

To find the C++ linker, the .NET native compiler runs the Visual Studio C++ environment script, and that script calls `vswhere.exe` by name. `vswhere.exe` is in the Visual Studio Installer folder, which is not always on `PATH`, for example on a PC with only the Build Tools installed. The error message then ends up inside the linker path, and the publish fails with:

```text
'vswhere.exe' is not recognized as an internal or external command,
operable program or batch file.
...
error MSB3073: The command "... link.exe" @"obj\Release\net10.0\win-x64\native\link.rsp"" exited with code 123.
```

Add the Visual Studio Installer folder to `PATH` for the current terminal only, and publish again:

```powershell
$env:PATH = "C:\Program Files (x86)\Microsoft Visual Studio\Installer;$env:PATH"
dotnet publish src\SoundNation.App -c Release -r win-x64
```

This changes `PATH` only in that terminal window.

If the error is about `link.exe` and `vswhere.exe` is found, the C++ workload is missing. Install it as described in [Native publish](#native-publish).

### The wrong SDK is used, or the build says the SDK was not found

`global.json` names the lowest .NET 10 SDK version the build accepts. A later .NET 10 SDK also works, but an older one does not. Run `dotnet --list-sdks` to see the SDKs you have, and install the latest .NET 10 SDK if none of them is new enough.
