#!/usr/bin/env python3
"""Compare angular sampling modes with a common absolute threshold and a
normal + outlier mixture model.

Usage:
    python analysis/angle_noise_model.py <csv-dir> [<csv-dir> ...]

Each directory is scanned for *.csv files with columns lba,radius_mm,weight.
The first token of the file name is treated as the mode label
(e.g. fixed-r2.csv -> fixed).
"""
from __future__ import annotations

import csv
import math
import sys
from pathlib import Path

import numpy as np


def load(path: Path):
    rows = []
    with path.open(newline="", encoding="utf-8") as handle:
        for row in csv.DictReader(handle):
            rows.append((float(row["lba"]), float(row["radius_mm"]), float(row["weight"])))
    return rows


def residuals(rows):
    x = np.array([r[0] for r in rows], dtype=float)
    r = np.array([r[1] for r in rows], dtype=float)
    w = np.array([r[2] for r in rows], dtype=float)
    y = r * r
    design = np.column_stack([np.ones_like(x), x])
    weighted = design.T @ (w[:, None] * design)
    beta = np.linalg.solve(weighted, design.T @ (w * y))
    # Huber IRLS so a single 0.3 mm point cannot dominate the summary RMS; the per-run
    # calibrator already uses a robust fit, and this keeps the analysis consistent with it.
    for _ in range(8):
        residual = y - design @ beta
        scale = 1.4826 * np.median(np.abs(residual - np.median(residual)))
        scale = max(scale, 1e-9)
        u = np.abs(residual) / scale
        huber = np.where(u <= 1.345, 1.0, 1.345 / np.maximum(u, 1e-9))
        robust_w = w * huber
        weighted = design.T @ (robust_w[:, None] * design)
        beta = np.linalg.solve(weighted, design.T @ (robust_w * y))
    # Convert the r^2 residual back to a radius residual.
    return r, (y - design @ beta) / (2 * r)


def mixture_mle(values: np.ndarray, outlier_scale: float = 4.0):
    """Grid search for sigma and outlier fraction in
    (1-p) N(0, s^2) + p N(0, (k s)^2).
    """
    values = values[np.isfinite(values)]
    if values.size < 5:
        return float("nan"), float("nan")
    best = (-math.inf, float("nan"), float("nan"))
    for sigma in np.linspace(max(1e-4, np.median(np.abs(values)) / 3), max(values) / 2 + 1e-4, 160):
        core = np.exp(-0.5 * (values / sigma) ** 2) / sigma
        tail = np.exp(-0.5 * (values / (outlier_scale * sigma)) ** 2) / (outlier_scale * sigma)
        for p in np.linspace(0.0001, 0.50, 120):
            density = (1 - p) * core + p * tail
            # Beta(1, 9) prior: the tail is expected but should not be allowed to run
            # to an unidentifiable 50 % just because a small bin has few points.
            score = np.log(np.maximum(density, 1e-300)).sum() + 8 * math.log(1 - p)
            if score > best[0]:
                best = (score, sigma, p)
    return best[1], best[2]


def main(directories):
    runs = []
    for directory in map(Path, directories):
        for path in sorted(directory.glob("*.csv")):
            mode = path.stem.split("-", 1)[1] if "-" in path.stem else path.stem
            r, e = residuals(load(path))
            runs.append((mode, path.stem, r, e))
    if not runs:
        raise SystemExit("no CSV files found")

    modes = sorted({run[0] for run in runs})
    print(f"runs: {len(runs)} ({', '.join(f'{m}:{sum(1 for r in runs if r[0]==m)}' for m in modes)})")
    print()
    print("Common absolute thresholds (counts / pooled points)")
    thresholds = [0.020, 0.025, 0.030, 0.040, 0.050]
    print("mode      " + " ".join(f">{t:.3f}" for t in thresholds))
    for mode in modes:
        errors = np.concatenate([run[3] for run in runs if run[0] == mode])
        counts = " ".join(f"{int((np.abs(errors) > t).sum()):>6d}" for t in thresholds)
        print(f"{mode:<9} {counts}   n={errors.size}")

    print()
    print("Radial bins: core sigma (MAD) and mixture (sigma, outlier p)")
    bins = [(24, 32), (32, 40), (40, 44), (44, 48), (48, 54), (54, 60)]
    header = "mode      " + " ".join(f"{a:02d}-{b:02d}" for a, b in bins)
    print(header)
    for mode in modes:
        cells = []
        for low, high in bins:
            values = np.concatenate([
                run[3][(run[2] >= low) & (run[2] < high)] for run in runs if run[0] == mode
            ])
            if values.size < 5:
                cells.append("   -  ")
                continue
            core = 1.4826 * np.median(np.abs(values - np.median(values)))
            sigma, p = mixture_mle(values)
            cells.append(f"{core:.4f}/{100*p:.0f}%")
        print(f"{mode:<9} " + " ".join(f"{c:>10}" for c in cells))

    print()
    print("Global mixture per mode")
    for mode in modes:
        values = np.concatenate([run[3] for run in runs if run[0] == mode])
        core = 1.4826 * np.median(np.abs(values - np.median(values)))
        sigma, p = mixture_mle(values)
        # Point-level bootstrap interval; it is descriptive only because points within a
        # run are correlated.
        rng = np.random.default_rng(7)
        ps = []
        for _ in range(200):
            sample = values[rng.integers(0, values.size, values.size)]
            _, pb = mixture_mle(sample)
            ps.append(pb)
        lo, hi = np.quantile(ps, [0.025, 0.975])
        print(f"{mode:<9} n={values.size:3d} core={core:.5f} mm  "
              f"mixture sigma={sigma:.5f} mm  p={100*p:.1f}% [{100*lo:.1f}, {100*hi:.1f}]  rms={np.sqrt(np.mean(values**2)):.5f} mm")

    print()
    print("Run summaries")
    for mode, name, r, e in runs:
        print(f"{name:<14} n={e.size:3d} rms={np.sqrt(np.mean(e**2)):.5f} "
              f"median_abs={np.median(np.abs(e)):.5f} max={np.max(np.abs(e)):.5f} mm")


if __name__ == "__main__":
    main(sys.argv[1:])
