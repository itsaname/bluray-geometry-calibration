# Default calibration workflow

This is the recommended, performance-optimal workflow. It uses only the burner and the disc.

## Profiles

| Profile | Geometry | Band | Time | Use |
|---|---|---|---|---|
| `best` (default) | 2 x 60 points, multi-spacing | 4 bands, 100k sectors, 5-45 % | 55-75 min | production/reference |
| `fast` | 1 x 60 points, multi-spacing | 3 bands, 5-45 % | 25-35 min | quick check |
| `research` | 1 x 120 points, multi-spacing | 6 bands, 5-75 % | 90-120 min | only when explicitly needed |

`120` points is not the default: the N effect is -2.3/+2.4 um, inside the session spread, so a
second 60-point session is more useful than doubling one session.

## One command

```bat
bluray-geometry-calibration pipeline --drive E: --profile best --output-dir runs\disc-A
```

Add `--dry-run` to print every stage without touching the drive. `--stage geo|band|stats`
runs only that part. `--period-states 11.904,9.011` passes known speed states to the band stage;
otherwise the pipeline uses `--period-auto`.

Outputs: `info.json`, `period-*.csv`, `cal-a.*`, (`cal-b.*`/`joint.json`/`sessions.json` for
Best), `band.*`, `fit.json`, `cubic.json`, `summary.json`, `README.txt`. The pipeline does not
write a DIS preset; run `fit --dis-preset ... --cubic-mode zero` separately if needed.

## Stages and acceptance

### 0. Qualification

`info` + three `perioddiag` probes (5/35/65 %). Record the speed states. If the probe spread is
>5 % or a third state appears, pass `--period-states` to the band stage. Any stage that produces
no output for >2 min should be stopped and the disc ejected.

### 1. Geometry

Two 60-point sessions, 6 angles, `--multi-spacing`, `--delay-ms 20`, `--scsi-timeout 5`;
the second session uses `--speed 9000`. `joint` fits one spiral with per-session scale/offset.

Accept: joint scale spread <=0.05 %, geometric result consistent with both sessions.

### 2. Band

Four 100k-sector bands (fast: three, research: six), chunk 64, 5-45 % (research 5-75 %). State-aware unwrap; validity gates reject period
drift, bad radius, excessive switches or repaired intervals.

Accept: residual <=0.5 turn, max |radius delta| <=0.05 mm, no more than two rejected bands.
If more are rejected, rerun with explicit states or inspect the bad-LBA list.

### 3. Statistics

`fit --profile-monotone --bootstrap 300 --profile-likelihood --cubic-report` and `analyze`.
Report geometry with CI, monotone pitch profile, band residual, and the cubic report.

## Cubic contract

Timing-only cubic coefficients have a precision of about 1e-3, not the 1e-5 of a photo
calibration. The report therefore contains:

- best `c1/c2/c3` and RMS;
- bootstrap intervals for each coefficient;
- profile-likelihood interval for `c1`;
- `clampHit`, `conditionNumber`, `identified`, `diagnosticOnly`, `precisionClass`.

Preset output defaults to `--cubic-mode zero`. `fit` writes the diagnostic point estimate and
marks it `diagnosticOnly`; `bound` writes zero unless the coefficients are identified.

## Failure handling

- Bad LBA / hang: stop, eject, add `--exclude-lba` to `calibrate` and rerun that stage.
- Speed-state switch during a band: the gate rejects the band; rerun with explicit states.
- `--period-auto` and `--period-states` are mutually exclusive.
- Do not exceed chunk 64: the drive rejects 96+ sector READ(10) transfers.
- Do not lengthen the period observation: long windows average speed states and fail.
