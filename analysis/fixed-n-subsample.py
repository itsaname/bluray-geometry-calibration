"""Same-session N effect via subsampling, plus session spread at fixed N.

For each measured session (committed point clouds), fit the full set and many random 60-point
subsets with the same weighted r^2 model. This separates:
  - N effect: full-N minus 60-point-subset, within one session (same disc, same time);
  - session effect: 60-point-subset errors across different sessions.
"""
import csv
import json
import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
REF = (23.987216, 57.988779)
TOTAL = 12_219_392


def load_csv(path):
    lba, radius, weight = [], [], []
    with open(path, newline="", encoding="utf-8") as handle:
        for row in csv.DictReader(handle):
            lba.append(float(row["lba"]))
            radius.append(float(row["radius_mm"]))
            weight.append(float(row["weight"]))
    return np.array(lba), np.array(radius), np.array(weight)


def load_json_points(path):
    data = json.loads(Path(path).read_text(encoding="utf-8"))
    pts = data["points"]
    return (np.array([p["lba"] for p in pts], float),
            np.array([p["radiusMm"] for p in pts], float),
            np.array([p["weight"] for p in pts], float))


def fit(lba, radius, weight):
    x, y, w = lba, radius * radius, weight
    sw = w.sum(); sx = (w * x).sum(); sy = (w * y).sum()
    sxx = (w * x * x).sum(); sxy = (w * x * y).sum()
    b = (sxy - sx * sy / sw) / (sxx - sx * sx / sw)
    a = (sy - b * sx) / sw
    inner = np.sqrt(max(0, a)); outer = np.sqrt(max(0, a + b * TOTAL))
    return (inner - REF[0]) * 1000, (outer - REF[1]) * 1000


def main():
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    sources = {
        "B 120/6": ROOT / "examples/verbatim-43614-discB-120x6-points.csv",
        "B 128/8": ROOT / "examples/verbatim-43614-discB-128x8-points.csv",
        "B 180/6": ROOT / "examples/verbatim-43614-discB-180x6-points.csv",
    }
    path60 = ROOT / "examples/session-60-a.json"
    sessions = {}
    for name, path in sources.items():
        if path.exists():
            sessions[name] = load_csv(path)
    if path60.exists():
        sessions["session-60-a"] = load_json_points(path60)

    rng = np.random.default_rng(20261207)
    rows = []
    subset_errors = []
    for name, (lba, radius, weight) in sessions.items():
        full_i, full_o = fit(lba, radius, weight)
        n = len(lba)
        m = min(60, n)
        draws_i, draws_o = [], []
        for _ in range(500):
            idx = rng.choice(n, size=m, replace=False)
            i, o = fit(lba[idx], radius[idx], weight[idx])
            draws_i.append(i); draws_o.append(o)
        di = np.array(draws_i); do = np.array(draws_o)
        subset_errors.append((name, di.mean(), do.mean(), di.std(ddof=1), do.std(ddof=1)))
        rows.append((name, n, full_i, full_o, di.mean(), do.mean(),
                     full_i - di.mean(), full_o - do.mean(), di.std(ddof=1), do.std(ddof=1)))

    print("| session | n | full inner/outer err | 60-subset mean | N effect (full−60) | subset SD |")
    print("|---|---|---|---|---|---|")
    for r in rows:
        print(f"| {r[0]} | {r[1]} | {r[2]:+.1f}/{r[3]:+.1f} | {r[4]:+.1f}/{r[5]:+.1f} | "
              f"{r[6]:+.1f}/{r[7]:+.1f} | {r[8]:.1f}/{r[9]:.1f} |")
    ni = np.array([r[6] for r in rows]); no = np.array([r[7] for r in rows])
    print(f"\nN effect across sessions: inner {ni.mean():+.2f} ± {ni.std(ddof=1):.2f}, "
          f"outer {no.mean():+.2f} ± {no.std(ddof=1):.2f} um (mean ± SD)")
    si = np.array([r[1] for r in subset_errors]); so = np.array([r[2] for r in subset_errors])
    print(f"60-point subset across sessions: inner {si.mean():+.2f} ± {si.std(ddof=1):.2f}, "
          f"outer {so.mean():+.2f} ± {so.std(ddof=1):.2f} um (session SD at fixed N=60)")


if __name__ == "__main__":
    main()
