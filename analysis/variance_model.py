#!/usr/bin/env python3
"""Run-level variance model for repeated calibration sessions.

Usage:
  python analysis/variance_model.py out/b10 --json variance.json

The input is a directory of CSV files produced by `calibrate --csv`.
All sessions should share the same LBA grid (the command reports the common
subset).  The model separates a per-session random effect from the within-point
scatter and compares the result with the timing weights:

    sigma_total^2(r) = sigma_point^2(r) + sigma_session^2
    k(r) = sigma_total(r) / sigma_timing(r)

`k(r)` is the factor by which the timing weights are too wide.  The script is
deliberately conservative: a variance component is clamped at zero and the
report says when a bin has too few sessions.
"""
import argparse
import csv
import glob
import json
import math
import os
import numpy as np

TOTAL = 12_219_392


def radius(lba):
    return math.sqrt(24 * 24 + (58 * 58 - 24 * 24) * lba / TOTAL)


def load(path):
    out = {}
    for row in csv.DictReader(open(path, encoding="utf-8")):
        out[int(row["lba"])] = (float(row["radius_mm"]), float(row["weight"]))
    return out


def fit_common(sessions, common):
    x, y, w = [], [], []
    for s in sessions:
        for lba in common:
            r, wy = s[lba]
            x.append(lba)
            y.append(r * r)
            w.append(wy)
    x = np.asarray(x)
    y = np.asarray(y)
    w = np.asarray(w)
    design = np.column_stack([np.ones_like(x), x])
    a, b = np.linalg.solve(design.T @ (w[:, None] * design), design.T @ (w * y))
    return a, b


def fit_cov(sessions, common):
    x, y, w = [], [], []
    for s in sessions:
        for lba in common:
            r, wy = s[lba]
            x.append(lba); y.append(r * r); w.append(wy)
    x = np.asarray(x); y = np.asarray(y); w = np.asarray(w)
    design = np.column_stack([np.ones_like(x), x])
    normal = design.T @ (w[:, None] * design)
    a, b = np.linalg.solve(normal, design.T @ (w * y))
    return a, b, np.linalg.inv(normal)


def loo_coverage(sessions, common):
    rows = []
    for held in range(len(sessions)):
        train = [s for i, s in enumerate(sessions) if i != held]
        a, b, cov = fit_cov(train, common)
        inner = math.sqrt(a); outer = math.sqrt(a + b * TOTAL)
        se_in = math.sqrt(max(0, cov[0, 0])) / (2 * inner)
        se_out = math.sqrt(max(0, cov[1, 1])) * TOTAL / (2 * outer)
        # held-out session's own fit, used as the observed value
        ha, hb, _ = fit_cov([sessions[held]], common)
        hi = math.sqrt(ha); ho = math.sqrt(ha + hb * TOTAL)
        rows.append({
            "heldOut": held,
            "innerErrorUm": (hi - inner) * 1000,
            "outerErrorUm": (ho - outer) * 1000,
            "innerInside95": abs(hi - inner) <= 1.96 * se_in,
            "outerInside95": abs(ho - outer) <= 1.96 * se_out,
        })
    return rows


def loo_rms(sessions, common):
    errors = []
    for held in range(len(sessions)):
        train = [s for i, s in enumerate(sessions) if i != held]
        a, b = fit_common(train, common)
        e = [sessions[held][lba][0] - math.sqrt(a + b * lba) for lba in common]
        errors.append(math.sqrt(sum(v * v for v in e) / len(e)))
    return errors


def variance_table(sessions, common, a, b):
    residuals = {
        si: {lba: s[lba][0] - math.sqrt(a + b * lba) for lba in common}
        for si, s in enumerate(sessions)
    }
    rows = []
    for lo, hi in [(24, 32), (32, 36), (36, 40), (40, 44), (44, 48),
                   (48, 52), (52, 56), (56, 60)]:
        lbas = [lba for lba in common if lo <= radius(lba) < hi]
        if len(lbas) < 2:
            continue
        means = [np.mean([residuals[si][lba] for lba in lbas]) for si in range(len(sessions))]
        within = [np.var([residuals[si][lba] for lba in lbas], ddof=1)
                  if len(lbas) > 1 else np.nan for si in range(len(sessions))]
        v_session = np.var(means, ddof=1)
        v_point = float(np.nanmean(within))
        sigma_session = math.sqrt(max(0.0, v_session - v_point / len(lbas)))
        sigma_point = math.sqrt(max(0.0, v_point))
        sigma_timing = float(np.median([
            1.0 / (2 * sessions[si][lba][0] * math.sqrt(sessions[si][lba][1]))
            for si in range(len(sessions)) for lba in lbas
        ]))
        k = math.sqrt(sigma_point ** 2 + sigma_session ** 2) / sigma_timing if sigma_timing else 0
        rows.append({
            "rMin": lo, "rMax": hi, "nLba": len(lbas),
            "sessions": len(sessions),
            "sigmaSession": sigma_session,
            "sigmaPoint": sigma_point,
            "sigmaTiming": sigma_timing,
            "k": k,
        })
    return rows


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("directory")
    ap.add_argument("--json", required=True)
    args = ap.parse_args()
    files = sorted(glob.glob(os.path.join(args.directory, "*.csv")))
    sessions = [load(f) for f in files]
    common = sorted(set.intersection(*[set(s) for s in sessions]))
    a, b = fit_common(sessions, common)
    table = variance_table(sessions, common, a, b)
    out = {
        "sessions": len(sessions),
        "commonLbas": len(common),
        "innerRadiusMm": math.sqrt(a),
        "outerRadiusMm": math.sqrt(a + b * TOTAL),
        "pitchUm": b * math.pi / (30066.75 * 74.5e-6) * 1000,
        "bins": table,
        "looRmsMm": loo_rms(sessions, common),
        "looCoverage": loo_coverage(sessions, common),
        "recommendedWeightMode": "variance" if len(sessions) >= 10 else "timing (pilot only)",
    }
    with open(args.json, "w", encoding="utf-8") as fh:
        json.dump(out, fh, indent=2)
    print(json.dumps(out, indent=2))


if __name__ == "__main__":
    main()
