"""Plateau analysis: endpoint error vs total measurements.

Reference: Verbatim BD-RE 43614 photo preset 23.987216 / 57.988779 mm.
Reads the committed result JSONs; missing future runs are skipped automatically.
"""
import json
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
REF = (23.987216, 57.988779)
CASES = [
    ("43614 A 60/6", "examples/verbatim-43614.json", 60, 6),
    ("43614 B 60/6", "examples/verbatim-43614-discB-60x6.json", 60, 6),
    ("43614 B 60/12", "examples/verbatim-43614-discB-60x12.json", 60, 12),
    ("43614 B 120/6", "examples/verbatim-43614-discB-120x6.json", 120, 6),
    ("43614 B 128/8", "examples/verbatim-43614-discB-128x8.json", 128, 8),
    ("43614 B 180/6", "examples/verbatim-43614-discB-180x6.json", 180, 6),
    ("43614 B 240/6", "examples/verbatim-43614-discB-240x6.json", 240, 6),
]


def main():
    rows = []
    for label, rel, points, angles in CASES:
        path = ROOT / rel
        if not path.exists():
            continue
        data = json.loads(path.read_text(encoding="utf-8"))
        inner = data["innerRadiusMm"]
        outer = data["outerRadiusMm"]
        rows.append({
            "label": label,
            "points": points,
            "angles": angles,
            "measurements": points * angles,
            "inner": inner,
            "outer": outer,
            "err_inner_um": (inner - REF[0]) * 1000,
            "err_outer_um": (outer - REF[1]) * 1000,
            "rms_mm": data["rmsResidualMm"],
            "se_inner_um": data.get("innerStdErrMm", float("nan")) * 1000,
            "se_outer_um": data.get("outerStdErrMm", float("nan")) * 1000,
        })
    rows.sort(key=lambda row: row["measurements"])
    print("| config | total measurements | inner err (um) | outer err (um) | RMS (mm) | SE inner (um) | SE outer (um) |")
    print("|---|---|---|---|---|---|---|")
    for row in rows:
        print(f"| {row['label']} | {row['measurements']} | {row['err_inner_um']:+.1f} | "
              f"{row['err_outer_um']:+.1f} | {row['rms_mm']:.4f} | {row['se_inner_um']:.1f} | {row['se_outer_um']:.1f} |")
    out = ROOT / "analysis" / "plateau.json"
    out.write_text(json.dumps(rows, indent=2), encoding="utf-8")
    print("wrote", out)


if __name__ == "__main__":
    main()
