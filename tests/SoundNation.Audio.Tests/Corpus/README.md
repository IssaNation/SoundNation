# Test sounds

Small sound files for the decoder tests, one per format and variant. `Supported` holds what
SoundNation reads, `Refused` what it must refuse with a clear message.

We made every file ourselves from synthetic sine tones: 0.25 s of silence, then

- mono: 1000 Hz at -6 dBFS;
- stereo: 1000 Hz on the left and 1500 Hz on the right, each at -6 dBFS;
- 5.1: 500 Hz front left, 700 Hz front right, 900 Hz center, 60 Hz LFE, 1100 Hz back left and
  1300 Hz back right, each at -14 dBFS;
- 4.0: 500 Hz front left, 700 Hz front right, 900 Hz center and 1100 Hz back center, each at -14 dBFS.

They last 1 s unless the table says otherwise. The tests make WAV files and damaged files themselves
while they run.

`./generate.sh <folder>` makes them again. With ffmpeg 9.0.2 (the Gyan full build for Windows) the
result is the same byte for byte; other versions encode slightly differently. The exact command of
each file is in the script.

To the extent possible under law, the SoundNation contributors have waived all copyright and related
rights to the sound files in this folder: they are released under
[CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/).

| File | Notes | Bytes | SHA-256 |
|---|---|---|---|
| `Supported/aac-22k-mono.m4a` | AAC; Windows corrects the format after the first block | 5677 | `908413c6b434cb658676897b34d62e4eeb2405575103917680d7435ad90f51a0` |
| `Supported/aac-44k.aac` | AAC without a container (ADTS) | 8133 | `c682f6e1defffd10c4666568e59c7e461ee75633e0426347f6c3abaafe1a72d0` |
| `Supported/aac-44k.m4a` | AAC | 8768 | `f9fc97854250b52d25060513a04c562dc4ec1c110e7622e9eb4127313cd9fd28` |
| `Supported/aac-48k-40.m4a` | AAC, 4.0 | 16478 | `d2210ee63ccfe18565d9fbeaa643cb6383dcbd3f97eda7f33f2fd360dc7f75fb` |
| `Supported/aac-48k-51.m4a` | AAC, 5.1 | 22503 | `7e52b8bf1f35759edcbfe239f640cf15719f3a00859ae1c80a39716d49317b12` |
| `Supported/alac-22k-mono.m4a` | ALAC, 0.5 s | 16875 | `bf068734a065471517e7e7397c1bb8da360b3398572ab85e2122c257165cf97c` |
| `Supported/flac-16bit-22k-mono.flac` | 0.5 s | 16991 | `e5fbefd072edb39e051571708e471f9c1c0814d547cd64bbdefc2abcaca7353b` |
| `Supported/flac-16bit-8k-51.flac` | 5.1, 0.5 s | 24236 | `6e61ff1b2b36cf838923fa4693736ed261b59b0dad86281bb3810746d383239f` |
| `Supported/flac-24bit-96k-mono.flac` | 0.5 s | 39800 | `308c5e71deda303e8eb08222afc9ebc559721b10e117fea06e45152eeaf58129` |
| `Supported/mp3-8k-mono.mp3` | MPEG-2.5 | 2540 | `180153f21dee47e1989be9445b9f691836b99ad57e94e21351c68fd5b4225b1f` |
| `Supported/mp3-cbr-44k.mp3` | constant bit rate | 8587 | `68c170243799b2a566550fe4657d993019c4bdbe03e7e64ebc10c7b052893f57` |
| `Supported/mp3-cover-art.mp3` | a picture in an ID3 tag before the sound | 8723 | `f8ead4fb561082523ba3566424424471f4c7986eb8854b8773ba701ac2d927df` |
| `Supported/mp3-vbr-44k.mp3` | variable bit rate | 6343 | `563ae19a49a607a8c82ec6a61d42e2b99e9a4e61c0226e96268b33087a5bb73e` |
| `Supported/opus-51.opus` | 5.1, mapping family 1 | 20445 | `81944b24895b07965b3d8a75dd5a687317cce79668a89e27f7c0c2bbdd96c924` |
| `Supported/opus-mono.opus` | - | 3442 | `905995d5ee7c4b156a54d0444fad1a0a70d09cd033ac092759daaef1d9bda103` |
| `Supported/opus-stereo.opus` | - | 7857 | `6d7103b902b291f29cf0c33047f7a040fff70daca5af3fc2036ce92823701991` |
| `Supported/vorbis-22k-mono.ogg` | - | 4384 | `d8557a85813ec7ac52a2d9afcd9c367ea39ff22576f8271f453501ed726681a2` |
| `Supported/vorbis-44k.ogg` | - | 6245 | `6b728efadfe98cd48e6b504995e9bbe90069d32254932afe062ced8950e26b39` |
| `Refused/aiff.aiff` | the first 4 KB | 4096 | `0da689628bc4c99622ea7549aebea47b1902312ec396b36b582fbe0cc69c0765` |
| `Refused/flac-in-ogg.oga` | the first 4 KB | 4096 | `1080ef15db77b4da749e1772cf11905bd16cfcc28b4bb6e927028b1d156020b5` |
| `Refused/vorbis-51.ogg` | 5.1, refused because NVorbis can turn more than two channels into noise | 13483 | `eb97bce67467ca921db045608bd798e0f8868724db46c02c8abed56b2ae34ae0` |
