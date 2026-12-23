# SoundNation Lab

A console tool for diagnostics and hardware checks. It ships with the repository, not with the
app. Run `SoundNation.Lab help` for the command list.

Build it like the app, ideally as Native AOT so the measurements match what users run:

```
dotnet publish tools/SoundNation.Lab -c Release -r win-x64
```

`devices` lists the active audio endpoints. Endpoints with the same `device:` line belong together,
such as the two ends of a virtual cable; the engine refuses to use such a pair as others and microphone.

## Sound files

`decoders` lists the audio decoders Windows has, and whether MP3, AAC, ALAC and FLAC files can be read.

```
SoundNation.Lab import <file or folder>... [--write-wav <folder>] [--worker <SoundNation.exe>] [--json]
```

decodes files as the app does and prints for each one its format, length, loudness, true peak,
playback gain, warnings and the time it took. In a folder, and the folders in it, it takes the files
with an extension SoundNation advertises; a file you name is always tried. `--write-wav` saves what
was decoded as 32-bit float WAV files, to listen to or compare. `--worker` has the given SoundNation
program decode in a process of its own, as the app does, and also prints the most memory that process
used. It takes a new process for each file, so the times include its start. `--json` prints JSON
instead. The exit code is 1 when a file could not be decoded, or when the process only started so
that it can read the files of the user. Neither command opens an audio device.

### Voice effects

```
SoundNation.Lab voice-effects --in <file> --out <file.wav> [--preset <id>]
```

sends a sound file through the app's own voice effects, 10 ms at a time as a microphone gives them, and writes what others
would hear: 48 kHz, 32-bit float, the same on both sides, as long as the file and in time with it. The preset is `clear` unless
you name another one: `noisy-room`, `broadcast`, `quiet-microphone` or `noise-suppression`. It prints how long the effects took per
packet (the mean, what 99 of 100 kept to, and the longest) and the memory they allocated, which has to be 0. Measure with a
native build, because otherwise the first packets include compiling. It opens no audio device, and overwrites the file
you name with `--out`.

Exit codes: 0 done, 1 the file could not be read or written, or something was allocated, 2 bad command line.

### Voice changer

```
SoundNation.Lab voice-changer --yes-open-engine --in <file> --out <file.wav> --engine <folder> --voice <file.pth> [--index <file.index>]
                [--pitch -24..24] [--formant -12..12] [--index-rate 0..1] [--volume-rate 0..1]
                [--piece 5..50] [--allowance 1..50] [--times N]
```

speaks a recording through the voice changer at the speed of real time, as a microphone would, and writes what others would
hear. `--engine` is the folder of an RVC engine for Windows with its own Python in `runtime`. The engine runs in a container
that can read only what is opened to it, so the folder gets one more permission. That takes some seconds, is taken back at the end,
and is not done without `--yes-open-engine`. If the Lab is killed, the permission stays until the next run. It needs the
graphics card, so do not measure beside a game unless that is what you want to know. `--piece` is how much is changed at once and
`--allowance` how long that may take, both in steps of 10 ms: a shorter piece means less delay and more work. `--times` says the
recording several times in a row.

It prints how long the start took, how long the engine and the whole way there and back took per piece, the delay, what the voice
bus counted, and the most memory the process used. It opens no audio device, and overwrites the file you name with `--out`.

Exit codes: 0 done without a gap, 1 it failed or there was a gap, 2 bad command line, 3 `--yes-open-engine` is missing, nothing was done.

### Sound libraries

```
SoundNation.Lab library import <file or folder>... --library <folder> [--board <name>]
SoundNation.Lab library list --library <folder>
SoundNation.Lab library load --library <folder> [--budget-mb N]
SoundNation.Lab library relink <folder> --library <folder>
```

These run the app's sound library on a folder you name. There is no default, and your own library is
refused.

- `import` copies files into the library, creating it if needed, and optionally puts them on a board.
  It prints each file that was not added, warnings, and the time. The exit code is 1 if a file failed.
- `list` prints the sounds with their ID, whether their file is there, format, length and playback
  gain, and the boards.
- `load` decodes the sounds into memory as the app does at its start, up to the budget (1024 MB by
  default). It prints the decode time of all threads together, the total time, the bytes loaded, and
  the private bytes of the process before and after. Sounds that did not fit are listed as `NoRoom`,
  which is not a failure.
- `relink` looks in a folder for the files of missing and damaged sounds, whatever their names are
  now, and copies them back. The exit code is 1 if some are still missing.

None of them opens an audio device.

## Audio engine checks

`audio-check` and `audio-soak` run the real audio engine on devices you name. Neither has a
default device: every device it plays to or records from is on the command line, by ID (from
`SoundNation.Lab devices`), exact name, or a part of the name that matches only one device.
Every test tone is -30 dBFS or quieter.

Both print each device's changes as they happen, with the time and the device's own sample rate, and
at the end how often it was opened and lost. The engine itself goes on without a device that does not open; the Lab needs all
of them and stops (exit code 1).

Me and others must be different devices: the engine keeps me closed on the device that others hear.

Use devices nobody listens to. A good set-up on a machine with VB-Audio Virtual Cable and Steam:

- `--me "Steam Streaming Speakers"`: a silent virtual output stands in for your headphones.
- `--others "CABLE Input (VB-Audio Virtual Cable)"`: what others hear goes into the cable, and the
  guard watches its far end, "CABLE Output" (see below).
- `--mic "Microphone (Steam Streaming Microphone)"` with
  `--mic-feed "Speakers (Steam Streaming Microphone)"`: the Lab plays a 440 Hz tone into the virtual
  microphone, which then stands in for a real one. A microphone without `--mic-feed` is muted in
  the mix before the engine starts, so its sound goes nowhere; only its queues are measured.

### The guard

Audio sent into a virtual cable or virtual microphone reaches whoever records from it, and people
in a voice call would hear it. So the Lab guards every recording endpoint that receives what it
plays: it lists the endpoint's audio sessions (read-only, through IAudioSessionManager2) and
refuses to start if another program is recording from it (exit code 3). It guards:

- `--others-capture`, the far end of the others output;
- every active recording endpoint of the same device as `--others`, that is with the same device
  name (PKEY_DeviceInterface_FriendlyName). "CABLE Input" and "CABLE Output" are both
  "VB-Audio Virtual Cable", and the two ends of the Steam microphone are both "Steam Streaming
  Microphone", so the far end of a cable is found without being named;
- the microphone fed by `--mic-feed`;
- each `--guard <recording device>`, for anything else.

`Describe` prints each guarded endpoint, why it is guarded and who records from it. If nothing is
guarded, for example because `--others` is a plain playback device, the Lab refuses to play unless
`--unguarded` confirms that nothing can record it. `--me` is not guarded: use a device nobody
records.

The watch starts before the tone feed and the engine, and checks again four times a second while
the test runs. If a program starts recording, the Lab mutes both outputs at once and stops; if a
check fails for any reason, it stops too. In a test here a recorder that started mid-run heard
260 ms of tone. `audio-sessions <recording device>` shows the same list on its own.

### audio-check

```
SoundNation.Lab audio-check --me <device> --others <device> [--mic <device|none>] [--mic-feed <device>]
    [--mic-feed-dbfs N] [--others-capture <recording device>] [--guard <recording device>]...
    [--unguarded] [--buffer-ms N] [--mic-queue-ms N] [--seconds N] [--library <folder>]
```

A self-test of about ten seconds. It plays 1030 Hz to me and 770 Hz to others (and passes the fed
440 Hz microphone tone to others), records what reached each device, and checks, from one second
after the tones start (the start-up itself is covered by the engine's own counters):

- each tone arrives at -30 dBFS without a single gap or click (a sample-by-sample predictor; a
  tone on the wrong output shows up as a glitch too);
- the engine counted no glitch, the output and capture threads allocated nothing and run at raised
  (MMCSS) priority;
- the microphone tone arrives at the expected level: the feed level plus the microphone endpoint's
  own volume, which the Lab reads but never changes. The Steam microphone, for one, adds +30 dB by
  default, so feed it with `--mic-feed-dbfs -60`. A microphone without `--mic-feed` is muted from
  the start; its queues are checked, its sound is not.

While the others tone goes on and is still checked, it then

- pauses the me tone, which must be silent, and resumes it, which must arrive whole;
- closes and reopens the me device, which must play whole afterwards. The tone at others must not
  have a single gap, and the engine must not count a glitch.

After that it offers the others device's own recording end ("CABLE Output" for "CABLE Input") as the
microphone. The engine must refuse it, and then open the real one again. This is left out when others has
no recording end.

Finally it times five short pulses from `PlaySound` to their first sample at each device. By default
the outputs are recorded by loopback; `--others-capture "CABLE Output"` records the far end of the
cable instead (and guards it), which is what a call app would get (loopback times of VB-Cable include its internal
buffer and read about 100 ms later than the cable's output). The device's own loopback is then recorded
too. A gap made by the engine is in both recordings; one that is in only one of them is the cable's own.
VB-Cable drops a little now and then: in 16 checks here, 3 had a gap at the far end only and one a gap in
the loopback only. A gap at the far end fails the check either way, on its own line. Loopback records every program's
sound on the device, so run `audio-check` on devices nothing else plays to.

With `--library`, it ends with files. It imports a 1 kHz tone per format into the library in that folder
(created if needed, never your own): AAC, ALAC, FLAC, MP3, Opus and Vorbis files of the decoder tests, which are built into
the Lab, and a WAV file it writes. It sets their volume so that they play at -30 dBFS, and plays each one through the library,
the cache and the engine to both outputs. Each must arrive within 1 dB of the level its gain gives, without a gap or
click, and at its full length (to 2 ms, the fade the engine puts on the end of a clip). As above, a fault that is only at the far end is
the cable's and has its own line.

Exit codes: 0 all checks passed, 1 a check failed, 2 bad command line, 3 the guard refused or stopped.

### audio-soak

```
SoundNation.Lab audio-soak --minutes N --me <device> --others <device> --mic <device|none>
    [--mic-feed <device>] [--mic-feed-dbfs N] [--pass-mic] [--others-capture <recording device>]
    [--guard <recording device>]... [--unguarded] [--buffer-ms N] [--mic-queue-ms N]
    [--verify] [--expect-reconnect] [--expect-mixed-rates] [--stress-cpu] [--stress-gc] [--interval-seconds N]
    [--library <folder>]
```

Runs the engine for N minutes with a quiet repeating test clip on both outputs and prints a line
every 10 s, then a summary. A microphone fed by `--mic-feed` is passed through to others. A
microphone without it, such as your real one, is opened and its queues measured, but it is muted
in the mix before the engine starts, so your voice never goes into the cable. `--pass-mic` passes
it through live instead; it cannot be combined with `--verify`, whose checks need known signals.

- `glitches`: the engine's glitch count (output underruns, microphone queue underruns and resyncs,
  capture overruns and discontinuities);
- per output: underruns, late callbacks, the longest gap between callbacks, the least headroom
  left in the device buffer, and the write-to-endpoint latency range;
- `mic q`: each output's microphone queue level range and the drift correction in ppm, then the
  capture overruns (`ovr`), the gaps Windows flagged (`disc`) and the device-position jumps
  (`jumps`). Jumps are a diagnostic only, not counted as glitches: they may be gaps Windows did not
  flag, or only a microphone that counts its position at its own rate;
- `gc`: collections per generation in the interval and the longest pause seen;
- with `--verify`, the outputs are also recorded and checked for glitches as in `audio-check`
  (`heard glitches`), and a fed microphone is checked at its source. With `--others-capture`, the Lab also
  records what Windows sends into the cable (`sent to it`): a glitch that is in only one of the two
  recordings is the cable's own. At the far end it fails the soak all the same. The me side records only the
  Lab's own sound (Windows' process loopback, Windows 10 version 2004 or later), so a game or a
  call playing to the same headset is not counted. That recording holds everything the Lab plays,
  on both outputs, so it is checked for both tones, and a gap in the others output is heard at me
  too. With `--mic-feed` it would hold three tones, more than the check can follow, so me is then
  recorded by loopback of the me device, as in `audio-check`, which hears every program on it.

The summary also has the private bytes, threads and handles of the Lab at the start and at the end. After the cache
was reloaded (see below) the private bytes can be far higher: the memory of the dropped sounds is freed only
when .NET next collects its large objects, which can be minutes later.

With `--library`, the soak also plays the sounds of that library, made with `library import`. They come in random
order from a fixed seed, up to 12 at once, on one or both outputs; some repeat, some are stopped, some are paused
and resumed, and none plays for longer than 15 s. After 5 minutes, and then every 10, the cache is emptied and loaded again,
because loading allocates large pieces of memory; use a library with some sounds of several minutes to make them large.

The library's sounds are played very quietly, together at or below -72 dBFS, under the test tones. The outputs get no louder, and
`--verify` can go on checking the tones: a gap in the mix is a gap in the tones as well. You will not hear the sounds. The soak
fails if a sound could not be played, or if a voice had not ended a few seconds after everything was stopped.

A device that goes away during the soak is an outage: it is listed after the summary, with how long it
was away and how soon it ran again. It is not a glitch, but it fails the soak. With
`--expect-reconnect` it does not, if the device runs again within 10 s of coming back; the me side is
then not checked by `--verify`, because its tone is interrupted. Unplug and replug a device by hand
to test it.

`--expect-mixed-rates` fails the soak at the start if every device runs at 48 kHz, so that a run
meant to test other sample rates cannot pass without one.

`--stress-cpu` runs busy threads on half the logical processors and `--stress-gc` allocates 256 MB/s
and forces a full blocking collection every 2 s, both at below-normal priority; with either, a soak
is limited to 5 minutes. Ctrl+C ends a soak early with its summary. The exit code is 0 when nothing
glitched, no outage counted as failed and the library's sounds passed, and 1 otherwise.

`--buffer-ms` (10 to 500, default 40) and `--mic-queue-ms` (25 to 200, default 50) set the
engine's sizes in both commands. The microphone queue must be longer than the output's device
period plus one microphone packet: 25 ms is enough against a device that asks every 10 ms, one
that asks every 20 ms needs about 40 ms.

Example, a 10-minute soak at a 30 ms buffer:

```
SoundNation.Lab audio-soak --minutes 10 --buffer-ms 30 --verify
    --me "Steam Streaming Speakers" --others "CABLE Input (VB-Audio Virtual Cable)"
    --others-capture "CABLE Output (VB-Audio Virtual Cable)"
    --mic "Microphone (Steam Streaming Microphone)" --mic-feed "Speakers (Steam Streaming Microphone)" --mic-feed-dbfs -60
```

### cable-test

```
SoundNation.Lab cable-test --others <device> [--end <recording device>] [--guard <recording device>]...
```

The test the app offers in its setup and on the Devices page (`CableRouteTest`): a tone of one second at -30 dBFS
to others only, and whether it arrives at the other end. It takes about three seconds, opens no microphone and
plays nothing at me. Without `--end` it records only from the one recording end of a known virtual cable; for any
other device, such as a headset, it opens nothing and says `OtherEndNotFound`. `--end` stands for the user's own
choice, so never name a real microphone there.

It guards the recording ends of the same device, `--end` and each `--guard`, as above. It takes no `--unguarded`.

| Command | Expected |
|---|---|
| `cable-test --others "CABLE Input (VB-Audio Virtual Cable)"` | `Heard`, exit code 0 |
| `cable-test --others "CABLE Input (VB-Audio Virtual Cable)" --end "Microphone (Steam Streaming Microphone)"` | `Silent`, exit code 1: the wrong end |
| `cable-test --others "Speakers (Steam Streaming Microphone)"` | `OtherEndNotFound`, exit code 1: looks like a headset, nothing is opened |

Exit codes: 0 heard, 1 any other result, 2 bad command line, 3 the guard refused or stopped.

## Mixer checks

```
SoundNation.Lab mixer list
SoundNation.Lab mixer try --device <playback device>
```

`mixer list` prints the programs that have sound, as the app's mixer sees them: the device, the program, the channel it is
sorted into, its volume and whether it plays. It only reads.

`mixer try` checks the mixer's own code in Windows. It starts a copy of the Lab named `SoundNation.Lab.MixerHelper.exe`, which
plays digital silence on the device you name, and changes only the processes it started itself. It checks levels, a
change by somebody else, an app that ends and starts again, two processes of one app, restoring, quitting, SoundNation
being killed at rest and while a fader moves, and uninstalling after that. At the end the helper's volume is back at
100 %, because Windows remembers it.

If the PC has the two silent devices that Steam installs, "Steam Streaming Speakers" and "Steam Streaming Microphone", it also
checks the device of an app on the same helper: choosing it, a stream that moves while it plays, an app that does not follow,
a restart, a change by somebody else, restoring at once and later, SoundNation being killed while it changes the device, and
uninstalling. The kills count only if Windows really took another device before at least one of them. It compares what
Windows has stored for every other program before and after. The helper plays only on these two. It takes about four minutes in all, because it waits for what Windows remembers.

Exit codes: 0 all checks passed, 1 a check failed, 2 bad command line.

## Output checks

```
SoundNation.Lab output show
SoundNation.Lab output try --device <playback device> --yes-move-all-sound
```

`output show` prints the devices Windows plays to by default. It only reads.

`output try` checks that SoundNation can switch the default device in this version of Windows, which nothing but a real
switch can show. **The sound of every program on this PC moves to the device you name for two seconds**, and the device for
calls too if it is the same as the default one. So never run it during a call or while others listen, and name a device on
which sound is harmless. It then puts everything back, also after Ctrl+C or when its window is closed, but not if its
process is killed: the devices it started with are printed first. If somebody else changes one of the defaults during the
two seconds, it leaves that one alone and says so. It refuses while `SOUNDNATION_MIXER_ONLY` is set, if the device is a
virtual cable or anything else whose sound comes out of a microphone, if it is the default already, and if Windows has
different devices for multimedia and console.

Exit codes: 0 all of it was switched and is back, as read from Windows, 1 anything else happened, 2 bad command line or
no such device connected, 3 refused, nothing was changed.

## Hotkey checks

`SoundNation.Lab hotkeys`: prints every key and mouse-button event the global hotkey listener
sees (stable name, layout name, scan code, virtual key, down/up, device), sample hotkeys firing
(F13, Ctrl+Alt+F9, Numpad5, Pause, RightCtrl, Ctrl+Alt+F10 reserved, Mouse3–5), and the window in
front with its elevation, until Ctrl+C. Output goes to this console only; nothing is stored. Raw
Input cannot tell typed from injected input, so every line says "injected: unknown". Mouse
movement is not shown.

Only chords on F1–F24, the keypad keys other than Enter, Pause and the media and volume keys can
be reserved; Windows reports any other key's press only by a virtual key it shares with another
key or that changes with the layout. A press of a reserved chord comes from Windows' hotkey
message, so it is printed as `(reserved: ...)` and counts as a new press every time.
