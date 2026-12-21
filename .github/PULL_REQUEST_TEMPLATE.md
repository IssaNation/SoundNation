## What changed and why

<!-- Describe the change and the reason for it. Link the issue it addresses, for example "Fixes #123". -->

## How it was tested

<!-- The commands you ran, the tests you added, and anything you checked by hand (Windows version, audio devices, virtual cable). -->

## Checklist

- [ ] I added or updated tests for this change, and `dotnet test SoundNation.slnx --filter "Category!=Hardware"` passes.
- [ ] `dotnet format SoundNation.slnx --verify-no-changes` passes.
- [ ] Every commit is signed off (`git commit -s`) under the [Developer Certificate of Origin](https://developercertificate.org/).
- [ ] The change adds no forbidden files: no voice models, engine binaries, copyrighted sound clips, secrets or build output ([CONTRIBUTING.md](https://github.com/IssaNation/SoundNation/blob/main/CONTRIBUTING.md#never-commit-these)).
- [ ] Code on audio threads follows the real-time rules, and any change to Windows audio state goes through the change journal ([docs/architecture.md](https://github.com/IssaNation/SoundNation/blob/main/docs/architecture.md)). Tick this if neither applies.
- [ ] I updated the documentation if behavior changed.
