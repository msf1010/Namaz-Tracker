"""Generates a gentle two-note reminder chime as 16-bit mono WAV."""
import math, os, struct, wave

OUT = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..", "src", "Namaz.App", "Assets", "chime.wav")
RATE = 44100
DURATION = 1.45
notes = [(523.25, 0.0, 0.55), (783.99, 0.24, 0.95), (1046.50, 0.24, 0.32)]

frames = []
for i in range(int(RATE * DURATION)):
    t = i / RATE
    sample = 0.0
    for freq, start, gain in notes:
        lt = t - start
        if lt < 0:
            continue
        env = math.exp(-lt * 3.4) * min(1.0, lt / 0.012)
        tone = math.sin(2 * math.pi * freq * lt) + 0.32 * math.sin(2 * math.pi * freq * 2 * lt) \
            + 0.12 * math.sin(2 * math.pi * freq * 3 * lt)
        sample += env * gain * tone
    sample /= 1.44
    sample = max(-1.0, min(1.0, sample))
    frames.append(struct.pack("<h", int(sample * 32767)))

os.makedirs(os.path.dirname(OUT), exist_ok=True)
with wave.open(OUT, "wb") as wav:
    wav.setnchannels(1)
    wav.setsampwidth(2)
    wav.setframerate(RATE)
    wav.writeframes(b"".join(frames))
print(f"wrote {OUT} ({os.path.getsize(OUT)/1024:.1f} KB)")
