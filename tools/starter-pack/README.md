# Starter sounds

`src/SoundNation.App/Assets/StarterSounds.snpack` holds the sounds that come with SoundNation. The user adds them with **Add starter sounds**.

`make.py` calculates every one of them from sine waves and noise. No recording and nobody else's work is in them.

**Licence:** the sounds and the pack are given to the public domain under [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/). Use them for anything, without asking and without naming anyone. The script itself is under SoundNation's licence, GPL-3.0-or-later.

To make the pack again, you need Python 3 with numpy and scipy, and ffmpeg:

```powershell
python tools/starter-pack/make.py src/SoundNation.App/Assets/StarterSounds.snpack
```

The same versions of the tools give the same file. Another version of ffmpeg or numpy may give files that sound the same but differ, so commit a new pack only when a sound has changed.
