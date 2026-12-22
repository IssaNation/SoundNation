# Contributing to SoundNation

Thank you for helping. This page explains how to build the code, how to send a change, and the rules every change has to follow.

SoundNation is pre-alpha. Much of the code does not exist yet, and the plan in [docs/PLAN.md](docs/PLAN.md) says what is being built and in what order. For anything larger than a small fix, open an issue first so we can agree on the approach before you spend time on it.

Everyone taking part follows the [Code of Conduct](CODE_OF_CONDUCT.md).

## Build and test

You need Windows and the .NET 10 SDK. The exact SDK version is pinned in `global.json`.

```powershell
dotnet build SoundNation.slnx
dotnet test SoundNation.slnx --filter "Category!=Hardware"
dotnet run --project src\SoundNation.App
```

The test command is the one CI runs. See [Tests](#tests) for the hardware tests it leaves out.

No build sends Avalonia's build telemetry: `Directory.Build.targets` turns it off, so you do not need to set `AVALONIA_TELEMETRY_OPTOUT` yourself. The .NET SDK's own usage data is a separate setting, explained in [docs/building.md](docs/building.md).

[docs/building.md](docs/building.md) has the full prerequisites, the native publish command and troubleshooting. [docs/architecture.md](docs/architecture.md) explains how the projects fit together and the rules for audio code.

## How to send a change

1. Fork the repository and create a branch from `main`. Give it a short name that says what it does, such as `fix-device-reconnect`.
2. Make your change. Keep each pull request to one topic. Small pull requests are reviewed faster.
3. Add or update tests, and run `dotnet test SoundNation.slnx --filter "Category!=Hardware"`.
4. Format the code (see [Code style](#code-style)).
5. Commit with a sign-off: `git commit -s`.
6. Push the branch and open a pull request against `main`. Fill in the template.

CI builds and tests every pull request, and it has to pass before a pull request is merged. A maintainer reviews the change and may ask for edits. Push new commits to the same branch to update the pull request.

## Sign your commits (Developer Certificate of Origin)

SoundNation uses the [Developer Certificate of Origin](https://developercertificate.org/) (DCO), version 1.1. By signing off a commit, you state that you wrote the change, or otherwise have the right to submit it under the project's license. Read the full text at the link before your first contribution.

Every commit needs a line like this at the end of its message:

```text
Signed-off-by: Your Name <you@example.com>
```

Git adds it for you when you commit with `-s`:

```powershell
git commit -s -m "Fix device reconnect after sleep"
```

The name and email in the sign-off must match the commit author. If you forgot the sign-off:

```powershell
# the last commit
git commit --amend -s --no-edit

# every commit on your branch since main
git rebase --signoff main
```

Then update your pull request with `git push --force-with-lease`.

There is no contributor license agreement (CLA). You keep the copyright on your work. Your contribution is licensed under GPL-3.0-or-later, the same as the rest of the project.

## Code style

The style rules are in `.editorconfig`, and `dotnet format` applies them. Before you push:

```powershell
# fix formatting
dotnet format SoundNation.slnx

# check without changing anything; this must pass
dotnet format SoundNation.slnx --verify-no-changes
```

Code that runs on an audio thread has extra rules: no memory allocation, no locks, no logging and no awaiting. [docs/architecture.md](docs/architecture.md) explains why. Any change to Windows audio state, such as an app's volume, must go through the change journal so it can be undone. Only Windows' default device stays as the user chose it.

## Texts and languages

Every text the user sees or hears is in `src/SoundNation.Core/Localization/Texts.resx`, also names for screen readers, tooltips and dialogs. The log, "Copy diagnostics" and the Lab stay in English and have their texts in the code.

- **A new text:** add an entry named `Area_Meaning`, such as `Pack_Import`. Use it as `Texts.Pack_Import` in C#, and as `{x:Static texts:Texts.Pack_Import}` in XAML. A name that does not exist does not build.
- **With something filled in:** write whole sentences with `{0}`, and call `Texts.Pack_Saved.With(name)`. Never put a sentence together from parts, because other languages have another order. The entry's comment says what each placeholder holds.
- **With a number:** make two entries, `...One` and `...Other`, and call `TextFormat.Count`.
- **A new language:** copy `Texts.resx` to `Texts.<language>.resx` beside it, for example `Texts.de.resx`, and translate the values. Keep the names and placeholders, and leave out what you cannot translate: it stays English. Nothing else is needed. SoundNation uses the display language of Windows.

The tests draw every page and dialog in a made-up language with longer words. They fail for a text that is not in the file and for one that no longer fits.

## Tests

Every change in behavior comes with tests. A bug fix comes with a test that fails without the fix. Pull requests without tests are not merged unless the change cannot be tested, and the pull request says why.

Tests that use the PC's own audio devices or keyboard input are marked `Category=Hardware`, and the test command above, like CI, leaves them out. They need a Windows desktop session on a PC with audio devices, and the ones that play sound or press keys also need you to opt in. [docs/building.md](docs/building.md#test) explains how to run them.

Generate test audio in code where you can, for example a sine tone. If a test needs an audio file, it must be one you made yourself or one released as CC0, with its source noted next to it.

## Never commit these

- **Voice models** of any kind (for example `.pth`, `.index`, `.onnx` or `.safetensors` files), including ones you trained yourself.
- **Voice changer engine binaries** or any other large third-party program or download.
- **Copyrighted sound clips.** Clips from games, films, TV, music or streams are not allowed, even short ones.
- **Secrets.** Signing certificates, private keys, `.pfx` files, passwords, API tokens or `.env` files.
- Personal recordings, logs or settings files from your own PC.
- Build output (`bin`, `obj`, publish folders).

If you commit one of these by mistake, do not just delete it in a later commit, because it stays in the history. Say so in the pull request and a maintainer will help remove it. If it was a secret, treat it as exposed and revoke it.

## AI-assisted contributions

You may use AI tools to help write a contribution. You are responsible for it in the same way as for code you typed yourself. That means you have reviewed every line, you have built and tested it, you understand what it does, and you can sign the DCO for it. A pull request that has not been built and tested will be closed.

## Reporting bugs and asking for features

Use the issue forms at <https://github.com/IssaNation/SoundNation/issues/new/choose>:

- **Bug report** for something that does not work.
- **Audio device report** for problems with a particular device, cable or route.
- **Feature request** for something new.

Search the existing issues first. [SUPPORT.md](SUPPORT.md) lists what to include.

Do not report security problems in a public issue. Follow [SECURITY.md](SECURITY.md) instead.

## License

SoundNation is licensed under GPL-3.0-or-later. See [LICENSE](LICENSE). The name and logo are covered separately by [TRADEMARKS.md](TRADEMARKS.md).

Every published build carries `LICENSE`, [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and [THIRD-PARTY-NOTICES-Velopack.txt](THIRD-PARTY-NOTICES-Velopack.txt), the licences and notices of the components the app includes. A change that adds, removes or updates a package that ships in the app also updates `THIRD-PARTY-NOTICES.txt` to match. `build\check-notices.ps1`, which CI runs, fails when the notices do not name the version of a shipped package. When the Velopack version changes, also run `build\collect-velopack-notices.ps1` to regenerate `THIRD-PARTY-NOTICES-Velopack.txt`.
