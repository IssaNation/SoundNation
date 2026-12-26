# SoundNation.Audio

The audio engine, the device catalog, the decoding of sound files, and the import, memory cache and playing of the sound library. Windows only: WASAPI shared mode through NAudio.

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
  device and never touches device volume, mute or Windows' default devices. Only `WindowsOutput`, which is
  not part of the engine, changes the default device, when the user switches.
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
| `Blocked` | The engine refuses to open it until the selection changes (the feedback rule, me on the others device, or the wrong direction). |

- Changes are acted on once they have been quiet for 300 ms: plugging in a headset causes a burst.
- A driver call may take 5 seconds. Then it is abandoned (`Unresponsive`), and whatever it still
  returns or delivers is thrown away. Such a device is tried again only when Windows reports a
  change to it, on `RetryEndpoint`, or when it is selected again: each attempt may cost a stuck thread.
  A change to another device leaves it alone.
- Me stays closed on the device that others hear (`Blocked`, `SameAsOthers`): whatever goes to me alone,
  the microphone included, would reach the call. Others wins, and me stops carrying the voice the moment
  others is set to its device. Only the two IDs are compared: two endpoints of one device are allowed.
- Only the microphone that is selected now feeds the voice. Another selection takes the old one off the
  voice bus at once, however long its driver needs to close it.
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

Others hear the voice only while both devices are the ones selected now and have been checked with
their current names. A change that Windows reports to either one closes that path at once and is checked at
once, so a harmless one costs others less than a tenth of a second. The microphone itself stays open meanwhile;
the 300 ms for a burst of changes apply only to opening and closing. The pair is also checked again when the
others output opens.

If Windows cannot describe one of the two devices, or does not answer, nothing says that they are separate. Then
others hear no voice, and the microphone's status says so: `Running` with the problem `FeedbackUnchecked`. The
check is made again after 0.5, 1, 2, 5, 10 and then every 30 s; one that got no answer within five seconds may
have cost a thread, and is made again only on a change, on `RetryEndpoint`, when others opens, or once the late
answer comes. A new others output only needs a new check: it does not open a microphone again whose driver hung.

## Sounds

`PlaySound` starts a sound on every output that runs and that it is sent to, and returns a
`VoiceId` for pausing, resuming, restarting, stopping and changing its gain. 32 sounds play at once; one
more fades out the oldest. `GetVoices` lists them without allocating. `EventRaised` reports each
sound once when it has ended everywhere, with the reason, on a pool thread.

`PlayOptions.Trim` plays a part of the clip, with a fade in and a fade out at its ends. The control side works it out in whole frames
inside the clip (`ClipPart`) before a voice gets it. The voice counts its position from the start of the part, so
positions, lengths, restarts and repeats are those of the part. The fades follow from the position, in straight lines, and a stop, pause or
restart during one multiplies with it. A part that is not in the clip at all plays the whole clip.

## Who hears the voice, and how old it may be

The others output decides at the moment it renders, from two things only: whether it is open to the voice
now, and when each frame was recorded. Every frame carries its capture time through the ring to the
output, so it does not matter which thread, device or driver was held up on the way, or whether the PC slept.

- **Closed** means that the microphone's level, its send or its mute makes the gain 0. A closed output takes
  nothing from the queue, not even for a fade: it fades out the last frame that it played. It looks at the
  settings again after it has read the queue. When it opens again, it plays only what was recorded since. Me
  follows the same rule, so turning on your own voice takes until the queue has filled with new audio.
- **Too old** means older than the queue's target (50 ms by default) plus 400 ms, the declared delay of an
  external source, and the 20 ms that noise suppression holds the voice back. Everything up to such a frame is dropped, the frames kept for interpolation included, and the
  queue fills again. That counts as a resync. The 400 ms are what ordinary running can need: 250 ms
  for the slowest wireless microphones, 100 ms for a thread or device that is held up, and the rest for packets.
- **Without a capture time** (Windows flags it, or it is more than 300 ms old or 50 ms ahead), a packet follows on from
  the one before it, for up to a second after the last good time. Beyond that the bus assumes the
  oldest time possible, 250 ms before the packet's arrival. The packets follow on from each other, so after a short pause the ones
  that waited are known to be older. After more than 120 ms, all that can have waited is dropped: 350 ms with the
  default buffers. `VoiceBusStatistics.LatencyMilliseconds` includes the assumed 250 ms.

What the rules cannot do:

- What has been handed to Windows, up to the device buffer, cannot be taken back. The same goes for the block
  that an output is making while a mute arrives. It holds what was said before the mute.
- The capture time is the driver's word. If a wireless microphone does not count the time its radio takes, up to
  about a quarter of a second from right before an unmute can be heard after it. Dropping that much after every
  unmute would cut off the first word for everybody, so the engine does not.
- For packets without a time, the age is an estimate and can be off by a few milliseconds at the limit.
- The voice effects keep to the same times. So what a wireless microphone passes off as recorded after an unmute goes
  through them like the rest.
- A sound for me alone can be heard on the device of others if that device was mine until a moment ago and Windows is
  slow to close it.

## The voice bus

`VoiceSource` chooses what others hear as your voice: the microphone, an external source such as a
voice changer, or nothing. An external source implements `IExternalVoiceTransport` and gets an
`IExternalVoiceLink` with two bounded queues of 10 ms mono blocks; the rules are on those two types. Its
code never runs on an audio thread, on a caller's thread or under a lock. What it declares is read once per use, and if that
fails, hangs or cannot work, the source counts as failed (`VoiceBusStatistics.Health` and `HealthDetail`).

- The settings choose nothing until the user turned the microphone on. "Nothing" closes the microphone; a mute
  keeps it open. A `SetVoiceSource` wins over a `ConfigureAsync` called before it, also over one that still waits.
- The microphone is the clock: one block is played for every 10 ms recorded. A block of an external source is played
  exactly as long after it was recorded as the source declared (`Delay`). So one that delivers 300 ms at a time, or takes
  now longer and now shorter, plays without gaps, as long as each block is there by then.
- Every mute, unmute, source change, reopened microphone, stall and `ResetVoiceBus` begins a new
  **session**, and so does turning all voice effects or noise suppression on or off, connecting others, or turning the microphone's level or its send to others
  up from zero. Everything from before it is dropped, wherever it is on its way, so that nothing said
  while muted, or before it, is heard after an unmute.
- Each start of a source gets a new link, and a link serves only the capture threads it was made for. A thread that
  had to be given up can wake up at any time, and then finds no link it may use.
- What the microphone recorded before a session is told by the time Windows gives each packet, for as long as the session
  lasts: the times jitter, so a later packet can begin before an earlier one ended. A packet
  without a usable time is dropped until one with a time has shown that the old ones are through. With a
  driver that never gives a time, as much audio is dropped as the driver and the device buffer can
  hold: with the default buffers, the first 350 ms after an unmute.
- A source answers within the delay it declared. When its answer is clearly older, because it was
  stuck or slow to start, a new session begins, so that it never plays what was said long ago. After
  the declared delay plus two seconds without an answer in time, `VoiceBusNotResponding` is raised.
- When the source delivers nothing for 100 ms, the voice goes silent and `VoiceBusStalled` is
  raised. The unchanged microphone never takes its place.

### Voice effects

`SetVoiceEffects` sets what is done to the voice on its way (`VoiceChain`), in this order: gain, low cut, noise suppression and
gate clean it, and equalizer, compressor and a limiter (-3 dBFS) shape it. An external source gets the cleaned voice, and what
it gives back is shaped. The level, the mute and the sends of the microphone come after all of it.

- A session runs in one of three ways. With every effect off, the voice stays **untouched**: the same samples, stereo, no delay.
  With effects it is mono, the average of both sides. Without noise suppression that costs no delay. With it, the
  voice comes 20 ms later, and up to 10 ms more pass until a frame of 480 samples is full.
- Going from one way to another begins a new session. That interrupts the voice for about a tenth of a second, and for longer
  with a driver that gives no times. Every other change glides within one block of up to 10 ms. A gate that is turned on or up
  begins closed: what is too quiet to open it could otherwise keep it open for good.
- **The effects remember nothing across a session.** Filters, levels and noise suppression hold on to what was said, so every new
  session makes them as good as new. What comes out after an unmute is, sample for sample, what new effects
  make of the same input. They also begin anew when the times of two packets are more than 20 ms apart, as after lost audio or
  sleep. Each frame keeps its own capture time on the way through, so the outputs still drop what is too old or was said while closed.
- `MicrophoneStatistics.MaxEffectsMilliseconds` is the longest that one packet took with effects, up to the outputs' queues.
  `Meters.Gate` shows the level that the gate compares with its threshold: the voice after noise suppression, averaged over 5 ms.
  With the gate off, but another effect on, it shows it too, so a threshold can be chosen first.

The Lab's `voice-effects` runs the same effects over a file.

### The voice changer

`VoiceChanger` is an external source that gives the voice to another process and gets it back changed (`VoiceChanging`). The
process is `voice_helper.py` in the Python of the RVC engine. The app does not use it yet; the Lab's `voice-changer` does.

- `Use` starts the process if there is none, and gives it a voice (`ChangedVoice`) or other settings for the one it has. `Status`
  says how far it is, or what went wrong. Use it as the voice source only when it is `Ready`.
- It collects 10 ms blocks into a piece (`VoiceChangerTiming`, 250 ms by default) and keeps their headers. The process gets the
  samples with a number, and answers with as many samples. An answer with another number or length ends the process.
- Each other voice begins a new session of the voice bus, and so does the moment when it is ready. So nothing is heard any more of
  what the voice before said last, nor of what was said while the new one was loaded. Other settings change without a pause.
- A piece begins anew after a new session and after anything that is missing between two blocks. Then the process forgets all
  it heard before. No piece ever holds blocks of two sessions.
- At most two pieces are on their way. If the process is slower than that, whole pieces are left out (`PiecesLeftOut`), so it
  never falls behind for good.
- The declared delay is a piece and an allowance for the computing (100 ms by default). What comes out is 150 to 160 ms older
  still, because the engine holds that back for its crossfade.
- One thread counts how long an answer takes: 120 s for the start, 60 s for a voice, 3 s for a piece. After that it ends the
  process. The time a PC sleeps does not count.
- The two pipes carry a kind, a length and the content (`VoiceHelperProtocol`). The process runs in a container without a
  network that can read only the engine, and gets the files of a voice as open handles, never their names.

The tests use a stand-in for the process. Those of the Python file itself are in `tests/SoundNation.VoiceHelper.Tests`, and need no
engine; with the engine's Python they also compare its readers with those of torch and faiss.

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

A collection still happens now and then, and it stops the audio threads too. It lasts until **every** .NET
thread of the program has reached a safe point, and a thread that gets no processor time does not reach
one. With all processors busy and the program at normal priority, that took up to 4.3 seconds; at "above
normal" it took at most 12 ms. So a program that uses this engine should raise its priority at the start:
the app and the Lab call `ProcessPriority.Raise()`.

How the control side talks to the audio threads without breaking those rules:

- **Sounds** are not started or stopped by messages. Each of the 48 voice slots of an output (32
  playing, the rest fading out) is a mailbox: the control side writes what it wants of the sound
  (play, pause, stop, a gain, a restart), and the audio thread reads the latest wish at its next
  block. It publishes the end the same way, and the slot is not used again before the control side
  has seen it. No request or end can be lost, and there is no queue that could be full.
- **Parameters** (levels, mutes, sends) are one immutable object per channel in `MixerParameters`, replaced as a
  whole, so an audio thread never sees half a change. It ramps to a new gain with `SmoothedGain`, so a
  change never clicks.
- **Fades** (5 ms in, 10 ms out) start, stop, pause and resume sounds for the same reason. A sound
  clip is immutable, so both outputs can play the same samples without copying them.
- **The voice** crosses from the capture thread to each output in a single-producer, single-consumer
  ring. The session number (`VoiceSession`) and each frame's capture time tell each output what in it is out of date.
- **Meters and counters** are written by their audio thread with `Volatile.Write` and read by
  anyone. `GetStatistics()` returns a struct snapshot and allocates nothing, so a UI can poll it.

`AudioThreadAllocatedBytes` in the statistics measures the first rule on the real device: it is the
memory allocated inside our callbacks after the first few, and must stay at zero. It covers our own
code only. NAudio's recorder grows a buffer on the capture thread when it first meets a larger silent
packet than before; that happens once or twice per opened microphone and is accepted. The unit
tests check the same for every audio-thread type without hardware. They cannot see one thing: native code creates a static
field whose value has to be worked out when it is first used. So types on the audio threads keep such values in instance fields.

## Glitch counters

`AudioEngineStatistics.GlitchCount` adds up the counters that mean an audible gap:

- output underruns: the device buffer had run empty when the device asked for more;
- gaps in an external voice source, after which it went on, and its resyncs (blocks had piled up, or
  were too old, and were dropped);
- microphone queue underruns (the queue ran dry) and resyncs (it had grown far past its target
  and was cut back, or held audio that was too old, as after the PC slept);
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

## Sound files (`Import`)

`SoundFileDecoder.Decode` turns a file into a `SoundClip`: it detects the format, decodes, converts
to 48 kHz stereo, and measures the loudness. It works on the caller's thread for as long as it
takes, so never call it on the UI thread or an audio thread.

- `SoundFormatDetector` goes by the contents. A wrong file name extension only gives a warning.
- WAV: our own reader. 8, 16, 24 and 32-bit PCM, 32 and 64-bit float.
- Opus: our own Ogg reader and Concentus. Vorbis: the same Ogg reader and NVorbis, whose own Ogg
  reader can loop forever on a damaged file. Vorbis with more than two channels is refused: NVorbis can turn it into noise.
  `VorbisSetupHeader` refuses headers that would make NVorbis use gigabytes or loop forever, with
  limits at least ten times what ffmpeg's encoders need. Behind it, NVorbis is stopped when it has
  allocated 256 MB for the headers or reads on long after the end of a packet.
- MP3, AAC (.m4a, .aac), ALAC and FLAC: Media Foundation, which is part of Windows except for the N
  editions. `MediaFoundationSupport` says what it can decode. MP3 and AAC sounds can come out up to
  0.2 s longer than the original, with silence at the ends. NAudio does not show the channel mask, so
  four channels in AAC and ALAC are taken for left, right, center and back center, their standard
  layout. The rare AAC file with two front and two back channels gets its back channels in the middle.
- WMA, WebM and compressed WAV files are not advertised, but work when Windows can open them.
- Other rates go through NAudio's WDL resampler (sinc, 64 points). More than two channels are mixed
  down with the center and the surrounds at -3 dB and without the LFE. Samples that are not numbers
  become 0, and nothing is louder than +24 dBFS.
- Sounds over 5 minutes get a warning (a minute takes 23 MB). Over `SoundDecodeOptions.MaxDuration`,
  20 minutes by default, they are refused as soon as that is known.
- A file that is damaged or cut short keeps what could be read, with a warning. Too damaged, it ends
  in a `SoundDecodeException` with a message for the user and a reason for the program. An error of
  the stream itself, such as a removed drive, comes through unchanged.
- `SoundFileDecoder` runs the decoders in the process that calls it. That is for the Lab and for tests with files of
  their own. The app uses `WorkerSoundDecoder`, described next.

### In a process of its own (`Import/Workers`)

A crafted file can crash a decoder, hang it, or take it over. So the app starts its own program again with
`--decode-worker`, and that process does nothing but detect, decode and convert. A crash costs one file, not the app
or a call.

- `DecodeWorker` is the work of that process, `WorkerSoundDecoder` and `WorkerPictureDrawer` are the app's side, and
  `WorkerPool` starts and ends processes. How a process is started and fenced in is `WorkerProcess` in
  Platform.Windows; here it is only an `IWorkerProcess`. The tests use a thread in its place.
- They talk through two pipes (`WorkerProtocol`): one byte for the kind of message, four for its length, and the content.
  The process gets a read-only handle to the file and the longest duration to accept, never a name or a path. It sends
  blocks of samples, and at the end the format, or a code for what is wrong.
- **Nothing it sends is trusted.** Every kind has the smallest limit for its length that works, checked before memory is
  taken. The app counts the frames itself, corrects samples that are not numbers or far too loud, collects them and
  measures the loudness. A picture comes as pixels, not as a file that would have to be decoded. Messages for the user are made in the app from codes and numbers. Only a short
  technical detail for the log is text, without control characters.
- A process that ends or gives a bad answer is replaced once. If the second one fails too, the file counts as damaged.
- Cancelling, the time limit and closing the app end the process at once.
- A process starts when it is needed, is used for one file after the other, and ends after 10 seconds without work. There are
  at most two for sounds, one for each thread of the cache. Pictures have another, so that a process for sounds never
  loads the library that draws.
- If a process that can read next to nothing does not start, one is started that can read what the user can, but change
  nothing, and the log says so. If that fails too, files cannot be read, and nothing is started again for 10 seconds. The
  app never decodes one itself.

`LoudnessMeter` follows ITU-R BS.1770-5: integrated loudness, and true peak with four-times
oversampling. It measures the part of the sound between the first and the last sample above
-60 dBFS. The tests run the EBU Tech 3341 signals that can be generated. `PlaybackGain` in Core makes
the gain out of the result.

The test sounds are in `tests/SoundNation.Audio.Tests/Corpus`, whose README says how they were made.
Tests marked `Category=MediaFoundation` skip themselves when Windows lacks the decoder.

## The library in memory (`Library`)

`SoundImporter` adds files to the `SoundLibrary` of Core, and `SoundCache` keeps the library's sounds
decoded in memory. `LibrarySoundPlayer` plays them on the engine.

- The importer copies a file into the library, decodes the copy, and only then makes it a sound. So a
  file that cannot be played never gets in, and one that is given up or cancelled leaves nothing
  behind. Every file has its own result with a message for the user. Two files are worked on at once;
  the sounds are added in the order of the files.
- An import takes up to 5,000 files of up to 2 GB, and looks 16 folders deep. It does not follow
  linked folders and leaves out hidden files. Content the library has already is not added again, but
  it brings back the file of a sound that was missing or damaged, whatever the extension.
- The cache keeps clips by the hash of their file, so sounds that share a file share the samples.
  `TryGet` takes no lock and never waits. `LoadNowAsync`, for a sound the user plays, goes before
  everything else; imports come next, and `PreloadAsync` last.
- A file's hash is checked before it is decoded. What was found out goes into the library: that a file
  is missing, damaged or not supported, and new measurements when there were none or old ones.
- Up to two threads decode, at below-normal priority within the program. They end when there is nothing to do.
- The samples are in memory outside the garbage collector's (`SampleBuffer`). As arrays, the program grew
  from 320 MB to 1,220 MB when a 270 MB library was loaded eight times; now it stays at 320 MB. The memory
  is freed when nothing refers to the clip any more, also no voice that plays it.
- The memory budget covers the clips and what the files being decoded are expected to need. The length
  is known from the last decoding; for a new file it is a guess from the file's size. Playing a sound
  drops those not played for longest. Loading ahead and importing never drop anything. A sound larger
  than the whole budget can still be played.
- After two minutes a file is reported as failed. If its decoder hangs, that ends the decoder's process, and the thread
  is free again. A disk or network folder can hang too, and no thread that waits for one can be stopped from
  outside. Then the thread is left behind for another to take its place, up to
  four times. After that the remaining threads go on, and once those hang too, loading fails at once
  until one of them ends or the program restarts. All are background threads, and closing the cache
  waits for none of them.
- The player takes a sound's ID and its trim, works out the gain from the sound's volume, its loudness and the sound
  settings (`PlaybackGain`), and answers at once: started, loading, or why not.
- A sound that is not in memory is loaded first and **starts by itself only within half a second** of being
  asked for (`StartLimit`). If it takes longer it stays silent, and plays at once the next time. Stopping it, or asking
  for it again, takes the first request back.
- Each sound has a number that goes to the engine as the `Tag` of its voices. So voices and events name
  their sound (`TryGetSound`), whichever comes first, the event or the answer of `Play`. Anything else that
  plays on the same engine leaves the tag at 0.
- Removing a sound from the library stops its voices. A changed volume or trim applies from the next time it is played.
- The loudness is that of the whole file, also for a trimmed sound.

`AudioSettingsMapping` turns the `audio` settings into an `AudioEngineConfiguration`, and sets the channels'
levels, mutes and sends. Set the channels before the engine starts: a new engine's microphone is not muted, but the
settings mute it by default.

## Does the cable work? (`CableRouteTest`)

Proves that others can hear the sounds: a tone of one second at -30 dBFS goes to others only, and the test listens for it at the
cable's recording end, first without the tone and then with it. People in a call hear the tone, so the app says so before.

A headset looks to Windows exactly like a cable, with the same device name on both ends, and its recording end is a real microphone.
So `KnownCables` holds a short list of products, matched by the device name their driver reports and never by the endpoint's name, which users can
change. By itself the test records only from a cable on that list with exactly one recording end, and checks that again right before it opens it.
For everything else, VoiceMeeter included because its outputs can carry the user's microphone, it answers `OtherEndNotFound` until the user
picks the end. The app suggests a known cable as the device for others, which records nothing.

Every wait has a limit, and any change to either device ends the test. What comes in is measured, never kept. To run it on real devices, use
`SoundNation.Lab cable-test`, which first makes sure that nobody else records from the cable.

## Not done yet

- Every device this was measured on runs at 48 kHz. Devices at other rates are converted by Windows and
  covered by a simulation of unequal clocks only, until `audio-soak --expect-mixed-rates` has been run.
