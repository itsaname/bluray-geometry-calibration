# 读时序的信息极限（只用烧录器 + 光盘）

> **Historical analysis (pre-2026-12-10 audit).** Results and RMS definitions in this
> note predate the controlled 2x CLV / paired-mode audit. Do not quote a single RMS
> without checking weighting and speed mode; see `README.md` (current results) and `docs/AUDIT-2026-12-10.md`.


## 1. 模型

对间隔 `D` 个扇区的两个 LBA，完成时间差给出相位角

```
theta = D * SectorBits * bit / r
```

相位噪声 `sigma_theta = 2*pi*sigma_t/T`，且 `T = 2*pi*r/v`，所以 `sigma_theta ∝ 1/r`。因此

```
theta / sigma_theta = D * SectorBits * bit / (sigma_t * v)
```

**与半径无关，只与 D 成正比**：在 175° 包裹门以内，越长间隔每对读的信息越大；组合多个间隔时信息相加（`sum D^2`）。

## 2. 可用间隔（170° 门）

`SectorBits*bit = 2.23997 mm/扇区`：

| r (mm) | D=32 | D=64 | D=96 | D=128 |
|---|---|---|---|---|
| 24 | 171° | 342° | — | — |
| 30 | 137°* | 274° | — | — |
| 40 | 103°* | 205° | — | — |
| 50 | 82°* | 164°* | 246° | — |
| 57.5 | 71°* | 143°* | 214° | — |

`*` 为可用。设计自然在 inner 用 32、outer 用 64；`32+64` 相对单 64 的信息增益为

```
(32² + 64²) / 64² = 1.25
```

若某些半径还能加 96，增益到 1.56；但 BD 数据区内圈/外圈通常只有 1–2 个可用间隔，**现实增益约 1.0–1.25×**，与计划中的 1.2–1.5× 一致。

## 3. 对 cubic 的 CRLB

cubic 的响应核峰值约 4 mm；把 `[1,n]` nuisance 投影掉后 `||P K|| ≈ 3 mm`。当前 120 点 × 96 对 ≈ 11,520 对，实测 `SE(c1)≈3e-3`。

`SE ∝ 1/sqrt(pairs)`：

| 总对数 | SE(c1) | 时间（0.1–0.2 s/对） |
|---|---|---|
| 1.2e4（当前） | 3e-3 | 20–40 min |
| 1e6 | 3e-4 | 1–2 天 |
| 1e8 | 3e-5 | 4–8 个月 |
| 1e9 | 1e-5 | 3–6 年 |

结论：**在 20 µm 点噪声下，纯计时无法达到 DIS 的 1e-5 cubic**；多间隔、最优设计、联合拟合只能改善 1.2–3×。

## 4. 绝对尺度

`SectorBits=30066.75` 是格式常数，不是可测量长度；换成相邻值会整体缩放。没有外部长度基准时，绝对 mm 不可知，只能报告“基于该常数的几何”。这与 disc-probe 的 BD 结论一致：计时给形状，不给尺度。

## 5. 可行改进

- `--multi-spacing`：按 Fisher 设计测 32/64/96 并加权合并，预期 SE 改善 1.0–1.25×；
- `joint`：多会话联合估计公共几何 + 每会话 scale/offset，分离系统项；
- `band` Viterbi 整数展开：把单区间 ±1 圈错误吸收，winding 残差目标 <0.1 圈；
- `fit --profile-monotone`：形状约束剖面，方差降 30–50% 并给覆盖带；
- `fit --bootstrap`：诚实 CI，cubic 区间通常仍覆盖 ±1e-3。

这些都不需要照片、DIS 或额外硬件。