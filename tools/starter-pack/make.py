"""Makes SoundNation's starter sounds and packs them as "StarterSounds.snpack".

Every sound is calculated here, from sine waves and noise. No recording and nobody else's work is in them,
so they can be given away as CC0. Needs Python 3 with numpy and scipy, and ffmpeg for the Ogg Vorbis files:

    python tools/starter-pack/make.py src/SoundNation.App/Assets/StarterSounds.snpack

The same versions of the tools make the same file again. docs/pack-format.md describes it.
"""

import hashlib
import json
import pathlib
import subprocess
import sys
import tempfile
import wave
import zipfile

import numpy as np
from scipy.signal import butter, lfilter, sosfilt

RATE = 48000
random = np.random.default_rng(2026)


def times(seconds):
    return np.arange(int(seconds * RATE)) / RATE


def noise(seconds):
    return random.standard_normal(int(seconds * RATE))


def band(sound, low, high, order=2):
    if low is None:
        return sosfilt(butter(order, high, "lowpass", fs=RATE, output="sos"), sound)
    if high is None:
        return sosfilt(butter(order, low, "highpass", fs=RATE, output="sos"), sound)
    return sosfilt(butter(order, [low, high], "bandpass", fs=RATE, output="sos"), sound)


def tone(frequency, harmonics):
    """A periodic sound whose frequency may change with each sample. Harmonics is a list of (number, level)."""
    phase = 2 * np.pi * np.cumsum(np.asarray(frequency, dtype=float)) / RATE
    return sum(level * np.sin(number * phase) for number, level in harmonics)


def envelope(length, attack, release):
    """Rises and falls in seconds, and stays up in between."""
    shape = np.ones(length)
    up, down = int(attack * RATE), int(release * RATE)
    shape[:up] = np.linspace(0, 1, up)
    shape[length - down:] *= np.linspace(1, 0, down) ** 2
    return shape


def mix(seconds, *parts):
    """Puts parts together: (start in seconds, level, sound)."""
    whole = np.zeros(int(seconds * RATE))
    for start, level, sound in parts:
        first = int(start * RATE)
        count = min(len(sound), len(whole) - first)
        whole[first:first + count] += level * sound[:count]
    return whole


def room(sound, seconds=0.6, level=0.2):
    """A little echo from a room, made of fading noise."""
    size = int(seconds * RATE)
    answer = random.standard_normal(size) * np.exp(-6.0 * np.arange(size) / size)
    answer = band(answer, 200, 6000)
    answer /= np.sqrt(np.sum(answer ** 2))
    length = len(sound) + size
    wet = np.fft.irfft(np.fft.rfft(sound, length) * np.fft.rfft(answer, length), length)
    dry = np.pad(sound, (0, size))
    return dry + level * wet


def brass(frequency, seconds, brightness=1.0, attack=0.04, release=0.08):
    frequency = np.broadcast_to(frequency, int(seconds * RATE))
    voice = tone(frequency, [(n, np.exp(-0.28 * n / brightness)) for n in range(1, 16)])
    return voice * envelope(len(voice), attack, release)


def snare(seconds=0.25):
    t = times(seconds)
    return 0.7 * band(noise(seconds), 1200, 9000) * np.exp(-22 * t) + 0.8 * np.sin(2 * np.pi * 190 * t) * np.exp(-30 * t)


def tom(frequency, seconds=0.35):
    t = times(seconds)
    return tone(frequency * (1 + 0.5 * np.exp(-30 * t)), [(1, 1), (2, 0.15)]) * np.exp(-11 * t) + 0.12 * band(noise(seconds), 500, 4000) * np.exp(-60 * t)


def cymbal(seconds=1.6):
    t = times(seconds)
    metal = sum(np.sign(np.sin(2 * np.pi * f * t)) for f in (2951, 3719, 4273, 5317, 6131, 7411))
    return (0.10 * band(metal, 5000, None) + 0.6 * band(noise(seconds), 5000, None)) * np.exp(-3.2 * t)


def bell(frequency, seconds):
    t = times(seconds)
    return sum(level * np.sin(2 * np.pi * frequency * ratio * t) * np.exp(-decay * t)
               for ratio, level, decay in ((1, 1, 4), (2, 0.5, 6), (3.01, 0.25, 9), (4.2, 0.12, 14))) * envelope(len(t), 0.001, 0.15)


def air_horn():
    def blast(seconds):
        t = times(seconds)
        bend = 1 - 0.06 * np.exp(-40 * t)
        voice = sum(tone(f * bend * (1 + 0.002 * np.sin(2 * np.pi * 31 * t)), [(n, 1 / n ** 0.75) for n in range(1, 22)]) for f in (466, 554, 698))
        return np.tanh(0.8 * voice) * envelope(len(t), 0.012, 0.05)
    return room(mix(1.85, (0, 1, blast(0.16)), (0.22, 1, blast(0.16)), (0.44, 1, blast(0.16)), (0.68, 1, blast(1.1))), 0.5, 0.25)


def ba_dum_tss():
    return room(mix(2.1, (0, 0.9, tom(165)), (0.17, 1, tom(110)), (0.42, 0.9, snare()), (0.42, 0.7, cymbal())), 0.4, 0.15)


def sad_trombone():
    parts = []
    for start, note, seconds in ((0, 293.66, 0.38), (0.42, 277.18, 0.38), (0.84, 261.63, 0.38), (1.26, 246.94, 1.5)):
        t = times(seconds)
        last = seconds > 1
        wobble = 1 + (0.022 if last else 0.004) * np.sin(2 * np.pi * 5.5 * t) * np.clip(t * 3, 0, 1)
        fall = np.exp(-0.05 * np.clip(t - 0.4, 0, None) * (1 if last else 0))
        growl = 1 + 0.25 * np.sin(2 * np.pi * 5.5 * t) * last
        parts.append((start, 1, band(brass(note * wobble * fall, seconds, 1.1, 0.05, 0.4 if last else 0.06), 150, 3500) * growl))
    return room(mix(2.8, *parts), 0.7, 0.25)


def ding():
    return room(mix(1.5, (0, 0.8, bell(1046.5, 0.5)), (0.11, 1, bell(1568, 1.35))), 0.4, 0.12)


def buzzer():
    t = times(0.9)
    voice = tone(np.full(len(t), 147.0), [(n, 1 / n) for n in range(1, 40, 2)]) + tone(np.full(len(t), 155.0), [(n, 1 / n) for n in range(1, 40, 2)])
    return band(np.tanh(1.5 * voice), 100, 5000) * envelope(len(t), 0.005, 0.03)


def drum_roll():
    seconds, parts, at = 3.0, [], 0.0
    while at < seconds - 0.05:
        rising = at / seconds
        parts.append((at, (0.35 + 0.5 * rising) * random.uniform(0.85, 1.1), snare(0.12)))
        at += 0.041 + random.uniform(-0.004, 0.004)
    return room(mix(4.6, *parts, (seconds, 1.4, snare()), (seconds, 1.1, cymbal()), (seconds, 1.2, tom(75, 0.6))), 0.5, 0.2)


def applause():
    seconds = 5.0
    whole = np.zeros(int(seconds * RATE))
    for _ in range(70):
        rate, at = random.uniform(3.2, 5.2), random.uniform(0, 0.5)
        low, loud = random.uniform(700, 1500), random.uniform(0.25, 1)
        while at < seconds - 0.1:
            t = times(0.05)
            clap = band(noise(0.05), low, low * 2.6) * np.exp(-110 * t)
            first = int(at * RATE)
            whole[first:first + len(clap)] += loud * clap
            at += random.normal(1 / rate, 0.02)
    t = times(seconds)
    return room(whole * np.clip(t / 0.5, 0, 1) * np.clip((seconds - t) / 1.8, 0, 1) ** 1.5, 0.9, 0.45)


def crickets():
    parts = []
    for start, pitch, loud in ((0.1, 4300, 1), (1.05, 4300, 1), (2.0, 4300, 1), (2.95, 4300, 1), (0.62, 4750, 0.35), (1.9, 4750, 0.35), (3.1, 4750, 0.35)):
        for pulse in range(4):
            t = times(0.045)
            parts.append((start + pulse * 0.062, loud, np.sin(2 * np.pi * pitch * t) * np.sin(np.pi * t / 0.045) ** 2))
    return room(mix(4.0, *parts, (0, 0.006, band(noise(4.0), 300, 2500) * envelope(4 * RATE, 0.3, 0.5))), 0.5, 0.12)


def laser():
    t = times(0.45)
    voice = tone(180 + 2600 * np.exp(-11 * t), [(1, 1), (2, 0.4), (3, 0.3), (5, 0.1)]) * np.exp(-5 * t) * envelope(len(t), 0.002, 0.08)
    return room(voice, 0.3, 0.2)


def boing():
    t = times(1.1)
    voice = tone(150 + 130 * t + 60 * np.exp(-2.5 * t) * np.sin(2 * np.pi * 13 * t), [(1, 1), (2, 0.6), (3, 0.45), (4, 0.2), (6, 0.12)])
    return voice * np.exp(-3.4 * t) * envelope(len(t), 0.003, 0.1)


def level_up():
    parts = []
    for index, note in enumerate((523.25, 659.25, 783.99, 1046.5, 1318.5, 1568.0)):
        seconds = 0.8 if index == 5 else 0.12
        t = times(seconds)
        square = tone(np.full(len(t), note), [(n, 1 / n) for n in range(1, 12, 2)])
        parts.append((index * 0.085, 1, square * np.exp(-(4 if index == 5 else 6) * t) * envelope(len(t), 0.002, 0.03)))
    return room(mix(1.25, *parts), 0.3, 0.12)


def dramatic():
    parts = []
    for start, seconds, notes in ((0, 0.34, (155.56, 185, 220)), (0.5, 0.34, (146.83, 174.61, 207.65)), (1.0, 2.0, (138.59, 164.81, 196, 98))):
        for note in notes:
            t = times(seconds)
            vibrato = 1 + 0.006 * np.sin(2 * np.pi * 5 * t) * np.clip(t * 2, 0, 1)
            parts.append((start, 0.6, brass(note * vibrato, seconds, 1.4, 0.015, 0.9 if seconds > 1 else 0.1)))
        parts.append((start, 1.6, tom(62, 0.8)))
    return room(mix(3.2, *parts), 1.4, 0.45)


def record_scratch():
    # The needle runs over the same groove back and forth, so the noise is read at a changing place.
    seconds = 0.62
    t = times(seconds)
    place = 0.10 * np.sin(2 * np.pi * 3.1 * t) + 0.05 * np.sin(2 * np.pi * 7.3 * t + 1)
    groove = band(noise(0.5), 300, 2500) + 0.6 * tone(np.full(RATE // 2, 330.0), [(n, 1 / n) for n in range(1, 8)])
    voice = np.interp((place + 0.2) * RATE, np.arange(len(groove)), groove)
    speed = np.abs(np.gradient(place, 1 / RATE))
    return band(voice * (speed / speed.max()) ** 0.5, 250, 7000) * envelope(len(t), 0.003, 0.05)


SOUNDS = [
    ("Air horn", "\U0001F4EF", "red", air_horn, "Restart"),
    ("Ba dum tss", "\U0001F941", "orange", ba_dum_tss, "Restart"),
    ("Sad trombone", "\U0001F3BA", "blue", sad_trombone, "Stop"),
    ("Applause", "\U0001F44F", "yellow", applause, "Stop"),
    ("Drum roll", "\U0001FA98", "orange", drum_roll, "Stop"),
    ("Crickets", "\U0001F997", "green", crickets, "Stop"),
    ("Right", "\u2705", "green", ding, "Restart"),
    ("Wrong", "\u274C", "red", buzzer, "Restart"),
    ("Dramatic", "\U0001F631", "purple", dramatic, "Stop"),
    ("Level up", "\U0001F3AE", "teal", level_up, "Overlap"),
    ("Laser", "\U0001F6F8", "teal", laser, "Overlap"),
    ("Boing", "\U0001F998", "pink", boing, "Overlap"),
    ("Record scratch", "\U0001F4BF", "purple", record_scratch, "Restart"),
]


def encode(sound, folder, name):
    sound = sound - np.mean(sound)
    sound = sound * 0.7 / np.max(np.abs(sound))
    sound[-480:] *= np.linspace(1, 0, 480)
    plain, small = folder / "sound.wav", folder / f"{name}.ogg"
    with wave.open(str(plain), "wb") as file:
        file.setnchannels(1)
        file.setsampwidth(2)
        file.setframerate(RATE)
        file.writeframes((sound * 32767).astype("<i2").tobytes())
    subprocess.run(["ffmpeg", "-v", "error", "-y", "-i", str(plain), "-map_metadata", "-1", "-c:a", "libvorbis", "-q:a", "5",
                    "-fflags", "+bitexact", "-flags:a", "+bitexact", str(small)], check=True)
    return small.read_bytes()


def main(target):
    entries, media = [], {}
    with tempfile.TemporaryDirectory() as folder:
        for name, emoji, color, make, mode in SOUNDS:
            content = encode(make(), pathlib.Path(folder), name)
            sha256 = hashlib.sha256(content).hexdigest()
            media[f"Media/{sha256}.ogg"] = content
            entries.append({"name": name, "media": {"sha256": sha256, "extension": ".ogg", "byteLength": len(content)},
                            "color": color, "emoji": emoji, "play": {"mode": mode}})
    manifest = {"format": "soundnation-pack", "version": 1, "name": "Starter sounds", "author": "The SoundNation contributors",
                "license": "CC0 1.0", "description": "A few sounds to begin with. Use them for whatever you like.", "sounds": entries}
    with zipfile.ZipFile(target, "w") as pack:
        for name, content in {"pack.json": json.dumps(manifest, ensure_ascii=False, indent=2).encode(), **media}.items():
            entry = zipfile.ZipInfo(name, (1980, 1, 1, 0, 0, 0))
            entry.compress_type = zipfile.ZIP_DEFLATED if name == "pack.json" else zipfile.ZIP_STORED
            entry.create_system = 0
            pack.writestr(entry, content)


if __name__ == "__main__":
    main(sys.argv[1])
