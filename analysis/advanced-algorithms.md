# 只用烧录器 + 光盘：已实现的最优算法

> **Historical analysis (pre-2026-12-10 audit).** Results and RMS definitions in this
> note predate the controlled 2x CLV / paired-mode audit. Do not quote a single RMS
> without checking weighting and speed mode; see `README.md` (current results) and `docs/AUDIT-2026-12-10.md`.


本页对应 `analysis/timing-information.md` 的路线，全部离线/仅 SPTI 读时序，不依赖照片、DIS 会话或额外硬件。

## 1. 多间距 Fisher 设计

- 代码：`FisherDesign.cs`，`calibrate --multi-spacing`
- 规则：`theta/sigma_theta ∝ D`，在 175° 门内取最长间隔；组合 `32+64` 相对单 64 的信息增益 `(32²+64²)/64² = 1.25`。
- 冒烟：12 点 ×3 角度，`multi-spacing` 正常完成（RMS 0.0465 mm，点少仅供功能验证）。

## 2. 多会话联合估计

- 代码：`JointFit.cs`，`joint a.json b.json ... --json out.json`
- 模型：公共 `r²=a+b·lba`，每会话 `r_obs = scale·r_model + offset`；交替最小二乘，scale 对数均值归零、offset 加权均值为零。
- 实测（新盘 60 点 a/b/c）：

```
joint: inner=24.0063 outer=58.0117 pitch=0.3201 rms=0.0154 mm
  a: scale=1.000422 offset=-18.6 um
  b: scale=0.999869 offset=+4.8 um
  c: scale=0.999709 offset=+15.7 um
```

三个会话的 scale 差约 0.04%、offset 差约 34 µm；联合几何与单会话均值一致。

## 3. 整数展开

- 代码：`ViterbiUnwrap.cs`；`band` 调用它且 `jumpPenalty=0`，因此在正常区间等价于带物理约束的逐区间取整；没有单独的残差钳位。
- 自检：100 个区间、一个 +1 圈离群，恢复 40.0 圈。
- 审计指出原 DP 有 in-place cost 更新错误，已改为双缓冲；默认 jumpPenalty=0，并强制 k≥0、0<dtheta≤max(1, expected+0.25)。
- 说明：band 使用 `ViterbiUnwrap`，但 `jumpPenalty=0`，等价于带物理约束的逐区间取整；有效性门决定 band 是否被采纳。

## 4. 形状约束 pitch 剖面

- 代码：`PitchProfile.RunMonotone`，`fit --profile-monotone --profile out.csv`
- 模型：`r²(x)=a+Σ s_m·ramp_m(x)`，`s_m≥0`，投影梯度 + 粗糙度罚；active-set 协方差给 pitch 带。
- 实测：120 点数据剖面全部 `pitch≥0`，RMS 0.0167 mm，与无约束 0.0166 mm 接近。

## 5. Bootstrap CI

- 代码：`BootstrapCI.cs`，`fit --bootstrap 200 [--bootstrap-json out.json]`
- 实测（120 点，100 次）：

```
inner 24.0075 [23.9958, 24.0181]
outer 58.0087 [58.0036, 58.0146]
pitch 0.3201 [0.3200, 0.3202]
c1 -5.75e-4 [-1.0e-3, 1.0e-3]
```

cubic 区间覆盖整个允许范围，直接说明“有字段、没信息”。

## 5b. Profile likelihood（c1）

- 代码：`ProfileLikelihood.cs`，`fit --profile-likelihood [--profile-likelihood-json out.json]`
- 对每个固定 `c1`，用有界 Nelder-Mead 重新优化 `inner/outer/c2/c3`，得到 RSS profile 与 Δχ²=1 区间。
- 120 点实测：`best c1 = -1.0e-3`（撞边界），1σ 区间 `[-1.0e-3, +1.0e-3]`，与 bootstrap 的 `[-1.0e-3, +1.0e-3]` 一致。
- 结论：c1 在允许范围整体不可辨；profile 与 bootstrap 互相验证。

## 6. 层次/多盘

- `analyze` 的 shrinkage 已给出组间/组内分解；`joint` 提供会话级 scale/offset。
- 不建议把不同盘强行共享 cubic：盘间差异是信号，不是噪声。

## 7. 结论

- 多间距：信息增益 1.0–1.25×，已实现；
- 联合估计：分离会话 scale/offset，已实现并验证；
- Viterbi：整数展开更稳，已实现；
- 单调剖面：方差略降、保证物理一致，已实现；
- Bootstrap：诚实 CI，已实现；
- cubic 1e-5：仍不可达，bootstrap 区间覆盖 ±1e-3 即为证据。

## 8. 验收状态

| 计划项 | 状态 | 证据 |
|---|---|---|
| Fisher 设计/信息界 | 完成 | `timing-information.md`；解析 SE(inner/outer)=3.75/4.12 µm，实测 3.45/3.12 µm，差 8–24% |
| 多间距 | 完成 | `--multi-spacing` 冒烟；现实增益 1.0–1.25×（仅外圈有两个可用间隔） |
| 联合估计 | 完成 | 三会话 scale ±0.04%、offset ±19 µm，几何与均值一致 |
| 整数展开/状态跟踪 | 完成（显式+自动） | 显式四 band 0.28–0.40 圈；自动四 band 0.12–0.41 圈，max |Δr|=0.0090 mm；合成测试 39/39 |
| 单调剖面 | 完成 | 120 点全 pitch≥0，RMS 0.0167 mm |
| Bootstrap / Profile | 完成 | c1 区间均为 [-1e-3,+1e-3] |
| 层次/多盘 | 部分 | `joint` 会话级；跨盘未合并 cubic |
| 绝对尺度 | 不可能 | 无外部长度基准 |

## 9. 结论

代码层面已实现计划中的全部可执行项；唯一未完成的是硬件长 band 的统计验收（合成测试通过），以及跨盘 cubic 共享（不建议）。

## 10. 硬件 band 结果（切换模型前，仅前后周期门；历史）

```
rejected band 0: period drift -24.302% (start 11.9043, end 9.0113 ms)
band 1: residual=+0.5573 turns, r=31.6948/31.7108 mm, drift=+0.005%
band 2: residual=+0.2863 turns, r=35.8275/35.8381 mm, drift=-0.001%
band 3: residual=+0.4372 turns, r=39.5174/39.5368 mm, drift=+0.003%
bands=3 rejected=1 meanResidual=+0.4269 maxAbs=0.5573
maxAbsRadiusDelta=0.0194 mm
```

- 前后周期一致性门拒绝了 band 0：扫描开始时 11.9043 ms，结束时 9.0113 ms，状态切换 −24.3%；同一命令不同运行被拒绝的 band 会变化（另一次是 band 2 +32.1%），这正是门在捕捉转速状态切换；
- 三个有效 band 残差 0.29–0.56 圈；单次最大半径偏差 0.0194 mm；
- 稳定 band 的 run-to-run scatter 约 0.01–0.02 mm，之间还有约 0.04 mm 的整段差异，因此 **0.03–0.05 mm 是诚实的重复性**，0.0194 mm 只是单次筛选后的值；
- 半径仍以标称 24/58 模型为锚；结论：band 是 ~0.03–0.05 mm 一致性检查，未达 0.1 圈绝对精度。

## 11. 切换状态周期模型（显式状态）

- 代码：`SwitchingUnwrap.cs`；命令：`band --period-states 11.904,9.011`
- DP 联合选择每个区间的周期状态与整数 `k`；状态切换罚 25；切换点前后各 1 个区间用几何角 `theta` 桥接，避免跨状态 READ 污染 winding。
- 最终硬件结果（4 band，同一命令）：

```
band 0: residual=+0.3973, r=26.9503/26.9589, switches=0, bridged=0
band 1: residual=+0.3897, r=31.6995/31.7108, switches=1, bridged=2
band 2: residual=+0.3214, r=35.8262/35.8381, switches=0, bridged=0
band 3: residual=+0.2764, r=39.5245/39.5368, switches=0, bridged=0
meanResidual=+0.3462 maxAbs=0.3973 maxAbsRadiusDelta=0.0123 mm
```

- 与前后周期门相比：不再拒绝整段，而是修正跨状态 band；最大残差从 0.56 降到 0.40 圈；
- 状态可显式给出（`--period-states`，审计路径），也可用 `--period-auto` 多候选 + 3 次重解码自动发现；探针聚类 + 带内残差段联合，能发现探针没看到的切换；
- 桥接比例受限：`repaired <= max(2,0.5% intervals)`，`switches <= max(2,0.2% intervals)`，且切换路径残差门为 `max(1,0.15% modelTurns)`；
- 仍未达到 0.1 圈；剩余误差来自状态内周期精度和桥接区间的几何近似。

### 自动发现（`--period-auto`）

最终 4-band 运行：

```
band 1: discovered 9.0110,11.9041 ms → residual=+0.2522, switches=0
band 2: discovered 9.0110,11.9041 ms → residual=+0.1238, switches=0, drift=+32.099% (multi-state, gate skipped)
band 3: discovered 9.0110,11.9037 ms → residual=+0.1881, switches=0
bands=4 rejected=0 meanResidual=+0.2446 maxAbs=0.4142 maxAbsRadiusDelta=0.0090 mm
```

- 单状态 auto band 仍走 0.05% 漂移门；仅当发现 ≥2 状态时跳过；
- 状态集合写入 `Band.StatesMs`、JSON 和 CSV；
- 段内周期按每段 `dt/(k+θ)` 中位数细化，限幅 0.2%；
- 合成测试覆盖：单初始状态发现第二状态、稳定单状态不虚构、切换 turns=80。

## 12. 默认流程与 cubic 契约

- 默认流程：`pipeline --profile best`，2×60 多间距 + 6 段状态感知 band + 统计，约 55–75 分钟；详见 `docs/WORKFLOW.md`；
- `fast`：1×60 + 4 band；`research`：120 + 8 band（边际收益低）；
- cubic 报告：`fit --cubic-report` 输出点估计、bootstrap/profile 区间、`clampHit`、`conditionNumber`、`identified`、`precisionClass="~1e-3"`；本数据集实测 `identified=false`；
- 预设默认 `--cubic-mode zero`；`fit` 写入诊断点估计并标 `diagnosticOnly`，`bound` 仅在识别时写系数；
- 明确：纯计时 cubic 不对标 DIS 的 1e-5。