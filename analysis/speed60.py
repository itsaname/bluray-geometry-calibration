"""60x12 dual-speed repeat analysis.

Reads examples/speed60-<speed>-<tag>.json, groups by speed, reports means, SD, the 1x-vs-4x
difference and its confidence interval, and writes analysis/speed60.md.
"""
import json
import re
from pathlib import Path

import numpy as np

ROOT = Path(__file__).resolve().parents[1]
REF = (23.987216, 57.988779)


def main():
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
    if 4500 in stats and 18000 in stats:
        ai, ao = stats[4500]
        bi, bo = stats[18000]
        def welch(a, b):
            va, vb = a.var(ddof=1)/len(a), b.var(ddof=1)/len(b)
            se = np.sqrt(va + vb)
            return b.mean() - a.mean(), se, 1.96 * se
        di, sei, ci = welch(ai, bi)
        do, seo, co = welch(ao, bo)
        lines += ["", "## 1x vs 4x", "",
                  f"- inner: Δ = {di:+.1f} ± {ci:.1f} µm (95 % CI), SE {sei:.1f}",
                  f"- outer: Δ = {do:+.1f} ± {co:.1f} µm (95 % CI), SE {seo:.1f}",
                  "", "> 若 CI 跨 0，则在该样本量下不能判定速度偏置；CI 半宽给出上界。"]
    text = "\n".join(lines) + "\n"
    out = ROOT / "analysis" / "speed60.md"
    out.write_text(text, encoding="utf-8")
    print(text)


if __name__ == "__main__":
    main()
