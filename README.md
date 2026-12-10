# bluray-geometry-calibration

**English** | [简体中文](README.zh-CN.md)

![License: GPL-3.0](https://img.shields.io/badge/license-GPL--3.0-blue)

**Camera-free Blu-ray geometry calibration from drive read timing.**

Measure the spiral a Blu-ray image is burned onto - inner radius, outer radius and track
pitch - using only the drive's own sector-completion timestamps. No photo, no tracking-error
hardware, no special calibration pattern: any burned readable disc covering the measured range
will do.

> **Current status (2026-12-10 audit).** The earlier validation table below was collected
> before read-speed mode was controlled, so its RMS values are historical, not the current
> typical result. The 2026 audit found that this BD-RE must be run with `--speed 9000`
> (2x CLV); the drive otherwise defaults to 6x CAV. New 40-point repeats give weighted RMS
> **0.009-0.015 mm**, not a single 0.0088 mm number. See
> [docs/AUDIT-2026-12-10.md](docs/AUDIT-2026-12-10.md) for all corrected claims.

Historical validation against community photo-calibrated presets on the same drive:

| disc | this tool (inner / outer, mm) | reference preset (mm) | error | rms |
|---|---|---|---|---|
| Verbatim BD-RE 43614, disc A, 60/6 | 23.9885 / 58.0040 | 23.9872 / 57.9888 | +0.001 / +0.015 | 0.021 |
| Verbatim BD-RE 43614, disc B, 60/6 | 23.9885 / 57.9993 | 23.9872 / 57.9888 | +0.001 / +0.011 | 0.023 |
| Verbatim BD-RE 43614, disc B, 60/12 | 23.9940 / 57.9954 | 23.9872 / 57.9888 | +0.007 / +0.007 | 0.015 |
| Verbatim BD-RE 43614, disc B, 120/6 | 23.9931 / 57.9956 | 23.9872 / 57.9888 | +0.006 / +0.007 | 0.018 |
| Verbatim BD-RE 43614, disc B, 128/8 | 23.9925 / 57.9934 | 23.9872 / 57.9888 | +0.005 / +0.005 | 0.017 |
| Verbatim BD-RE 43614, disc B, 180/6 | 23.9920 / 57.9960 | 23.9872 / 57.9888 | +0.005 / +0.007 | 0.022 |
| Verbatim BD-R 64099, 60/6 | 24.0044 / 58.0086 | 23.9870 / 57.9880 | +0.017 / +0.021 | 0.023 |

> **Status: experimental.** Windows only (SPTI, .NET 8), single-layer 25 GB BD-R/BD-RE.
> Validated on two Verbatim BD-RE 43614 discs with one drive (HL-DT-ST BD-RE WH16NS40);
> BD-R has not been validated. DVD/CD are out of scope. Read the limits section before
> using it on production media.

At a glance:

- one elevated command, 20-25 minutes for 60 points / 6 angles;
- output: inner/outer/pitch as JSON plus the measured `(LBA, radius, weight, period, angles, elapsed_ms)` CSV;
- `fit --csv` refits saved points offline; `selftest` needs no drive;
- GPL-3.0, with attribution to disc-probe / Discratcher / DiscImageStudio.

## Quick start

```bat
git clone <this repo>
cd bluray-geometry-calibration
dotnet build -c Release
dotnet run -c Release --project src\BluRayGeometryCalibration -- selftest
dotnet run -c Release --project src\BluRayGeometryCalibration -- pipeline --drive E: --profile best --output-dir runs\disc-A
:: or a single geometry pass (BD-RE: force 2x CLV)
dotnet run -c Release --project src\BluRayGeometryCalibration -- calibrate --drive E: --speed 9000 --json bd.json
```

For a BD-RE, `--speed 9000` is not optional cosmetics: without it the drive may
read at 6x CAV and the phase model is much noisier. Do not add
`--period-prior` when using `--speed 9000` unless the prior was measured in the
same mode. For a BD-R, use the speed that matches the burn/read strategy and
record it.

Requires Windows, the .NET 8 SDK, an elevated shell, and a **burned** disc with readable data
over 2-92 % of its capacity. The full option list and the offline `fit` command are below.

## Use with DiscImageStudio

`--dis-preset <file>` writes a schema-v4 document whose `bluRayPresets` entry has exactly the
fields DIS expects (checked against the built-in `bd-re-verbatim-43614` entry). To install it
into DIS directly:

```bat
bluray-geometry-calibration calibrate --drive E: ^
  --dis-merge "%LOCALAPPDATA%\DiscImageStudio\disc-presets.json"
```

`--dis-merge` keeps every existing preset, replaces an entry with the same id, and writes a
timestamped `.bak` next to the file before touching it. Restart DIS to pick up the change.
Use `--dis-preset` instead if you only want a standalone fragment.

The preset uses the measured inner/outer radii, the disc's full capacity for
`totalSectors`/`usableSectors`, `invertMapping: false`, and zero pitch coefficients: the
constant-pitch fit is the validated model, and DIS's cubic terms are far below this method's
noise floor. Spare-area formatted discs (usable < total) are not yet split into the separate
`usableSectors` mapping DIS expects.

## Why

Burning a picture onto the data side of a disc requires knowing where sector *N* sits: both
its radius and its angle. Track pitch and channel-bit length vary slightly per disc batch, and
a few 0.1 % of pitch error turns an image into a swirl after tens of thousands of turns.

The usual fix is a calibration burn plus a photo of the disc. This project measures the spiral
directly with the drive: because the drive reads at constant linear velocity, the angular rate is v/r (locally
constant over the fraction of a turn a pair spans), and the instant a
sector finishes reading marks the instant it passed under the head. Alternating reads of two
sectors converts completion-time differences into an angle, and hence into a radius.

## Advanced algorithms (drive + disc only)

- `calibrate --multi-spacing` combines 32/64/96-sector spacings by Fisher weight (1.0-1.25x information).
- `joint a.json b.json ...` fits one spiral across sessions with per-session scale/offset.
- `band --period-at-start --period-slope 0.635` measures the period with `perioddiag` at each actual band start and extrapolates it with radius; this is the recommended 2x CLV setup. `band --radius-model cal.json` uses the linear inner/outer from a calibration instead of the nominal 24/58 model. `--period-states` (measured in the same mode) or `--period-auto` enables switching-state tracking across speed changes. Do not reuse a `11.904,9.011` state list across modes.
- `fit --profile-monotone` gives a shape-constrained pitch profile; `fit --bootstrap 200` and `fit --profile-likelihood` give honest CIs.
- Information bound and validation: `analysis/timing-information.md`, `analysis/advanced-algorithms.md`.
- Scale consistency: `calibrate --expect-inner 24 --expect-outer 58 --expect-pitch 0.32 --scale-tolerance 0.005` reports whether the measured geometry matches the format nominals (capacity is the declared profile, not a measurement); `--strict-scale` exits 6 on failure. This is a format check, not an absolute scale proof.

## Method

The full derivation (numbered equations, error budget, assumptions) is in
[docs/DERIVATION.md](docs/DERIVATION.md) (Chinese: [DERIVATION.zh-CN.md](docs/DERIVATION.zh-CN.md)).

### Local phase slope

For two reads `dn` channel bits apart, the disc turns by `dtheta = dn*bit / r`, where
`bit` is the channel-bit length. Therefore

```
r = dn*bit / dtheta
```

with no cross-radius phase unwrapping at all. This matters on Blu-ray drives: they read CLV
(or ZCLV), so the spindle period changes with radius and an absolute-phase ladder is invalid.
One cluster (32 sectors) gives ~170° at the inner radius but only ~100° mid-disc; two clusters
would exceed the 175° gate below 47 mm and give 141–175° above it, so the spacing is chosen
per radius.

### Making it precise

1. **Multi-angle averaging** — each radius is measured at 6 angular positions a sixth of a turn
   apart (all within one turn), so clamp eccentricity and once-per-revolution runout average out.
   Clamp eccentricity and radial runout are once-per-revolution terms and cancel.
2. **SNR weighting** — each sample is weighted by `(theta / (r*sigma_theta))^2`, since
   `sigma_r ∝ r · sigma_theta / theta`. The global `r²` fit uses `w/(4r²)` because
   `sigma_(r²) = 2r·sigma_r`.
3. **Trimmed circular mean** — the 10 % farthest phases are dropped before computing mean and
   sigma.
4. **Period-consistency gate** — angles whose spindle period differs by more than 10 % are
   dropped (speed-zone boundary).
5. **Theil–Sen seed + 3σ rejection** — a few zone-change outliers cannot set the initial slope.
6. **Shuffled order** — long runs drift; randomising the order prevents drift from aliasing
   into a monotonic scale error.

The final model is `r² = a + b·lba`, fitted by weighted least squares and extrapolated to the
whole disc. An optional cubic-pitch model (`--cubic`) is available, but see the limits below.

## Current audit (2026-12-10)

The full corrected status is in [docs/AUDIT-2026-12-10.md](docs/AUDIT-2026-12-10.md).
The points that matter for users:

- BD-RE on the test drive: use `--speed 9000` (2x CLV). Default 6x CAV is about
  2.4x noisier.
- 40-point weighted RMS across repeats: **0.009-0.015 mm**. The 0.0088 mm in an
  earlier run is the minimum of that set, not a typical value.
- Paired 5 x 60 fixed/stratified/random: means 0.0104/0.0110/0.0114 mm; no
  angle mode is significantly better. The effective sample size is five
  sessions per mode, and the experiment can only exclude differences >~25 %.
- 40-47 mm excess variance is real in 5/5 sessions, but with one disc and one
  drive it is **not separable** into disc vs drive. Part of the step is a
  read-pair density change at 47 mm.
- The second drive (USB2 bridge) is not usable for 0.01 mm timing; it agrees
  with the main drive only at the 0.05 mm level.
- c3 is not identifiable: all cubic coefficients hit the +/-1e-3 clamp, the
  profile likelihood is flat, and cubic improves unweighted RMS by ~2 %.
- Absolute scale has a ~0.55 % ambiguity (0.32 mm at the outer radius) that
  timing alone cannot resolve; `--scale-tolerance` is a format check, not an
  absolute proof.

## Measured accuracy (historical)

Reference: the community photo-calibrated preset for the Verbatim BD-RE 43614
(`inner 23.987216 mm`, `outer 57.988779 mm`; MID `CMCMAG-CN2`).

Two Verbatim BD-RE 43614 discs (A and B) were measured with the current code; the reference is
the community photo preset (23.987216 / 57.988779 mm). A Verbatim BD-R 64099 was tested once as a
supplementary write-once check (reference 23.987042 / 57.987960 mm).

| Disc / configuration | inner (mm) | outer (mm) | inner error | outer error | RMS (mm) |
|---|---|---|---|---|---|
| A, 60 targets / 6 angles, 59 accepted | 23.9885 | 58.0040 | +0.001 | +0.015 | 0.021 |
| B, 60 targets / 6 angles, 59 accepted | 23.9885 | 57.9993 | +0.001 | +0.011 | 0.023 |
| B, 60 targets / 12 angles, 58 accepted | 23.9940 | 57.9954 | +0.007 | +0.007 | 0.015 |
| B, 120 targets / 6 angles, 118 accepted | 23.9931 | 57.9956 | +0.006 | +0.007 | 0.018 |
| B, 128 targets / 8 angles, 128 accepted | 23.9925 | 57.9934 | +0.005 | +0.005 | 0.017 |
| B, 180 targets / 6 angles, 177 accepted | 23.9920 | 57.9960 | +0.005 | +0.007 | 0.022 |
| BD-R 64099, 60 targets / 6 angles | 24.0044 | 58.0086 | +0.017 | +0.021 | 0.023 |

Disc A and disc B have almost identical inner errors (+1.3 um each); the ~16 um gap is between
the 43614 discs and the BD-R 64099 (a different medium, one supplementary test). On disc B the
endpoint errors are flat from 696 to 1062 accepted measurements (inner +5.7 +- 1.4, outer
+6.3 +- 1.8 um, run-level 95 %), but every post-360 run is a later disc-B session, so measurement
count and session are confounded and the data do not establish 720 as a causal plateau. All 12
endpoint errors are positive (sign test p = 4.9e-4), and inner/outer errors are anti-correlated
(r = -0.85): this is a pitch/scale trade-off, not a scalar common-mode bias. The BD-R 64099 row is
a single supplementary test, not a matched point-count series.

A full fixed-N matrix (60 and 120 points, three sessions each, fresh disc) is in
`analysis/matrix3.md`. N=120 - N=60 is -2.3 +- 12.7 um (inner) and +2.4 +- 7.6 um (outer),
95 % interval, while the session SD is 2.9-10.8 um: the N effect is not resolvable, and the
mean offset (+18 to +26 um on this disc) is disc/reference/session, not point count.
A machine-readable plateau table is in `analysis/plateau.md` / `analysis/plateau.json`.
Accepted-point counts are 59/59/58/118/128/177, i.e. 354/354/696/708/1024/1062 measurements,
not the nominal 360/720/1080. The point-count bootstrap is in `analysis/point-count.json`; it
resamples a fixed design without replacement, so its N^-1 slope is not a run-to-run 1/sqrt(N) law.
Run-level standard errors do fall roughly as N^-0.55, but the absolute error is flat after 696
measurements in these sessions.

## Alternative methods

Experimental commands that go beyond the radius fit:

```bat
band   --drive E: --bands 20 --length 100000 --label session-A --json band-a.json
band   --drive E: --speed 18000 --label 4x --json band-4x.json
compare 2x.json 4x.json
info   --drive E: --json media.json
analyze band-a.json band-b.json 2x.json 4x.json --json summary.json
```

- `band` reads contiguous bands and reports **absolute winding (turns)**, not just radius; that is
  the quantity a burn actually needs. Short bands (~4k sectors) reach ~0.3 turns; 50k-sector bands
  reach 0.1-1.9 turns with segmented T(lba) fitting, robust period rejection and an unwrap guard,
  but still miss the 0.1-turn target. Experimental. See [docs/ALT_METHODS.md](docs/ALT_METHODS.md).
- `--speed` / `compare` separate completion-latency bias from geometry.
- `info` dumps INQUIRY, GET CONFIGURATION, READ DISC STRUCTURE, MODE SENSE and an ATA SMART attempt;
  most of it is media identity, not radii.
- `analyze` computes per-group means, pooled sigma, a control chart and a shrinkage estimate.

### Speed and session differential

`calibrate --speed <kbps>` performs the same radius fit at a selected speed. At 60 points /
12 angles on the 43614 B disc, two 1x runs gave inner errors +3.1 and +11.0 um (mean +7.1,
repeat SD 5.6) and outer +8.0/+4.0 um (mean +6.0, repeat SD 2.8). One complete 4x run gave
+10.1/+4.1 um. The 4x-1x difference is +3.1/-1.9 um; with n=1 at 4x and the 1x repeat SD
(5.6/2.8) its 95 % interval is roughly +-15-20 um, not +-9/5.5. Two further 4x attempts hung in a
READ (CPU idle, no result) and were abandoned, so the 4x sample is a single survivor and cannot
bound typical 4x behaviour. The defensible statement is "no resolvable speed effect below
~10-15 um", not "bias below 9/5.5 um". See `analysis/speed60.md`.

These are experimental and need validation on the target drive before being trusted.

## Build and run

Requires Windows and the .NET 8 SDK (or newer). Raw device access requires an **elevated**
process.

```bat
dotnet build -c Release
dotnet run -c Release --project src\BluRayGeometryCalibration -- selftest
dotnet run -c Release --project src\BluRayGeometryCalibration -- pipeline --drive E: --profile best --output-dir runs\disc-A
:: or a single geometry pass
dotnet run -c Release --project src\BluRayGeometryCalibration -- calibrate --drive E: --json bd.json --csv points.csv
```

Options:

```
--drive <letter>   optical drive, e.g. E: (required)
--points <n>       target radii across the disc (default 60)
--angles <n>       angular positions averaged per radius (default 6)
--reps <n>         read pairs per block (default 16)
--max-frac <f>     fraction of the disc to measure (default 0.92)
--min-frac <f>     first fraction (default 0.02)
--point-timeout <s> skip a point after this many seconds
--chunk-points <n>  cool down after every n points
--cooldown <s>      cool-down duration
--allow-period-recovery  allow >2P period recovery (diagnostic; off by default)
--speed <kbps>     SET CD SPEED before measuring (BD-RE: 9000 = 2x CLV)
--cubic            also fit cubic pitch coefficients (experimental)
--json <file>      full result as JSON (geometry + measured points)
--csv <file>       measured points as CSV
--quiet            only the final summary
```

Exit code `0` on success, `5` when the result is flagged `suspect`, `2` on error.

Raw output from the validation run is in `examples/verbatim-43614.json` (geometry + measured points)
and `examples/verbatim-43614-points.csv`; the reference preset values are quoted from the
DiscImageStudio built-in `bd-re-verbatim-43614`

The disc must contain readable data over the measured range (2 %–92 % of capacity); a blank
disc is rejected. The tool never writes to the disc.

## Limits

- **Absolute scale** uses a fixed physical constant of 30,066.75 channel bits per sector
  (`(2760 + 496*1932 + 1104)/32`), independent of the reported capacity. The nominal 24/58 mm
  derivation reproduces it to 7e-7. The frequently quoted `16384 × 66/36 = 30037.3` converts user bits at the
  1x rates (66.0/36.0 Mbps); the 0.098 % gap to 30,066.75 is consistent with the rounded
  36 Mbps specification and run-in/out, so it is not a competing absolute scale. Without an independent reference, absolute accuracy is
  ~0.01–0.05 mm.
- Weights are relative inverse variances; overall scale cancels in the fit and in the
  reported standard errors, which are computed from the weighted residual variance. `chi2/dof`
  is normalised to mean weight 1. `sigmaRad` is a per-sample phase sigma, so the absolute scale
  of the weights is not a calibrated inverse variance; treat the SEs as model-based.
  The JSON field `reducedChiSquare` is `chi2/dof / meanWeight` and carries mm^2 units; it is
  not the conventional chi2/dof. The timing sigmas are conservative (implied sigma 4-7x the
  observed scatter), so center values are stable but standard errors are model dependent.
- **Read-speed mode matters.** On the reference BD-RE, `--speed 9000` selects 2x CLV and is
  the validated condition; the default was 6x CAV with about 2.4x the RMS. CAV is still
  measurable, so a 0-usable run should be diagnosed from the mode, any `--period-prior`, and
  read stalls, not assumed to be "CAV unsupported".
- The outlier cut is effectively 0.18–0.30 mm, i.e. roughly 9–14 sigma at the observed
  0.02 mm residual, not a literal 3-sigma cut. It runs only with at least 12 points and never
  trims below 9; results are flagged `suspect` when fewer than 12 points survive or more than
  25 % are rejected.
- Reads require FUA. If the drive does not support it, the result is marked `suspect` and a
  warning is printed, because cached reads break the completion-time assumption.
- The period search covers 2–120 ms (about 1x–8x BD).
- **Pitch profile** (experimental): `fit --csv points.csv --profile profile.json` fits a
  penalised piecewise-linear `r^2(n)` (linear spline, GCV-selected roughness) and reports
  `p(r)` with a standard-error band. It is the honest replacement for the cubic model: it can
  detect percent-level steps without claiming unidentifiable coefficients. On the committed
  data it reduces residual RMS from 0.0212 to 0.0176 mm (BD-RE) and 0.0181 to 0.0148 mm
  (disc B, 120 points), while the fitted pitch stays flat at 0.3201/0.3200 um.
- **Cubic pitch** coefficients are not identifiable at this noise level. The local covariance
  SE(c1) ≈ 0.05 is a boundary/collinearity artifact; a profile-likelihood / bootstrap analysis
  gives |c1| ≲ 3e-3 (1 sigma), i.e. constant pitch to ~0.3 %. A 3-sigma detection of 1e-5 would
  need nanometre-level points or ~1e8 samples (using the 3e-3 bound). Cubic fits hit the ±1e-3
  clamps and improve the unweighted RMS by <1 % (F ≈ 0.47, not significant); the weighted cubic
  RMS is slightly better (120 points: 0.01804 vs 0.01814), so the earlier "worse" comparison
  mixed weighted and unweighted metrics.
  The earlier "unweighted cubic worse than linear" comparison was the wrong metric: unweighted
  linear is 0.0271, so the cubic is only a non-significant 3 % better. At 1e-5 the radius effect
  is ~40 nm; format pitch tolerance is ~1 %. Use a penalised monotone pitch profile if a shape
  model is really needed.
- **Single-layer 25 GB only.** `DiscProfile.BluRay` accepts 11,000,000–12,219,392 sectors
  (32-aligned); anything else is rejected rather than silently mis-scaled.
- **BD-R** was tested once on a Verbatim 64099 full-disc burn (60/6: +0.017 / +0.021 mm);
  write-once media still needs an already-burned disc to measure.
- Reads request one sector. `CompletionBit` models the end of the containing 32-sector cluster,
  so differences between probes are exact, but absolute sector offsets are not used.
- The method needs a drive whose completion timestamp is stable to a few microseconds; some
  drives/USB bridges are noisier. Check `rms` and the `suspect` flag.

## License and attribution

GPL-3.0. The read-timing method follows the published approach of
[disc-probe](https://github.com/Ashley-QwQ/disc-probe) (GPL-3.0-or-later) and
[Discratcher](https://github.com/POPCORNBOOM/Discratcher) (GPL-3.0), and the code was extracted
from the DiscImageStudio read-timing integration (GPL-3.0). See `THIRD-PARTY-NOTICES.md`.
