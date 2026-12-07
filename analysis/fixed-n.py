"""Fixed-N repeated-session analysis: separate N from session.

Reads examples/session-{60,120}-{a,b,c}.json, computes endpoint errors against the 43614
reference, reports per-N mean/SD, the N=120 minus N=60 difference with a Welch interval, and
a variance decomposition (between-session vs within-N).
"""
import json
import sys
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
REF = (23.987216, 57.988779)


def main():
    try:
        sys.stdout.reconfigure(encoding="utf-8")
    except Exception:
        pass
    rows = []
    for points in (60, 120):
        for tag in ("a", "b", "c"):
            path = ROOT / "examples" / f"session-{points}-{tag}.json"
            if not path.exists():
                continue
            data = json.loads(path.read_text(encoding="utf-8"))
            rows.append({
                "points": points,
                "tag": tag,
                "inner": data["innerRadiusMm"],
                "outer": data["outerRadiusMm"],
                "err_i": (data["innerRadiusMm"] - REF[0]) * 1000,
                "err_o": (data["outerRadiusMm"] - REF[1]) * 1000,
                "rms": data["rmsResidualMm"],
                "se_i": data.get("innerStdErrMm", 0) * 1000,
                "se_o": data.get("outerStdErrMm", 0) * 1000,
            })
    if not rows:
        print("no session results yet")
        return
    print("| N | session | inner err (um) | outer err (um) | RMS | SE i/o (um) |")
    print("|---|---|---|---|---|---|")
    for r in rows:
        print(f"| {r['points']} | {r['tag']} | {r['err_i']:+.1f} | {r['err_o']:+.1f} | "
              f"{r['rms']:.4f} | {r['se_i']:.1f}/{r['se_o']:.1f} |")
    print()
    groups = {}
    for points in (60, 120):
        group = [r for r in rows if r["points"] == points]
        if not group:
            continue
        groups[points] = group
        ei = np.array([r["err_i"] for r in group])
        eo = np.array([r["err_o"] for r in group])
        print(f"N={points}: n={len(group)} inner {ei.mean():+.1f} ± "
              f"{ei.std(ddof=1) if len(ei) > 1 else 0:.1f}, outer {eo.mean():+.1f} ± "
              f"{eo.std(ddof=1) if len(eo) > 1 else 0:.1f} (SD across sessions)")
    if 60 in groups and 120 in groups and len(groups[60]) > 1 and len(groups[120]) > 1:
        a = np.array([r["err_i"] for r in groups[60]])
        b = np.array([r["err_i"] for r in groups[120]])
        se = np.sqrt(a.var(ddof=1) / len(a) + b.var(ddof=1) / len(b))
        print(f"\nN effect inner: {b.mean() - a.mean():+.2f} ± {1.96 * se:.2f} um (95% normal)")
        a = np.array([r["err_o"] for r in groups[60]])
        b = np.array([r["err_o"] for r in groups[120]])
        se = np.sqrt(a.var(ddof=1) / len(a) + b.var(ddof=1) / len(b))
        print(f"N effect outer: {b.mean() - a.mean():+.2f} ± {1.96 * se:.2f} um (95% normal)")
        print("\nSession SD is estimated from only 3 runs per N; the interval is indicative.")


if __name__ == "__main__":
    main()
