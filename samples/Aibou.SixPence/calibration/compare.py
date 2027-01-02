"""Compare independent, pitch-matched probes. No reference samples written or reused."""
import argparse
import subprocess
from pathlib import Path

import numpy as np
import soundfile as sf
from scipy.signal import find_peaks

RATE = 48000
SWITCHES = {"BM": 6, "N": 1, "BN-": 37, "NM-": 19}
# Rounded inward from video captions. Split before listening to any synthesized probes.
# BM25 and BM100 have separate takes; otherwise the last third is reserved.
TAKES = [
    ("BM", 25, 5, 25, "fit"), ("BM", 25, 29, 60, "hold"),
    ("BM", 33, 64, 91), ("BM", 50, 95, 112), ("BM", 75, 116, 142),
    ("BM", 100, 146, 167, "fit"), ("N", 25, 171, 184), ("N", 50, 188, 202),
    ("N", 75, 206, 223), ("N", 100, 227, 255), ("BN-", 50, 259, 291),
    ("BN-", 100, 295, 313), ("NM-", 100, 317, 341), ("BM", 100, 345, 380, "hold"),
]
BANDS = [75, 160, 315, 630, 1250, 2500, 5000, 9000]
NOTES = np.arange(40, 89)
F0 = 440 * 2 ** ((NOTES - 69) / 12)
F = np.fft.rfftfreq(16384, 1 / RATE)


def spectrum(x):
    y = np.fft.rfft(x * np.hanning(len(x))[:, None], 16384, axis=0)
    return (abs(y) ** 2).mean(axis=1)


def pitches(p):
    """Greedily explain spectral peaks by up to four distinct harmonic series."""
    peaks = find_peaks(p, height=p.max() * .0025)[0]
    peaks = peaks[(F[peaks] >= 77) & (F[peaks] < 5100)]
    if not len(peaks):
        return [], 0
    freq, power = F[peaks], p[peaks]
    h = np.rint(freq / F0[:, None])
    hit = (h >= 1) & (h <= 18) & (abs(freq - F0[:, None] * h) < np.maximum(4, freq * .021))
    weights = hit / np.maximum(1, h) ** .46
    left = power.copy()
    notes = []
    for _ in range(4):
        # Avoid diagnosing a subharmonic on the strength of one loud overtone.
        support = (hit & (left > .008 * power.sum())).sum(axis=1)
        scores = (weights @ np.sqrt(left)) * np.where(support >= 2, 1., .61)
        i = np.argmax(scores)
        if left[hit[i]].sum() < power.sum() * .072:
            break
        notes.append(int(NOTES[i]))
        left[hit[i]] = 0
        weights[abs(NOTES - NOTES[i]) <= 1] = 0
        if left.sum() < .15 * power.sum():
            break
    return sorted(notes), 1 - left.sum() / power.sum()


def rms_db(x):
    return 10 * np.log10((x ** 2).mean() + 1.e-14)


def features(x, notes):
    body = x[1920:9600]
    p = spectrum(body)
    b = np.histogram(F, BANDS, weights=p)[0]
    db = 10 * np.log10(np.maximum(.001, b / b.sum()))
    fundamental = 440 * 2 ** ((notes[0] - 69) / 12)
    mask = abs(F - fundamental) < max(14, fundamental * .04)
    # A harmonic-richness proxy, not a sine-wave THD measurement.
    overtones = 10 * np.log10((p[(F > 1.5 * fundamental) & (F < 9000)].sum() + 1.e-8)
                              / (p[mask].sum() + 1.e-8))
    level = rms_db(body)
    crest = 20 * np.log10(np.max(abs(body))) - level
    return np.r_[db, level, crest, rms_db(x[:1920]) - level,
                 rms_db(x[10080:14400]) - level, overtones]


def events(x, start, stop):
    # 30 ms spectral flux with 10 ms stride, aligned to the leading edge.
    y = x[int(start * RATE):int(stop * RATE)]
    frames = np.lib.stride_tricks.sliding_window_view(y, 1440, axis=0)[::480]
    mag = abs(np.fft.rfft(frames * np.hanning(1440), axis=2)[:, :, 2:235]).mean(axis=1)
    flux = np.maximum(0, np.diff(mag ** .55, axis=0)).sum(axis=1)
    attacks = find_peaks(flux, distance=14, prominence=.45 * np.std(flux))[0]
    chosen = []
    for i in attacks[np.argsort(-flux[attacks])]:
        if i < 3 or i + 31 >= len(frames) or any(abs(i - j) < 33 for j, *_ in chosen):
            continue
        z = y[(i+1)*480:(i+31)*480]
        notes, coverage = pitches(spectrum(z[1920:9600]))
        if coverage < .66 or not notes or rms_db(z) < -34:
            continue
        # No impossible simultaneous voicings (particularly notes below A2).
        if any(n < base for n, base in zip(notes, [40, 45, 50, 55])):
            continue
        isolated = not np.any((attacks > i) & (attacks <= i + 29))
        chosen.append((i, notes, features(z, notes), isolated))
        if len(chosen) == 12:
            break
    return chosen


def extract(path, split):
    x, rate = sf.read(path, always_2d=True)
    assert rate == RATE and x.shape[1] == 2
    tests = []
    for switch, volume, a, b, *fixed in TAKES:
        if fixed and fixed[0] != split:
            continue
        if not fixed:
            cut = a + 2 * (b - a) / 3
            if split == "fit":
                b = cut
            else:
                a = cut
        for i, notes, ref, isolated in events(x, a, b):
            tests.append((switch, volume, notes, ref, isolated, a + (i + 1) / 100))
    return tests


def run(exe, tests, velocity=.8, full=False):
    lines = [f"{SWITCHES[s]} {1 if full else v / 100} {velocity} " + " ".join(map(str, n))
             for s, v, n, *_ in tests]
    keys = list(dict.fromkeys(lines))
    raw = subprocess.check_output([str(Path(exe).resolve())], input=("\n".join(keys) + "\n").encode())
    probes = np.frombuffer(raw, dtype="<f4").reshape(len(keys), 14400, 2)
    lookup = {k: features(y, [int(k.split()[3])]) for k, y in zip(keys, probes)}
    return np.array([lookup[k] for k in lines])


def report(tests, probe, detail):
    ref = np.array([r[3] for r in tests])
    groups = sorted(set((s, v) for s, v, *_ in tests))
    print("wiring %   n  mono ref/body   sim/body    MAE     bias 75-160 ... 5-9k (dB)")
    for s, v in groups + [(s, 0) for s in SWITCHES] + [("ALL", 0)]:
        m = np.array([(s == "ALL" or s == r[0]) and (not v or v == r[1]) for r in tests])
        if not m.any():
            continue
        dif = probe[m, :7] - ref[m, :7]
        print(f"{s:3} {v:3} {sum(m):3} {sum(b and len(t[2]) == 1 for b,t in zip(m,tests)):3} "
              f"{ref[m,7].mean():8.1f} {probe[m,7].mean():9.1f} {abs(dif).mean():8.2f}  "
              + " ".join(f"{i:5.1f}" for i in dif.mean(axis=0)))
    for i, name in enumerate(["crest", "attack", "decay", "overtone"], 8):
        m = np.array([r[4] if i == 10 else len(r[2]) == 1 if i == 11 else True for r in tests])
        print(f"{name:9} n={sum(m)} ref {np.median(ref[m,i]):.2f} sim {np.median(probe[m,i]):.2f}"
              f" paired MAE {abs(probe[m,i]-ref[m,i]).mean():.2f}")
    if detail:
        for row, p in zip(tests, probe):
            print(f"{row[5]:6.2f} {row[0]} {row[1]} {row[2]}: "
                  f"{np.rint(row[3][:7]).astype(int)} / {np.rint(p[:7]).astype(int)}")


if __name__ == "__main__":
    ap = argparse.ArgumentParser()
    ap.add_argument("reference")
    ap.add_argument("probe")
    ap.add_argument("--split", choices=["fit", "hold"], default="fit")
    ap.add_argument("--detail", action="store_true")
    ap.add_argument("--full", action="store_true")
    args = ap.parse_args()
    tests = extract(args.reference, args.split)
    report(tests, run(args.probe, tests, full=args.full), args.detail)
