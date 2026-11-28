"""Checks a soundtrack by numbers (it can't be listened to here): level per bar, low/mid/high balance, stereo width,
and a spectrogram picture (BMP) to see the sections.

    python -I tools/demo-video/inspect_audio.py <file.wav> [<spectrogram.bmp>]
"""
import struct
import sys

import numpy as np
import soundfile as sf

BAR = 4 * 60 / 110


def bmp(path, rgb):
    h, w, _ = rgb.shape
    row = (w * 3 + 3) & ~3
    data = bytearray()
    for y in range(h - 1, -1, -1):
        line = rgb[y, :, ::-1].astype(np.uint8).tobytes()
        data += line + b"\0" * (row - w * 3)
    header = struct.pack("<2sIHHI", b"BM", 54 + len(data), 0, 0, 54)
    info = struct.pack("<IiiHHIIiiII", 40, w, h, 1, 24, 0, len(data), 2835, 2835, 0, 0)
    with open(path, "wb") as f:
        f.write(header + info + data)


def main():
    x, sr = sf.read(sys.argv[1])
    mono = x.mean(axis=1)
    print(f"{len(x) / sr:.2f} s, peak {20 * np.log10(np.abs(x).max()):.1f} dBFS, dc {x.mean():.5f}")
    side = (x[:, 0] - x[:, 1]) / 2
    print(f"side/mid ratio {np.sqrt(np.mean(side ** 2)) / np.sqrt(np.mean(mono ** 2)):.2f}")
    n = int(BAR * sr)
    print("bar  rms(dB)  low<150  mid  high>4k (dB, relative)")
    for b in range(int(len(x) / n) + 1):
        seg = mono[b * n:(b + 1) * n]
        if len(seg) < 1000:
            break
        spec = np.abs(np.fft.rfft(seg * np.hanning(len(seg)))) ** 2
        f = np.fft.rfftfreq(len(seg), 1 / sr)
        total = spec.sum() + 1e-12
        low = spec[f < 150].sum() / total
        high = spec[f > 4000].sum() / total
        rms = 20 * np.log10(np.sqrt(np.mean(seg ** 2)) + 1e-9)
        print(f"{b + 1:3d}  {rms:6.1f}  {10 * np.log10(low + 1e-9):6.1f}  {10 * np.log10(1 - low - high + 1e-9):6.1f}  {10 * np.log10(high + 1e-9):6.1f}")
    if len(sys.argv) > 2:
        hop, win = 512, 2048
        frames = (len(mono) - win) // hop
        cols = []
        for i in range(0, frames, max(1, frames // 1600)):
            seg = mono[i * hop:i * hop + win] * np.hanning(win)
            cols.append(np.abs(np.fft.rfft(seg)))
        s = np.array(cols).T
        f = np.fft.rfftfreq(win, 1 / sr)
        # Log frequency axis, 30 Hz - 16 kHz, 400 rows.
        rows = np.geomspace(30, 16000, 400)
        idx = np.searchsorted(f, rows)
        img = 20 * np.log10(s[idx] + 1e-6)
        img = np.clip((img - img.max() + 80) / 80, 0, 1)[::-1]
        rgb = np.stack([img ** 0.7 * 255, img ** 1.2 * 230, img ** 2.2 * 255], axis=2)
        # Bar lines.
        for b in range(1, 38):
            c = int(b * BAR * sr / hop / max(1, frames // 1600))
            if c < rgb.shape[1]:
                rgb[:, c] = [60, 60, 60] if b % 4 else [120, 120, 120]
        bmp(sys.argv[2], rgb)


if __name__ == "__main__":
    main()
