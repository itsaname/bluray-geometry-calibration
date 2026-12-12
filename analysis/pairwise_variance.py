#!/usr/bin/env python3
"""Pairwise (all-available-LBA) variance model for repeated sessions.

The common-LBA analysis in variance_model.py can lose an entire radial band when
random point selection means no single LBA is shared by all sessions.  This
script uses every pair of sessions that share at least one LBA in a bin:

    E[(e_s - e_t)^2] = 2 sigma_session^2 + sigma_point^2 (1/n_s + 1/n_t)

where e_s is the session mean residual in the bin and n_s is the number of LBAs
that session contributes.  sigma_point^2 is estimated from the within-session
variance across LBAs.  The result is still a pilot: the number of independent
pairs is much smaller than the number of rows.

Usage:
  python analysis/pairwise_variance.py out/b40all --json pairwise.json
"""
import argparse
import csv
import glob
import json
import math
import os
from collections import defaultdict

import numpy as np

TOTAL = 12_219_392
BIT = 74.5e-6
SECTOR_BITS = 30066.75


def radius(lba):
    return math.sqrt(24 * 24 + (58 * 58 - 24 * 24) * lba / TOTAL)


def load(path):
    out = {}
    for row in csv.DictReader(open(path, encoding="utf-8")):
        out[int(row["lba"])] = (float(row["radius_mm"]), float(row["weight"]))
    return out


def fit_all(sessions):
    x, y, w = [], [], []
    for s in sessions:
        for lba, (r, wy) in s.items():
            x.append(lba)
            y.append(r * r)
            w.append(wy)
    x = np.asarray(x)
    y = np.asarray(y)
    w = np.asarray(w)
    design = np.column_stack([np.ones_like(x), x])
    normal = design.T @ (w[:, None] * design)
    a, b = np.linalg.solve(normal, design.T @ (w * y))
    return a, b, np.linalg.inv(normal)


def pairwise_bin(sessions, residuals, lo, hi, a, b):
    # residuals[session][lba]
    members = []
    for si, s in enumerate(sessions):
        lbas = [l for l in s if lo <= radius(l) < hi]
        if lbas:
            members.append((si, lbas))
    if len(members) < 3:
        return None

    # Robust point scatter: a single bad radial point must not inflate the whole bin.
    all_residuals = np.array([residuals[si][l] for si, lbas in members for l in lbas])
    med = float(np.median(all_residuals))
    sigma_point = 1.4826 * float(np.median(np.abs(all_residuals - med)))

    # pairwise session-mean differences on shared LBAs
    diffs = []
    noise = []
    for i in range(len(members)):
        si, li = members[i]
        for j in range(i + 1, len(members)):
            sj, lj = members[j]
            common = sorted(set(li) & set(lj))
            if not common:
                continue
            d = np.mean([residuals[si][l] for l in common]) - np.mean(
                [residuals[sj][l] for l in common])
            diffs.append(float(d * d / 2))
            noise.append(sigma_point ** 2 * 0.5 * (1 / len(common) + 1 / len(common)))
    if len(diffs) < 3:
        return None

    raw = float(np.median(diffs))
    subtract = float(np.mean(noise))
    sigma_session2 = max(0.0, raw - subtract)
    # standard error of the pairwise mean; still optimistic because pairs share sessions
    se = 1.4826 * float(np.median(np.abs(np.array(diffs) - raw))) / math.sqrt(len(diffs))
    sigma_timing = float(np.median([
        1.0 / (2 * sessions[si][l][0] * math.sqrt(sessions[si][l][1]))
        for si, lbas in members for l in lbas
    ]))
    k = math.sqrt(sigma_point ** 2 + sigma_session2) / sigma_timing if sigma_timing else 0.0
    return {
        "rMin": lo,
        "rMax": hi,
        "sessions": len(members),
        "observations": sum(len(l) for _, l in members),
        "pairs": len(diffs),
        "sigmaSession": math.sqrt(sigma_session2),
        "sigmaSessionSe": math.sqrt(se),
        "sigmaSessionUpper": math.sqrt(raw),
        "sigmaPoint": sigma_point,
        "sigmaTiming": sigma_timing,
        "k": k,
    }


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("directory")
    ap.add_argument("--json", required=True)
    args = ap.parse_args()
    files = sorted(glob.glob(os.path.join(args.directory, "*.csv")))
    sessions = [load(f) for f in files]
    a, b, cov = fit_all(sessions)
    residuals = {
        si: {lba: r - math.sqrt(a + b * lba) for lba, (r, _) in s.items()}
        for si, s in enumerate(sessions)
    }
    bins = []
    for lo in range(24, 60, 4):
        row = pairwise_bin(sessions, residuals, lo, lo + 4, a, b)
        if row:
            bins.append(row)
    out = {
        "sessions": len(sessions),
        "innerRadiusMm": math.sqrt(a),
        "outerRadiusMm": math.sqrt(a + b * TOTAL),
        "bins": bins,
        "method": "pairwise session means on shared LBAs; within-session point variance subtracted",
    }
    with open(args.json, "w", encoding="utf-8") as fh:
        json.dump(out, fh, indent=2)
    print(json.dumps(out, indent=2))


if __name__ == "__main__":
    main()
