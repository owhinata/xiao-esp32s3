# model/

Training and evaluation tools of the throat-microphone swallowing indication
detector "M4" (a small CNN on 40 log-mel bands, 0-4000 Hz, of 1.0 s windows
every 0.25 s; three seeds averaged; hysteresis enter 0.85 / exit 0.65 and a
0.5 s refractory period), with the recordings it was trained on. The
detector's output is an *indication* of swallowing for the user's own notes.
It is not a medical device and makes no judgement or diagnosis.

The files come from the author's repository zaitaku-mealpace; a few
scripts were extended here for the experimental feature variants below
(`ORIGIN.md` lists the edited and added files). The copied comments,
messages and decision records are in Japanese.

## Layout

| Path | Contents |
|---|---|
| `analysis/` | the scripts, their tests, the mel matrices, `models/m4-0038.npz` (the M4 model), `models/m4-f200.npz`, `models/m4-f500.npz`, `models/m4-ms.npz`, `models/m4-heater-w10.npz`, `models/m4-shift-d2e20.npz`, `models/m4-shift-d2e10.npz`, `models/m4-t4mm-2.npz`, `models/m4-t4mm-3.npz`, `models/m4-t4mm-4.npz` and `models/m4-t4mm-5.npz` (experimental variants) |
| `tools/throat_check.py` | reading and checking a throat-microphone session (used by `analysis/features.py`) |
| `docs/` | evaluation rules (`evaluation.md`), session format (`data-schema.md`), recording protocol, the decision records the code checks or implements (`decisions/`), the markers of the one-time evaluation-side scoring (`log/`) |
| `data/` | the recordings (not in Git) |
| `.venv/` | the Python environment (not in Git) |

The scripts take the repository root as the parent of `analysis/` (this
directory), so run them from `model/`.

## Data

`data/raw/<yyyymmdd>-<HHMMSS>_<subject>_<cond>/` is one session
(`docs/data-schema.md`). The throat-microphone sessions (`meta.json` `fw`
= `pc-throat`) hold `throat.wav` (48 kHz, 2 ch, 16 bit; the left channel is
used, decimated to 16 kHz), `throat_chunks.csv` (sample index and PC time of
each block), `events.csv` (`t_ms,label,note`: `o start` begins the scored
range, `s` is a swallow marker; `t`, `c`, `n` other markers) and
`meta.json`. `cond` is `meal` or one of the condition sessions (`quiet`,
`water`, `saliva`, `talk`, `cough`, `neck`). Earlier sessions of other
milestones (IMU, detector firmware) are in the same directory; the M4 tools
skip them. `data/sample/` is a 10 s example of the format.

M4 training side (`analysis/fixed_eval.py` `M4_EXPECTED_TRAIN`, decision
0037): the 21 condition sessions of 2026-10-11/12 and the 5 meals of
2026-10-25 to 10-28. Evaluation side (`M4_EXPECTED_EVAL`): the 4 meals of
2026-10-30 to 11-01.

## Environment

```
python3 -m venv model/.venv
model/.venv/bin/pip install --index-url https://download.pytorch.org/whl/cpu torch==2.14.1+cpu
model/.venv/bin/pip install numpy==2.5.3 scipy==1.18.1 scikit-learn==1.9.1 librosa==1.0.0 matplotlib==3.11.2
```

Use `-B`, so no `__pycache__` is written beside the scripts (one test
starts a child interpreter with `-I`, which still writes
`analysis/__pycache__/`; it is ignored by Git).

## Tests

```
cd model
.venv/bin/python -B -m unittest discover -s analysis   # 452 tests, about 3 minutes
.venv/bin/python -B -m unittest discover -s tools      # 10 tests
```

The tests use synthetic data in temporary directories, not `data/`.

## Training and evaluation

```
cd model
.venv/bin/python -B analysis/m4_compare.py data/raw [--figures docs/log/<dir>]
.venv/bin/python -B analysis/m4_compare.py data/raw --final-model analysis/models/<name>.npz
```

- The first command compares 25 candidate rows (classifier C1-C5 x
  post-processing P0-P4) by cross-validation on the training side only
  (folds by collection day) and prints a Markdown report. It takes about
  2.5 hours of CPU (81 CNN trainings).
- `--final-model` trains the configuration `fixed_eval.M4_CONFIG` (which
  must equal the `M4-CONFIG:` line of `docs/decisions/0038`) on all training
  sessions, saves it, reads it back and prints its sha256. It refuses an
  existing output file. About 16 minutes (41 minutes of CPU, 4.7 GiB of
  memory); with the same package versions it reproduces
  `analysis/models/m4-0038.npz` bit for bit.
- Both refuse to start when a tracked file of the Git repository has an
  uncommitted change (the repository is the whole xiao-esp32s3 tree), so
  that the report's commit reproduces it.
- `--smoke` (the dry run) only works while `M4_EXPECTED_TRAIN` is `None`.
- `analysis/m4_final_eval.py data/raw` scores evaluation-side sessions
  recorded by the source's device (`detect.csv`); it stops here because the
  marker `docs/log/m4-final-49.txt` exists.

The training labels: a window is positive when its centre is in
`[t, t + 1.0]` after a swallow marker `t`, not used in the 0.5 s around
that, negative otherwise (decision 0014). Counting: a swallow is found when
a positive window's centre is in `[t - 0.5, t + 1.5]`; false indications
per minute are runs of positive windows outside those intervals per minute
of the rest (`docs/evaluation.md`, decision 0011).

## Experimental feature variants

The CNN feature set names the edges and the number of its mel bands
(`features_np.CNN_MEL`):

| set | bands | range |
|---|---|---|
| `mfe40` (the M4 set) | 40 | 0-4000 Hz |
| `mfe40f200`, `mfe40f500` | 40 | 200 / 500-4000 Hz (the mains hum below left out) |
| `mfe40h6000`, `mfe40h8000` | 40 | 0-6000 / 0-8000 Hz |
| `mfe47h6000`, `mfe53h8000` | 47 / 53 | 0-6000 / 0-8000 Hz (about `mfe40`'s band width on the mel scale) |

Framing, pre-emphasis, window, FFT, HTK scale and the log are the same;
only the mel matrix differs (`analysis/mel<bands>_htk_<low>_<high>.npy`,
built by `make_features_np_consts.py`). The CNN input is 98 frames x the
set's band count; every network of `m4_arch.py` averages over frequency, so
it takes any width, and a saved model's per-band mean / std have the set's
width. A model's `config` string names its set (`set=mfe40f200 ...`), and
`m4_infer` (`Detector`, `model_prob` callers) computes that set's features.
AudioStudio loads models of `mfe40`, `mfe40f200` and `mfe40f500` only.

`analysis/m4_variant.py` runs a variant with the otherwise identical 0038
configuration (`classifier=cnn seeds=0,1,2 hard_negative=none post=hyst
enter=0.85 exit=0.65 cap_s=none refractory_s=0.5`) on the training-side
sessions only (`M4_EXPECTED_TRAIN`; the evaluation side is not opened). It
is not the recorded M4 result: `fixed_eval.M4_CONFIG`, the 0037 / 0038
lines, `m4_compare.py --final-model` and `m4_final_eval.py` still take only
`set=mfe40`.

```
cd model
.venv/bin/python -B analysis/m4_variant.py data/raw --set mfe40f200 --cv
.venv/bin/python -B analysis/m4_variant.py data/raw --set mfe40f200 --final-model analysis/models/m4-f200.npz
.venv/bin/python -B analysis/m4_variant.py data/raw --hum analysis/models/m4-0038.npz analysis/models/m4-f200.npz analysis/models/m4-f500.npz
```

- `--cv`: the cross-validation of the candidate C4 x P2 of `m4_compare.py`
  (folds by collection day, 18 CNN trainings, about an hour), with the
  numbers at the configuration's operating point and at the point the rule
  picks from the P2 grid. `--set mfe40 --cv` repeats the recorded C4 x P2
  numbers.
- `--final-model`: trains on all training sessions, saves, reads back and
  prints the sha256 (about 16 minutes); refuses an existing file and the set
  `mfe40` (that is `m4_compare.py --final-model`).
- `--hum`: each model over the training-side `quiet` sessions as recorded,
  with the 50 Hz line at -7 dB, and with the hum lines 50-450 Hz removed
  (FFT of the whole 16 kHz signal, +-3 Hz around each multiple of 50 Hz);
  prints the median probability and the fraction of windows at or above
  0.85. The edited signals stay in memory. The quiet sessions are in every
  model's training data.
- `--allow-dirty` runs although tracked files have uncommitted changes; the
  report says so.

### AudioStudio recordings

`analysis/studio.py` reads an AudioStudio recording (16 kHz mono 16-bit
WAV and its `<name>.marks.csv`) as a session. Copy the recording's two
files into `data/studio/<name>/` (not in Git). Labels follow the
application's reading of the marks (`MarkReview.cs`): an indication without
a `false` mark, and every `swallow` mark, is a swallow (a `swallow` mark
near a hit is the same swallow); `other` marks and `setup` rows (the
detector setup the application ran) give no label; the window labels are those of a
throat-microphone session. Windows are 1.0 s every 0.25 s from the start of
the range, all inside it; the features come from the 16 kHz samples (no
48 kHz step). A spec `DIR@A:B` takes only the seconds `[A, B)`.

```
cd model
R=data/studio/<name>
.venv/bin/python -B analysis/m4_variant.py data/raw --models analysis/models/m4-0038.npz --test $R
.venv/bin/python -B analysis/m4_variant.py data/raw --set mfe40 --cv --extra $R@0:42 --extra-weight 10 --test $R@42:
.venv/bin/python -B analysis/m4_variant.py data/raw --set mfe40 --final-model analysis/models/<name>.npz --extra $R --extra-weight 10 --test $R
```

- `--extra SPEC` (repeatable) adds a recording to the training side of
  every cross-validation fold and of the final model; the folds stay those
  of the training-side sessions, and an extra recording is never a
  validation session. `--extra-weight W` puts the loss weight `W` on its
  windows (the `sample_weight` path of `hard_negative=w3.0`; the positive
  weight still counts windows). With `--extra`, `--set mfe40 --final-model`
  is allowed: the model's config is the 0038 line and loads with the
  unchanged inference code and AudioStudio, but it is not the recorded M4
  model.
- `--test SPEC` (repeatable) scores recordings: with `--cv` by each fold's
  models (mean of the seeds), with `--final-model` by the saved model, and
  with `--models M.npz ...` by the given models without training. It prints
  per recording the windows, the indications (rising edges of the
  post-processing output), the fraction of windows at or above 0.85, and the
  median probability inside and outside the intervals `[t, t + 7 s)` of the
  indications marked `false`.
- `--studio-pos A:B` (with `--extra`; seconds, `A < B`, default `0:1.0`;
  write `--studio-pos=-0.2:0.4` when `A` is negative) moves the positive
  windows of the AudioStudio recordings, whose mark sits on the swallow:
  the windows whose centre is in `[t + A, t + B]` of a swallow `t` are
  positive, the windows `[t, t + 1.0]` would make positive and no such
  range holds are unused (never negative), and the unused margin
  `[t - 0.5, t + 1.5]` stays (`studio.window_labels`). The
  throat-microphone sessions keep their labels. The `--test` recordings
  are labelled the same way, but no `--test` number reads window labels.
  The report prints the range and the extra recordings' positive / unused
  window counts.

### Front-end set mfe40ms

`mfe40ms` is `analysis/mains_spike.py` on the 16 kHz signal, then `mfe40`.
The front-end limits short bursts in the band above about 450 Hz that come
back at the same place of every mains period (seen with a hand on or near
an electric heater), and leaves sound that is not synchronous with the
mains alone: at a burst phase it limits the signal to twice a reference
level, but takes away no more than the burst its template expects there,
so a swallow that falls on a burst phase keeps what it has above the
expected burst. It is causal and runs from the first sample of the signal (of
a session, of a recording, of a stream); the output is the input delayed
by 80 samples (5 ms) wherever it does not act. The module docstring gives
the algorithm and constants; `MainsSpike` is the per-sample reference for
ports, `apply` the same over a whole signal. A model of this set names
`set=mfe40ms` in its config; `m4_infer.model_prob` scores its features,
`Detector` (which takes windows) and AudioStudio reject it, since the
front-end has to run on the stream before the windows are cut. AudioStudio
has the front-end as its **Spike filter** switch (a C# port of
`MainsSpike`, checked against it) before the `mfe40` models it loads.

```
.venv/bin/python -B analysis/m4_variant.py data/raw --set mfe40ms --cv --final-model analysis/models/m4-ms.npz --test $R
.venv/bin/python -B analysis/m4_variant.py data/raw --front analysis/models/m4-0038.npz --test $R [--test ...] \
    [--front-param current] [--front-param ALPHA=1/16 ...]
```

`analysis/models/m4-ms.npz` was trained with earlier constants of the
front-end (template rate `ALPHA = 1/16`, now `1/8`, and the limit without
the bound by the expected burst, `SPREAD`); it was not retrained, so its
training input differs from what `mfe40ms` now computes.

`--front M.npz` (an `mfe40` model, no training) scores the model on its own
and behind the front-end, once per `--front-param` case (`NAME=VALUE,...`
of the constants `ALPHA`, `MARGIN`, `LIMIT`, `SPREAD`, `WARMUP`, `QUANT_STEP`,
`FLOOR_GAIN2`, `ENV_TAU`, `PERIOD_RATE`, values as numbers or fractions;
`current` or none: the module's constants), and prints:

- per touch of each `--test` recording: the time from the touch's start
  until the probability stays below 0.85 and below 0.5 (window centres),
  the indications from 0.5 s before the touch to 1 s after it, and the
  fraction of the touch's windows at or above 0.85. The touches are found
  offline (`sync_touches`, non-causal, only to measure the causal
  front-end): the 500-4000 Hz envelope folded over 12 mains periods every
  5 ms, the per-bin median over the periods, its top 10 % against its lower
  half above 11 dB, runs of at least 2 s;
- the probability at each swallow of each recording (the highest in its
  counting interval) and the swallows found. The recording's windows start
  at its sample 0, every 0.25 s; the front-end's output is read 80 samples
  late, as AudioStudio reads it, so a window holds the output for the raw
  samples of the same window. A short or light swallow's probability
  depends on where the 0.25 s grid falls (on AudioStudio's live stream the
  grid starts with the stream, not with the recording): judge it over
  several grid offsets, not one;
- the training-side swallow check, on the `water` and `saliva` condition
  sessions and the first meal (10 sessions, 162 swallows; in the model's
  training data): swallows found, false indications, the mean probability
  of the positive windows, and the change of their 500-4000 Hz energy by
  the front-end (mean and lowest, dB). About 1 minute per case.

### Shift augmentation and grid sensitivity

`analysis/m4_shift.py` (through `m4_variant.py`) trains the CNN on windows
off the 0.25 s grid and measures how much a model depends on where the
grid falls relative to a swallow.

```
.venv/bin/python -B analysis/m4_variant.py data/raw --set mfe40 --cv --grid-cv --shift random:4
.venv/bin/python -B analysis/m4_variant.py data/raw --set mfe40 --shift random:4 --final-model analysis/models/m4-shift-r4e20.npz
.venv/bin/python -B analysis/m4_variant.py data/raw --grid analysis/models/m4-0038.npz --test $R [--test ...] [--grid-train]
```

- `--shift dense:K[:E]`: the training windows are those at the offsets
  `0.25 s * p / K` (`p = 0 .. K-1`, `K` one of 1, 2, 4, 5, 8, 10) of the
  grid, every offset once per epoch, for `E` epochs (default 20; `E = 20 / K`
  keeps the plain fit's number of optimizer steps). `--shift random:K[:E]`:
  per epoch one offset per grid position, drawn uniformly among that
  position's usable offsets (the plain number of windows and steps per
  epoch). Each window is labelled by the rule above applied to its own
  centre. Network, optimiser (Adam 1e-3), batch 64 and the per-band
  normalisation (from the 0.25 s grid's windows) are those of
  `compare.cnn_fit`; the positive weight is negatives / positives over the
  usable shifted windows. `dense:1` is `compare.cnn_fit` exactly. Validation
  and scoring stay on the 0.25 s grid. With `--shift`, `--set mfe40
  --final-model` is allowed; the model's config is the unchanged 0038 line
  (it loads in AudioStudio as it is), so the augmentation is named by the
  file name (`m4-shift-<name>.npz`) and the report only.
- `--grid-cv` (with `--cv`): each fold's models (mean of the seeds) score
  their validation sessions at window positions every 25 ms. Per swallow:
  the highest probability of the windows whose centre is in `[t - 0.5,
  t + 1.5]`, the span (positions there with p >= 0.85, times 25 ms) and in
  how many of the 10 grid phases the post-processing (run over the whole
  stream of that phase) finds it. Printed as aggregates (median and 10th
  percentile of the span, share below 250 ms, share found in all 10 phases,
  detection averaged over the phases), with the fraction of the windows
  outside the swallows at or above 0.85 and the false indications per
  minute averaged over the phases; all, meals, condition sessions.
- `--grid M.npz ...` (no training): the same over the `--test` recordings
  (whole recordings; per swallow, plus the indications inside the touches
  of `sync_touches`), and with `--grid-train` over the training-side
  sessions (in-sample for a model trained on them). The probabilities
  come from PyTorch's forward of the saved weights.

### CNN architectures

`analysis/m4_arch.py` (through `m4_variant.py --arch NAME`) trains other
CNN architectures on the same input, so that the network can use how long
a sound lasts (the M4 CNN's receptive field is 18 frames and its global
mean drops duration):

| arch | network | parameters |
|---|---|---|
| `base` | the M4 CNN: conv 1->8->16->32 (3x3, ReLU, max-pool 2 after the first two), mean over time and frequency, linear | 5921 |
| `mm` | base's convolutions, mean over frequency, `[mean, max]` over time (64), linear | 5953 |
| `t4mm` | base's convolutions, max-pool 2, conv4 32->32 (3x3, ReLU; receptive field 38 frames), head as `mm` | 15201 |
| `tcmm` | base's convolutions, mean over frequency, two 1-D convolutions over time (32->32, kernel 5, dilation 1 and 2, ReLU; receptive field 66 frames), head as `mm` | 16257 |

```
.venv/bin/python -B analysis/m4_variant.py data/raw --set mfe40 --arch t4mm --cv [--grid-cv] [--extra $R ...] [--test $R ...]
.venv/bin/python -B analysis/m4_variant.py data/raw --set mfe40 --arch t4mm --final-model analysis/models/m4-t4mm.npz [--extra $R ...] [--test $R]
```

- Training is `compare.cnn_fit` with the architecture's network (Adam
  1e-3, batch 64, 20 epochs, seeds 0, 1, 2, the positive weight, the
  determinism and 4 threads unchanged); `--extra-weight` works,
  `--shift` is refused with an `--arch` other than `base`. Default `base`:
  the reports and saved files are those without `--arch`.
- A saved model of another architecture has `arch=NAME` at the end of its
  config string. `--models`, `--front`, `--grid` and `--hum` read the arch
  from the file and score by its network (`m4_arch.load_model` /
  `model_prob`, numpy; `--grid` by PyTorch). `m4_infer` (the device path)
  rejects such a file; AudioStudio loads a `t4mm` file and rejects the
  other architectures. With `--arch`, `--set mfe40
  --final-model` is allowed.

## The evaluation side

The M4 evaluation side has been scored once (2026-11-01, the marker in
`docs/log/`). Do not use those sessions, or any session dated after
`M4_TRAIN_CUTOFF` (2026-10-28), for training, threshold or configuration
choice: `m4_compare.py` does not open them (not even `meta.json`). Choose
anything new by cross-validation on the training side, and score a new
held-out set, fixed before it is looked at, only once.

## Privacy

The recordings are the user's own meal and speech audio. Keep them only in
`model/data/`. Do not print, plot, upload or summarise their audio content
or samples; the scripts print only aggregate numbers (counts, durations,
rates). The figures of `--figures` draw meal sessions only as window-level
summaries. No tool here uses the network.
