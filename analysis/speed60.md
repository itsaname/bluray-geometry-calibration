# 60×12 双速重复（统计修订版）

> **Historical analysis (pre-2026-12-10 audit).** Results and RMS definitions in this
> note predate the controlled 2x CLV / paired-mode audit. Do not quote a single RMS
> without checking weighting and speed mode; see `README.md` (current results) and `docs/AUDIT-2026-12-10.md`.


参考：43614 **23.987216 / 57.988779 mm**。同一 B 盘，60 点 × 12 角度。

| 运行 | inner (mm) | outer (mm) | inner 误差 (µm) | outer 误差 (µm) | RMS | SE inner/outer (µm) |
|---|---|---|---|---|---|---|
| 1x a | 23.9903 | 57.9967 | +3.08 | +7.96 | 0.0157 | 4.1 / 4.2 |
| 1x b | 23.9983 | 57.9928 | +11.05 | +3.99 | 0.0134 | 3.5 / 3.5 |
| 4x a | 23.9973 | 57.9928 | +10.12 | +4.06 | 0.0148 | 4.2 / 3.9 |

## 分组

| speed | n | inner 误差 mean ± SD | outer 误差 mean ± SD |
|---|---|---|---|
| 1x | 2 | +7.07 ± 5.64 | +5.98 ± 2.81 |
| 4x | 1 | +10.12 | +4.06 |

4x − 1x（点估计）：inner **+3.05 µm**，outer **−1.92 µm**。

## 区间与结论

- 4x 只有 **n=1**，且两次额外的 4x 尝试都因 READ 挂起中止；缺失与速度相关，
  这一次 4x 是幸存者，不能代表典型 4x 行为。
- 用 1x 重复方差 + 4x 拟合 SE 的平方根合成：inner SE ≈ **5.8 µm**，outer ≈ **4.4 µm**；
  正态 95% 区间约 **±11.3 / ±8.5 µm**。若按 n=1 的小样本 t 区间，则约 **±25 / ±26 µm**。
- 观测到的 1x 重复差为 **+7.97 / −3.97 µm**；两次成功 4x（20 点与 60 点）之间也差
  **5.1 / 6.1 µm**。因此可辩护的表述是：**在 ~10–15 µm 以下无法分辨速度效应**，
  而不是“偏置上界 9/5.5 µm”。
- 20 点数据的 4x−1x（+5.9/−9.9 µm）与 60 点（+3.1/−1.9 µm）外圈差 8 µm，
  说明会话/设计间异质性大于速度效应；把不同点数的运行直接合并会构成伪重复。