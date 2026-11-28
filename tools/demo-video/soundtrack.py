"""
The demo video's soundtrack, made from nothing but numpy: warm electronic, 110 BPM in D major, built to the
video's bars (see tools/Modal.Snapshots/Demo/DemoVideo.cs). Then the interface's own small sounds (clicks, keys,
the wheel, the camera's moves) from the recording's timeline.json, mixed under it.

    python -I tools/demo-video/soundtrack.py <demo folder>      (reads take/timeline.json; writes soundtrack.wav, mix.wav)

Bars: 1-3 title (pads open up, a riser), 4-6 Home (beat comes in softly), 7-19 the features (full groove, the
melody from 12), 20-24 Make it yours (a breakdown that builds back), 25-33 the second half (everything, plus a
counter-line), 34- the end card (the drums stop, IV - V - I, ringing out).
"""
import json
import math
import os
import sys

import numpy as np
import soundfile as sf

SR = 48000
BPM = 110.0
BEAT = 60.0 / BPM
BAR = 4 * BEAT
TAIL = 1.7
LENGTH = 36 * BAR + TAIL
N = int(round(LENGTH * SR))
rng = np.random.default_rng(1115)


def B(bar, beat=0.0):
    return (bar - 1) * BAR + beat * BEAT


def mtof(m):
    return 440.0 * 2 ** ((m - 69) / 12)


# ---------------------------------------------------------------- buffers

class Bus:
    def __init__(self):
        self.x = np.zeros((N, 2))

    def add(self, start, sig, pan=0.0, gain=1.0):
        i = int(round(start * SR))
        if sig.ndim == 1:
            a = (pan + 1) * math.pi / 4
            sig = np.stack([sig * math.cos(a), sig * math.sin(a)], axis=1) * math.sqrt(2)
        j0, j1 = max(i, 0), min(i + len(sig), N)
        if j1 > j0:
            self.x[j0:j1] += sig[j0 - i:j1 - i] * gain


def times(n):
    return np.arange(n) / SR


# ---------------------------------------------------------------- filters (zero-phase, in the frequency domain)

def spectral(x, response):
    n = x.shape[0]
    nfft = 1 << (n + 1024 - 1).bit_length()
    X = np.fft.rfft(x, nfft, axis=0)
    f = np.fft.rfftfreq(nfft, 1 / SR)
    H = response(np.maximum(f, 1e-3))
    if x.ndim == 2:
        H = H[:, None]
    return np.fft.irfft(X * H, nfft, axis=0)[:n]


def lowpass(x, fc, order=2):
    return spectral(x, lambda f: 1 / np.sqrt(1 + (f / fc) ** (2 * order)))


def highpass(x, fc, order=2):
    return spectral(x, lambda f: 1 / np.sqrt(1 + (fc / f) ** (2 * order)))


def bandpass(x, lo, hi, order=2):
    return spectral(x, lambda f: 1 / np.sqrt(1 + (f / hi) ** (2 * order)) / np.sqrt(1 + (lo / f) ** (2 * order)))


def convolve(x, ir):
    n = x.shape[0] + ir.shape[0]
    nfft = 1 << (n - 1).bit_length()
    out = np.fft.irfft(np.fft.rfft(x, nfft, axis=0) * np.fft.rfft(ir, nfft, axis=0), nfft, axis=0)
    return out[:x.shape[0]]


def reverb_ir(seconds, predelay=0.015, dark=6500.0):
    n = int(seconds * SR)
    t = times(n)
    ir = rng.standard_normal((n, 2)) * np.exp(-6.91 * t / seconds)[:, None]
    ir = lowpass(ir, dark, 1)
    # Darker as it decays: the late part loses its top.
    late = lowpass(ir, dark / 3, 1)
    mix = np.clip(t / seconds * 2.2, 0, 1)[:, None]
    ir = ir * (1 - mix) + late * mix
    ir[: int(predelay * SR)] = 0
    # A few early reflections, spread.
    for d, g, side in [(0.019, 0.5, 0), (0.027, 0.42, 1), (0.041, 0.33, 0), (0.053, 0.28, 1), (0.067, 0.2, 0)]:
        ir[int(d * SR), side] += g
    return ir / np.sqrt(np.sum(ir ** 2) / 2)


def pingpong(x, delay, feedback=0.36, repeats=7, tone=3800.0):
    out = np.zeros_like(x)
    d = int(delay * SR)
    wet = lowpass(x, tone, 1)
    g = 1.0
    for k in range(1, repeats + 1):
        g *= feedback
        side = k % 2
        shifted = np.zeros(x.shape[0])
        shifted[d * k:] = (wet[: x.shape[0] - d * k, 0] + wet[: x.shape[0] - d * k, 1]) * 0.5
        out[:, side] += shifted * g
    return out


# ---------------------------------------------------------------- sources

def saw(freq, n, phase=0.0):
    dt = freq / SR
    ph = (phase + dt * np.arange(n)) % 1.0
    s = 2 * ph - 1
    m = ph < dt
    x = ph[m] / dt
    s[m] -= x + x - x * x - 1
    m = ph > 1 - dt
    x = (ph[m] - 1) / dt
    s[m] -= x * x + x + x + 1
    return s


def envelope(n, attack, release, total_hold):
    t = times(n)
    env = np.minimum(1.0, t / max(attack, 1e-4))
    rel_start = total_hold
    env = np.where(t > rel_start, env * np.exp(-(t - rel_start) / max(release, 1e-4)), env)
    return env


def pad_note(freq, hold, attack=0.45, release=1.1):
    n = int((hold + release * 4) * SR)
    voices = []
    for side in (0, 1):
        s = np.zeros(n)
        for cents in ((-11, -3, 5, 12) if side else (-12, -4, 3, 10)):
            f = freq * 2 ** (cents / 1200)
            s += saw(f, n, rng.random())
        voices.append(s / 4)
    sig = np.stack(voices, axis=1)
    return sig * envelope(n, attack, release, hold)[:, None]


def pluck(freq, length=0.6, bright=1.0):
    n = int(length * SR)
    t = times(n)
    out = np.zeros(n)
    top = max(1, min(34, int(SR / 2 / freq) - 1))
    for k in range(1, top + 1):
        decay = 4.5 + 1.9 * k / bright
        out += (1.0 / k) * (1.0 if k % 2 else 0.55) * np.sin(2 * np.pi * k * freq * t) * np.exp(-decay * t)
    return out * np.minimum(1, t / 0.0025) * 0.55


def bell(freq, length=1.6):
    n = int(length * SR)
    t = times(n)
    index = 1.9 * np.exp(-t * 4.2) + 0.25
    mod = np.sin(2 * np.pi * freq * 2.0 * t) * index
    body = np.sin(2 * np.pi * freq * t + mod) * np.exp(-t * 1.9)
    shine = np.sin(2 * np.pi * freq * 4.0 * t) * np.exp(-t * 7.0) * 0.12
    return (body + shine) * np.minimum(1, t / 0.004) * 0.5


def bass_note(freq, hold):
    n = int((hold + 0.05) * SR)
    t = times(n)
    s = np.sin(2 * np.pi * freq * t) + 0.32 * np.sin(2 * np.pi * 2 * freq * t) + 0.12 * np.sin(2 * np.pi * 3 * freq * t)
    s = np.tanh(1.6 * s) / np.tanh(1.6)
    return s * envelope(n, 0.004, 0.025, hold)


def kick():
    n = int(0.5 * SR)
    t = times(n)
    f = 46 + 110 * np.exp(-t * 30)
    body = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * 7.0)
    click = highpass(rng.standard_normal(n) * np.exp(-t * 380), 2500) * 0.25
    return np.tanh(1.4 * (body + click)) * 0.95


def clap():
    n = int(0.4 * SR)
    t = times(n)
    noise = rng.standard_normal(n)
    env = np.zeros(n)
    for start in (0.0, 0.0105, 0.0215, 0.031):
        env += np.where(t >= start, np.exp(-(t - start) * 170), 0)
    env += np.where(t >= 0.031, np.exp(-(t - 0.031) * 17) * 0.55, 0)
    return bandpass(noise * env, 850, 5200) * 0.6


def hat(open_=False):
    n = int((0.38 if open_ else 0.09) * SR)
    t = times(n)
    s = highpass(rng.standard_normal(n), 7200, 3) * np.exp(-t * (11 if open_ else 85))
    return s * 0.5


def shaker():
    n = int(0.09 * SR)
    t = times(n)
    env = np.minimum(1, t / 0.008) * np.exp(-t * 48)
    return bandpass(rng.standard_normal(n), 4800, 11000) * env * 0.45


def riser(length):
    n = int(length * SR)
    t = times(n)
    p = t / length
    noise = rng.standard_normal((n, 2))
    dark = lowpass(noise, 900, 1)
    bright = highpass(noise, 3500, 1)
    s = dark * (1 - p[:, None]) + bright * p[:, None]
    sweep = np.sin(2 * np.pi * np.cumsum(220 * 2 ** (2.6 * p)) / SR) * 0.18
    return (s * 0.5 + sweep[:, None]) * (p ** 2.2)[:, None]


def impact():
    n = int(2.4 * SR)
    t = times(n)
    f = 38 + 30 * np.exp(-t * 6)
    boom = np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * 2.4)
    hiss = lowpass(rng.standard_normal(n), 2400, 1) * np.exp(-t * 5.5) * 0.35
    return np.tanh(1.2 * (boom + hiss))


def swish(length=1.6):
    n = int(length * SR)
    t = times(n)
    s = bandpass(rng.standard_normal((n, 2)), 3000, 12000, 1)
    return s * (np.minimum(1, t / 0.02) * np.exp(-t * 2.6))[:, None] * 0.35


# ---------------------------------------------------------------- the music

# I - vi - IV - V in D, with sevenths and ninths; the loop starts on bar 4.
CHORDS = {
    "D": (38, [57, 61, 62, 64, 66]),
    "Bm": (35, [57, 61, 62, 66, 69]),
    "G": (43, [59, 62, 66, 69, 71]),
    "A": (45, [61, 64, 66, 69, 71]),
    "Asus": (45, [62, 64, 69, 71, 74]),
}
LOOP = ["D", "Bm", "G", "A"]


def chord_at(bar):
    if bar == 1 or bar == 2:
        return "G"
    if bar == 3:
        return "Asus"
    if bar >= 34:
        return {34: "G", 35: "A"}.get(bar, "D")
    return LOOP[(bar - 4) % 4]


MELODY = [
    [(0.0, 0.5, 78), (0.5, 0.5, 81), (1.0, 1.0, 83), (2.5, 0.5, 81), (3.0, 1.0, 78)],
    [(0.0, 0.5, 76), (0.5, 0.5, 78), (1.0, 1.5, 74), (3.0, 0.5, 73), (3.5, 0.5, 74)],
    [(0.0, 0.5, 71), (0.5, 0.5, 74), (1.0, 1.0, 78), (2.5, 0.5, 76), (3.0, 1.0, 74)],
    [(0.0, 1.5, 76), (2.0, 0.5, 73), (2.5, 0.5, 76), (3.0, 1.0, 81)],
    [(0.0, 0.5, 86), (0.5, 0.5, 83), (1.0, 1.0, 81), (2.5, 0.5, 78), (3.0, 1.0, 81)],
    [(0.0, 0.5, 83), (0.5, 0.5, 81), (1.0, 1.5, 78), (3.0, 0.5, 76), (3.5, 0.5, 78)],
    [(0.0, 0.5, 74), (0.5, 0.5, 76), (1.0, 1.0, 78), (2.5, 0.5, 81), (3.0, 1.0, 83)],
    [(0.0, 2.5, 81), (3.0, 0.5, 76), (3.5, 0.5, 73)],
]

# The ending: the opening phrase, slower, settling on the tonic.
ENDING = [(34, 0.0, 78), (34, 1.0, 81), (34, 2.0, 83), (35, 0.0, 81), (35, 1.5, 76), (35, 3.0, 73), (36, 0.0, 74)]


def section(bar):
    if bar <= 3:
        return "intro"
    if bar <= 6:
        return "verse"
    if bar <= 19:
        return "main"
    if bar <= 21:
        return "break"
    if bar <= 24:
        return "build"
    if bar <= 33:
        return "main2"
    return "end"


def compose():
    pads, plucks, bells, bass, drums, fx = Bus(), Bus(), Bus(), Bus(), Bus(), Bus()
    kicks = []
    K, C, HC, HO, SH = kick(), clap(), hat(), hat(True), shaker()

    for bar in range(1, 37):
        name = chord_at(bar)
        root, notes = CHORDS[name]
        sec = section(bar)
        start = B(bar)
        hold = BAR if bar < 36 else BAR + TAIL

        # Pads: always; the final chord rings out.
        for m in notes:
            pads.add(start, pad_note(mtof(m), hold * 0.98, attack=0.6 if sec == "intro" else 0.08, release=2.4 if bar >= 36 else 0.5),
                     gain=0.9 if sec != "end" else 1.1)
        if sec in ("main2", "end") or bar >= 25:
            pads.add(start, pad_note(mtof(notes[-1] + 12), hold * 0.98, attack=0.1, release=0.6), gain=0.35)

        # The arpeggio: chord tones climbing in sixteenths (bars 2 on), quieter in the intro and the break.
        if 2 <= bar <= 33:
            tones = notes[:4] + [notes[1] + 12, notes[2] + 12]
            pattern = [0, 2, 4, 1, 3, 5, 2, 4, 0, 2, 4, 1, 3, 5, 4, 2]
            hi = sec in ("break", "build")
            for i, k in enumerate(pattern):
                m = tones[k] + (12 if hi else 0)
                vel = (0.9 if i % 4 == 0 else 0.62) * (0.55 if sec == "intro" else 1.0)
                plucks.add(start + i * BEAT / 4, pluck(mtof(m), 0.55, bright=0.8 if sec == "intro" else 1.3),
                           pan=(-0.35 if i % 2 else 0.35), gain=vel)

        # Bass: eighths on the root from bar 4, the last one up an octave; out in the break.
        if 4 <= bar <= 33 and sec != "break":
            for i in range(8):
                if sec == "verse" and i % 2:
                    continue
                m = root + (12 if i == 7 and sec != "verse" else 0)
                bass.add(start + i * BEAT / 2, bass_note(mtof(m), BEAT / 2 * 0.86), gain=1.0 if i % 2 == 0 else 0.8)
        if bar >= 34:
            bass.add(start, bass_note(mtof(root), (BAR if bar < 36 else BAR + 1.2)), gain=0.55)

        # Drums.
        if sec == "verse":
            for b in (0, 2):
                drums.add(start + b * BEAT, K, gain=0.7)
                kicks.append((start + b * BEAT, 0.35))
            for i in range(16):
                drums.add(start + i * BEAT / 4, SH, pan=0.25, gain=0.55 if i % 2 else 0.3)
        if sec in ("main", "main2") or (sec == "build" and bar >= 22):
            for b in range(4):
                if sec == "build" and bar == 24 and b == 3:
                    continue
                drums.add(start + b * BEAT, K, gain=0.95 if sec != "build" else 0.8)
                kicks.append((start + b * BEAT, 0.55))
            for b in (1, 3):
                drums.add(start + b * BEAT, C, pan=0.05, gain=0.65)
            for i in range(8):
                if i % 2:
                    drums.add(start + i * BEAT / 2, HC, pan=0.3, gain=0.6)
            for i in range(16):
                if i % 4 in (1, 3):
                    drums.add(start + i * BEAT / 4, HC, pan=-0.3, gain=0.22)
            if bar % 2 == 1:
                drums.add(start + 3.5 * BEAT, HO, pan=0.35, gain=0.35)
            for i in range(16):
                drums.add(start + i * BEAT / 4, SH, pan=0.2, gain=0.32 if i % 2 else 0.18)
        if sec == "break":
            drums.add(start + 3 * BEAT, C, gain=0.55)
            for i in range(16):
                drums.add(start + i * BEAT / 4, SH, pan=0.2, gain=0.4 if i % 2 else 0.22)

        # A snare roll into bar 25.
        if bar == 24:
            for i in range(16):
                p = i / 16
                drums.add(start + i * BEAT / 4, C, gain=0.12 + 0.5 * p ** 1.5)

        # The melody: bars 12-19 and 25-32.
        if 12 <= bar <= 19 or 25 <= bar <= 32:
            phrase = MELODY[(bar - 12) % 8 if bar <= 19 else (bar - 25) % 8]
            for beat, length, m in phrase:
                bells.add(start + beat * BEAT, bell(mtof(m), max(0.6, length * BEAT + 0.8)), pan=-0.1, gain=0.85)
                if bar >= 25:
                    bells.add(start + beat * BEAT, bell(mtof(m - 12), max(0.6, length * BEAT + 0.8)), pan=0.25, gain=0.35)

    for bar, beat, m in ENDING:
        bells.add(B(bar, beat), bell(mtof(m), 2.6 if bar == 36 else 1.6), gain=0.9)
        bells.add(B(bar, beat), bell(mtof(m - 12), 2.6 if bar == 36 else 1.6), pan=0.2, gain=0.3)

    # Risers and landings.
    for to_bar, length in [(4, BAR * 1.0), (12, BAR * 0.5), (16, BAR * 0.5), (20, BAR * 0.5), (25, BAR * 1.0)]:
        fx.add(B(to_bar) - length, riser(length), gain=0.5 if to_bar in (4, 25) else 0.3)
    for bar in (4, 25):
        fx.add(B(bar), swish(), gain=0.7)
        fx.add(B(bar), impact(), gain=0.35)
    fx.add(B(34), impact(), gain=0.55)
    fx.add(B(34), swish(2.2), gain=0.8)
    return pads, plucks, bells, bass, drums, fx, kicks


def automate(points):
    """A curve through (time, value) points, linear between them."""
    t = times(N)
    xs, ys = zip(*points)
    return np.interp(t, xs, ys)


def sidechain(kicks):
    g = np.ones(N)
    rel = 0.16
    for t0, depth in kicks:
        i = int(t0 * SR)
        n = min(int(0.45 * SR), N - i)
        if n <= 0:
            continue
        tt = np.arange(n) / SR
        curve = 1 - depth * np.exp(-tt / rel) * np.minimum(1, tt / 0.004 + 0.3)
        g[i:i + n] = np.minimum(g[i:i + n], curve)
    return g


def running(x, size, fn):
    """Running min or max over a window of 2^k samples (by doubling)."""
    out = x.copy()
    span = 1
    while span < size:
        shifted = np.empty_like(out)
        shifted[span:] = out[:-span]
        shifted[:span] = out[:span]
        out = fn(out, shifted)
        span *= 2
    return np.roll(out, -size // 2)


def limit(x, ceiling=0.89, window=0.006):
    w = int(window * SR)
    peak = np.max(np.abs(x), axis=1)
    gain = ceiling / np.maximum(peak, ceiling)
    gain = running(gain, 2 * w, np.minimum)
    c = np.cumsum(np.concatenate([[0], gain]))
    smooth = (c[w:] - c[:-w]) / w
    smooth = np.concatenate([smooth, np.full(N - len(smooth), smooth[-1])])
    smooth = np.roll(smooth, -w // 2)
    return x * smooth[:, None]


def master(parts, kicks):
    pads, plucks, bells, bass, drums, fx = parts
    duck = sidechain(kicks)[:, None]
    # The pads open up through the intro, close for the break and open again for the build.
    open_ = automate([(0, 0.3), (B(3, 2), 0.7), (B(4), 1.0), (B(20), 1.0), (B(20, 2), 0.55), (B(22), 0.6), (B(25) - 0.05, 1.0), (LENGTH, 1.0)])[:, None]
    pad = lowpass(pads.x, 420, 2) * (1 - open_) + lowpass(pads.x, 2300, 2) * open_
    lift = automate([(0, 2.4), (B(4) - 0.2, 2.4), (B(4), 1.0), (B(20), 1.0), (B(20, 1), 1.9), (B(22), 1.9), (B(22, 1), 1.0), (B(34), 1.0), (B(34, 1), 1.25), (LENGTH, 1.25)])[:, None]
    pad = highpass(pad, 140, 1) * duck * 0.15 * lift
    arp_open = automate([(0, 0.0), (B(4), 0.7), (B(7), 1.0), (LENGTH, 1.0)])[:, None]
    arp = lowpass(plucks.x, 900, 1) * (1 - arp_open) + plucks.x * arp_open
    arp = highpass(arp, 220, 1) * (0.5 + 0.5 * duck) * 0.24 * np.sqrt(lift)
    arp = arp + pingpong(arp, 0.75 * BEAT, 0.34) * 0.8
    lead = highpass(bells.x, 250, 1) * 0.32
    lead = lead + pingpong(lead, 0.75 * BEAT, 0.3, tone=3000) * 0.55
    low = lowpass(bass.x, 1600, 2) * duck * 0.2
    beat = highpass(drums.x, 28, 2) * 0.36 + highpass(drums.x, 5000, 1) * 0.35
    effects = fx.x * 0.32

    ir = reverb_ir(2.8)
    send = pad * 0.6 + arp * 0.45 + lead * 0.6 + highpass(drums.x, 400, 1) * 0.05 + effects * 0.5
    wet = convolve(highpass(send, 180, 1), ir) * 0.22

    mix = pad + arp + lead + low + beat + effects + wet
    mix = highpass(mix, 26, 2)
    # Fade with the picture.
    fade = automate([(0, 1.0), (LENGTH - 1.2, 1.0), (LENGTH, 0.0)])[:, None]
    mix *= fade
    return mix


def loudness(mix, target_db=-15.5):
    # The loud stretches' RMS (gated, roughly as loudness meters do), brought to the target, then limited.
    block = int(0.4 * SR)
    rms = np.array([np.sqrt(np.mean(mix[i:i + block] ** 2)) for i in range(0, N - block, block // 2)])
    gated = rms[rms > np.max(rms) * 0.18]
    level = 20 * np.log10(np.sqrt(np.mean(gated ** 2)) + 1e-9)
    mix = mix * 10 ** ((target_db - level) / 20)
    mix = np.tanh(mix * 1.05) / 1.05
    return limit(mix)


# ---------------------------------------------------------------- the interface's sounds

def tick(freq=2600.0, length=0.03, level=1.0):
    n = int(length * SR)
    t = times(n)
    body = np.sin(2 * np.pi * freq * t) * np.exp(-t * 260)
    snap = highpass(rng.standard_normal(n), 3000, 2) * np.exp(-t * 900) * 0.6
    return (body * 0.6 + snap) * level


def whoosh(length=0.55, level=1.0, up=True):
    n = int(length * SR)
    t = times(n)
    p = t / length
    noise = rng.standard_normal((n, 2))
    lo = lowpass(noise, 700, 1)
    hi = bandpass(noise, 1500, 6000, 1)
    mix_ = (p if up else 1 - p)[:, None]
    env = np.sin(np.pi * np.clip(p, 0, 1)) ** 1.6
    return (lo * (1 - mix_) + hi * mix_) * env[:, None] * level


def thump():
    n = int(0.25 * SR)
    t = times(n)
    f = 70 + 90 * np.exp(-t * 40)
    return np.sin(2 * np.pi * np.cumsum(f) / SR) * np.exp(-t * 16) * 0.9


def interface_sounds(timeline):
    bus = Bus()
    width = timeline["width"]
    events = timeline["events"]
    last_camera = None
    for e in events:
        t, kind = e["t"], e["type"]
        if kind == "click":
            pan = (e.get("x", width / 2) / width - 0.5) * 0.6
            bus.add(t, tick(2400 + rng.uniform(-150, 150), level=0.55), pan=pan)
        elif kind == "release":
            bus.add(t, tick(3100, 0.02, level=0.18))
        elif kind == "key":
            bus.add(t, tick(1800 + rng.uniform(-250, 250), 0.025, level=0.32), pan=rng.uniform(-0.1, 0.1))
        elif kind == "wheel":
            bus.add(t, tick(4200, 0.012, level=0.1))
        elif kind == "camera":
            pose = e.get("pose")
            if pose in ("intro",):
                continue
            key = pose or round(e.get("zoom", 1), 1)
            if key != last_camera:
                bus.add(t, whoosh(0.6, level=0.05 if pose else 0.035, up=pose is None))
                last_camera = key
        elif kind == "reveal" and e.get("style") == "circle":
            bus.add(t - 0.08, whoosh(0.8, level=0.06))
        elif kind == "dragfile" and e.get("phase") == "drop":
            bus.add(t, thump(), gain=0.25)
            bus.add(t, tick(1500, level=0.3))
        elif kind == "file":
            bus.add(t, tick(900, 0.06, level=0.2))
    return lowpass(bus.x, 9000, 1)


def main():
    folder = sys.argv[1]
    parts = compose()
    *buses, kicks = parts
    music = loudness(master(buses, kicks))
    sf.write(os.path.join(folder, "soundtrack.wav"), music.astype(np.float32), SR, subtype="FLOAT")
    timeline_path = os.path.join(folder, "take", "timeline.json")
    if os.path.exists(timeline_path):
        with open(timeline_path, encoding="utf-8") as f:
            timeline = json.load(f)
        ui = interface_sounds(timeline)
        mix = music + ui * 0.22
        mix = limit(mix)
    else:
        mix = music
    sf.write(os.path.join(folder, "mix.wav"), mix.astype(np.float32), SR, subtype="FLOAT")
    peak = np.max(np.abs(mix))
    print(f"soundtrack: {LENGTH:.2f} s, peak {20 * np.log10(peak):.1f} dBFS")


if __name__ == "__main__":
    main()
