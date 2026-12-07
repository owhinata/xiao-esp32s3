#!/usr/bin/env python3
# SPDX-License-Identifier: MIT
"""Writes the test fixtures of the M4 swallow detector from its Python code.

Run with the interpreter of the model directory (numpy only); --mealpace is
this repository's model/ (or a zaitaku-mealpace checkout, which has no
variant models):

    ../../model/.venv/bin/python tools/make_m4_fixtures.py \
        --mealpace ../../model --out tests/AudioStudio.Core.Tests/Fixtures

It imports features_np, m4_infer, postprocess and led_rule from
<mealpace>/analysis and reads the weights analysis/models/m4-0038.npz and,
when they are there, the experimental variants' weights (VARIANTS). It
writes nothing into that directory (no bytecode either). All signals are
synthetic: formulas and a fixed-seed generator, written out as the samples
the C# tests read.

Files written to --out:
  m4_reference.npz  reference_signal() (float64), its mfe40, the probability
                    of each seed and of the ensemble.
  m4_windows.npz    synthetic int16 windows, their mfe40 and probabilities.
  m4_stream.npz     a 30 s int16 signal and Detector.step's probability,
                    positive and LED of every window; and the same signal
                    with some windows marked invalid, through model_prob,
                    PostStepper and LedStepper.
  m4_post.npz       probability sequences through PostStepper with several
                    settings, and window sequences through LedStepper.
  m4_configs.json   configuration strings and what parse_config makes of them.
  m4_variant_<set>.npz  for each variant model: the reference signal's and
                    the synthetic windows' (those of m4_windows.npz) features
                    and probabilities, and the probability, positive and LED
                    of every window of the stream of m4_stream.npz through
                    its Detector.
  m4_mains_spike.npz  when <mealpace>/analysis/mains_spike.py is there (it
                    also needs scipy): a 24 s int16 signal (hum, a noise
                    floor, bursts twice per mains period with a wobbling
                    amplitude from 3 to 14 s, two broadband transients, three
                    swallow-like bursts), the front-end's output (apply over
                    the signal and MainsSpike.Delay zeros after it), the
                    probability, positive and LED of every window of the
                    output read Delay samples late (the delay compensated)
                    through the M4 Detector, the raw signal's probabilities,
                    a 6 s signal at 60 Hz with its output at 60 Hz, and the
                    front-end's constants.
  m4_t4mm_model.npz, m4_t4mm.npz  when <mealpace>/analysis/m4_arch.py is
                    there: a model file of the experimental architecture
                    t4mm (m4_arch.save_model; the configuration of
                    m4-0038.npz with " arch=t4mm", m4_arch.random_params
                    from a fixed-seed generator for the seeds 0, 1, 2, and
                    the normalisation of m4-0038.npz; not trained), and the
                    probability of each seed and of the ensemble
                    (m4_arch.model_prob) of the reference signal, of the
                    synthetic windows of m4_windows.npz and of every window
                    of the stream of m4_stream.npz.
  m4_h100m3.npz     the stream of m4_stream.npz at the form h100m3 of
                    zaitaku-mealpace's device (a hop of 1600 samples, the
                    causal mean of the last 3 window probabilities before
                    the post-processing, a green hold of 1900 ms):
                    Detector(hop_s=0.1, mean_n=3, led_hold_ms=1900) of
                    m4-0038.npz gives the probability (before the mean),
                    positive and LED of every window, causal_mean the mean;
                    and, when m4_arch.py and analysis/models/m4-t4mm-4.npz
                    are there, the same for that model (the device's), its
                    probabilities from m4_arch.model_prob through
                    causal_mean, PostStepper(hop_s=0.1) and
                    LedStepper(hold_ms=1900).
  m4_embedding.npz  the values the final linear layer of seed 0 takes (the
                    window inspector's map): for the synthetic windows of
                    m4_windows.npz, their mfe40 normalised with seed 0's
                    mean and std (float32), and that seed's input of its
                    linear layer, of m4-0038.npz (base: the 32 channel
                    means of conv3) and, when m4_arch.py and
                    analysis/models/m4-t4mm-4.npz are there, of that model
                    (t4mm: the 32 means and the 32 maxima over time),
                    with that seed's probability; the forward is the one
                    of features_np.cnn_forward / m4_arch.forward stopped
                    before the linear layer, checked to give the same
                    probability.
"""

import argparse
import json
import sys
from pathlib import Path
from types import SimpleNamespace

sys.dont_write_bytecode = True

SR = 16000
WINDOW = 16000
HOP = 4000
# The form h100m3 (zaitaku-mealpace device/unoq/detector.py, trial_params).
H100_HOP = 1600
H100_HOP_MS = 100
H100_MEAN_N = 3
H100_HOLD_MS = 2000 - H100_HOP_MS
# The experimental CNN sets (features_np.CNN_MEL) and their weights in
# analysis/models/ (model/analysis/m4_variant.py).
VARIANTS = (("mfe40f200", "m4-f200.npz"), ("mfe40f500", "m4-f500.npz"))


def load(mealpace: Path):
    sys.path.insert(0, str(mealpace / "analysis"))
    import numpy as np
    import features_np
    import led_rule
    import m4_infer
    import postprocess

    return np, features_np, m4_infer, postprocess, led_rule


def to_int16(np, x):
    return np.clip(np.round(np.asarray(x) * 32768.0), -32768, 32767).astype(np.int16)


def seed_probs(np, m4, model, M):
    """The probability of each seed alone, and of the ensemble."""
    cfg = model["cfg"]
    out = []
    for s in cfg["seeds"]:
        single = dict(model)
        single["cfg"] = dict(cfg, seeds=(s,))
        out.append(float(m4.model_prob(single, np.asarray(M)[None])[0]))
    return out, float(m4.model_prob(model, np.asarray(M)[None])[0])


def event(np, rng, n_total):
    """A synthetic burst: a chirp, filtered noise or clicks under an envelope."""
    x = np.zeros(n_total)
    n = int(SR * rng.uniform(0.05, 0.6))
    s = int(rng.integers(0, n_total - n))
    tt = np.arange(n) / SR
    kind = int(rng.integers(0, 3))
    if kind == 0:
        f0, f1 = 10 ** rng.uniform(1.5, 3.5), 10 ** rng.uniform(1.5, 3.5)
        b = np.sin(2 * np.pi * (f0 * tt + (f1 - f0) * tt * tt / (2 * tt[-1])))
    elif kind == 1:
        b = rng.standard_normal(n)
        k = int(rng.integers(1, 60))
        b = np.convolve(b, np.ones(k) / k, "same")
        b /= np.abs(b).max()
    else:
        b = np.zeros(n)
        b[:: int(rng.integers(20, 800))] = 1.0
    env = np.hanning(n) ** rng.uniform(0.3, 3.0)
    x[s : s + n] = 10 ** rng.uniform(-3, -0.3) * env * b
    return x


def find_events(np, fnp, det, rng, want):
    """1 s windows of bursts, picked by the probability bands in `want`
    ((low, high) -> count), in the order the generator finds them."""
    found = {band: [] for band in want}
    for _ in range(20000):
        x = event(np, rng, WINDOW)
        if rng.uniform() < 0.5:
            x = x + event(np, rng, WINDOW)
        q = to_int16(np, np.clip(x, -1, 1))
        p = det.prob(fnp.mfe40((q / 32768.0).astype(np.float32)))
        for band, n in want.items():
            if band[0] <= p < band[1] and len(found[band]) < n:
                found[band].append(q)
        if all(len(found[b]) == n for b, n in want.items()):
            break
    return found


def main():
    ap = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    ap.add_argument("--mealpace", required=True, type=Path)
    ap.add_argument("--out", required=True, type=Path)
    a = ap.parse_args()
    mealpace = a.mealpace.resolve()
    out = a.out.resolve()
    if out == mealpace or mealpace in out.parents:
        ap.error("--out must not be inside the zaitaku-mealpace checkout")
    np, fnp, m4, post, led = load(mealpace)
    out.mkdir(parents=True, exist_ok=True)

    model = m4.load_model(mealpace / "analysis" / "models" / "m4-0038.npz")
    det = m4.Detector(model)
    cfg = model["cfg"]

    # (a) the reference signal of features_np.
    sig = fnp.reference_signal()
    M = fnp.mfe40(sig)
    seeds, p = seed_probs(np, m4, model, M)
    np.savez_compressed(
        out / "m4_reference.npz",
        signal=sig.astype(np.float64),
        mfe40=M,
        seed_prob=np.array(seeds, dtype=np.float64),
        prob=np.float64(p),
    )

    # (b) synthetic int16 windows.
    t = np.arange(WINDOW) / SR
    rng = np.random.default_rng(20261127)
    names, wins = [], []

    def add(name, x):
        names.append(name)
        wins.append(to_int16(np, np.clip(x, -1, 1)))

    add("zeros", np.zeros(WINDOW))
    add("sine 440 Hz -6 dBFS", 0.5 * np.sin(2 * np.pi * 440 * t))
    add("sines 150 + 2300 Hz", 0.2 * np.sin(2 * np.pi * 150 * t) + 0.05 * np.sin(2 * np.pi * 2300 * t + 1.0))
    add("chirp 50..4000 Hz", 0.3 * np.sin(2 * np.pi * (50 * t + (4000 - 50) * t * t / 2)))
    add("white noise -30 dBFS", 0.0316 * rng.standard_normal(WINDOW))
    add("quiet noise", 3e-4 * rng.standard_normal(WINDOW))
    add("full-scale square 100 Hz", np.sign(np.sin(2 * np.pi * 100 * t + 0.1)))
    bursts = find_events(np, fnp, det, rng, {(0.95, 1.01): 1, (0.65, 0.85): 1})
    add("burst (high)", bursts[(0.95, 1.01)][0] / 32768.0)
    add("burst (between exit and enter)", bursts[(0.65, 0.85)][0] / 32768.0)
    W = np.stack(wins)
    mfe, probs, sp = [], [], []
    for w in W:
        Mw = fnp.mfe40((w / 32768.0).astype(np.float32))
        s_, p_ = seed_probs(np, m4, model, Mw)
        mfe.append(Mw)
        probs.append(p_)
        sp.append(s_)
    np.savez_compressed(
        out / "m4_windows.npz",
        names=np.array(names),
        windows=W,
        mfe40=np.stack(mfe),
        prob=np.array(probs),
        seed_prob=np.array(sp),
    )

    # (c) a 30 s stream: digital silence, a stretch of quiet noise, and bursts.
    n = 30 * SR
    x = np.zeros(n)
    x[12 * SR : 20 * SR] = 2e-4 * rng.standard_normal(8 * SR)
    picks = find_events(np, fnp, det, rng, {(0.97, 1.01): 6, (0.6, 0.85): 3})
    places = {  # seconds -> burst: close pairs reach the refractory period
        2.0: picks[(0.97, 1.01)][0],
        3.0: picks[(0.97, 1.01)][1],
        7.0: picks[(0.6, 0.85)][0],
        9.0: picks[(0.97, 1.01)][2],
        9.5: picks[(0.6, 0.85)][1],
        14.0: picks[(0.97, 1.01)][3],
        18.0: picks[(0.97, 1.01)][4],
        18.75: picks[(0.6, 0.85)][2],
        24.0: picks[(0.97, 1.01)][5],
    }
    for at, q in places.items():
        i = int(at * SR)
        x[i : i + WINDOW] += q / 32768.0
    stream = to_int16(np, np.clip(x, -1, 1))
    k_n = 1 + (n - WINDOW) // HOP
    d = m4.Detector(model)
    stream_rows = []
    for k in range(k_n):
        seg = (stream[k * HOP : k * HOP + WINDOW] / 32768.0).astype(np.float32)
        p_, pos, led_, _ = d.step(seg, k * 250)
        stream_rows.append((p_, pos, led_))
    # The same windows with some invalid (as if samples were lost there).
    invalid = np.zeros(k_n, dtype=bool)
    for lo, hi in ((10, 14), (34, 35), (70, 76)):
        invalid[lo:hi] = True
    ps = post.PostStepper(cfg["enter"], cfg["exit"], cfg["cap_s"], cfg["refractory_s"])
    ls = led.LedStepper()
    pos_inv, led_inv = [], []
    for k in range(k_n):
        v = not invalid[k]
        q = ps.step(stream_rows[k][0], v, k * m4.HOP_S)
        pos_inv.append(int(q))
        led_inv.append(ls.step(k * 250, q))
    np.savez_compressed(
        out / "m4_stream.npz",
        signal=stream,
        prob=np.array([r[0] for r in stream_rows], dtype=np.float64),
        positive=np.array([r[1] for r in stream_rows], dtype=np.int64),
        led=np.array([r[2] for r in stream_rows], dtype=np.int64),
        invalid=invalid,
        positive_invalid=np.array(pos_inv, dtype=np.int64),
        led_invalid=np.array(led_inv, dtype=np.int64),
    )

    # (d) PostStepper and LedStepper on hand-made sequences.
    cases = [
        # name, enter, exit, cap_s, refractory_s, probabilities, valid
        ("enter and exit", 0.85, 0.65, None, None,
         [0.1, 0.84, 0.85, 0.7, 0.65, 0.64, 0.9, 0.2, 0.86, 0.66, 0.1], None),
        ("an invalid window ends a run and cannot start one", 0.85, 0.65, None, None,
         [0.9, 0.9, 0.9, 0.95, 0.95, 0.2, 0.99, 0.99], [1, 1, 0, 1, 1, 1, 0, 1]),
        ("refractory suppression", 0.85, 0.65, None, 0.5,
         [0.9, 0.9, 0.1, 0.9, 0.1, 0.1, 0.9, 0.2, 0.1, 0.1, 0.9, 0.9, 0.1], None),
        ("a suppressed run restarts the refractory period", 0.85, 0.65, None, 0.5,
         [0.9, 0.1, 0.9, 0.1, 0.9, 0.1, 0.1, 0.1, 0.9, 0.9], None),
        ("invalid windows inside the refractory period", 0.85, 0.65, None, 0.5,
         [0.9, 0.9, 0.9, 0.9, 0.2, 0.9, 0.9], [1, 0, 1, 1, 1, 0, 1]),
        ("cap of a run", 0.85, 0.65, 1.5, None,
         [0.9] * 9 + [0.1, 0.9, 0.9, 0.7, 0.66, 0.65, 0.9, 0.9, 0.5], None),
        ("cap and refractory", 0.85, 0.65, 2.0, 0.5,
         [0.9] * 10 + [0.1, 0.1, 0.9, 0.9, 0.1, 0.1, 0.1, 0.9] + [0.9] * 9, None),
        ("exit equal to enter", 0.5, 0.5, 2.5, 0.5,
         [0.5, 0.49, 0.5, 0.5, 0.1, 0.1, 0.1, 0.6, 0.6, 0.6] + [0.7] * 12, None),
    ]
    rng_post = np.random.default_rng(7)
    cases.append(("random", 0.85, 0.65, 2.0, 0.5,
                  list(rng_post.uniform(0, 1, 400)),
                  list((rng_post.uniform(0, 1, 400) > 0.05).astype(int))))
    cases.append(("random, the device's settings", 0.85, 0.65, None, 0.5,
                  list(rng_post.beta(0.3, 0.3, 400)),
                  list((rng_post.uniform(0, 1, 400) > 0.03).astype(int))))
    arrays = {"names": np.array([c[0] for c in cases])}
    for i, (_, enter, exit_, cap, refr, probs_, valid) in enumerate(cases):
        valid = [1] * len(probs_) if valid is None else valid
        st = post.PostStepper(enter, exit_, cap, refr)
        res = [st.step(p_, bool(v), k * post.HOP_S) for k, (p_, v) in enumerate(zip(probs_, valid))]
        nan = float("nan")
        arrays[f"c{i}/settings"] = np.array(
            [enter, exit_, nan if cap is None else cap, nan if refr is None else refr])
        arrays[f"c{i}/prob"] = np.array(probs_, dtype=np.float64)
        arrays[f"c{i}/valid"] = np.array(valid, dtype=bool)
        arrays[f"c{i}/positive"] = np.array(res, dtype=bool)
    led_cases = [
        ([0, 250, 500, 750, 1000, 1250, 1500, 1750, 2000, 2250, 2500], [0, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0]),
        ([0, 250, 2000, 2001, 3750, 3751, 9000], [1, 0, 0, 0, 0, 0, 0]),
        ([100, 200, 300], [0, 0, 0]),
        ([0, 1750, 1751, 3501, 3502], [1, 0, 1, 0, 0]),
    ]
    for i, (w, p_) in enumerate(led_cases):
        st = led.LedStepper()
        arrays[f"led{i}/window_t_ms"] = np.array(w, dtype=np.int64)
        arrays[f"led{i}/positive"] = np.array(p_, dtype=np.int64)
        arrays[f"led{i}/led"] = np.array([st.step(a_, b_) for a_, b_ in zip(w, p_)], dtype=np.int64)
    np.savez_compressed(out / "m4_post.npz", **arrays)

    # Configuration strings.
    base = "set=mfe40 classifier=cnn seeds=0,1,2 hard_negative=none post=hyst threshold=- enter=0.85 exit=0.65 cap_s=none refractory_s=0.5"
    texts = [
        base,
        model["config"],
        base.replace("seeds=0,1,2", "seeds=0"),
        base.replace("cap_s=none", "cap_s=2.0"),
        base.replace("cap_s=none", "cap_s=1.5").replace("refractory_s=0.5", "refractory_s=none"),
        base.replace("hard_negative=none", "hard_negative=w3.0"),
        "set=mfe40 classifier=cnn seeds=0 hard_negative=none post=none threshold=0.5 enter=- exit=- cap_s=none refractory_s=none",
        "set=a52 classifier=lr seeds=- hard_negative=none post=hyst threshold=- enter=0.7 exit=0.4 cap_s=none refractory_s=none",
        base.replace("cap_s=none", "cap_s=3.0"),
        base.replace("refractory_s=0.5", "refractory_s=1.0"),
        base.replace("seeds=0,1,2", "seeds=0,1"),
        base.replace("set=mfe40", "set=a52"),
        base.replace("enter=0.85", "enter=x"),
        base.replace("threshold=-", "threshold=0.5"),
        "set=mfe40 classifier=cnn seeds=0 hard_negative=none post=none threshold=0.5 enter=0.8 exit=- cap_s=none refractory_s=none",
        "set=mfe40 classifier=cnn seeds=0 hard_negative=none post=none threshold=0.5 enter=- exit=- cap_s=2.0 refractory_s=none",
        base.replace(" refractory_s=0.5", ""),
        base.replace("set=mfe40 classifier=cnn", "classifier=cnn set=mfe40"),
        base.replace(" ", "  ", 1),
        base + " extra=1",
        base.replace("enter=0.85", "enter=0.85=1"),
        base.replace("set=mfe40", "set=mfe40f200"),
        base.replace("set=mfe40", "set=mfe40f500"),
        base.replace("set=mfe40", "set=mfe40f100"),
        base.replace("set=mfe40", "set=mfe40f200").replace("classifier=cnn", "classifier=lr"),
    ]
    rows = []
    for text in texts:
        try:
            c = m4.parse_config(text)
        except ValueError:
            rows.append({"text": text, "ok": False})
            continue
        rows.append({
            "text": text,
            "ok": True,
            "set": c["set"],
            "kind": c["kind"],
            "seeds": list(c["seeds"]),
            "hard_negative": c["hard_negative"],
            "post": c["post"],
            "threshold": c["threshold"],
            "enter": c["enter"],
            "exit": c["exit"],
            "cap_s": c["cap_s"],
            "refractory_s": c["refractory_s"],
        })
    (out / "m4_configs.json").write_text(json.dumps(rows, indent=1) + "\n", encoding="utf-8")

    # (e) the variant models, on the same signals.
    written = []
    for set_name, file_name in VARIANTS:
        path = mealpace / "analysis" / "models" / file_name
        if not path.exists():
            continue
        vm = m4.load_model(path)
        if vm["cfg"]["set"] != set_name:
            raise SystemExit(f"{file_name}: set {vm['cfg']['set']}, not {set_name}")
        vd = m4.Detector(vm)
        rM = fnp.mfe(sig, set_name)
        r_seeds, r_p = seed_probs(np, m4, vm, rM)
        w_mfe, w_prob, w_sp = [], [], []
        for w in W:
            Mw = fnp.mfe((w / 32768.0).astype(np.float32), set_name)
            s_, p_ = seed_probs(np, m4, vm, Mw)
            w_mfe.append(Mw)
            w_prob.append(p_)
            w_sp.append(s_)
        rows_v = []
        for k in range(k_n):
            seg = (stream[k * HOP : k * HOP + WINDOW] / 32768.0).astype(np.float32)
            p_, pos, led_, _ = vd.step(seg, k * 250)
            rows_v.append((p_, pos, led_))
        np.savez_compressed(
            out / f"m4_variant_{set_name}.npz",
            config=np.array(vm["config"]),
            ref_mfe=rM,
            ref_seed_prob=np.array(r_seeds, dtype=np.float64),
            ref_prob=np.float64(r_p),
            win_mfe=np.stack(w_mfe),
            win_prob=np.array(w_prob),
            win_seed_prob=np.array(w_sp),
            stream_prob=np.array([r[0] for r in rows_v], dtype=np.float64),
            stream_positive=np.array([r[1] for r in rows_v], dtype=np.int64),
            stream_led=np.array([r[2] for r in rows_v], dtype=np.int64),
        )
        written.append(f"{set_name} ({sum(r[1] for r in rows_v)} positive stream windows)")

    # (f) the mains-synchronous spike front-end (model/analysis/mains_spike.py).
    if (mealpace / "analysis" / "mains_spike.py").exists():
        import mains_spike as ms

        D = (ms.LP_TAPS - 1) // 2
        rng_ms = np.random.default_rng(20261128)

        def spiky(seconds, mains, burst_from, burst_to, amp):
            n_ = int(seconds * SR)
            tt = np.arange(n_) / SR
            x_ = (2e-3 * np.sin(2 * np.pi * mains * tt) + 4e-4 * np.sin(2 * np.pi * 3 * mains * tt + 0.3)
                  + 3e-4 * rng_ms.standard_normal(n_))
            period = SR / mains
            k = 0
            while True:
                c = burst_from * SR + 37.0 + k * period / 2
                i = int(c)
                if i + 24 >= min(n_, burst_to * SR):
                    break
                a_ = amp * (0.55 + 0.45 * np.sin(2 * np.pi * 14.3 * i / SR))
                x_[i : i + 24] += a_ * np.hanning(24) * rng_ms.standard_normal(24)
                k += 1
            return x_

        def transient(x_, at, length, amp):
            i, L = int(at * SR), int(length * SR)
            x_[i : i + L] += amp * np.hanning(L) * rng_ms.standard_normal(L)

        def front(q, mains):
            x_ = (q / 32768.0).astype(np.float32)
            return ms.apply(np.concatenate((x_, np.zeros(D, np.float32))), mains_hz=mains)

        x = spiky(24.0, 50.02, 3.0, 14.0, 0.005)
        transient(x, 8.0, 0.3, 0.01)
        transient(x, 16.0, 0.4, 0.01)
        picks = find_events(np, fnp, det, rng_ms, {(0.97, 1.01): 3})
        for at, q in zip((10.0, 17.5, 20.0), picks[(0.97, 1.01)]):
            i = int(at * SR)
            x[i : i + WINDOW] += 4.0 * q / 32768.0
        sig_ms = to_int16(np, np.clip(x, -1, 1))
        y = front(sig_ms, 50.0)
        k_ms = 1 + (len(sig_ms) - WINDOW) // HOP
        d_on, d_off = m4.Detector(model), m4.Detector(model)
        on_rows, raw_prob = [], []
        for k in range(k_ms):
            seg = y[D + k * HOP : D + k * HOP + WINDOW]
            p_, pos, led_, _ = d_on.step(seg, k * 250)
            on_rows.append((p_, pos, led_))
            raw = (sig_ms[k * HOP : k * HOP + WINDOW] / 32768.0).astype(np.float32)
            raw_prob.append(d_off.step(raw, k * 250)[0])
        sig60 = to_int16(np, np.clip(spiky(6.0, 60.03, 1.0, 6.0, 0.005), -1, 1))
        np.savez_compressed(
            out / "m4_mains_spike.npz",
            signal=sig_ms,
            output=y.astype(np.float32),
            prob=np.array([r[0] for r in on_rows], dtype=np.float64),
            positive=np.array([r[1] for r in on_rows], dtype=np.int64),
            led=np.array([r[2] for r in on_rows], dtype=np.int64),
            raw_prob=np.array(raw_prob, dtype=np.float64),
            signal60=sig60,
            output60=front(sig60, 60.0).astype(np.float32),
            constants=np.array([
                ms.LP_HZ, ms.LP_TAPS, ms.ENV_TAU, ms.HUM_Q, ms.REFRACTORY, ms.PERIOD_TOL,
                ms.PERIOD_RATE, ms.ALPHA, ms.QUANT_STEP, ms.MARGIN, ms.LIMIT, ms.FLOOR_GAIN2,
                ms.F_INIT, ms.WARMUP, ms.SPREAD], dtype=np.float64),
        )
        written.append(
            f"mains spike ({k_ms} windows, {sum(r[1] for r in on_rows)} positive with the front-end, "
            f"{sum(p_ >= cfg['enter'] for p_ in raw_prob)} raw windows >= enter)")

    # (g) the experimental architecture t4mm (model/analysis/m4_arch.py).
    if (mealpace / "analysis" / "m4_arch.py").exists():
        import m4_arch

        rng_t4 = np.random.default_rng(20261129)
        nets = {}
        for s in cfg["seeds"]:
            nets[s] = SimpleNamespace(
                params=m4_arch.random_params("t4mm", rng_t4),
                mean=model["arrays"][f"s{s}/mean"],
                std=model["arrays"][f"s{s}/std"],
            )
        t4_path = out / "m4_t4mm_model.npz"
        m4_arch.save_model(t4_path, m4_arch.arch_config(model["config"], "t4mm"), nets)
        tm = m4_arch.load_model(t4_path)

        def t4_probs(X):
            """(seeds, windows) probabilities of each seed alone, and the ensemble's."""
            sp_ = [m4_arch.model_prob({**tm, "cfg": dict(tm["cfg"], seeds=(s,))}, X)
                   for s in tm["cfg"]["seeds"]]
            return np.stack(sp_), m4_arch.model_prob(tm, X)

        X_win = np.stack(mfe)
        X_stream = np.stack([
            fnp.mfe40((stream[k * HOP : k * HOP + WINDOW] / 32768.0).astype(np.float32))
            for k in range(k_n)
        ])
        r_sp, r_p = t4_probs(M[None])
        w_sp, w_p = t4_probs(X_win)
        s_sp, s_p = t4_probs(X_stream)
        np.savez_compressed(
            out / "m4_t4mm.npz",
            config=np.array(tm["config"]),
            ref_seed_prob=r_sp[:, 0].astype(np.float64),
            ref_prob=np.float64(r_p[0]),
            win_prob=w_p.astype(np.float64),
            win_seed_prob=np.ascontiguousarray(w_sp.T, dtype=np.float64),
            stream_prob=s_p.astype(np.float64),
            stream_seed_prob=np.ascontiguousarray(s_sp.T, dtype=np.float64),
        )
        written.append(
            f"t4mm (stream probabilities {s_p.min():.3f} to {s_p.max():.3f}, "
            f"windows {w_p.min():.3f} to {w_p.max():.3f})")

    # (h) the form h100m3, on the stream of (c).
    k_h = 1 + (n - WINDOW) // H100_HOP
    segs_h = [
        (stream[k * H100_HOP : k * H100_HOP + WINDOW] / 32768.0).astype(np.float32)
        for k in range(k_h)
    ]
    d_h = m4.Detector(model, hop_s=H100_HOP_MS / 1000, mean_n=H100_MEAN_N, led_hold_ms=H100_HOLD_MS)
    rows_h = [d_h.step(seg, k * H100_HOP_MS)[:3] for k, seg in enumerate(segs_h)]
    prob_h = np.array([r[0] for r in rows_h], dtype=np.float64)
    h100 = {
        "prob": prob_h,
        "mean": post.causal_mean(prob_h, H100_MEAN_N),
        "positive": np.array([r[1] for r in rows_h], dtype=np.int64),
        "led": np.array([r[2] for r in rows_h], dtype=np.int64),
    }
    t4mm_path = mealpace / "analysis" / "models" / "m4-t4mm-4.npz"
    if (mealpace / "analysis" / "m4_arch.py").exists() and t4mm_path.exists():
        import m4_arch

        tm4 = m4_arch.load_model(t4mm_path)
        tcfg = tm4["cfg"]
        X_h = np.stack([fnp.mfe40(seg) for seg in segs_h])
        tp = m4_arch.model_prob(tm4, X_h).astype(np.float64)
        tq = post.causal_mean(tp, H100_MEAN_N)
        ps_h = post.PostStepper(tcfg["enter"], tcfg["exit"], tcfg["cap_s"], tcfg["refractory_s"],
                                hop_s=H100_HOP_MS / 1000)
        ls_h = led.LedStepper(hold_ms=H100_HOLD_MS)
        tpos = [ps_h.step(q_, True, k * (H100_HOP_MS / 1000)) for k, q_ in enumerate(tq)]
        h100.update({
            "t4mm_prob": tp,
            "t4mm_mean": tq,
            "t4mm_positive": np.array(tpos, dtype=np.int64),
            "t4mm_led": np.array([ls_h.step(k * H100_HOP_MS, q_) for k, q_ in enumerate(tpos)], dtype=np.int64),
        })
        written.append(f"h100m3 m4-t4mm-4 ({sum(tpos)} positive windows)")
    np.savez_compressed(out / "m4_h100m3.npz", **h100)
    written.append(f"h100m3 m4-0038 ({k_h} windows, {int(h100['positive'].sum())} positive)")

    # (i) the input of the final linear layer of seed 0 (the window inspector's map).
    def penultimate(arch, params, Z):
        """(B, 32) or (B, 64): forward of arch up to the linear layer, as
        features_np.cnn_forward (base) and m4_arch.forward (t4mm) compute it."""
        x = np.asarray(Z, dtype=np.float32)[:, None, :, :]
        for k in range(3):
            x = fnp._conv3x3(x, params[f"conv{k + 1}.weight"], params[f"conv{k + 1}.bias"])
            x = np.maximum(x, 0.0)
            if k < 2:
                x = fnp._maxpool2(x)
        if arch == "base":
            return x.mean(axis=(2, 3))
        x = fnp._conv3x3(fnp._maxpool2(x), params["conv4.weight"], params["conv4.bias"])
        x = np.maximum(x, 0.0).mean(axis=3)
        return np.concatenate((x.mean(axis=2), x.max(axis=2)), axis=1)

    def embedding(arch, arrays, forward):
        s0 = 0
        names_ = [k for k in arrays if k.startswith(f"s{s0}/") and k not in (f"s{s0}/mean", f"s{s0}/std")]
        params = {k[len(f"s{s0}/"):]: arrays[k] for k in names_}
        Z = ((np.stack(mfe) - arrays[f"s{s0}/mean"]) / arrays[f"s{s0}/std"]).astype(np.float32)
        g = penultimate(arch, params, Z)
        z = g @ params["fc.weight"].T[:, 0] + params["fc.bias"][0]
        p_ = 1.0 / (1.0 + np.exp(-z.astype(np.float64)))
        if not np.array_equal(p_, forward(params, Z)):
            raise SystemExit(f"{arch}: the forward stopped before the linear layer does not give its probability")
        return Z, g.astype(np.float32), p_

    emb = {}
    Zb, gb, pb = embedding("base", model["arrays"], fnp.cnn_forward)
    emb.update({"normalized": Zb, "base_embedding": gb, "base_prob": pb})
    if (mealpace / "analysis" / "m4_arch.py").exists() and t4mm_path.exists():
        import m4_arch

        tm4 = m4_arch.load_model(t4mm_path)
        Zt, gt, pt = embedding("t4mm", tm4["arrays"], lambda prm, Z: m4_arch.forward("t4mm", prm, Z))
        if not np.array_equal(Zt, Zb):
            emb["t4mm_normalized"] = Zt
        emb.update({"t4mm_embedding": gt, "t4mm_prob": pt})
        written.append(f"embedding t4mm (values {gt.min():.3f} to {gt.max():.3f})")
    np.savez_compressed(out / "m4_embedding.npz", **emb)
    written.append(f"embedding base (values {gb.min():.3f} to {gb.max():.3f})")

    print(
        f"variants: {', '.join(written) or 'none'}", file=sys.stderr)
    print(
        f"stream: {k_n} windows, {sum(pos_ok for _, pos_ok, _ in stream_rows)} positive, "
        f"{sum(pos_inv)} positive with the invalid windows; written to {out}",
        file=sys.stderr,
    )


if __name__ == "__main__":
    main()
