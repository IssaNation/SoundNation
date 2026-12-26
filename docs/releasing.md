# Releasing SoundNation

This page is for maintainers. It explains how a release is built and published, which files it contains, how users can check them, and how updates reach installed copies.

SoundNation is installed and updated with [Velopack](https://velopack.io). Updates come from this repository's GitHub Releases. There is no update server.

## Cut a release

1. Make sure `main` is green in CI and `CHANGELOG.md` describes the release.
   - Before the first public release, confirm that Dependabot alerts and Dependabot security updates are turned on in the repository's settings (see [Package security advisories](building.md#package-security-advisories)).
   - Ask whether everything that the voice changer downloads can still be had: `python tools/voice-engine/make.py check`. Its lists are part of the program, so a file that has moved can only be fixed with a new release. [Its README](../tools/voice-engine/README.md) says how to make them again.
   - When the Velopack version has changed, regenerate the Velopack notices with `build\collect-velopack-notices.ps1`. The notices check (`build\check-notices.ps1`) must pass.
2. Raise `SoundNationAotPackVersion` in `Directory.Build.targets` to the newest .NET 10 patch, if it is not already. The native app carries that .NET runtime, not the SDK's, so this is how a .NET security fix reaches users. Changing it changes the lock files: run `dotnet restore SoundNation.slnx --force-evaluate` and commit them. Also update the .NET version in `THIRD-PARTY-NOTICES.txt`, or the notices check fails. The workflow stops if the SDK on the build machine has a newer runtime than this setting.
3. Choose the version. Use `0.2.0` for a stable release and `0.2.0-beta.1` (any pre-release suffix) for a beta.
4. Tag the commit and push the tag:

   ```powershell
   git tag -a v0.2.0 -m "SoundNation 0.2.0"
   git push origin v0.2.0
   ```

5. The [Release workflow](../.github/workflows/release.yml) runs on the tag, in three jobs. The **check** job stops the run if a release for the tag already exists, drafts included. Only a token that can write releases sees drafts, so this job has that permission; it checks out nothing and runs only the GitHub CLI.

   The **build** job runs the repository's code, and the third-party code its build and tests use, so it can only read the repository. It:
   - checks that the tag is `v<major>.<minor>.<patch>[-<suffix>]`
   - stops if the SDK's .NET runtime is newer than `SoundNationAotPackVersion`
   - restores in locked mode and runs the tests (hardware tests excluded)
   - downloads the previous release with `vpk download github`, so that a delta package can be made from it: the latest stable release for a stable build, the latest pre-release for a beta
   - runs `build\pack.ps1`, which signs the files if signing is set up (see [Code signing](#code-signing)); the signing secret is in the environment of this step only
   - writes `SHA256SUMS.txt` and keeps all the files as a workflow artifact

   The **publish** job holds the permissions to write releases and to sign attestations. It checks out nothing and runs no repository code. It:
   - checks again that the tag has no release, in case one was made while the build ran
   - creates a build provenance attestation for every file
   - creates a **draft** GitHub release with all the files, marked as a pre-release when the tag has a suffix
6. Open the draft on GitHub. Check the files and edit the notes.
7. Publish the draft. Installed copies only see published releases, so nothing reaches users before this step.

To build a tag again, for example after setting up signing or after moving the tag to a fix, delete the draft for this tag before rebuilding. The workflow stops when a release for the tag already exists, and a draft that is left over is found by the check job, before the build starts. Never move the tag of a published release; release a new version instead.

Publish or delete a draft before you tag the next release. The next build makes its delta package from the newest release it can see, and a draft that is never published makes a useless delta. Updates then fall back to the full package, which works but is larger.

The version in `Directory.Build.props` is only for local builds. A release build takes its version from the tag.

## Files in a release

| File | What it is |
|---|---|
| `SoundNation-<version>-Setup.exe` | The installer. It installs for the current user only, in `%LOCALAPPDATA%\IssaNation.SoundNation`, without administrator rights, and adds a Start menu shortcut. |
| `SoundNation-<version>-portable.zip` | The portable copy: the program files and a file named `portable`, with no updater. Its data is kept in a `data` folder beside `SoundNation.exe`. It never checks for updates. The only network requests it can make are those for the engine and voices of the voice changer, when the user asks for them. |
| `IssaNation.SoundNation-<version>-full.nupkg` | The full update package. |
| `IssaNation.SoundNation-<version>-delta.nupkg` | The delta update package from the previous release. It is missing when there was no previous release. |
| `releases.win.json` | The update feed for this release. It lists only this release's packages. |
| `SHA256SUMS.txt` | SHA-256 checksums of all the files above. |

Do not rename the `.nupkg` files or `releases.win.json`. The updater looks for them by these names.

The update package (which the installer also holds) and the portable zip contain every file of the publish folder, such as the license and notices files, except debug symbols (`.pdb`). The script stops with an error if a file is missing from either.

`vpk` also makes its own self-updating portable zip. It is not published, because the portable copy has no updater ([PRIVACY.md](../PRIVACY.md)). The script only takes the signed program files from it.

To build the same files on your own PC:

```powershell
.\build\pack.ps1 -Version 0.2.0
```

The files are written to `artifacts\release\assets`. `-OutputDir` chooses another output folder instead of `artifacts\release`; a relative path is taken from the current PowerShell folder. The script empties the `publish`, `assets` and `work` folders inside the output folder, so it refuses a drive root or your user profile folder. The script needs what a Native AOT publish needs (see [building.md](building.md#native-publish)). It restores `vpk`, Velopack's packaging tool, from `.config\dotnet-tools.json`. `vpk` must stay at the same version as the `Velopack` package in `Directory.Packages.props`; update both together.

For a delta package, put the previous release's full `.nupkg` and its `releases.win.json` in `artifacts\release\feed` first, or run `dotnet vpk download github --repoUrl https://github.com/IssaNation/SoundNation -o artifacts\release\feed`.

## How users check a download

**Checksum.** Download `SHA256SUMS.txt` from the same release, then compare:

```powershell
Get-FileHash .\SoundNation-0.2.0-Setup.exe -Algorithm SHA256
```

The hash must match the line for that file (`SHA256SUMS.txt` uses lowercase; the comparison is not case-sensitive). On Linux or in Git Bash, `sha256sum -c SHA256SUMS.txt` checks every file in the folder.

**Provenance.** Every release file has a build provenance attestation. It shows that the file was built by this repository's Release workflow from the tagged commit. With the [GitHub CLI](https://cli.github.com):

```powershell
gh attestation verify .\SoundNation-0.2.0-Setup.exe --repo IssaNation/SoundNation
```

**Signature.** Once code signing is set up, the installer and the programs carry an Authenticode signature. In Explorer, open the file's Properties and look at the Digital Signatures tab, or run `Get-AuthenticodeSignature .\SoundNation-0.2.0-Setup.exe`.

## How updates reach users

- Updates have three modes: **Off**, **Tell me** and **Download and install when I quit**. There is no default: until the user has answered, in the setup or in the status strip, nothing is checked. With Off, SoundNation makes no network requests by itself. **Check now** in Settings works in every mode.
- The first check runs 60 seconds after SoundNation starts, and checks run at most once every 24 hours by the clock (a change of the channel checks at once), counted across restarts, with time the PC spends asleep included. A check that fails waits for the next interval; it is not retried sooner. A check is several requests, one after another; each request gives up after 10 seconds without an answer, and the whole check gives up after 2 minutes. Checks run in the background and never show a dialog. Failures are written to the log and shown on the Settings page.
- The updater asks GitHub for this repository's 10 newest published releases and reads `releases.win.json` from each.
- There are two channels, **stable** and **beta**. They are not separate feeds; the GitHub pre-release flag decides. Stable copies ignore pre-releases. Beta copies take the newest release of either kind. A copy follows the channel of its own version until the user chooses one.
- In Tell me mode the status strip offers the download; in the third mode the update is downloaded in the background. The delta package is used when the installed version is its base; otherwise the full package is downloaded. Every package is checked against the size and SHA-256 in the feed.
- **SoundNation never restarts itself to install an update.** A downloaded update is installed after the user quits SoundNation, and SoundNation is not started again. If SoundNation ended without quitting (it crashed, or Windows shut down), the update is installed at the next start, before any window opens, and then the new version starts. To the user that is one start.
- Velopack's own install-at-startup is turned off. It would close the running copy when a second copy is started.
- The log of update checks is `%LOCALAPPDATA%\SoundNation\Logs\updates.log`. It is not part of "Copy diagnostics".

## Withdraw a bad release

1. On GitHub, turn the bad release back into a draft, or delete it.
2. Installed copies of the bad version find that their version is no longer the newest published release. They are offered the newest remaining release instead, as a rollback. This happens at the next check (within 24 hours), unless updates are off. The app says that the user's version is no longer offered. A rollback is downloaded and installed when the user quits, like any update, but if SoundNation ends without quitting, Velopack forgets the downloaded rollback, and it is offered again.

A user can also roll back by hand: run an older `Setup.exe`. It replaces the installed version. When run without `--silent` it first asks whether to overwrite the existing install. User data is kept.

A user who moves from the beta channel to stable while running a beta that is newer than the latest stable release gets that stable release as a rollback in the same way.

## Code signing

Release files are not signed until signing is set up. Unsigned installers work, but Windows SmartScreen warns when they are run. The workflow then shows a warning on the run's summary page.

`build\pack.ps1` passes signing to `vpk pack`, which signs `SoundNation.exe`, `Update.exe`, the launcher, and finally `Setup.exe`. Third-party DLLs that are already signed by their publisher keep their own signatures. The portable zip is made from the signed files.

There are two ways to pass signing to the script:

- `-SignParams`: parameters for `signtool.exe sign`, for example `/fd SHA256 /tr http://timestamp.digicert.com /td SHA256 /f C:\path\cert.pfx /p <password>`.
- `-SignTemplate`: a complete signing command with `{{file}}` where the path of the file to sign goes. `vpk` runs it once for each file, through `cmd.exe`.

In the Release workflow, signing is turned on by setting the repository variable `SOUNDNATION_SIGN_TEMPLATE` (Settings, Secrets and variables, Actions, Variables). The workflow passes it to the script as `-SignTemplate`. If the command needs a secret, store it as the repository secret `SOUNDNATION_SIGN_SECRET` and write `%SOUNDNATION_SIGN_SECRET%` in the template. `cmd.exe` fills it in at run time, so the secret is never part of the variable. The secret is in the environment of the "Build the release files" step only. When the variable is set, the workflow also fails if an `.exe` file in the release is not validly signed.

Any set-up a signing service needs before signing, such as signing in or installing its tool, goes in extra steps of the build job before "Build the release files", with the condition `if: ${{ vars.SOUNDNATION_SIGN_TEMPLATE != '' }}`. Signing happens while the files are packed, so it has to happen in the build job, which also runs third-party build and test code.

Neither of the services below has been set up or tested yet. Check their current documentation before you use these outlines.

- **Azure Artifact Signing** (formerly Trusted Signing). Add a step that signs in to Azure with OpenID Connect (`azure/login`), and a step that installs the `Microsoft.ArtifactSigning.Client` NuGet package and writes a `metadata.json` with the endpoint, account name and certificate profile name. Then set the template to the Windows SDK's signtool with the signing library:

  ```text
  "C:\Program Files (x86)\Windows Kits\10\bin\<version>\x64\signtool.exe" sign /fd SHA256 /tr http://timestamp.acs.microsoft.com /td SHA256 /dlib "<path>\bin\x64\Azure.CodeSigning.Dlib.dll" /dmdf "<path>\metadata.json" {{file}}
  ```

  Signing in through OpenID Connect needs `id-token: write` in the build job, which it does not have now: the build job runs third-party build and test code, so whether to give it that permission is a later decision, to be made when signing is set up.

  `vpk` also has an `--azureTrustedSignFile` option, but the `vpk` version used here does not include the signing library, so use the template.
- **SignPath** (free for open-source projects through the SignPath Foundation). Velopack must sign the program files before it packs them, so SignPath has to sign single files during the build. One way is SignPath's PowerShell module in the template, with the API token in `SOUNDNATION_SIGN_SECRET`. Check with SignPath which flows its open-source program allows; it may require submitting whole build artifacts instead.

To test signing locally, make a throwaway self-signed code-signing certificate in a PFX file, pass it with `-SignParams "/fd SHA256 /f <pfx> /p <password>"`, and delete the PFX afterwards. Do not add the certificate to the Trusted Root or Trusted Publishers stores. `Get-AuthenticodeSignature` then shows the signer with the status `UnknownError` ("terminated in a root certificate which is not trusted"), which is expected. Every `signtool /f` run also stores a copy of the private key in `%APPDATA%\Microsoft\Crypto\Keys`; remove those copies afterwards.

## Install folder and user data

The installer puts the program in `%LOCALAPPDATA%\IssaNation.SoundNation`. **Uninstalling deletes that whole folder**, and every update replaces its `current` folder. That is why no user data may ever be stored there:

| What | Where |
|---|---|
| Settings | `%APPDATA%\SoundNation` |
| Sound library and logs | `%LOCALAPPDATA%\SoundNation` |
| Everything, in the portable copy | `data` beside `SoundNation.exe` |

A file named `portable` beside `SoundNation.exe` turns on portable mode, which has no updater. Inside an install it is ignored, because the next update would delete data kept in the program folder.

A copy counts as installed only when Velopack's `Update.exe` is one folder up and Velopack's manifest `sq.version` is beside `SoundNation.exe`, which is also how Velopack itself recognises an install. The script removes `sq.version` from the portable zip, so a portable copy unpacked next to some other program's `Update.exe` stays portable.

Uninstalling removes the install folder, the Start menu shortcut, the uninstall entry in Windows, the "Start with Windows" entry if it is the one this install wrote, and Velopack's temporary folder. It also deletes the voice changer's engine if SoundNation downloaded it, wherever the user put it. It has 15 seconds for that and does not get in the way of the uninstall, so an engine that is in use can be left. It keeps the settings, the library, the voices and the logs. To remove everything, delete `%APPDATA%\SoundNation` and `%LOCALAPPDATA%\SoundNation` after uninstalling. Velopack also keeps its own log, `%LOCALAPPDATA%\velopack\velopack_IssaNation.SoundNation.log`, which the uninstaller does not delete.

## Test an update without GitHub

The environment variable `SOUNDNATION_UPDATE_FEED` points an installed test build at a test feed: a folder that holds `releases.win.json` and the packages, or an `http(s)` address that serves one. Only a test build, packed under another package id as below, reads it. SoundNation itself never does: it always takes updates from this repository's GitHub Releases. A test build without the variable makes no update checks, so it never reads this repository's releases. Portable copies ignore the variable. Every copy also ignores a release whose package id is not its own, and writes that to its log.

**Never publish a release with a test package id to this repository's releases.** They are SoundNation's update feed. To try updates through GitHub (M0 check 4), publish pre-releases of SoundNation itself; to try them with a test package id, use a local feed as described here.

Build test releases under their own package id, so they install beside a real install without touching it. Build and install the first version:

```powershell
.\build\pack.ps1 -Version 0.0.1 -PackageId IssaNation.SoundNation.UpdateTest -OutputDir $env:TEMP\sn-test
& "$env:TEMP\sn-test\assets\SoundNation.UpdateTest-0.0.1-Setup.exe" --silent
```

Then build the next version into the same folder. Each run replaces the `assets` folder, so install (or copy aside) the earlier version's files first:

```powershell
.\build\pack.ps1 -Version 0.0.2 -PackageId IssaNation.SoundNation.UpdateTest -OutputDir $env:TEMP\sn-test
```

The second run makes a delta package from the first, because both use the same feed folder. A test build is named `SoundNation.UpdateTest`. It installs in `%LOCALAPPDATA%\IssaNation.SoundNation.UpdateTest`, keeps its data in `%APPDATA%\SoundNation.UpdateTest` and `%LOCALAPPDATA%\SoundNation.UpdateTest`, and has its own Start menu entry and single-instance slot.

Start `%LOCALAPPDATA%\IssaNation.SoundNation.UpdateTest\current\SoundNation.exe` with `SOUNDNATION_UPDATE_FEED` set to the `feed` folder (`$env:TEMP\sn-test\feed`). To see a check at once, press **Check now** in Settings. To try the scheduled one again without waiting 24 hours, choose a mode, quit the test build and remove `lastCheckUtc` from its `settings.json`. Remove the test install with `%LOCALAPPDATA%\IssaNation.SoundNation.UpdateTest\Update.exe --uninstall --silent`.
