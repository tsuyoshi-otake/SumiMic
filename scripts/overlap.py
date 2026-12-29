"""Offline evaluation with Zhang et al., speechocean762 (OpenSLR 101, CC BY 4.0).
See VERIFICATION.md for the three commands. No recordings go into the app.
"""
import argparse
import csv
import io
import tarfile
from pathlib import Path

import numpy as np
import soundfile as sf
from pystoi import stoi
from scipy import signal

# Fixed before inference. Two girls and two boys as targets, plus four
# different children as distractors. Use disjoint speakers in each half.
GIRLS = [92, 5414, 149, 3021]
BOYS = [5551, 2034, 48, 1502]
WOMEN = [9640, 9611, 2380, 9645]
MEN = [1293, 9619, 2355, 9634]
# Disjoint from the original cases. Same-gender pairs first, then mixed.
PAIRS = [
    (93, 112), (1061, 49), (2014, 3075), (5017, 3083), (5406, 5428), (3027, 133),
    (1469, 3), (1046, 1075), (1050, 1465), (3012, 3014), (3007, 5015), (5029, 5220),
    (6, 44), (1042, 1076), (3631, 3060), (5432, 5547),
]
RATE = 16000
DELAY = 384 * 3 + 189  # VoxStream and both sample rate converters at 48 kHz


def normal(x):
    y = x - x.mean()
    return y / y.std()


def fade(x):
    ramp = np.linspace(0, 1, 160)
    x[:160] *= ramp
    x[-160:] *= ramp[::-1]
    return x


def trim(data):
    x, sr = sf.read(io.BytesIO(data))
    if sr != RATE or x.ndim != 1:
        raise ValueError("Expected 16 kHz mono")
    z = signal.sosfilt(signal.butter(3, 85, fs=sr, btype="high", output="sos"), x)
    frames = z[:len(z) // 160 * 160].reshape(-1, 160)
    active = np.flatnonzero(frames.std(axis=1) > .18 * z.std())
    if not active.size:
        return np.zeros(0)
    y = z[max(active[0] - 4, 0) * 160:(active[-1] + 5) * 160]
    return fade(normal(y)) if y.size > RATE * .35 else np.zeros(0)


def utterances(archive, speakers=None):
    if speakers is None:
        speakers = GIRLS + BOYS + WOMEN + MEN
    files, utterances = {}, {}
    with tarfile.open(archive, "r|gz") as corpus:
        for item in corpus:
            if not item.isfile():
                continue
            name = Path(item.name)
            if name.name == "spk2utt":
                for line in corpus.extractfile(item).read().decode().splitlines():
                    speaker, *ids = line.split()
                    utterances[int(speaker)] = sorted(ids)
            elif name.suffix == ".WAV" and int(name.stem[:5]) in speakers:
                files[name.stem] = corpus.extractfile(item).read()

    def clip(ids, seconds):
        samples = np.concatenate([trim(files[u]) for u in ids])[:RATE * seconds]
        if len(samples) != RATE * seconds:
            raise ValueError("Short recording")
        return normal(fade(samples))

    result = {}
    for k in speakers:
        ids = utterances[k]
        result[k] = clip(ids[:6], 3), clip(ids[6:13], 4), clip(ids[13:], 4)
    return result


def room(x, seed):
    h = np.zeros(4800)
    h[0] = 1
    h[[226, 430, 671, 1048]] = [.35, -.25, .15, .10]
    h[800:] += np.random.default_rng(seed).normal(size=4000) * .008 * np.exp(-np.arange(4000) / 1050)
    return normal(signal.fftconvolve(x, h)[:len(x)])


def scenarios(target, kid, woman, man, second):
    silence = np.zeros_like(kid)
    burst = silence.copy()
    for start, end in [(9600, 20000), (32800, 36320), (43200, 59680)]:
        burst[start:end] = fade(kid[start:end].copy())
    yield "kid", target, kid
    yield "woman", target, woman
    yield "man", target, man
    yield "soft", target, kid * 10**(-9/20)
    yield "loud", target, kid * 10**(6/20)
    yield "interrupt", target, burst
    yield "two", target, normal(kid + second)
    yield "room", room(target, 2), room(kid, 5)
    yield "solo", target, silence
    yield "absent", silence, kid


def prepare_pairs(folder, archive):
    """One identical mixture per pair. Swap the three-second enrollment and scoring labels."""
    speakers = [person for pair in PAIRS for person in pair]
    assert len(set(speakers)) == 32 and not set(speakers).intersection(GIRLS + BOYS + WOMEN + MEN)
    data = utterances(archive, speakers)
    inputs = folder / "set"
    inputs.mkdir(parents=True, exist_ok=True)
    for i, pair in enumerate(PAIRS):
        group = "G" if i < 6 else "B" if i < 12 else "X"
        a, b = [signal.resample_poly(data[s][1], 3, 1) for s in pair]
        gain = min(.04, .8 / abs(a + b).max())
        for j, (t, o) in enumerate([(a, b), (b, a)]):
            sample = data[pair[j]][0]
            for suffix, waveform in [("voice", .04*sample), ("ref", gain*t), ("other", gain*o),
                                     ("mix", gain*(a+b))]:
                waveform.astype("<f4").tofile(inputs / f"{group}{i:02}{j}_pair.{suffix}")


def prepare_controls(folder):
    """Preserve levels and the profile when removing one speaker from each pair."""
    output = folder / "controls" / "set"
    output.mkdir(parents=True, exist_ok=True)
    for name in ("B060", "B100", "G000", "G030", "X120", "X140"):
        source = folder / "set" / (name + "_pair")
        for label, keep in (("solo", "ref"), ("absent", "other")):
            samples = source.with_suffix("." + keep).read_bytes()
            for suffix in ("voice", "mix", "ref", "other"):
                if suffix == "voice":
                    raw = source.with_suffix(".voice").read_bytes()
                else:
                    raw = samples if suffix in ("mix", keep) else bytes(len(samples))
                (output / f"{name}_{label}.{suffix}").write_bytes(raw)


def prepare(folder, archive):
    inputs = folder / "set"
    inputs.mkdir(parents=True, exist_ok=True)
    voices = utterances(archive)
    for j in range(4):
        a, b = (GIRLS, BOYS) if j % 2 == 0 else (BOYS, GIRLS)
        for role, speaker in zip("CFM", [a[j], WOMEN[j], MEN[j]]):
            sample, target, _ = voices[speaker]
            others = [b[j] if role == "C" else a[j], WOMEN[j ^ (role == "F")],
                      MEN[j ^ (role == "M")], a[j ^ 1] if role == "C" else b[j]]
            assert len({speaker, *others}) == 5
            for tag, t, o in scenarios(target, *(voices[k][2] for k in others)):
                name = f"{role}{j}_{tag}"
                x, y = [signal.resample_poly(z, 3, 1) for z in (t, o)]
                gain = min(.04, .8 / abs(x + y).max())
                for suffix, data in [("voice", sample * .04), ("ref", gain*x),
                                     ("other", gain*y), ("mix", gain*(x+y))]:
                    data.astype("<f4").tofile(inputs / f"{name}.{suffix}")


def db(v):
    return 10 * np.log10(max(v, 1e-16))


def sdr(x, y):
    scaled = x * ((x @ y) / (x @ x))
    err = y - scaled
    return db((scaled @ scaled) / max(err @ err, 1e-16))


def scores(x, b, y):
    if x.shape != y.shape or not np.isfinite(y).all():
        raise ValueError("Invalid inference output")
    if not x.any():
        return [None] * 5 + [db((y @ y) / (b @ b))]
    full = [sdr(x, y), stoi(x[::3], y[::3], RATE)]
    if not b.any():
        return full + [None] * 4

    def active(v):
        return np.mean(v.reshape(-1, 960) ** 2, axis=1) > .003**2

    mask = np.repeat(active(x) & active(b), 960)
    if mask.sum() < 4800:
        raise ValueError("Insufficient simultaneous speech")
    t, o, z = x[mask], b[mask], y[mask]
    # Fit y ≈ a*target + c*other. This measures only correlated leakage.
    a, c = np.linalg.solve([[t @ t, t @ o], [t @ o, o @ o]], [t @ z, o @ z])
    return full + [sdr(t, z), db(a*a) - db(c*c), db(a*a), db(c*c)]


def report(folder):
    fields = ["si_sdr", "stoi", "overlap_si_sdr", "rejection_db", "target_db", "other_db"]
    with (folder / "scores.csv").open("w", newline="") as out:
        writer = csv.writer(out)
        writer.writerow(["case", "mode", *fields])
        for path in sorted((folder / "set").glob("*.mix")):
            x, b = [np.fromfile(path.with_suffix(ext), "<f4").astype(float) for ext in (".ref", ".other")]
            for mode in ("standard", "focus", "multitalker"):
                if mode == "multitalker" and not (folder / mode).is_dir():
                    continue
                y = np.fromfile(folder / mode / path.stem, "<f4").astype(float)
                writer.writerow([path.stem, mode, *scores(x, b, y[DELAY:DELAY + len(x)])])


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("command", choices=["prepare", "pairs", "controls", "report"])
    parser.add_argument("directory", type=Path)
    parser.add_argument("--archive", type=Path)
    args = parser.parse_args()
    if args.command in ("prepare", "pairs"):
        if not args.archive:
            parser.error("--archive is required to prepare the mixtures")
        (prepare_pairs if args.command == "pairs" else prepare)(args.directory, args.archive)
    elif args.command == "controls":
        prepare_controls(args.directory)
    else:
        report(args.directory)
