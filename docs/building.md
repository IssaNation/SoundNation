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
| `src\SoundNation.Core` | Core logic, with no UI and no Windows APIs |
| `src\SoundNation.Audio` | The audio engine, built on NAudio |
| `src\SoundNation.Platform.Windows` | Win32 interop: hotkeys, single instance, start with Windows, the per-app volume mixer |
| `src\SoundNation.App` | The Avalonia user interface |
| `tools\SoundNation.Lab` | A console program for diagnostics |
| `tests\*` | Automated tests |

## Run

```powershell
dotnet run --project src\SoundNation.App
```

The diagnostics console:

```powershell
dotnet run --project tools\SoundNation.Lab
```

## Test

```powershell
dotnet test SoundNation.slnx
```

This runs the tests that need no special hardware.

Tests that need real audio hardware, such as a virtual cable or a headset, are opt-in. A normal `dotnet test` run skips them. Run them only on a PC where it is fine for the tests to open your audio devices and play test tones through them.

## Check formatting

The style rules are in `.editorconfig`. Pull requests must pass the check:

```powershell
# fix formatting
dotnet format SoundNation.slnx

# check without changing anything
dotnet format SoundNation.slnx --verify-no-changes
```

## Native publish

SoundNation is planned to ship as a native executable, compiled ahead of time (Native AOT). Milestone M0 checks whether that stays possible with the libraries it uses. To produce a native build:

```powershell
dotnet publish src\SoundNation.App -c Release -r win-x64
```

The last lines of the output show the publish folder.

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
