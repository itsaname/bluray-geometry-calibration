# 替代与补充方法

> **Audit note (2026-12-10).** Mode-sensitive examples in this document were collected
> before read-speed control. On the reference BD-RE, force `--speed 9000` (2x CLV) and
> do not reuse a period state or prior measured in CAV.

> **Current canonical results (2026-12-12).** 40 sessions × 40 points: weighted RMS
> 0.011–0.016 mm, best 0.0107 mm; 60-point fixed best 0.00833 mm. Absolute scale
> ambiguity remains ~0.55 %. See `README.md` and `docs/AUDIT-2026-12-10.md`.


本文记录在“线性读时序已接近信息极限”之后，评估并实现的几条补充路线：连续带扫描、双速/双会话差分、MID 与多盘统计、MMC 侦察，以及数轨级测量（donor pickup）的可行性设计。

## 0. 先修正指标：半径不是最终目标

刻图真正需要的是 **LBA→角度映射 θ(N)**，它是无量纲的；半径拟合只是间接手段。

```
N_turns = L·N / (π(ri+ro)) ≈ 1.06×10⁵ 圈
δθ[圈] ≈ N_turns · δ(ri+ro)/(ri+ro)
```

- 1 µm 的公共半径误差 ≈ **1.3 圈**；
- 当前 0.02 mm ≈ **26 圈**；
- 0.1% 的尺度误差 ≈ 36 圈。

所以“半径和社区 preset（非实际照片测量）差 0.02 mm”并不等于“刻出来不歪”。后续验收应同时看 **winding 残差（圈）**，而不只是半径。

## 1. 连续带扫描（已实现：`band`；默认流程见 `docs/WORKFLOW.md`）

### 原理

不再跳读两个扇区，而是顺序读一整段连续扇区。设带内主轴周期为 `T`，顺序读的总耗时为 `elapsed`，则

```
θ_total = elapsed / T   （圈）
r_band  = chunkBits·bit·T / (2π·meanChunkTime)
```

- 每条 READ 命令在这台光驱上有约 2–3 圈的旋转等待，**不能**直接把总耗时除以 `T`；
- 正确做法：对相邻完成时刻求 `dt/T`，用标称几何选出整数圈 `k`，展开相位增量
  `dtheta = dt/T − k`，再累加成绕圈数；
- 带首、带尾各用**成对探针**测一次 `T`（与主标定相同的 `ChoosePeriod` 逻辑），并报告周期漂移；
- 实测（4000 扇区、chunk 32）：winding 残差 **−0.32 圈**，半径 **−41 µm**（相对标称 24/58）；
  早期直接 `elapsed/T` 的版本会放大 5–10 倍，已废弃；
- 长带（50k 扇区）在加入**逐段周期拟合（5 点线性 T(lba)）+ 成对差分周期细化 + 稳健剔除 +
  读失败重试/跨块桥接 + 相位展开守卫**后：多次运行残差在 -0.4 ~ -1.9 圈，
  早期版本半径偏差 +0.1 ~ +1.1 mm；当前版本加周期别名修正与前后周期门后，三有效 band 残差 0.29–0.56 圈、单次半径偏差 ≤0.019 mm，重复性约 0.03–0.05 mm；
  仍显著高于 0.1 圈目标；
- 10 段旧版本曾出现最大 15.4 圈、部分带只读到 17–448 个 chunk（读失败后提前结束）；
- 三次项不是中段偏差的原因：同一带用线性模型与三次模型，平均残差 -0.44 vs -0.56 圈；
  周期仅缩放 ±0.4% 就会把残差推到 -35.6 / +15.0 圈（见 `analysis/band-cubic.md`）。
  当前 `band` 是 ~0.03–0.05 mm 的一致性检查，仍不应作为生产 winding 的唯一依据（周期状态切换会被门拒绝）。

### 用法

```bat
bluray-geometry-calibration band --drive E: --bands 20 --length 100000 ^
  --label session-A --json band-a.json --csv band-a.csv

:: 跨转速状态（状态值来自 perioddiag）
bluray-geometry-calibration band --drive E: --bands 4 --length 100000 ^
  --period-states 11.904,9.011 --json band-switch.json
```

输出每段：起止 LBA、chunk 数、首尾周期、chunk 平均时间、实测/模型圈数、残差（圈）、实测/模型半径、周期漂移。

### 预期

- 每段约 0.3 GB，2× 下约 1 分钟；20 段约 7–10 分钟；
- winding 残差目标：单周期模式 <1 圈；显式/自动状态切换模式实测 0.12–0.41 圈；<0.1 圈尚未达到；
- band 半径重复性约 0.03–0.05 mm；单次偏差 0.009–0.048 mm（随状态切换位置变化）。

## 2. 双速 / 双会话差分（已实现：`--speed` + `compare`）

```bat
bluray-geometry-calibration band --drive E: --speed 9000  --label 2x --json 2x.json
bluray-geometry-calibration band --drive E: --speed 18000 --label 4x --json 4x.json
bluray-geometry-calibration compare 2x.json 4x.json
```

判读：

- **半径随速度变** → 完成延迟/缓存偏差（系统项）；
- **半径不变、winding 变** → 几何/形状问题；
- 隔 1 小时再跑一次，可区分热漂移与盘片本身。

`SET CD SPEED` 失败时会打印 SCSI 状态，不影响后续测量。

## 3. MID、多盘统计与控制图（已实现：`info` + `analyze`）

### 媒体侦察

```bat
bluray-geometry-calibration info --drive E: --json info.json
```

采集：

- INQUIRY（厂商/型号/固件/序列号）、VPD 0x80；
- GET CONFIGURATION（当前 profile，例如 0x0041 = BD-R、0x0043 = BD-RE）；
- READ DISC STRUCTURE 格式 0x00 / 0x08 / 0x80 的原始字节与 SHA-256；
- MODE SENSE page 0x3F；
- ATA SMART READ DATA 尝试（USB 桥接常被拒绝，会记录状态）。

这些数据主要提供 **LBA 范围、介质身份（MID/指纹）与批次键**，**不提供毫米级半径**；ADIP/wobble 信号不通过 SCSI 暴露，stock drive 无法读取。

### 多盘统计

```bat
bluray-geometry-calibration analyze band-a.json band-b.json 2x.json 4x.json --json summary.json
```

输出：

- 每组（label）均值、标准差；
- 合并组内 σ 与组间 σ；
- 简单正态–正态收缩估计（组均值向总均值收缩）；
- 控制图：`|z|>3` 标为 out of control。

它不能创造信息，但能把“会话漂移/批次差异”从拟合噪声里分离出来。

## 4. MMC / vendor / ADIP / SMART 侦察结论

| 项目 | 是否可用 | 几何信息 |
|---|---|---|
| INQUIRY / VPD | 是 | 无 |
| GET CONFIGURATION | 是 | profile、特性 |
| READ DISC STRUCTURE | 是 | LBA 范围、介质信息 |
| MODE SENSE | 是 | 写保护、缓存等 |
| ADIP/ATIP/wobble | **否**（信号不暴露） | 地址，无半径 |
| Vendor 命令 | 依固件 | 通常只有抖动/伺服计数 |
| ATA SMART | USB 桥接常失败 | 无径向量 |

**结论**：stock drive 的可观测几何只有“通道位单位下的螺旋”，绝对毫米尺度必须外部锚定。

## 5. Donor pickup 数轨（设计，不实现）

目标：直接数出径向移动了多少条轨，得到 nm–亚 µm 级螺距/剖面。

### 两条路线

**A. 借用现成 BD 光驱的 TE 信号**

- 打开光驱，找到 tracking error（TE）或 DPD 信号的测试点；
- 用步进/压电平台做径向微动，同时用示波器/ADC 记录 TE 过零数；
- `螺距 = 径向位移 / 过零数`；
- 优点：不需要自建伺服；缺点：需要找到测试点，且不同固件/板型差异大。

**B. Donor pickup + 自建伺服**

- 元件：BD 拾音头（NA 0.85，405 nm）、激光驱动、四象限光电二极管、聚焦/循迹两轴 actuator、模拟前端、ADC/DAC（FPGA 或 Red Pitaya）、精密位移台；
- 闭环聚焦与循迹，径向扫描时对 TE 计数；
- 预期：数 1000 条轨、位移测量 1 µm 时，单轨分辨率约 nm；实际螺距精度 1–2%；
- 工作量：数周；风险：BD 光学容差、聚焦捕获、0.1 mm 覆盖层。

### BOM 粗估

| 项 | 估价 |
|---|---|
| donor BD pickup | $20–50 |
| 激光驱动/模拟前端 | $50–150 |
| FPGA/Red Pitaya | $200–400 |
| 精密位移台 | $200–1000 |
| 隔振/结构件 | $100–300 |

### 建议

先做 **band scan + 一次平板/照片锚定**：成本低、当天可验证 winding 与尺度；donor pickup 只在确实需要“螺距剖面/nm 级”时再上。

## 6. 排序与结论

| 方案 | 增益 | 投入 | 状态 |
|---|---|---|---|
| band scan | 10²–10³×（对 winding） | 1–2 天 | **已实现** |
| 双速/双会话 | 归因系统项 | 3 小时 | **已实现** |
| MID + analyze | 批次先验/控制图 | 1 天 | **已实现** |
| MMC 侦察 | ≈0，封口 | 2 小时 | **已实现** |
| 平板锚定 | 尺度 1e-4 | 1–2 天 | 设计 |
| donor pickup | nm 螺距剖面 | 数周 | 设计 |

最后提醒：以上 band/info/analyze 均为实验性代码，尚未在目标机完成系统验证；首次使用请先跑小样本并检查 JSON 字段。