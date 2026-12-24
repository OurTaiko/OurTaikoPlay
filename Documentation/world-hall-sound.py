#!/usr/bin/env python3
"""Makes the sounds of world mode's hall, all of them from sine waves and noise:

    uv run --with numpy Documentation/world-hall-sound.py Assets/OurTaiko/World/Sound

ambience.wav is the room when nobody plays: air conditioning, people talking far off, a cabinet's jingle now and
then behind a wall. It is a loop, and as quiet as it is meant to be heard. seat, stand, turn and invite are cues.
"""
import sys, wave, pathlib
import numpy as np

RATE = 44100
rng = np.random.default_rng(20261224)


def band(noise, low, high, loop=True):
    """Noise kept between two frequencies; done on the whole circle, so that its end meets its beginning."""
    f = np.fft.rfftfreq(len(noise), 1 / RATE)
    shape = 1 / (1 + (low / np.maximum(f, 1)) ** 4) / (1 + (f / high) ** 4)
    return np.fft.irfft(np.fft.rfft(noise) * shape, len(noise))


def level(x, rms):
    return x * rms / np.sqrt(np.mean(x ** 2))


def tone(hz, seconds, decay, partials=((1, 1.0), (2, 0.35), (3.01, 0.12), (5.4, 0.05))):
    t = np.arange(int(seconds * RATE)) / RATE
    x = sum(a * np.sin(2 * np.pi * hz * k * t) * np.exp(-t * decay * (0.6 + 0.4 * k)) for k, a in partials)
    x[: 90] *= np.linspace(0, 1, 90)
    x[-400:] *= np.linspace(1, 0, 400)
    return x


def clack(seconds=0.09, hz=900):
    t = np.arange(int(seconds * RATE)) / RATE
    return np.sin(2 * np.pi * hz * t * (1 - t)) * np.exp(-t * 70) + 0.4 * band(rng.standard_normal(len(t)), 1500, 6000) * np.exp(-t * 120)


def mix(length, *parts):
    out = np.zeros(int(length * RATE))
    for at, gain, x in parts:
        start = int(at * RATE)
        end = min(len(out), start + len(x))
        out[start:end] += gain * x[: end - start]
    return out


def room(x, wet=0.25):
    """A small hall: a few hundred echoes, thinner and duller as they go."""
    n = int(0.9 * RATE)
    tail = band(rng.standard_normal(n) * np.exp(-np.arange(n) / RATE * 6.5), 250, 4200)
    tail /= np.sqrt(np.sum(tail ** 2))
    size = len(x) + n
    echo = np.fft.irfft(np.fft.rfft(x, size) * np.fft.rfft(tail, size), size)
    return np.concatenate([x, np.zeros(n)]) + wet * echo


def ambience(seconds=24):
    n = seconds * RATE
    t = np.arange(n) / RATE
    air = level(band(rng.standard_normal(n), 60, 260), 0.6)
    # Voices: noise in the places of vowels, each opening and closing in a rhythm of its own that fits the loop.
    talk = np.zeros(n)
    for _ in range(16):
        low = rng.uniform(280, 700)
        voice = band(rng.standard_normal(n), low, low * 1.5) + 0.5 * band(rng.standard_normal(n), low * 2.7, low * 3.4)
        rate = rng.integers(60, 120)
        syllables = np.clip(np.sin(2 * np.pi * rate * t / seconds + rng.uniform(0, 7)), 0, 1) ** 1.5
        phrase = np.clip(np.sin(2 * np.pi * rng.integers(2, 6) * t / seconds + rng.uniform(0, 7)) + 0.25, 0, 1)
        talk += level(voice, 1) * syllables * phrase
    talk = level(talk, 0.55)
    # Behind a wall: a cabinet asking to be played, twice in the loop, in a scale without half tones.
    jingle = np.zeros(n)
    scale = [392.0, 440.0, 523.25, 587.33, 659.25, 783.99]
    for start, tune in ((3.0, [0, 2, 3, 5, 3, 4]), (14.5, [5, 4, 2, 3, 0, 2])):
        for i, step in enumerate(tune):
            note = tone(scale[step], 0.9, 5)
            at = int((start + i * 0.24) * RATE)
            jingle[at: at + len(note)] += note
    jingle = level(band(jingle, 200, 1100), 0.16)
    x = air + talk + jingle
    return level(x, 0.02)


def save(folder, name, x, peak=None):
    if peak:
        x = x * peak / np.max(np.abs(x))
    data = (np.clip(x, -1, 1) * 32767 + rng.uniform(-0.5, 0.5, len(x))).astype("<i2")
    with wave.open(str(folder / (name + ".wav")), "wb") as file:
        file.setnchannels(1), file.setsampwidth(2), file.setframerate(RATE)
        file.writeframes(data.tobytes())


folder = pathlib.Path(sys.argv[1])
folder.mkdir(parents=True, exist_ok=True)
save(folder, "ambience", ambience())
# Up to the drums, and down from them.
save(folder, "seat", room(mix(0.8, (0, 0.8, clack()), (0.07, 0.5, tone(523.25, 0.5, 9)), (0.16, 0.6, tone(783.99, 0.6, 7)))), 0.42)
save(folder, "stand", room(mix(0.8, (0, 0.5, tone(783.99, 0.4, 10)), (0.1, 0.5, tone(523.25, 0.6, 8)), (0.2, 0.5, clack(hz=700)))), 0.34)
# The player's turn: two calls of three bells, to be heard from another window.
call = [(0, 0.8, tone(659.25, 0.9, 5)), (0.13, 0.8, tone(880.0, 0.9, 5)), (0.26, 1.0, tone(1174.66, 1.2, 4))]
save(folder, "turn", room(mix(2.4, *call, *[(at + 0.75, gain, x) for at, gain, x in call])), 0.55)
save(folder, "invite", room(mix(1.2, (0, 0.8, tone(880.0, 0.7, 6)), (0.15, 0.8, tone(1318.51, 0.9, 5)))), 0.4)
