"""Subsampling study: how do endpoint errors scale with the number of measured points?

Uses the committed CSVs (already measured). For each N, draw random subsets, refit the same
weighted r^2 = a + b*lba model, and report the spread of inner/outer. This isolates the
point-count effect without new hardware time.
"""
import csv
import json
import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
TOTAL = 12_219_392


def load(path):
    lba, radius, weight = [], [], []
    with open(path, newline="", encoding="utf-8") as handle:
        for row in csv.DictReader(handle):
            lba.append(float(row["lba"]))
            radius.append(float(row["radius_mm"]))
            weight.append(float(row["weight"]))
    return np.array(lba), np.array(radius), np.array(weight)


def fit(lba, radius, weight):
    x = lba
    y = radius * radius
    w = weight
    sw = w.sum()
    sx = (w * x).sum()
    sy = (w * y).sum()
    sxx = (w * x * x).sum()
    sxy = (w * x * y).sum()
    b = (sxy - sx * sy / sw) / (sxx - sx * sx / sw)
    a = (sy - b * sx) / sw
    inner = np.sqrt(max(0.0, a))
    outer = np.sqrt(max(0.0, a + b * TOTAL))
    return inner, outer


def main():
    files = {
        "BD-RE 43614 60/6": ROOT / "examples/verbatim-43614-points.csv",
        "BD-RE 43614 discB 120/6": ROOT / "examples/verbatim-43614-discB-120x6-points.csv",
    }
    rng = np.random.default_rng(12345)
    report = {}
    for name, path in files.items():
        lba, radius, weight = load(path)
        n_total = len(lba)
        rows = []
        counts = [n for n in (15, 20, 30, 40, 60, 80, 100, 118) if n <= n_total]
        if n_total not in counts:
            counts.append(n_total)
        for n in counts:
            draws = 400 if n < n_total else 1
            inners, outers = [], []
            for _ in range(draws):
                idx = rng.choice(n_total, size=n, replace=False)
                i, o = fit(lba[idx], radius[idx], weight[idx])
                inners.append(i)
                outers.append(o)
            rows.append({
                "n": n,
                "draws": draws,
                "inner_mean": float(np.mean(inners)),
                "inner_sd": float(np.std(inners, ddof=1)) if draws > 1 else 0.0,
                "outer_mean": float(np.mean(outers)),
                "outer_sd": float(np.std(outers, ddof=1)) if draws > 1 else 0.0,
            })
        report[name] = rows
    print(json.dumps(report, indent=2))
    out = ROOT / "analysis" / "point-count.json"
    out.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print("wrote", out, file=sys.stderr)


if __name__ == "__main__":
    main()
