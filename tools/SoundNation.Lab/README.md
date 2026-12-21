# SoundNation Lab

A console tool for diagnostics and hardware checks. It ships with the repository, not with the
app. Run `SoundNation.Lab help` for the command list.

Build it like the app, ideally as Native AOT so the measurements match what users run:

```
dotnet publish tools/SoundNation.Lab -c Release -r win-x64
```

## Audio engine checks

`audio-check` and `audio-soak` run the real audio engine on devices you name. Neither has a
default device: every device it plays to or records from is on the command line, by ID (from
`SoundNation.Lab devices`), exact name, or a part of the name that matches only one device.
Every test tone is -30 dBFS or quieter.

Use devices nobody listens to. A good set-up on a machine with VB-Audio Virtual Cable and Steam:

- `--me "Steam Streaming Speakers"`: a silent virtual output stands in for your headphones.
- `--others "CABLE Input (VB-Audio Virtual Cable)"` with
  `--guard "CABLE Output (VB-Audio Virtual Cable)"`: what others hear goes into the cable, and the
  guard watches the far end (see below).
- `--mic "Microphone (Steam Streaming Microphone)"` with
  `--mic-feed "Speakers (Steam Streaming Microphone)"`: the Lab plays a 440 Hz tone into the virtual
  microphone, which then stands in for a real one. Never point `--mic` at your real microphone
  during a check.

### The guard

Audio sent into a virtual cable or virtual microphone reaches whoever records from it, and people
in a voice call would hear it. `--guard <recording device>` names a recording endpoint that must
stay free: the Lab lists its audio sessions (read-only, through IAudioSessionManager2) and refuses
to start if another program is recording from it (exit code 3). It checks again four times a second
while the test runs and, if a program starts recording, mutes both outputs at once and stops; in a
test here a recorder that started mid-run heard 260 ms of tone. The microphone fed by `--mic-feed`
is guarded automatically. `audio-sessions <recording device>` shows the same list on its own.

### audio-check

```
SoundNation.Lab audio-check --me <device> --others <device> [--mic <device|none>] [--mic-feed <device>]
    [--mic-feed-dbfs N] [--others-capture <recording device>] [--guard <recording device>]...
    [--buffer-ms N] [--mic-queue-ms N] [--seconds N]
```

A self-test of about ten seconds. It plays 1000 Hz to me and 750 Hz to others (and passes the fed
440 Hz microphone tone to others), records what reached each device, and checks, from one second
after the tones start (the start-up itself is covered by the engine's own counters):

- each tone arrives at -30 dBFS without a single gap or click (a sample-by-sample predictor; a
  tone on the wrong output shows up as a glitch too);
- the engine counted no glitch, the output and capture threads allocated nothing and run at raised
  (MMCSS) priority;
- the microphone tone arrives at the expected level: the feed level plus the microphone endpoint's
  own volume, which the Lab reads but never changes. The Steam microphone, for one, adds +30 dB by
  default, so feed it with `--mic-feed-dbfs -60`.

Then it times five short pulses from `PlaySound` to their first sample at each device. By default
the outputs are recorded by loopback; `--others-capture "CABLE Output"` records the far end of the
cable instead, which is what a call app would get (loopback times of VB-Cable include its internal
buffer and read about 100 ms later than the cable's output).

Exit codes: 0 all checks passed, 1 a check failed, 2 bad command line, 3 the guard refused or stopped.

### audio-soak

```
SoundNation.Lab audio-soak --minutes N --me <device> --others <device> --mic <device|none>
    [--mic-feed <device>] [--mic-feed-dbfs N] [--others-capture <recording device>]
    [--guard <recording device>]... [--buffer-ms N] [--mic-queue-ms N]
    [--verify] [--stress-cpu] [--stress-gc] [--interval-seconds N]
```

Runs the engine for N minutes with a quiet repeating test clip on both outputs (and the microphone
passed through, if given) and prints a line every 10 s, then a summary:

- `glitches`: the engine's glitch count (output underruns, microphone queue underruns and resyncs,
  capture overruns and discontinuities);
- per output: underruns, late callbacks, the longest gap between callbacks, the least headroom
  left in the device buffer, and the write-to-endpoint latency range;
- `mic q`: each output's microphone queue level range and the drift correction in ppm;
- `gc`: collections per generation in the interval and the longest pause seen;
- with `--verify`, the outputs are also recorded and checked for glitches as in `audio-check`
  (`heard glitches`), and a fed microphone is checked at its source.

`--stress-cpu` runs busy threads on half the logical processors and `--stress-gc` allocates 256 MB/s
and forces a full blocking collection every 2 s, both at below-normal priority; with either, a soak
is limited to 5 minutes. Ctrl+C ends a soak early with its summary. The exit code is 0 when nothing
glitched and 1 otherwise.

Example, a 10-minute soak at a 30 ms buffer:

```
SoundNation.Lab audio-soak --minutes 10 --buffer-ms 30 --verify
    --me "Steam Streaming Speakers" --others "CABLE Input (VB-Audio Virtual Cable)"
    --guard "CABLE Output (VB-Audio Virtual Cable)" --others-capture "CABLE Output (VB-Audio Virtual Cable)"
    --mic "Microphone (Steam Streaming Microphone)" --mic-feed "Speakers (Steam Streaming Microphone)" --mic-feed-dbfs -60
```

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
