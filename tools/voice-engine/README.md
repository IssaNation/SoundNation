# What the voice changer downloads

SoundNation fetches the engine of its voice changer in parts, each from where its makers publish it. `src/SoundNation.Core/VoiceChanging/Fetching` has two lists that the app is built with: `engine.json` with the parts of the engine, and `voices.json` with free voices. Each file on them has its address, its size and its SHA256. SoundNation refuses everything that differs.

`make.py` makes both lists. It needs Python 3.12 or later, a folder for about 4 GB of downloads, and nothing else:

```powershell
python tools/voice-engine/make.py lists D:\cache
```

**Before each release,** ask whether everything can still be had:

```powershell
python tools/voice-engine/make.py check
```

**To change a version,** change it at the top of `make.py`, make the lists again, and try the engine that comes of it with a real graphics card. The second command puts it together as SoundNation does; the third runs it as SoundNation does, with a voice of yours:

```powershell
python tools/voice-engine/make.py lists D:\cache
python tools/voice-engine/make.py engine D:\cache D:\engine
$env:SOUNDNATION_ENGINE = 'D:\engine'; $env:SOUNDNATION_VOICES = 'D:\voices'
dotnet test tests/SoundNation.App.Tests -c Release --filter "FullyQualifiedName~EngineCageHardwareTests"
```

Then raise the number at the end of the engine's `id` in `make.py`, so that a download that was begun with the old list is not finished with the new one.

**Where it all comes from**

| What | From | License |
|---|---|---|
| Python | python.org | PSF-2.0 |
| PyTorch and torchaudio, with NVIDIA's CUDA libraries in them | pytorch.org | BSD-3-Clause, BSD-2-Clause, and [NVIDIA's terms](https://docs.nvidia.com/cuda/eula/index.html) |
| Small Python packages | PyPI | each its own, as the list says |
| RVC and the weights it needs | RVC's repository on GitHub, and its page on Hugging Face | MIT. The license file beside the weights has a sentence above it that says they are for research only, and that whoever uses them or passes on what they make is responsible for it. The app says so before the download |
| Voices | [Nekochu/RVC-VCTK_Voice-sample](https://huggingface.co/Nekochu/RVC-VCTK_Voice-sample) on Hugging Face, made from the [CSTR VCTK Corpus](https://doi.org/10.7488/ds/2645) | Apache-2.0, and CC BY 4.0 for the recordings |

The packages have the versions of RVC's own package for Windows, 2.3.260718. The files of RVC and the weights are the same as in there, byte for byte. Only PyTorch differs: it is the same version, but built for CUDA 12.8 instead of 11.8, so that one engine is enough for the GTX 10 series and everything after it.

None of these files is in this repository, and none may be added to it.
