# The weights of the noise suppression

`rnnoise-little.bin` holds the weights of the "little" model of [RNNoise](https://github.com/xiph/rnnoise) 0.2, for
`RnNoiseNetwork.cs`. The RNNoise authors trained it and publish it under the licence of RNNoise (BSD-3-Clause), which is in
`THIRD-PARTY-NOTICES.txt`.

| | SHA-256 |
|---|---|
| Source: `src/rnnoise_data_little.c` in [`rnnoise_data-0a8755f8….tar.gz`](https://media.xiph.org/rnnoise/models/rnnoise_data-0a8755f8e2d834eff6a54714ecc7d75f9932e845df35f8b59bc52a7cfe6e8b37.tar.gz) | `0a8755f8e2d834eff6a54714ecc7d75f9932e845df35f8b59bc52a7cfe6e8b37` (the archive) |
| Result: `rnnoise-little.bin`, 1,473,956 bytes | `ca51224fd4dea8e287ad3cfdd7e32e51a5fe4611d889d273a940ddce0fd956dc` |

RNNoise's commit `70f1d256acd4b34a572f999a05c87bf00b67730d` names this archive in its file `model_version`.

To make the file again, download the archive (59 MB) and run:

```powershell
.\build\convert-rnnoise-weights.ps1 -Archive <path of the archive>
```

The script checks the archive's hash and prints that of the result, which is the same byte for byte each time.

## Format

There is no header: the arrays of the C file follow each other in the order of the list in the script, which is the order in
which `RnNoiseWeights.cs` reads them. Numbers are little-endian. `float` stays as it is, `opus_int8` is one byte, and the
indices are 16 bits wide instead of 32.

Left out are the arrays that the C code does not use when it runs with whole numbers and AVX2: the weights as floating-point
numbers (`..._weights_float`) of the layers that have whole ones, and the `..._bias` of these layers, which use `..._subias`.
Added is an index for the second layer, so that it has the same format as the recurrent layers.
