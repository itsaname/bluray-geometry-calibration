# bluray-geometry-calibration

**English** | [简体中文](README.zh-CN.md)

**Turn a Blu-ray drive into a geometry probe — no camera, no photo target.**

An experiment for **DiscImageStudio (DIS)** calibration: recover a burned disc's
inner radius, outer radius and pitch from the drive's own sector-completion timing,
without the usual photo-calibration workflow.

## The headline

| what | result |
|---|---|
| best 60-point fixed session | **0.00833 mm** weighted RMS |
| best 40-point session | **0.0107 mm** weighted RMS |
| 40-session typical | **0.011–0.016 mm** |
| absolute scale uncertainty | **~0.55 %**, not resolved by timing alone |

The best 60-point result agreed with a **community BD-RE preset** to
**+0.0003 mm inner / +0.0097 mm outer** on one disc. That preset is not an actual
photo measurement of the disc and not a metrology reference.

## Can it replace photo calibration?

**Absolute geometry: not from this data alone.** Timing is a very precise relative
measurement, but a wrong ruler and a non-standard disc produce the same timing
signature. The ~0.55 % scale ambiguity (≈0.32 mm at the outer edge) is much larger
than the ~0.01 mm repeatability.

**Per-disc photo workflow: conditionally, yes.** If an absolute anchor already
exists for the drive/disc family — an actual photo measurement, a known disc, or a
metrology reference — timing can replace repeated per-disc photo sessions:

- ~0.01 mm repeatability;
- inner, outer and pitch in one pass;
- DIS-compatible preset and offline CSV;
- detects disc-to-disc variation at the 0.01 mm level.

For DIS, the practical route is hybrid: keep photo calibration as the absolute
reference, use timing for every subsequent disc and for QC, and re-check when the
two disagree by more than ~0.02 mm.

## How it works

For two reads separated by a known number of sectors:

```
r = dn * bit / theta
bit = 74.5 nm
SectorBits = 30066.75
```

The phase `theta` comes from sector-completion timestamps. Points at several angles
and spacings are combined into a radius; a global linear fit of `r²` versus LBA
gives inner radius, outer radius and pitch.

The main failure mode is a period lock on a harmonic (especially 8×). The period
chooser has a hard 2× cap by default and drops low-lock points instead of silently
averaging them.

## Quick start

```bat
git clone <this repo>
cd bluray-geometry-calibration
dotnet build -c Release
dotnet run -c Release --project src\BluRayGeometryCalibration -- selftest

:: 40-point geometry pass; this BD-RE needs 2x CLV
dotnet run -c Release --project src\BluRayGeometryCalibration -- calibrate ^
  --drive E: --speed 9000 --points 40 --angles 6 --multi-spacing ^
  --json bd.json --csv bd.csv
```

Requires Windows, .NET 8, an elevated shell, and a burned readable disc.
Do not use `--period-prior` with `--speed 9000` unless the prior was measured in
the same mode.

## What is in this repository

| path | content |
|---|---|
| [docs/DATA.md](docs/DATA.md) | **all campaigns and detailed result tables** (English) |
| [docs/DATA.zh-CN.md](docs/DATA.zh-CN.md) | detailed data (Chinese) |
| [docs/AUDIT-2026-12-10.md](docs/AUDIT-2026-12-10.md) | canonical technical audit |
| [docs/WORKFLOW.md](docs/WORKFLOW.md) | recommended calibration workflow |
| [docs/DERIVATION.md](docs/DERIVATION.md) | full derivation |
| [analysis/](analysis/) | historical analysis notes and variance scripts |

Detailed data includes:

- 15 × 60-point angle-mode sessions (fixed / stratified / random);
- 40 × 40-point 2× CLV repeat sessions;
- common-LBA and pairwise variance, including 40–44 mm;
- 1× vs 2×, strict spacing vote, period Monte Carlo, narrow-pulse test;
- band/winding validation with the paired radius model;
- drive/disc scope and all limitations.

## Established

- timing weights are **3.5–6× too wide** (k ≈ 0.17–0.28);
- 40-point repeatability **0.011–0.016 mm**, best **0.0107 mm**;
- 60-point fixed can reach **0.00833 mm**;
- 2× CLV is the correct default; 1× was not better;
- strict spacing voting does **not** improve precision;
- band residuals fall from ~0.37 to ~0.10 turns with the paired radius model.

## Not established

- absolute radius/pitch calibration;
- separable session variance per radial band (values are bounds);
- production use across drives/discs; this is one drive and one disc family;
- any benefit from the cubic term;
- a joint band+paired pipeline.

Absolute scale ambiguity remains **~0.55 %** (≈0.32 mm at the outer edge). Read
[docs/DATA.md](docs/DATA.md) for the full evidence and caveats.

## License

GPL-3.0. Attribution to disc-probe / Discratcher / DiscImageStudio.
