"""Makes the test signals, runs RNNoise's own C code over them and writes both as the .bin files here.

Usage: python make.py <reference program> <folder for the .bin files>
The README says how to build the reference program and describes the files.
"""
import math
import pathlib
import random
import struct
import subprocess
import sys
import tempfile

RATE = 48000
FRAME = 480


def voice(frames, seed):
    """A made-up voice: pulses with a gliding pitch through the resonances of vowels, and a hiss between the syllables."""
    vowels = [(700, 1200, 2600), (300, 2300, 3000), (450, 850, 2400), (500, 1800, 2500), (320, 800, 2300)]
    rng = random.Random(seed)
    memory = [[0.0, 0.0] for _ in range(3)]
    hiss_before = 0.0
    phase = 0.0
    result = []
    for i in range(frames * FRAME):
        time = i / RATE
        syllable, place = divmod(time, 0.18)
        place /= 0.18
        vowel = vowels[int(syllable) % len(vowels)]
        phase += (135 + 45 * math.sin(2 * math.pi * 0.9 * time) + 10 * math.sin(2 * math.pi * 5 * time)) / RATE
        pulse = 0.0
        if phase >= 1:
            phase -= 1
            pulse = 1.0
        pulse *= math.sin(math.pi * min(1, place / 0.8))
        value = 0.0
        for state, frequency, weight in zip(memory, vowel, (1.0, 0.6, 0.3)):
            radius = math.exp(-math.pi * 90 / RATE)
            y = pulse + 2 * radius * math.cos(2 * math.pi * frequency / RATE) * state[0] - radius * radius * state[1]
            state[1], state[0] = state[0], y
            value += weight * y * math.sin(2 * math.pi * frequency / RATE)
        noise = rng.gauss(0, 1)
        if place > 0.85:
            value += 0.25 * (noise - hiss_before)
        hiss_before = noise
        result.append(0.35 * value)
    return result


def noise(frames, seed):
    """The hum and hiss of a fan, with a key pressed now and then."""
    rng = random.Random(seed)
    low = 0.0
    key = 0.0
    result = []
    for i in range(frames * FRAME):
        white = rng.gauss(0, 1)
        low = 0.98 * low + 0.02 * white
        key = 1.0 if i % 7000 == 3000 else key * 0.995
        result.append(0.25 * low + 0.01 * white + 0.12 * key * rng.gauss(0, 1) + 0.02 * math.sin(2 * math.pi * 100 * i / RATE))
    return result


def signals():
    """Name, scale and samples. The sample values are those of 16-bit sound; the scale makes them smaller."""
    speech = voice(60, 1)
    yield 'speech', 1, speech
    yield 'noise', 1, noise(30, 2)
    yield 'speech-in-noise', 1, [a + b for a, b in zip(speech, noise(60, 3))]
    silence = [0.0] * (12 * FRAME)
    yield 'silence', 1, silence + speech[12 * FRAME:30 * FRAME] + silence
    yield 'clipped', 1, [20 * a for a in speech[:30 * FRAME]]
    yield 'quiet', 2 ** -9, speech[:30 * FRAME]


def main():
    program, folder = pathlib.Path(sys.argv[1]).resolve(), pathlib.Path(sys.argv[2])
    with tempfile.TemporaryDirectory() as work:
        for name, scale, samples in signals():
            samples = [max(-32768, min(32767, round(32768 * x))) for x in samples]
            source, target = pathlib.Path(work, 'in'), pathlib.Path(work, 'out')
            source.write_bytes(struct.pack(f'<{len(samples)}f', *(x * scale / 32768 for x in samples)))
            subprocess.run([program, source, target], check=True)
            reference = target.read_bytes()
            with open(folder / f'{name}.bin', 'wb') as file:
                file.write(struct.pack('<f', scale))
                for frame in range(len(samples) // FRAME):
                    values = struct.unpack_from('<513f', reference, frame * 513 * 4)
                    output = values[33:]
                    peak = max(map(abs, output))
                    file.write(struct.pack('<480h', *samples[frame * FRAME:(frame + 1) * FRAME]))
                    file.write(struct.pack('<33f', *values[:33]))
                    file.write(struct.pack('<f', peak))
                    file.write(struct.pack('<480h', *(round(x / peak * 32767) if peak else 0 for x in output)))


main()
