"""生成随程序分发的两枚原创离线钟琴音效（16 位单声道 WAV）。"""
import math
import random
import struct
import wave
from pathlib import Path

OUT = Path(__file__).resolve().parent.parent / "assets" / "chimes"
RATE = 44100


def save(name, buf):
    OUT.mkdir(parents=True, exist_ok=True)
    with wave.open(str(OUT / name), "wb") as wav:
        wav.setnchannels(1)
        wav.setsampwidth(2)
        wav.setframerate(RATE)
        wav.writeframes(b"".join(struct.pack("<h", int(max(-1.0, min(1.0, v)) * 32767)) for v in buf))


def jingle():
    length = 2.15
    notes = [659.25, 659.25, 659.25, 698.46, 880.0, 783.99]
    starts = [0.00, 0.30, 0.60, 0.92, 1.24, 1.58]
    durations = [0.26, 0.26, 0.34, 0.34, 0.36, 0.52]
    amps = [0.82, 0.65, 0.92, 0.8, 0.9, 0.85]
    buf = [0.0] * int(RATE * length)
    for hz, start_t, dur, amp in zip(notes, starts, durations, amps):
        start = int(start_t * RATE)
        for i in range(int(dur * RATE)):
            if start + i >= len(buf):
                break
            t = i / RATE
            attack = min(1.0, t / 0.008)
            decay = math.exp(-6.8 * t / dur)
            p = 2 * math.pi * hz * t
            bell = math.sin(p) + 0.36 * math.sin(2.03 * p) + 0.16 * math.sin(3.92 * p)
            buf[start + i] += 0.105 * attack * decay * bell * amp
    rnd = random.Random(1225)
    for i in range(len(buf)):
        t = i / RATE
        env = max(0.0, math.sin(t * 15.0 + math.sin(t * 4.1) * 2.0)) ** 14.0 * 0.008
        buf[i] += (rnd.random() * 2.0 - 1.0) * env
    save("sleigh_bells_v1.wav", buf)


def sparkle():
    length = 1.25
    notes = [1046.5, 1318.51, 1567.98, 2093.0]
    starts = [0.0, 0.075, 0.15, 0.25]
    durations = [0.42, 0.42, 0.48, 0.85]
    buf = [0.0] * int(RATE * length)
    for hz, start_t, dur in zip(notes, starts, durations):
        start = int(start_t * RATE)
        for i in range(int(dur * RATE)):
            if start + i >= len(buf):
                break
            t = i / RATE
            env = math.exp(-6.2 * t / dur) * min(1.0, t / 0.006)
            p = 2 * math.pi * hz * t
            buf[start + i] += 0.075 * env * (math.sin(p) + 0.3 * math.sin(2.71 * p))
    save("gift_sparkle_v1.wav", buf)


if __name__ == "__main__":
    jingle()
    sparkle()
    for path in sorted(OUT.glob("*.wav")):
        print(path.name, path.stat().st_size)
