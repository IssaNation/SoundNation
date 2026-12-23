# Test signals for the noise suppression

Each `.bin` file holds a sound and what RNNoise's own C code makes of it, for `RnNoiseTests`. `make.py` calculates the
sounds, so no recording of anybody is in them: a made-up voice, the noise of a fan with keys being pressed, both together, a
voice between silence, a clipped one and a very quiet one (at most -62 dBFS). SoundNation's contributors release the files
as CC0.

## Format

Little-endian. First a `float`, the scale of the input. Then for each frame of 10 ms:

| Type | Meaning |
|---|---|
| 480 × `int16` | the input; times the scale, 32768 is full scale |
| `float` | how likely it is that somebody speaks; 0 for a silent frame, which does not get to the network |
| 32 × `float` | the gain of each band as the network gives it (without meaning in a silent frame) |
| `float` | the highest absolute sample of the output |
| 480 × `int16` | the output; 32767 is that highest sample |

## Making them again

You need RNNoise at commit `70f1d256acd4b34a572f999a05c87bf00b67730d`, the weights
([the README of the model](../../../src/SoundNation.Audio/VoiceInput/Effects/Model/README.md) says where they are), Visual
Studio's C++ tools and Python 3. In a developer command prompt for x64, in a folder with RNNoise in `rnnoise`, the archive's
`src` in `model` and this folder's `reference.c`:

```bat
set OPTIONS=/O2 /fp:fast /arch:AVX2 /DDISABLE_DEBUG_FLOAT /D_USE_MATH_DEFINES /Irnnoise\include /Irnnoise\src /Imodel
cl /c %OPTIONS% /Dcompute_rnn=recorded_compute_rnn rnnoise\src\denoise.c
cl %OPTIONS% reference.c denoise.obj rnnoise\src\rnn.c rnnoise\src\pitch.c rnnoise\src\kiss_fft.c rnnoise\src\celt_lpc.c rnnoise\src\nnet.c rnnoise\src\nnet_default.c rnnoise\src\parse_lpcnet_weights.c rnnoise\src\rnnoise_tables.c model\rnnoise_data_little.c
python make.py reference.exe <folder for the .bin files>
```

Without `DISABLE_DEBUG_FLOAT` the C code quietly uses the weights as floating-point numbers instead of the whole ones.

The files here were made with MSVC 19.44 on an AMD Ryzen 9 9950X. Another compiler or processor gives slightly different
ones; the remarks of the test say why, and how much that is.
