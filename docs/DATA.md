# Detailed data — bluray-geometry-calibration

**English** | [简体中文](DATA.zh-CN.md)

This is the detailed measurement supplement to the short [README](../README.md).
It preserves all campaigns, per-run tables and caveats behind the summary numbers.

**Turn a Blu-ray drive into a geometry probe — no camera, no photo target.**

This is an experiment for **DiscImageStudio (DIS)** calibration: can a drive's own
sector-completion timing recover the spiral geometry well enough to replace the
usual photo-calibration workflow?

The short answer:

- **Repeatability: yes, around 0.01 mm.** A 60-point fixed run reached **0.0083 mm**
  weighted RMS; a 40-point run reached **0.0107 mm**. Across 40 repeat sessions the
  typical value is **0.011–0.016 mm** (mean ≈0.0134 mm).
- **Absolute accuracy: not yet.** Timing alone still has a **~0.55 % scale
  ambiguity** (≈0.32 mm at the outer edge) and no independent metrology reference.
  It can generate and cross-check a DIS preset, but it cannot yet replace the
  absolute anchor that photo calibration provides.

> **Status: experimental, one drive, one disc family.** This is a repeatability
> study, not a traceable calibration. Read the limits before using it for
> production media.

---

## The result in one screen

| what | result |
|---|---|
| best 60-point fixed session | **0.00833 mm** weighted RMS |
| best 40-point session | **0.0107 mm** weighted RMS |
| 40-session typical | **0.011–0.016 mm**, mean ≈0.0134 mm |
| best agreement with the community BD-RE preset | inner **+0.0003 mm**, outer **+0.0097 mm** (60-point, one disc; preset is not a photo measurement of this disc) |
| absolute scale uncertainty | **~0.55 %**, not resolved by timing alone |
| speed mode | **2× CLV** (`--speed 9000`); 1× was not better |

Best 60-point fixed example (Verbatim BD-RE 43614, b02):

```
this tool:      23.98749 / 57.99849 mm
community preset: 23.98720 / 57.98880 mm  (not a photo measurement of this disc)
error:          +0.0003 / +0.0097 mm
weighted RMS:   0.00833 mm
```

That is a single best-case session. The honest production number is the spread
across repeats, not the best row.

---

## Can it replace photo calibration?

**For absolute geometry: no, not from this data alone.**

The only absolute comparison available here is a **community preset**, not an
actual photo measurement of this disc and not a metrology reference. Treat the
+0.0003 / +0.0097 mm agreement as a consistency check, not proof of absolute
accuracy.

Timing gives a very precise *relative* measurement. It does not independently
know the absolute radius scale: a wrong ruler and a non-standard disc produce the
same timing signature. The remaining **0.55 %** scale ambiguity is much larger
than the 0.01 mm repeatability, so timing cannot be the absolute reference.

**For the per-disc photo workflow: conditionally, yes.**

If one absolute anchor already exists for the drive/disc family (an actual photo
measurement, a known disc, or a metrology reference), timing can replace repeated
per-disc photo sessions:

- it reaches ~0.01 mm repeatability;
- it measures inner radius, outer radius and pitch in one pass;
- it produces a DIS-compatible preset and a CSV for offline refit;
- it can detect disc-to-disc and drive-to-drive variation at the 0.01 mm level.

Without that anchor, use it as a fast **cross-check / QC probe**, not as the
source of absolute truth.

**For DIS specifically:** the practical path is a hybrid — keep photo calibration
as the absolute reference, use timing for every subsequent disc and for
repeatability checks, and treat a disagreement larger than ~0.02 mm as a signal
to re-check the community preset, the photo measurement, or the disc.

---

## What it measures

For a pair of reads separated by a known number of sectors:

```
r = dn * bit / theta
bit = 74.5 nm
SectorBits = (2760 + 496*1932 + 1104) / 32 = 30066.75
```

`theta` is the phase from completion timestamps. One point combines several
angles and spacings; the reported radius is the weighted mean. The global fit is
linear in `r²` versus LBA:

```
r² = a + b * LBA
```

Inner radius is `sqrt(a)`, outer radius is `sqrt(a + b * totalSectors)`, and `b`
gives pitch. No photo, no tracking-error signal, no special pattern.

The main failure mode is a period lock on a harmonic (notably 8×). The period
chooser therefore has a hard 2× cap by default; low-lock points are dropped rather
than silently averaged.

---

## Test programme — all campaigns

| campaign | sessions | points/session | mode | purpose |
|---|---:|---:|---|---|
| `paired60d` | 15 | 60 | fixed / stratified / random | angle-sampling comparison |
| `b10` | 10 | 40 | fixed, 2× CLV | repeatability |
| `b20` | 10 | 40 | fixed, 2× CLV | repeatability |
| `b30` | 10 | 40 | fixed, 2× CLV | repeatability |
| `b40` | 10 | 40 | fixed, 2× CLV | repeatability |
| `ab40` | 6 | 40 | 3× 1× + 3× 2× | speed comparison |
| `ab10` | 6 | 10 | 3× 1× + 3× 2× | speed pilot |
| `voteAB` | 4 | 40 | 2× default + 2× strict vote | vote comparison |
| `bandrm` | 3 accepted bands | 1562 chunks/band | 2× CLV | winding validation |
| period tests | 200 MC + narrow pulse | synthetic | — | alias/recovery validation |

About **3,000 measured point rows**, plus the band chunks.

Drive/disc:

- HL-DT-ST BD-RE WH16NS40
- Verbatim BD-RE 43614
- 2× CLV: `--speed 9000`

---

## Angle modes: `paired60d`

15 sessions, 5 discs, 60 points each.

Per-disc weighted RMS (mm):

| disc | fixed | stratified | random |
|---|---:|---:|---:|
| b01 | 0.01095 | 0.00990 | 0.01089 |
| b02 | 0.00833 | 0.01072 | 0.01276 |
| b03 | 0.01054 | 0.00825 | 0.00964 |
| b04 | 0.01159 | 0.01389 | 0.01172 |
| b05 | 0.01198 | 0.01212 | 0.01194 |

Means:

| mode | mean RMS (mm) |
|---|---:|
| fixed | **0.01068** |
| stratified | 0.01098 |
| random | 0.01139 |

Effective sample size is 5 per mode (one mean per session). The ordering
fixed < stratified < random is small and **not statistically significant** in
this sample. The 60-point data does not justify claiming one angle mode is
better.

Geometry ranges (mm):

| mode | inner | outer |
|---|---|---|
| fixed | 23.98749–24.00159 | 57.99401–58.00137 |
| stratified | 23.99091–24.00242 | 57.99456–58.00576 |
| random | 23.99595–24.00411 | 57.99331–58.00645 |

---

## 40-session repeatability

Four batches of 10 sessions, same disc, grid and exclusions, 2× CLV:

| batch | sessions | points range | RMS min / mean / max (mm) |
|---|---:|---:|---:|
| `b10` | 10 | 34–40 | 0.0107 / 0.01263 / 0.0151 |
| `b20` | 10 | 37–40 | 0.0117 / 0.01371 / 0.0157 |
| `b30` | 10 | 38–40 | 0.0115 / 0.01368 / 0.0152 |
| `b40` | 10 | 39–40 | 0.0113 / 0.01348 / 0.0162 |

Overall: **40 sessions**, weighted RMS **0.0107–0.0162 mm**, mean
**≈0.0134 mm**.

Any single-number claim hides real session-to-session variation. This spread is
the production reality.

### Common-LBA result

Only **24 LBAs** are shared by all 40 sessions.

| radius band (mm) | σ_session (mm) | σ_point (mm) | k = σ_total/σ_timing | common LBAs |
|---|---:|---:|---:|---:|
| 24–32 | 0.0022 | 0.0109 | 0.24 | 5 |
| 32–36 | 0.0000 | 0.0132 | 0.21 | 2 |
| 36–40 | 0.0084 | 0.0165 | 0.26 | 2 |
| **40–44** | — | — | — | **0** |
| 44–48 | 0.0000 | 0.0198 | 0.26 | 2 |
| 48–52 | 0.0000 | 0.0145 | 0.25 | 5 |
| 52–56 | 0.0000 | 0.0140 | 0.20 | 6 |

Global fit:

```
inner = 24.0063 mm
outer = 57.9995 mm
```

Leave-one-session-out (40 folds):

- 95 % coverage: **31/40 inner**, **39/40 outer**
- LOO RMS: min 0.0095, median **0.0146**, max 0.0306 mm

### Pairwise result — filling 40–44 mm

The 40–44 mm band has **5 LBAs and all 40 sessions**, but no single LBA shared by
every session. A pairwise estimator uses every pair of sessions sharing at least
one LBA in the band, with a robust median to suppress bad points.

| radius band (mm) | σ_point (mm) | σ_session (mm) | σ_session upper bound (mm) | k |
|---|---:|---:|---:|---:|
| 24–28 | 0.0106 | 0 | 0.0039 | 0.28 |
| 28–32 | 0.0100 | 0 | 0.0043 | 0.21 |
| 32–36 | 0.0121 | 0 | 0.0034 | 0.20 |
| 36–40 | 0.0180 | 0 | 0.0065 | 0.24 |
| **40–44** | **0.0188** | **0** | **0.0089** | **0.20** |
| 44–48 | 0.0216 | 0 | 0.0080 | 0.20 |
| 48–52 | 0.0115 | 0 | 0.0030 | 0.20 |
| 52–56 | 0.0115 | 0 | 0.0030 | 0.17 |
| 56–60 | 0.0127 | 0 | 0.0094 | 0.17 |

Global fit:

```
inner = 24.0045 mm
outer = 58.0020 mm
```

`σ_session = 0` is a **bound, not a detection**. With ~5 LBAs per session per
band, the session component is not separable from point noise. The useful number
is the upper bound, below 0.01 mm in every band.

**k ≈ 0.17–0.28** everywhere: timing weights are **3.5–6× too wide**. This is the
most stable quantitative finding in the project.

---

## Period robustness

Default:

- hard cap at **2×** the estimator period;
- no recovery;
- no acceptable candidate → drop the point (`NaN`);
- bimodal period clusters are rejected.

Optional:

```bat
--allow-period-recovery
```

Recovery requires candidate >2×, phase distance ≤0.01 cycle, coherence above the
normal candidates, and an independent `expectedPeriodMs` check (≤20 % deviation).

`--period-log <file>` records every candidate evaluation as JSONL.

Monte Carlo, 200 synthetic 8× low locks:

```
strict path rejected:   200/200
recovery succeeded:     190/200
false recovery:           0/200
```

The 10 misses are rejections, not wrong periods. 0/200 false recovery has a
95 % upper bound of about **1.5 %**. A narrow-pulse test (24 samples clustered in
phase, P/8 highly coherent) also passes: strict rejects, recovery selects the
true period. `selftest`: **56 passed**.

### Strict spacing vote

Implemented but **opt-in**:

```bat
--strict-spacing-vote
```

Two alternating 40-point pairs:

| run | mode | points | weighted RMS (mm) | SE inner / outer (mm) |
|---|---|---:|---:|---:|
| default-1 | default | 40 | **0.0119** | .0039 / .0037 |
| strict-1 | strict | 25 | 0.0164 | .0062 / .0125 |
| default-2 | default | 39 | **0.0109** | .0035 / .0034 |
| strict-2 | strict | 22 | 0.0134 | .0056 / .0120 |

Strict voting keeps 22–25 of 40 points and makes the fit worse. It remains a
diagnostic, not a production default.

---

## 1× vs 2×

Three 40-point runs at each speed, alternating, same disc and grid:

| speed | run | points | weighted RMS (mm) | SE inner / outer (mm) | dropped angles |
|---|---|---:|---:|---:|---:|
| 1× | r1 | 22 | 0.0105 | .0055 / .0045 | 91 |
| 1× | r2 | 35 | 0.0159 | .0057 / .0051 | 31 |
| 1× | r3 | 35 | 0.0156 | .0056 / .0051 | 35 |
| 2× | r1 | 34 | 0.0132 | .0047 / .0044 | 20 |
| 2× | r2 | 36 | 0.0125 | .0045 / .0040 | 33 |
| 2× | r3 | 35 | 0.0142 | .0054 / .0045 | 35 |

Means:

```
1× = 0.0140 mm
2× = 0.0133 mm
```

40–47 mm pooled RMS:

```
1× = 0.0267 mm
2× = 0.0251 mm
```

Median elapsed time: about **1.7×10⁴ ms** at both speeds. The first 1× run lost
most of its points. **2× remains the default.** A 10-point pilot (`ab10`) agreed:
1× mean .0143, 2× mean .0117.

---

## Band / winding validation

`band --radius-model <cal.json>` compares measured winding against the paired
linear geometry instead of the nominal 24/58 mm model.

Three accepted bands (1562 chunks each):

| start LBA | end LBA | measured radius (mm) | residual (turns) |
|---:|---:|---:|---:|
| 610976 | 710976 | 26.9476 | +0.002123 |
| 1832864 | 1932864 | 31.6967 | +0.188120 |
| 4276640 | 4376640 | 39.5265 | +0.100003 |

Summary:

```
accepted: 3/4
mean residual: 0.0967 turns
max |residual|: 0.188 turns
max |radius delta|: 0.0056 mm
```

Nominal-model comparison:

```
mean residual: 0.37 turns
max |radius delta|: 0.0155 mm
```

One band was rejected at start radius ≈36.1 mm: residual −8.01 turns, 24/1561
chunks unwrapped. It is excluded rather than averaged into the fit.

Adding the three band-centre radii as independent constraints (σ=5 µm) moves the
paired outer radius from about **+9.7 µm** to **+3.9 µm** relative to the
historical community preset, and inner by about **−2.5 µm**. The comparison is
against a preset, not an independent photo measurement of this disc.

Leave-one-band-out:

| held-out band | paired error (µm) | joint error (µm) |
|---|---:|---:|
| 0 | −1.1 | +5.1 |
| 1 | −6.0 | −3.9 |
| 2 | −4.8 | −1.8 |

Two folds improve, one gets worse. There is no independent metrology reference.
**The joint fit is not in the automatic pipeline.** `--radius-model` band remains
the supported validation path.

---

## Drive and disc scope

All timing results are from drive **E:** (HL-DT-ST BD-RE WH16NS40). The second
drive path available here is behind a USB2/ICH7 bridge; its timing resolution is
not usable for 0.01 mm geometry, although its geometry agrees at the ~0.05 mm
level. No drive-to-drive timing attribution is possible from this data set.

Discs: Verbatim BD-RE 43614. BD-R was not validated. Results do not establish
behaviour on other drives, other BD-RE batches, or BD-R.

---

## What is established — and what is not

Established:

- timing weights are **3.5–6× too wide** (k ≈ 0.17–0.28);
- 40-point repeatability is **0.011–0.016 mm**, best **0.0107 mm**;
- 60-point fixed can reach **0.00833 mm**;
- 2× CLV is the correct default; 1× was not better;
- strict period selection rejects low locks; recovery is bounded at ~1.5 %
  false-recovery upper limit in the 200-trial test;
- strict spacing voting does **not** improve precision;
- band residuals fall from ~0.37 to ~0.10 turns with the paired radius model.

Not established:

- an independent absolute radius/pitch calibration;
- a separable session variance per radial band (the 0–9 µm values are bounds);
- 40–44 mm session variance from a globally common grid;
- any benefit from the cubic term (`c3` is not identifiable);
- production use across drives/discs; this is one drive and one disc family;
- a joint band+paired pipeline (mixed LOO, no metrology reference).

Absolute scale ambiguity remains **~0.55 %** (≈0.32 mm at the outer edge). A wrong
ruler and a non-standard disc cannot be separated from timing alone.

---

## Commands

```bat
git clone <this repo>
cd bluray-geometry-calibration
dotnet build -c Release
dotnet run -c Release --project src\BluRayGeometryCalibration -- selftest

:: 40-point geometry pass; BD-RE must be at 2x CLV
dotnet run -c Release --project src\BluRayGeometryCalibration -- calibrate ^
  --drive E: --speed 9000 --points 40 --angles 6 --multi-spacing ^
  --json bd.json --csv bd.csv

:: every period candidate
dotnet run -c Release --project src\BluRayGeometryCalibration -- calibrate ^
  --drive E: --speed 9000 --period-log period-audit.jsonl ^
  --json bd.json --csv bd.csv

:: offline refit
dotnet run -c Release --project src\BluRayGeometryCalibration -- fit ^
  --csv bd.csv --json refit.json
```

Output JSON contains inner/outer/pitch, weighted and unweighted RMS, standard
errors, scale consistency and points. CSV columns:

```
lba,radius_mm,weight,period_ms,usable_angles,dropped_angles,elapsed_ms
```

Do not use `--period-prior` with `--speed 9000` unless the prior was measured in
the same mode.

---

## Analysis scripts and raw data

```bat
python analysis\variance_model.py out\b40all --json variance.json
python analysis\pairwise_variance.py out\b40all --json pairwise.json
```

- `variance_model.py` — common-LBA variance components, LOO RMS and coverage.
- `pairwise_variance.py` — pairwise/robust variance for bands with no globally
  common LBA, including 40–44 mm.

Raw CSV roots:

```
out/paired60d/         15 × 60-point sessions
out/b10/ .. out/b40/   40 × 40-point sessions
out/b40all/            merged 40-session set
out/ab10/              6 × 10-point 1x/2x pilot
out/ab40/              6 × 40-point 1x/2x + one 1x trial
out/voteAB/            4 × 40-point default/strict
bandrm.json            3 accepted bands + rejected band
candidate-vote-40.jsonl period audit sample
```

---

## License

GPL-3.0. Attribution to disc-probe / Discratcher / DiscImageStudio.
