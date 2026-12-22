# SoundNation.Audio

The audio engine and the device catalog. Windows only: WASAPI shared mode through NAudio.

## Engine at a glance

- Fixed format: 48 kHz, 32-bit float, stereo. Windows converts to and from each device's own
  format (`AutoConvertPcm`), so the engine never resamples sound clips.
- Two engine channels, `Microphone` and `Sounds`. Each has a level, a mute and two sends:
  **Me** (what you hear, your monitor) and **Others** (what people in a call hear, normally a
  virtual cable). Defaults: sounds go to both, the microphone goes to Others only.
- Two outputs. Each one is a separate WASAPI stream with its own device clock, its own audio
  thread (NAudio's `WasapiPlayer`, event driven, MMCSS "Pro Audio") and its own `OutputMixer`:
  voice pool, gains, peak limiter (-1 dBFS ceiling) and peak meter. The outputs share nothing
  that needs a lock.
- The microphone is one capture stream (`WasapiRecorder`) whose thread runs the voice bus and
  writes the voice into one ring buffer per output. Each output reads its ring at its own clock
  through a `DriftCorrector`: a small adaptive resampler that holds the ring at its target level (default
  50 ms) by varying the read rate by at most 0.5 %, which is inaudible.
- The device buffer size is explicit (`AudioEngineConfiguration.BufferDuration`, default 40 ms) and
  is what Windows is asked for; `OutputStatistics.BufferMilliseconds` shows what it granted. The
  defaults come from the measurements described in `AudioEngineConfiguration`.
- The engine opens exactly the devices in `AudioEngineConfiguration`. It never falls back to a default
  device and never touches device volume, mute or Windows' default devices.
- Starting, stopping and disposing take turns (one `SemaphoreSlim`, on the control side only). A
  stop or dispose that comes while a start is still opening devices waits for it and closes what it
  opened, and a start waits until a stop has closed everything. A cancelled stop still closes the
  devices and clears the meters; the token only stops the caller waiting.

## Devices that come and go

Me, others and the microphone each have an `EndpointController`: one async loop that opens the
device, notices when it goes away and opens it again. The three share nothing, so others plays on
while the headset is unplugged. A device problem never throws from `StartAsync`. It shows in the
device's `EndpointStatus` and in `EndpointStatusChanged`:

| State | Meaning |
|---|---|
| `Off` | Closed on purpose: nothing selected, or the engine or the voice source is off. |
| `Opening`, `Running` | As they say. |
| `Waiting` | The device is not there. It opens when Windows reports it again. |
| `Failed` | It is there but does not open. Tried again after 0.5, 1, 2, 5, 10 and then every 30 s, and whenever Windows reports a change. |
| `Blocked` | The engine refuses to open it until the selection changes (the feedback rule, or the wrong direction). |

- Changes are acted on once they have been quiet for 300 ms: plugging in a headset causes a burst.
- A driver call may take 5 seconds. Then it is abandoned (`Unresponsive`), and whatever it still
  returns or delivers is thrown away. Such a device is tried again only when Windows reports a
  change to it, or on `RetryEndpoint`: each attempt may cost a stuck thread.
- Every opening uses new stream, mixer and queue objects. A sound that played only on a lost
  device ends (`OutputLost`); one that also plays on the other output goes on there.

### The feedback rule

If the microphone were the recording end of the cable that others is played into, others would
hear themselves in a loop. So the engine refuses a microphone that belongs to the same Windows device
as the others output (`Blocked`, `FeedbackLoop`), and never connects such a pair, not even for a
moment while devices are being switched. **It is a heuristic:** it compares device names
(PKEY_DeviceInterface_FriendlyName), the only thing the two ends of a virtual cable have in common.
It can miss a loop made with two differently named devices, and it can hit a headset used both as
microphone and as others. `AllowMicrophoneFromOthersDevice` allows one such pair by its two IDs.

## Sounds

`PlaySound` starts a sound on every output that runs and that it is sent to, and returns a
`VoiceId` for pausing, resuming, restarting, stopping and changing its gain. 32 sounds play at once; one
more fades out the oldest. `GetVoices` lists them without allocating. `EventRaised` reports each
sound once when it has ended everywhere, with the reason, on a pool thread.

## The voice bus

`VoiceSource` chooses what others hear as your voice: the microphone, an external source such as a
voice changer, or nothing. An external source implements `IExternalVoiceTransport` and gets an
`IExternalVoiceLink` with two bounded queues of 10 ms mono blocks; the rules are on those two types.

- The microphone is the clock: one block is played for every 10 ms recorded. A source that delivers
  300 ms at a time therefore plays without gaps, as long as each batch is on time.
- Every mute, unmute, source change, reopened microphone, stall and `ResetVoiceBus` begins a new
  **session**. Everything from before it is dropped, wherever it is on its way, so that nothing said
  while muted, or before it, is heard after an unmute.
- When the source delivers nothing for 100 ms, the voice goes silent and `VoiceBusStalled` is
  raised. The unchanged microphone never takes its place.

## Real-time rules

The code that runs on an audio thread (`WasapiRenderDevice.Read`, `OutputStream` and `OutputMixer`
below it, `WasapiCaptureDevice.OnDataAvailable`, `MicrophoneStream` and `VoiceBus` below that) runs once per device period, about every 10 ms, at
"Pro Audio" priority. A stall there is an audible click for everyone in the call. So, on those
threads:

- **No allocation.** Every buffer, voice and queue slot is allocated when a device opens. A GC
  that has to suspend the audio thread is the most likely cause of a glitch in a .NET engine.
- **No locks.** No `lock`, `Monitor`, `Mutex`, `SemaphoreSlim` or `ConcurrentQueue`: the UI thread
  holding a lock would stall the audio thread.
- **No logging, no I/O, no `await`, no waiting** on anything except the device event NAudio waits on.
- **No exceptions on the normal path.** Bad input is rejected on the control side before it is sent.

How the control side talks to the audio threads without breaking those rules:

- **Sounds** are not started or stopped by messages. Each of the 48 voice slots of an output (32
  playing, the rest fading out) is a mailbox: the control side writes what it wants of the sound
  (play, pause, stop, a gain, a restart), and the audio thread reads the latest wish at its next
  block. It publishes the end the same way, and the slot is not used again before the control side
  has seen it. No request or end can be lost, and there is no queue that could be full.
- **Parameters** (levels, mutes, sends) are plain `volatile` floats in `MixerParameters`. The audio
  thread reads them once per block and ramps to them with `SmoothedGain`, so a change never clicks.
- **Fades** (5 ms in, 10 ms out) start, stop, pause and resume sounds for the same reason. A sound
  clip is immutable, so both outputs can play the same samples without copying them.
- **The voice** crosses from the capture thread to each output in a single-producer, single-consumer
  ring. The session number (`VoiceSession`) tells each output what in it is out of date.
- **Meters and counters** are written by their audio thread with `Volatile.Write` and read by
  anyone. `GetStatistics()` returns a struct snapshot and allocates nothing, so a UI can poll it.

`AudioThreadAllocatedBytes` in the statistics measures the first rule on the real device: it is the
memory allocated inside our callbacks after the first few, and must stay at zero. It covers our own
code only. NAudio's recorder grows a buffer on the capture thread when it first meets a larger silent
packet than before; that happens once or twice per opened microphone and is accepted. The unit
tests check the same for every audio-thread type without hardware.

## Glitch counters

`AudioEngineStatistics.GlitchCount` adds up the counters that mean an audible gap:

- output underruns: the device buffer had run empty when the device asked for more;
- gaps in an external voice source, after which it went on;
- microphone queue underruns (the queue ran dry) and resyncs (it had grown far past its target
  and was cut back);
- capture overruns (a queue was full, so microphone audio was dropped) and capture
  discontinuities (Windows flagged a packet with `AUDCLNT_BUFFERFLAGS_DATA_DISCONTINUITY`).

`MicrophoneStatistics.PositionJumps` counts packets whose device position advanced by well over
one packet. It is a diagnostic only, outside `GlitchCount`: Microsoft does not document the unit of
the position when Windows converts the format, so a microphone at another rate might advance it
by more than a packet every time. Positions flagged `AUDCLNT_BUFFERFLAGS_TIMESTAMP_ERROR` are not
compared. The Lab prints it, so real microphones can show whether it means anything.

**An outage is a state, not a glitch.** A headset that is unplugged, or a voice changer that stalls,
shows in `EndpointStatistics` (`Losses`, `Opens`, `Status`) and `VoiceBusStatistics.Stalls`. A queue
that ran dry counts as an underrun only when audio flows again in the same session, and the queue of
an output that has gone is no longer written. Counters go on across reopened devices.

Late callbacks, the minimum headroom, the longest callback interval and the write-to-endpoint
latency are diagnostics around them. The first few callbacks after a stream starts are not
counted: some devices take the whole first buffer at once.

## Not done yet

- Only 48 kHz clips are loaded (`WavReader`); there is no sample-rate conversion for files.
- Every device this was measured on runs at 48 kHz. Devices at other rates are converted by Windows and
  covered by a simulation of unequal clocks only, until `audio-soak --expect-mixed-rates` has been run.
