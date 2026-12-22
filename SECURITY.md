# Security policy

## Supported versions

SoundNation has not been released yet, so no version is supported. Once releases exist, security fixes go into the latest release only. Please update to it before you report a problem.

## Reporting a vulnerability

Report vulnerabilities privately through GitHub:

<https://github.com/IssaNation/SoundNation/security/advisories/new>

Do not open a public issue, pull request or discussion about a vulnerability.

Please include:

- what the problem is and what an attacker could do with it;
- the SoundNation version, or the commit if you built from source;
- your Windows version;
- steps to reproduce it, or a proof of concept.

## What to expect

- We aim to acknowledge your report within 7 days.
- We will tell you whether we accept it as a vulnerability, and keep you informed while we work on a fix.
- We will agree on a disclosure date with you. Please give us up to 90 days to release a fix before you publish details.
- Once a fix is released, we publish a GitHub security advisory and credit you, unless you ask us not to.

SoundNation is maintained by volunteers, so a complex fix can take longer. We will tell you if it does.

## Scope

These notes describe how SoundNation is designed. They help you judge what counts as a vulnerability.

- **The app runs unelevated.** SoundNation runs as a normal user and does not ask for administrator rights. A way to make it run code with higher rights is in scope.
- **There is no network service.** SoundNation does not listen on any network port. If a local control API is added later, it will be off by default, reachable only from the same PC, and in scope.
- **Updates come from this repository only.** Update packages are downloaded from this repository's GitHub Releases, and only packages with SoundNation's own package id are accepted. A way to make the app install a package from anywhere else, or to accept a tampered package, is in scope. (The test-feed variable in [docs/releasing.md](docs/releasing.md) works only in test builds packed under another package id, never in SoundNation itself.)
- **Files you import are untrusted input.** Sound files and sound packs may come from strangers. A crash, code execution or file write outside the app's own folders caused by a crafted file is in scope. The app decodes sound files and pictures in a separate process that cannot change your files and, in the released program, cannot read your profile folder either. [docs/architecture.md](docs/architecture.md#files-from-strangers) says what it can still do. A way out of that process is in scope too.
- **Hotkeys.** SoundNation reads keyboard and mouse input to detect its hotkeys. A way to get other keystrokes out of it is in scope.

Out of scope:

- problems in VB-CABLE or other third-party drivers and apps (report them to their makers);
- problems in Windows itself;
- attacks that need an attacker who already has administrator rights or full control of your user account;
- the Windows SmartScreen warning on unsigned beta builds, which is expected until builds are signed.
