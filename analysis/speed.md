# 双速 / 双会话差分

> **Historical analysis (pre-2026-12-10 audit).** Results and RMS definitions in this
> note predate the controlled 2x CLV / paired-mode audit. Do not quote a single RMS
> without checking weighting and speed mode; see `README.md` (current results) and `docs/AUDIT-2026-12-10.md`.


同一张 Verbatim BD-RE 43614（B 盘），20 点 / 6 角度，用 `SET CD SPEED` 分别设 1x、2x、4x；
每个速度跑一次，最后再用 1x 复测一次会话重复性。误差参考 43614 预设 23.987216 / 57.988779 mm。

| 运行 | inner (mm) | outer (mm) | inner 误差 (µm) | outer 误差 (µm) | RMS (mm) | SE inner | SE outer |
|---|---|---|---|---|---|---|---|
| 1x（4500 kB/s） | 23.9868 | 58.0044 | -0.4 | +15.7 | 0.0171 | 7.8 | 8.1 |
| 2x（9000 kB/s） | 23.9980 | 57.9982 | +10.8 | +9.4 | 0.0187 | 8.5 | 8.9 |
| 4x（18000 kB/s） | 23.9923 | 57.9989 | +5.0 | +10.1 | 0.0228 | 10.6 | 10.7 |
| 1x 复测 | 23.9859 | 58.0132 | -1.3 | +24.4 | 0.0186 | 10.4 | 8.7 |

## 差分

| 比较 | Δinner (µm) | Δouter (µm) | 合成 SE (µm) |
|---|---|---|---|
| 2x − 1x | +11.2 | -6.2 | ~12 |
| 4x − 2x | -5.7 | +0.7 | ~14 |
| 1x 复测 − 1x | -0.9 | +8.7 | ~13 |

## 结论

- 读数随速度的变化在 **约 10 µm** 以内，与 20 点配置的 SE（8–11 µm）同量级；
- 没有可重复的“速度越高半径越大/越小”趋势；RMS 随速度上升（0.017 → 0.023 mm），
  符合时间戳抖动随转速增加的预期；
- 同速复测的外半径差 +8.7 µm，说明**会话/装夹重复性本身就有约 10 µm**；
- 要分辨 <5 µm 的速度偏置，需要 60 点以上、每速度重复多次，当前数据只能给出
  “速度偏置 <~15 µm”的上界。