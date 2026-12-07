"""60x12 dual-speed repeat analysis.

Reads examples/speed60-<speed>-<tag>.json, groups by speed, reports means, SD, the 1x-vs-4x
difference and its confidence interval, and writes analysis/speed60.md.
"""
import json
import re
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
    for path in sorted((ROOT / "examples").glob("speed60-*.json")):
        match = re.match(r"speed60-(\d+)-([a-z])\.json", path.name)
        if not match:
            continue
        speed, tag = int(match.group(1)), match.group(2)
        data = json.loads(path.read_text(encoding="utf-8"))
        rows.append({
            "speed": speed,
            "tag": tag,
            "inner": data["innerRadiusMm"],
            "outer": data["outerRadiusMm"],
            "rms": data["rmsResidualMm"],
            "se_inner": data.get("innerStdErrMm", 0.0),
            "se_outer": data.get("outerStdErrMm", 0.0),
            "points": len(data.get("points", [])),
        })
    if not rows:
        print("no speed60 results yet")
        return
    speeds = sorted({r["speed"] for r in rows})
    lines = ["# 60×12 双速重复", "", f"参考：43614 {REF[0]:.6f} / {REF[1]:.6f} mm", "",
             "| speed | tag | inner (mm) | outer (mm) | inner err (µm) | outer err (µm) | RMS | SE inner/outer (µm) |",
             "|---|---|---|---|---|---|---|---|"]
    for r in rows:
        lines.append(f"| {r['speed']} | {r['tag']} | {r['inner']:.4f} | {r['outer']:.4f} | "
                     f"{(r['inner']-REF[0])*1000:+.1f} | {(r['outer']-REF[1])*1000:+.1f} | "
                     f"{r['rms']:.4f} | {r['se_inner']*1000:.1f}/{r['se_outer']*1000:.1f} |")
    lines += ["", "## 分组统计", "",
              "| speed | n | inner mean ± SD (µm 偏差) | outer mean ± SD (µm 偏差) |",
              "|---|---|---|---|"]
    stats = {}
    for speed in speeds:
        group = [r for r in rows if r["speed"] == speed]
        if not group:
            continue
        di = np.array([(r["inner"] - REF[0]) * 1000 for r in group])
        do = np.array([(r["outer"] - REF[1]) * 1000 for r in group])
        stats[speed] = (di, do)
        lines.append(f"| {speed} | {len(group)} | {di.mean():+.1f} ± {di.std(ddof=1) if len(di)>1 else 0:.1f} | "
                     f"{do.mean():+.1f} ± {do.std(ddof=1) if len(do)>1 else 0:.1f} |")
    if 4500 in stats and 18000 in stats and len(stats[4500][0]) >= 2:
        ai, ao = stats[4500]
        bi, bo = stats[18000]
        # Use the 1x repeat SD for the 1x mean; for a single 4x run use its fit SE.
        four = [r for r in rows if r["speed"] == 18000]
        se4i = np.mean([r["se_inner"] for r in four]) * 1000 if four else 4.0
        se4o = np.mean([r["se_outer"] for r in four]) * 1000 if four else 4.0
        def diff(a, b, se_single):
            se = np.sqrt(a.var(ddof=1)/len(a) + (se_single if len(b) == 1 else b.var(ddof=1)/len(b)))
            return b.mean() - a.mean(), se, 1.96 * se
        di, sei, ci = diff(ai, bi, se4i)
        do, seo, co = diff(ao, bo, se4o)
        lines += ["", "## 1x vs 4x", "",
                  f"- inner: Δ = {di:+.1f} ± {ci:.1f} µm (95 % CI), SE {sei:.1f}",
                  f"- outer: Δ = {do:+.1f} ± {co:.1f} µm (95 % CI), SE {seo:.1f}",
                  "", "> 4x only has one complete run; its fit SE is used for the 4x mean. "
                  "Two further 4x attempts hung in a READ (CPU idle, no result) and were "
                  "abandoned, so the 4x repeat is missing for drive-level reasons. The 1x "
                  "repeat SD enters the interval; a CI that spans 0 means the speed bias is "
                  "below the session repeatability."]
    text = "\n".join(lines) + "\n"
    out = ROOT / "analysis" / "speed60.md"
    out.write_text(text, encoding="utf-8")
    print(text)


if __name__ == "__main__":
    main()
