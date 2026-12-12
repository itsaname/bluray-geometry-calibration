# band 中段偏差：三次项还是周期？（统计修订版）

> **Historical analysis (pre-2026-12-10 audit).** Results and RMS definitions in this
> note predate the controlled 2x CLV / paired-mode audit. Do not quote a single RMS
> without checking weighting and speed mode; see `README.md` (current results) and `docs/AUDIT-2026-12-10.md`.


同一盘（43614 B）、同一组 3 段 × 50k 扇区带，只改 band 的半径模型或周期。数据：
`examples/band-base.json`、`band-cubic.json`、`band-p4.json`、`band-m4.json`。

| 运行 | 半径模型 | 周期缩放 | 平均残差 (圈) | 最大 |绝对| (圈) | 半径偏差 (mm) |
|---|---|---|---|---|---|---|
| base | 线性 23.992 / 57.994 | ×1.000 | −0.439 | 0.706 | +0.288 |
| cubic | 120 点三次拟合 | ×1.000 | −0.561 | 1.169 | +0.267 |
| p4 | 线性 | ×1.004 | −35.56 | 75.70 | +3.35 |
| m4 | 线性 | ×0.996 | +14.97 | 15.96 | −0.89 |

## 配对比较

三次与线性是同一组带、同一会话，应按 band 配对：

| band | base | cubic | 差 |
|---|---|---|---|
| 0 | −0.706 | −1.169 | −0.464 |
| 1 | −0.673 | −0.969 | −0.296 |
| 2 | +0.061 | +0.454 | +0.393 |

配对差均值 **−0.122 ± 0.262 圈**（t ≈ −0.47，p ≈ 0.69）。三次模型预测的绕圈变化本身只有
−0.11 / +0.01 / 0.00 圈，低于 0.4–0.9 圈的带间散布，所以这个 3 段实验**没有功效**去检验
“1.8 圈”假设——它只能说明三次模型不会带来可见改善。

## p4 的谐波伪影

p4 的 band 1 周期被锁到 **3.03× 谐波**（5.272 ms vs 约 15.97 ms），产生 −75.7 圈的伪影；
剔除 band 1 后 p4 约为 **−15.49 圈**，m4 为 +14.55 / +14.39 / +15.96 圈。
因此有效的 ±0.4% 周期敏感性约为 **±15 圈**，而不是 −35.6/+15.0。

## 结论

1. **三次项不是中段偏差的原因**：钳制上限 `c=1e-3` 时，中段半径变化约 4 µm，464 圈累计
   约 0.05 圈；要产生 1.8 圈需要 `c≈0.037`，比上限大 37 倍。配对实验也未见改善（p≈0.69），
   但该实验功效不足，结论主要靠解析量级。
2. **周期是主导量，但现有观测只给出弱证据**：有效 ±0.4% 周期扰动约 ±15 圈；观测到的
   −0.44 圈对应约 **0.011%** 周期误差（最大 0.71 圈 → 0.018%），落在周期拟合 RMS
   0.011–0.036% 之内。1.8 圈需要约 0.047% 的周期误差，不是先前说的 0.02%。
3. **band 自身还有 +0.29 mm 的平均半径偏差**（最大 0.42 mm），约为三次项效应的 70 倍，
   这部分尚未解释，可能来自周期/相位或名义几何，不应忽略。
4. p4/m4 重新估计了周期，不是干净的 ±0.4% 操纵；p4 band 1 的谐波说明周期选峰仍不稳健。

## 复现

```bat
band --drive E: --bands 3 --length 50000 --chunk 32 --inner 23.992 --outer 57.994 --json band-base.json
band --drive E: --bands 3 --length 50000 --chunk 32 --cubic-model cubic.json --json band-cubic.json
band --drive E: --bands 3 --length 50000 --chunk 32 --inner 23.992 --outer 57.994 --period-scale 1.004 --json band-p4.json
band --drive E: --bands 3 --length 50000 --chunk 32 --inner 23.992 --outer 57.994 --period-scale 0.996 --json band-m4.json
```

`cubic.json` 由 `fit --csv points.csv --cubic --json cubic.json` 生成。