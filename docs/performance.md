# Performance

SoundNation runs beside a game, a call and whatever else is open, so it should take little. This page compares what it takes with the targets in [the plan](PLAN.md#1-what-the-research-found).

Measured on 2026-12-22 with a native build of commit `f957295`, on a fast 16-core desktop PC with Windows 11 and an NVIDIA graphics card. A slower processor takes a larger share of a core for the same work, and another graphics driver takes another amount of memory.

## In the tray

| | Target | Idle | Microphone on | Microphone on, three sounds playing |
|---|---|---|---|---|
| Processor, share of one core | under 0.5% | 0.23% | 0.26% | 0.47% |
| Private memory | under 150 MB, without the sounds | 82 MB | 83 MB | **189 MB** |
| Threads | under 80 | 21 | 23 | 64 |
| Graphics memory | about 50 MB | 11 MB | 11 MB | **83 MB** |

The first two columns are SoundNation started hidden, as when it starts with Windows. For the third, its window was opened, three sounds were started and the window was closed to the tray.

**Opening the window once costs more than the target.** What the window and the graphics driver take is kept until SoundNation is closed. The sounds themselves are a small part of it. Anyone who needs that memory can turn on low-impact mode.

## In the tray, low-impact mode

Low-impact mode is in the settings. It draws with the processor and leaves the graphics card alone.

| | Idle | Microphone on | Microphone on, three sounds playing |
|---|---|---|---|
| Processor, share of one core | 0.21% | 0.16% | 0.68% |
| Private memory | 29 MB | 30 MB | 87 MB |
| Threads | 12 | 14 | 11 |
| Graphics memory | 0 | 0 | 0 |

## With the window open

With three sounds playing, the tiles, the progress and the meters move all the time.

| | Normal | Low-impact mode |
|---|---|---|
| Processor, share of one core | 3.8% | 13% |
| Private memory | 192 MB | 87 MB |
| Graphics memory | 83 MB | 0 |

## The mixer

Measured on the same PC and day with a native build of the mixer's commit `ab1edfb`, with one output, no sounds loaded and five small programs as the apps, playing on a virtual device. That is a lighter setup than above, so compare only within this table.

| | Hidden, no apps | Hidden, five apps playing | Mixer page open, meters moving | Mixer page open, meters still |
|---|---|---|---|---|
| Processor, share of one core | 0.16% | 0.13% | 3.3% | 0.7% |
| Private memory | 66 MB | 70 MB | 180 MB | 168 MB |
| Graphics memory | 11 MB | 11 MB | 78 MB | 78 MB |

While the window is hidden, the mixer takes no processor time that could be measured.

## On the disk

The program files take 59 MB; the target is under 150 MB.

## How it was measured

- The library had the 13 starter sounds, all in memory. Both outputs were open the whole time, on virtual devices that make no sound. The microphone was a virtual one too.
- After 15 to 20 seconds of rest, the processor time of the process was counted for 60 seconds. Memory is the private bytes of the process, and graphics memory is the dedicated memory that Windows counts for it.
- Each state was measured once, so differences of a tenth of a percent mean nothing.
- The buttons were pressed through Windows' interface for screen readers, which adds some memory in the states with sounds and with a window.
- While files are read, another process runs for a moment and ends 10 seconds after the last one. None ran during these measurements.
- Not measured yet: a run beside a demanding game, and hours of use. Both are planned for the last stage.
