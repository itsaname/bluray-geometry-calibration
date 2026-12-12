# 详细数据 — bluray-geometry-calibration

**简体中文** | [English](DATA.md)

这是简短 [README](../README.zh-CN.md) 的详细测量补充文档，保留所有 campaign、逐次运行表格和结论背后的 caveat。

**把 Blu-ray 光驱变成几何探针 —— 不用相机，不用照片靶标。**

这是为 **DiscImageStudio（DIS）** 标定做的一个实验：光驱自己的扇区完成时间，
能否恢复蓝光螺旋几何，好到可以替代通常的照片标定流程？

简短回答：

- **重复性：可以，约 0.01 mm。** 60 点 fixed 最好 **0.0083 mm** 加权 RMS；
  40 点最好 **0.0107 mm**；40 次重复的典型范围 **0.011–0.016 mm**
  （均值约 0.0134 mm）。
- **绝对准确度：还不行。** 纯 timing 仍有 **约 0.55% 的尺度歧义**
  （外圈约 0.32 mm），且没有独立计量参考。它可以生成和交叉检查 DIS preset，
  但还不能替代照片标定提供的绝对锚点。

> **状态：实验性，单光驱、单盘片系列。** 这是重复性研究，不是可溯源的标定。
> 生产使用前请先读限制。

---

## 一眼看结果

| 项目 | 结果 |
|---|---|
| 最好 60 点 fixed session | **0.00833 mm** 加权 RMS |
| 最好 40 点 session | **0.0107 mm** 加权 RMS |
| 40 次重复典型 | **0.011–0.016 mm**，均值约 0.0134 mm |
| 与社区 BD-RE preset 的最好几何一致 | inner **+0.0003 mm**，outer **+0.0097 mm**（60 点，单张盘） |
| 绝对尺度不确定度 | **约 0.55%**，纯 timing 无法消除 |
| 速度模式 | **2× CLV**（`--speed 9000`）；1× 没有更好 |

最好的 60 点 fixed 例子（Verbatim BD-RE 43614，b02）：

```
本工具:        23.98749 / 57.99849 mm
社区 preset:   23.98720 / 57.98880 mm
误差:          +0.0003 / +0.0097 mm
加权 RMS:      0.00833 mm
```

这是单次最好情况。生产上应看重复分布，不是最好那一行。

---

## 能替代照片标定吗？

**绝对几何：不能，至少这份数据不能。**

timing 给出的是非常精确的**相对**测量。它不知道绝对半径尺度：尺子错了，
和非标准盘，会产生相同的 timing 特征。剩余 **0.55%** 尺度歧义远大于
0.01 mm 重复性，所以 timing 不能作为绝对参考。

这里唯一可用的绝对比较对象是**社区 preset**，不是这张盘的实际照片测量，
也不是计量参考。`+0.0003 / +0.0097 mm` 只能算一致性检查，不能证明绝对准确。

**逐盘照片流程：有条件可以。**

如果该 drive/disc family 已经有一个绝对锚点（实际照片测量、已知盘、或计量
参考），timing 可以替代反复的逐盘照片 session：

- 重复性约 0.01 mm；
- 一次测量 inner / outer / pitch；
- 生成 DIS 兼容 preset 和可离线 refit 的 CSV；
- 能在 0.01 mm 级别发现盘间和光驱间差异。

没有这个锚点时，把它当作快速**交叉检查 / QC 探针**，不要当作绝对真值来源。

**对 DIS 的实际建议：** 走混合路线 —— 保留照片标定作为绝对参考；timing 用于
后续每张盘和重复性检查；差异大于约 0.02 mm 时回查社区 preset、照片测量或盘。

---

## 测量原理

对相隔已知扇区数的两次读取：

```
r = dn * bit / theta
bit = 74.5 nm
SectorBits = (2760 + 496*1932 + 1104) / 32 = 30066.75
```

`theta` 由完成时间戳拟合。一个点合并多个角度和 spacing，报告半径是加权均值。
全局拟合对 `r²` 与 LBA 做线性回归：

```
r² = a + b * LBA
```

内半径 `sqrt(a)`，外半径 `sqrt(a + b * totalSectors)`，`b` 给出螺距。
不需要照片、跟踪误差信号或特殊图案。

主要失效模式是锁到周期谐波（尤其 8×）。因此默认对周期做 **2× 硬上限**；
低锁点直接丢弃，不静默平均。

---

## 测试计划 —— 全部 campaign

| campaign | session 数 | 每 session 点数 | 模式 | 目的 |
|---|---:|---:|---|---|
| `paired60d` | 15 | 60 | fixed / stratified / random | 角度采样对比 |
| `b10` | 10 | 40 | fixed，2× CLV | 重复性 |
| `b20` | 10 | 40 | fixed，2× CLV | 重复性 |
| `b30` | 10 | 40 | fixed，2× CLV | 重复性 |
| `b40` | 10 | 40 | fixed，2× CLV | 重复性 |
| `ab40` | 6 | 40 | 3× 1× + 3× 2× | 速度对比 |
| `ab10` | 6 | 10 | 3× 1× + 3× 2× | 速度 pilot |
| `voteAB` | 4 | 40 | 2× default + 2× strict vote | 投票对比 |
| `bandrm` | 3 个 accepted band | 每 band 1562 chunks | 2× CLV | winding 验证 |
| period tests | 200 MC + narrow pulse | 合成 | — | 混叠/recovery 验证 |

约 **3,000 个测量点行**，另加 band chunks。

光驱/盘片：

- HL-DT-ST BD-RE WH16NS40
- Verbatim BD-RE 43614
- 2× CLV：`--speed 9000`

---

## 角度模式：`paired60d`

15 个 session，5 张盘，每张 60 点。

每张盘的加权 RMS（mm）：

| 盘 | fixed | stratified | random |
|---|---:|---:|---:|
| b01 | 0.01095 | 0.00990 | 0.01089 |
| b02 | 0.00833 | 0.01072 | 0.01276 |
| b03 | 0.01054 | 0.00825 | 0.00964 |
| b04 | 0.01159 | 0.01389 | 0.01172 |
| b05 | 0.01198 | 0.01212 | 0.01194 |

均值：

| 模式 | 平均 RMS（mm） |
|---|---:|
| fixed | **0.01068** |
| stratified | 0.01098 |
| random | 0.01139 |

每个模式有效样本量是 5（每个 session 一个均值）。fixed < stratified < random
的排序很小，在这份数据中**不显著**。60 点数据不足以声称某一种角度模式更好。

几何范围（mm）：

| 模式 | inner | outer |
|---|---|---|
| fixed | 23.98749–24.00159 | 57.99401–58.00137 |
| stratified | 23.99091–24.00242 | 57.99456–58.00576 |
| random | 23.99595–24.00411 | 57.99331–58.00645 |

---

## 40 个 session 重复性

四批，每批 10 个 session，同盘、同网格、同排除区，2× CLV：

| 批次 | session 数 | 点数范围 | RMS min / mean / max（mm） |
|---|---:|---:|---:|
| `b10` | 10 | 34–40 | 0.0107 / 0.01263 / 0.0151 |
| `b20` | 10 | 37–40 | 0.0117 / 0.01371 / 0.0157 |
| `b30` | 10 | 38–40 | 0.0115 / 0.01368 / 0.0152 |
| `b40` | 10 | 39–40 | 0.0113 / 0.01348 / 0.0162 |

总体：**40 个 session**，加权 RMS **0.0107–0.0162 mm**，均值
**约 0.0134 mm**。

任何单数字结论都会掩盖真实的 session 间变化；这个分布才是生产现实。

### Common-LBA 结果

40 个 session 全都共享的 LBA 只有 **24 个**。

| 半径带（mm） | σ_session（mm） | σ_point（mm） | k = σ_total/σ_timing | common LBA 数 |
|---|---:|---:|---:|---:|
| 24–32 | 0.0022 | 0.0109 | 0.24 | 5 |
| 32–36 | 0.0000 | 0.0132 | 0.21 | 2 |
| 36–40 | 0.0084 | 0.0165 | 0.26 | 2 |
| **40–44** | — | — | — | **0** |
| 44–48 | 0.0000 | 0.0198 | 0.26 | 2 |
| 48–52 | 0.0000 | 0.0145 | 0.25 | 5 |
| 52–56 | 0.0000 | 0.0140 | 0.20 | 6 |

全局拟合：

```
inner = 24.0063 mm
outer = 57.9995 mm
```

Leave-one-session-out（40 折）：

- 95% 覆盖率：inner **31/40**，outer **39/40**
- LOO RMS：min 0.0095，median **0.0146**，max 0.0306 mm

### Pairwise 结果 —— 补出 40–44 mm

40–44 mm 带有 **5 个 LBA、全部 40 个 session**，但没有一个 LBA 被所有 session
共享。pairwise 估计使用该带内所有至少共享一个 LBA 的 session 对，并用稳健中位数
抑制坏点。

可用性：

| 半径带（mm） | LBA 数 | session 数 | 观测数 |
|---|---:|---:|---:|
| 24–28 | 3 | 40 | 115 |
| 28–32 | 4 | 40 | 160 |
| 32–36 | 4 | 40 | 156 |
| 36–40 | 5 | 40 | 194 |
| **40–44** | **5** | **40** | **192** |
| 44–48 | 5 | 40 | 192 |
| 48–52 | 7 | 40 | 278 |
| 52–56 | 6 | 40 | 280 |
| 56–60 | 1 | 40 | 40 |

稳健 pairwise 结果：

| 半径带（mm） | σ_point（mm） | σ_session（mm） | σ_session 上界（mm） | k |
|---|---:|---:|---:|---:|
| 24–28 | 0.0106 | 0 | 0.0039 | 0.28 |
| 28–32 | 0.0100 | 0 | 0.0043 | 0.21 |
| 32–36 | 0.0121 | 0 | 0.0034 | 0.20 |
| 36–40 | 0.0180 | 0 | 0.0065 | 0.24 |
| **40–44** | **0.0188** | **0** | **0.0089** | **0.20** |
| 44–48 | 0.0216 | 0 | 0.0080 | 0.20 |
| 48–52 | 0.0115 | 0 | 0.0030 | 0.20 |
| 52–56 | 0.0115 | 0 | 0.0030 | 0.17 |
| 56–60 | 0.0127 | 0 | 0.0094 | 0.17 |

全局拟合：

```
inner = 24.0045 mm
outer = 58.0020 mm
```

关键解释：

- **σ_session = 0 是上界，不是“检出为 0”。** 每个 session 每带只有约 5 个 LBA，
  session 分量无法与点噪声分开；真正有用的是上界，所有带都 <0.01 mm。
- **k ≈ 0.17–0.28**，timing 权重约宽 **3.5–6 倍**。这是整个项目最稳定的定量结论。

---

## 周期稳健性

默认：

- 周期硬上限 **2×**；
- 不 recovery；
- 无合格候选则丢点（`NaN`）；
- 双峰周期簇拒绝。

可选：

```bat
--allow-period-recovery
```

recovery 要求候选 >2×、phase distance ≤0.01 cycle、coherence 高于正常候选，
并通过独立 `expectedPeriodMs` 检查（偏差 ≤20%）。

`--period-log <file>` 把每次候选评估写成 JSONL。

200 次合成 8× 低锁 Monte Carlo：

```
strict 拒绝:     200/200
recovery 成功:   190/200
false recovery:    0/200
```

10 次未恢复是拒绝，不是选错周期。0/200 的 95% 上界约 **1.5%**。
窄脉冲测试（每圈 24 个相位聚集样本，P/8 高度相干）也通过：strict 拒绝，
recovery 选中真实周期。`selftest`：**56 passed**。

### 严格 spacing 投票

已实现，但 **opt-in**：

```bat
--strict-spacing-vote
```

两对交替 40 点：

| run | 模式 | 点数 | 加权 RMS（mm） | SE inner / outer（mm） |
|---|---|---:|---:|---:|
| default-1 | default | 40 | **0.0119** | .0039 / .0037 |
| strict-1 | strict | 25 | 0.0164 | .0062 / .0125 |
| default-2 | default | 39 | **0.0109** | .0035 / .0034 |
| strict-2 | strict | 22 | 0.0134 | .0056 / .0120 |

strict 只保留 22–25/40 个点，拟合反而变差。它损失杠杆和径向覆盖，
剩下的点是选择后的子集。保留为诊断工具，不作为生产默认。

---

## 1× vs 2×

每种速度 3 次 40 点，交替，同盘同网格：

| 速度 | run | 点数 | 加权 RMS（mm） | SE inner / outer（mm） | dropped angles |
|---|---|---:|---:|---:|---:|
| 1× | r1 | 22 | 0.0105 | .0055 / .0045 | 91 |
| 1× | r2 | 35 | 0.0159 | .0057 / .0051 | 31 |
| 1× | r3 | 35 | 0.0156 | .0056 / .0051 | 35 |
| 2× | r1 | 34 | 0.0132 | .0047 / .0044 | 20 |
| 2× | r2 | 36 | 0.0125 | .0045 / .0040 | 33 |
| 2× | r3 | 35 | 0.0142 | .0054 / .0045 | 35 |

均值：

```
1× = 0.0140 mm
2× = 0.0133 mm
```

40–47 mm pooled RMS：

```
1× = 0.0267 mm
2× = 0.0251 mm
```

中位耗时约 **1.7×10⁴ ms**，两种速度接近。第一次 1× 丢了大部分点。
**2× 仍是默认。** 10 点 pilot（`ab10`）一致：1× 均值 .0143，2× .0117。

---

## Band / winding 验证

`band --radius-model <cal.json>` 用 paired 线性几何，而不是 nominal 24/58 mm
模型来比较 measured winding。

3 个 accepted band（每个 1562 chunks）：

| start LBA | end LBA | measured radius（mm） | residual（turns） |
|---:|---:|---:|---:|
| 610976 | 710976 | 26.9476 | +0.002123 |
| 1832864 | 1932864 | 31.6967 | +0.188120 |
| 4276640 | 4376640 | 39.5265 | +0.100003 |

汇总：

```
accepted: 3/4
mean residual: 0.0967 turns
max |residual|: 0.188 turns
max |radius delta|: 0.0056 mm
```

Nominal 模型对比：

```
mean residual: 0.37 turns
max |radius delta|: 0.0155 mm
```

一个 band 在起始半径约 36.1 mm 处被拒绝：residual −8.01 turns，
24/1561 chunks unwrap。它被排除，而不是平均进拟合。

把 3 个 band 中心半径作为独立约束（σ=5 µm）加入后，paired outer 相对
历史社区 preset 从约 **+9.7 µm** 移到 **+3.9 µm**，inner 约 **−2.5 µm**。
这是与 preset 的比较，不是这张盘的实际照片测量。

Leave-one-band-out：

| held-out band | paired 误差（µm） | joint 误差（µm） |
|---|---:|---:|
| 0 | −1.1 | +5.1 |
| 1 | −6.0 | −3.9 |
| 2 | −4.8 | −1.8 |

两折改善，一折变差；没有独立计量参考。**joint fit 不进入自动 pipeline。**
`--radius-model` band 是支持的验证路径。

---

## 光驱和盘片范围

所有 timing 结果来自 **E:**（HL-DT-ST BD-RE WH16NS40）。另一条光驱路径在
USB2/ICH7 bridge 后面，timing 分辨率不足以做 0.01 mm 几何，虽然几何在
约 0.05 mm 级别一致。这份数据无法做 drive-to-drive timing 归因。

盘片：Verbatim BD-RE 43614。BD-R 未验证。结果不外推到其他光驱、其他
BD-RE 批次或 BD-R。

---

## 已经成立 / 尚未成立

已经成立：

- timing 权重宽 **3.5–6 倍**（k ≈ 0.17–0.28）；
- 40 点重复性 **0.011–0.016 mm**，最好 **0.0107 mm**；
- 60 点 fixed 可到 **0.00833 mm**；
- 2× CLV 是正确默认；1× 没有更好；
- strict 周期选择拒绝低锁；200 次测试中 recovery false-recovery 上界约 1.5%；
- strict spacing 投票**不提升**精度；
- band residual 用 paired radius model 从约 0.37 降到约 0.10 turns。

尚未成立：

- 独立绝对半径/螺距标定；
- 每个半径带可分离的 session 方差（0–9 µm 是上界）；
- 由全局 common 网格得到的 40–44 mm session 方差；
- cubic 项收益（`c3` 不可识别）；
- 跨光驱/盘片的生产可用性；目前只有单光驱、单盘片系列；
- joint band+paired pipeline（LOO 混合，无计量参考）。

绝对尺度歧义仍约 **0.55%**（外圈约 0.32 mm）。尺子错和非标准盘无法只靠
timing 分开。

---

## 命令

```bat
git clone <this repo>
cd bluray-geometry-calibration
dotnet build -c Release
dotnet run -c Release --project src\BluRayGeometryCalibration -- selftest

:: 40 点几何；BD-RE 必须 2x CLV
dotnet run -c Release --project src\BluRayGeometryCalibration -- calibrate ^
  --drive E: --speed 9000 --points 40 --angles 6 --multi-spacing ^
  --json bd.json --csv bd.csv

:: 记录全部周期候选
dotnet run -c Release --project src\BluRayGeometryCalibration -- calibrate ^
  --drive E: --speed 9000 --period-log period-audit.jsonl ^
  --json bd.json --csv bd.csv

:: 离线 refit
dotnet run -c Release --project src\BluRayGeometryCalibration -- fit ^
  --csv bd.csv --json refit.json
```

输出 JSON 含 inner/outer/pitch、加权/未加权 RMS、标准误、尺度一致性和点。
CSV 列：

```
lba,radius_mm,weight,period_ms,usable_angles,dropped_angles,elapsed_ms
```

使用 `--speed 9000` 时不要加 `--period-prior`，除非 prior 是在同一模式下测的。

---

## 分析脚本和原始数据

```bat
python analysis\variance_model.py out\b40all --json variance.json
python analysis\pairwise_variance.py out\b40all --json pairwise.json
```

- `variance_model.py` —— common-LBA 方差分量、LOO RMS 和 coverage。
- `pairwise_variance.py` —— 没有全局 common LBA 的带的 pairwise/robust 方差，
  包括 40–44 mm。

原始 CSV 根目录：

```
out/paired60d/         15 × 60 点 session
out/b10/ .. out/b40/   40 × 40 点 session
out/b40all/            合并的 40 session 集
out/ab10/              6 × 10 点 1x/2x pilot
out/ab40/              6 × 40 点 1x/2x + 一次 1x trial
out/voteAB/            4 × 40 点 default/strict
bandrm.json            3 个 accepted band + rejected band
candidate-vote-40.jsonl 周期审计样例
```

---

## 许可

GPL-3.0。致谢 disc-probe / Discratcher / DiscImageStudio。
