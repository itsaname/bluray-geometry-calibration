# Default calibration workflow

Detailed tables: [docs/DATA.md](DATA.md) · [docs/DATA.zh-CN.md](DATA.zh-CN.md)

This is the recommended workflow for a burner-only geometry pass. It uses only the
drive and the disc; no camera or photo target.

> **Current evidence base (2026-12-12):** 40 repeat sessions at 40 points, 2× CLV;
> typical weighted RMS **0.011–0.016 mm**, best **0.0107 mm**. A 60-point fixed
> session reached **0.00833 mm**. See
> [docs/AUDIT-2026-12-10.md](AUDIT-2026-12-10.md) for the canonical audit.

## Profiles

| Profile | Geometry | Band | Time | Use |
|---|---|---|---|---|
| `best` (default) | 2 × 60 points, multi-spacing | 4 bands, 100k sectors, 5–45 % | 55–75 min | production/reference |
| `fast` | 1 × 60 points, multi-spacing | 3 bands, 5–45 % | 25–35 min | quick check |
| `research` | 1 × 120 points, multi-spacing | 6 bands, 5–75 % | 90–120 min | only when explicitly needed |

`120` points is not the default. The N effect is small compared with the session
spread; a second independent 60-point session is more useful than doubling one
session.

## One command

```bat
bluray-geometry-calibration pipeline --drive E: --profile best --output-dir runs\disc-A
```

Add `--dry-run` to print every stage without touching the drive. `--stage
geo|band|stats` runs only that part. For a BD-RE, pass the same forced CLV speed to
every stage; do not mix modes.

Outputs: `info.json`, `period-*.csv`, `cal-a.*`, `cal-b.*`, `joint.json`,
`sessions.json`, `band.*`, `fit.json`, `cubic.json`, `summary.json`, `README.txt`.
The pipeline does not write a DIS preset; run `fit --dis-preset ...
--cubic-mode zero` separately if needed.

## Stages and acceptance

### 0. Qualification

Run `info` and three `perioddiag` probes (5/35/65 %). Record the speed states. If
the probe spread is >5 % or a third state appears, pass `--period-states` to the
band stage. Any stage that produces no output for >2 min should be stopped and the
disc ejected.

### 1. Geometry

Two 60-point sessions, 6 angles, `--multi-spacing`, `--delay-ms 20`,
`--scsi-timeout 1–2`; on the reference BD-RE both sessions use `--speed 9000`
(2× CLV). Do not add `--period-prior` unless it was measured in the same speed
mode. `joint` fits one spiral with per-session scale/offset.

Accept: joint scale spread ≤0.05 %, geometric result consistent with both
sessions.

For a faster repeatability check, 40 points at 6 angles is the configuration used
for the 40-session study; its typical RMS is 0.011–0.016 mm. Do not quote one best
session as the production number.

### 2. Band

Four 100k-sector bands (fast: three, research: six), chunk 64, 5–45 % (research
5–75 %). For BD-RE 2× CLV use `--period-at-start --period-slope 0.635`: the period
is measured with `perioddiag` at the actual band start and extrapolated with
radius. State-aware unwrap remains available for genuine speed switching.

Accept: residual ≤0.5 turn, max |radius delta| ≤0.05 mm, no more than two rejected
bands. In the current 3-band validation the mean residual was 0.0967 turns and the
max radius delta 0.0056 mm; one band rejected at residual −8.01 turns. If more are
rejected, inspect whether the supply period was measured at the band start in the
same mode. A fixed period 1 % wrong produces about 0.4 mm radius error; do not use
a single global period for a CLV band.

### 3. Statistics

Run `fit --profile-monotone --bootstrap 300 --profile-likelihood --cubic-report`
and `analyze`. Report geometry with CI, monotone pitch profile, band residual and
the cubic report.

## Period safety

Default:

- hard cap at 2× the estimator period;
- no recovery;
- no acceptable candidate → drop the point;
- bimodal period clusters rejected.

`--allow-period-recovery` is diagnostic. It requires candidate >2×, phase distance
≤0.01 cycle, coherence above normal candidates, and an independent
`expectedPeriodMs` check (≤20 %). In 200 synthetic 8× trials: strict rejected
200/200, recovery succeeded 190/200, false recovery 0/200 (95 % upper bound about
1.5 %).

`--strict-spacing-vote` is opt-in. It keeps only 22–25 of 40 points and made RMS
worse in the controlled comparison; use it to diagnose spacing disagreements, not
as a production default.

## Cubic contract

Timing-only cubic coefficients have a precision of about 1e-3, not the 1e-5 of a
photo calibration. The report contains:

- best `c1/c2/c3` and RMS;
- bootstrap intervals for each coefficient;
- profile-likelihood interval for `c1`;
- `clampHit`, `conditionNumber`, `identified`, `diagnosticOnly`,
  `precisionClass`.

Preset output defaults to `--cubic-mode zero`. `fit` writes the diagnostic point
estimate and marks it `diagnosticOnly`; `bound` writes zero unless the coefficients
are identified.

## Scale consistency

The timing ruler is `30066.75 × 74.5 nm`. A common-mode error in that product
scales every radius and the pitch together and cannot be detected from timing
alone. `calibrate` and `fit` therefore compare the measured geometry with the
format nominal values (24/58 mm, 0.32 µm) and report; capacity is the declared
profile (12,219,392), not a timing measurement:

- `impliedInnerScale`, `impliedOuterScale`, `impliedPitchScale`,
  `declaredCapacityScale`;
- `consistent` from the three timing scales within `--scale-tolerance`
  (default 0.5 %);
- a message that explicitly says this cannot distinguish a wrong ruler from a
  non-standard disc.

`--strict-scale` exits 6 when the check fails. The pipeline records
`scaleConsistent` in `summary.json`; it is a format check, not an absolute scale
proof.

The remaining absolute scale ambiguity is about **0.55 %** (≈0.32 mm at the outer
edge). The only absolute comparison in this data set is a community BD-RE preset,
not an actual photo measurement and not a metrology reference.

## Failure handling

- Bad LBA / hang: stop, eject, add `--exclude-lba` to `calibrate` and rerun that
  stage.
- 0 usable points: check the actual period mode first. On the reference BD-RE,
  6× CAV is measurable but noisy; 0 usable usually means a `--period-prior` from a
  different mode, a phase gate rejection, or a stalled READ, not CAV by itself.
- Speed-state switch during a band: the gate rejects the band; rerun with states
  measured in the same mode.
- `--period-auto` and `--period-states` are mutually exclusive.
- Do not exceed chunk 64: the drive rejects 96+ sector READ(10) transfers.
- Do not lengthen the period observation: long windows average speed states and
  fail.
