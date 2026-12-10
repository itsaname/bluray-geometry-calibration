# bluray-geometry-calibration

[English](README.md) | **简体中文**

**无需相机的蓝光光盘几何标定：用光驱自身的读取完成时刻，测量螺旋的内半径、外半径与轨距。**

不需要拍照，不需要跟踪误差测量硬件，也不需要专门的标定图案——只要一张**已刻录、可读**、覆盖测量范围的盘。

> **当前状态（2026-12-10 审计）。** 下面的旧验证表是在读速模式未受控之前采集的，RMS
> 只能当历史数据，不代表当前典型结果。审计发现这张 BD-RE 必须用 `--speed 9000`
> （2× CLV）；否则驱动默认 6× CAV。新的 40 点重复加权 RMS 为 **0.009–0.015 mm**，
> 不应再单独引用 0.0088 mm。完整修正见 [docs/AUDIT-2026-12-10.md](docs/AUDIT-2026-12-10.md)。

历史验证（与社区照片标定预设对比）：

| 光盘 | 本工具（内 / 外，mm） | 参考预设（mm） | 误差 | RMS |
|---|---|---|---|---|
| Verbatim BD-RE 43614（A 盘，60/6） | 23.9885 / 58.0040 | 23.9872 / 57.9888 | +0.001 / +0.015 | 0.021 |
| Verbatim BD-RE 43614（B 盘，60/6） | 23.9885 / 57.9993 | 23.9872 / 57.9888 | +0.001 / +0.011 | 0.023 |
| Verbatim BD-RE 43614（B 盘，60/12） | 23.9940 / 57.9954 | 23.9872 / 57.9888 | +0.007 / +0.007 | 0.015 |
| Verbatim BD-RE 43614（B 盘，120/6） | 23.9931 / 57.9956 | 23.9872 / 57.9888 | +0.006 / +0.007 | 0.018 |
| Verbatim BD-RE 43614（B 盘，128/8） | 23.9925 / 57.9934 | 23.9872 / 57.9888 | +0.005 / +0.005 | 0.017 |
| Verbatim BD-RE 43614（B 盘，180/6） | 23.9920 / 57.9960 | 23.9872 / 57.9888 | +0.005 / +0.007 | 0.022 |
| Verbatim BD-R 64099（60/6，补充一次） | 24.0044 / 58.0086 | 23.9870 / 57.9880 | +0.017 / +0.021 | 0.023 |

> **状态：实验性。** 仅支持 Windows（SPTI，.NET 8），仅支持单层 25 GB BD-R/BD-RE。
> 目前只在一种光驱（HL-DT-ST BD-RE WH16NS40）上验证过：两张 Verbatim BD-RE 43614，
> 以及一次 BD-R 64099 补充测试；DVD/CD 不在范围内。
> 用于生产介质前请先阅读“限制”一节。

## 快速开始

需要 Windows、.NET 8 SDK、**管理员权限**的终端，以及一张已刻录的盘（2%–92% 容量范围内有可读数据）。

```bat
git clone <本仓库地址>
cd bluray-geometry-calibration
dotnet build -c Release

rem 不需要光驱的自检
dotnet run -c Release --project src\BluRayGeometryCalibration -- selftest

rem 完整标定（默认 60 个半径 × 6 个角度，约 20–25 分钟）
dotnet run -c Release --project src\BluRayGeometryCalibration -- pipeline --drive E: --profile best --output-dir runs\disc-A
:: 或单次几何标定（BD-RE 必须强制 2× CLV）
dotnet run -c Release --project src\BluRayGeometryCalibration -- calibrate --drive E: --speed 9000 --json bd.json
```

对 BD-RE，`--speed 9000` 不是可选项：不加时驱动可能以 6× CAV 读，相位模型噪声约 2.4 倍。
使用 `--speed 9000` 时不要同时加 `--period-prior`，除非该 prior 是在同一模式下测得的。
BD-R 请选择与刻录/读取策略匹配的速度并记录。

输出示例：

```
inner=23.9885 mm outer=58.0040 mm pitch=0.3201 um rms=0.0212 mm points=59 suspect=False
```

## 只用驱动+光盘的高级算法

- `calibrate --multi-spacing`：按 Fisher 权重组合 32/64/96 扇区间隔（信息量 1.0–1.25×）；
- `joint a.json b.json ...`：跨会话联合拟合同一条螺旋，每会话独立 scale/offset；
- `band --period-at-start --period-slope 0.635` 在每个 band 实际起始 LBA 用 `perioddiag` 测周期，再按半径外推；这是 2× CLV 的推荐设置。`band --radius-model cal.json` 用标定的线性内外半径替代 nominal 24/58 模型。`--period-states`（必须在同一模式下测量）或 `--period-auto` 启用跨转速状态的切换跟踪；不要跨模式复用 `11.904,9.011` 状态表。
- `fit --profile-monotone` 输出单调形状约束的 pitch 剖面；`fit --bootstrap 200` / `--profile-likelihood` 给诚实 CI；
- 信息上限与验证见 `analysis/timing-information.md`、`analysis/advanced-algorithms.md`。
- 尺度一致性：`calibrate --expect-inner 24 --expect-outer 58 --expect-pitch 0.32 --scale-tolerance 0.005` 报告实测几何与格式标称值的偏差；`--strict-scale` 失败时退出 6。这是格式一致性检查，不是绝对尺度证明。

## 原理

完整推导（编号公式、误差预算、假设）见中文文档 [docs/DERIVATION.zh-CN.md](docs/DERIVATION.zh-CN.md)（英文：[DERIVATION.md](DERIVATION.md)）。核心只有一步：

对相隔 `dn` 个通道位的两次读取，盘转过的角度是

```
dtheta = dn * bit / r
```

所以

```
r = dn * bit / dtheta
```

这里的 `bit` 是通道位长。这个式子**只在局部成立**：两次读取只隔 32 或 64 个扇区，转速周期相同，完成时刻的公共偏移会在差值中抵消。这正是它能在 CLV/ZCLV 光驱上工作的原因——跨半径的绝对相位阶梯在蓝光上不成立。

在此基础上做了几件事：

1. **多角度平均**：每个半径在**同一圈内**取 6 个相隔 1/6 圈的位置，偏心与每转一次的径向跳动会相互抵消；
2. **按信噪比加权**：权重取 `(theta / (r*sigma_theta))^2`；
3. **修剪圆均值**：先算圆均值，丢掉最远的 10% 再重算，抑制坏点；
4. **周期一致性门限**：同一半径的角度之间，转速周期差超过 10% 就丢弃；
5. **Theil–Sen 种子 + 离群裁剪**：先按 LBA 排序，用全部点对的中位斜率做种子；随后实际上是一个 0.18–0.30 mm 的固定裁剪（约 9–14σ），再做加权最小二乘。

最终拟合 `r² = a + b*lba`，外推得到内外半径与平均轨距。

## 与 DiscImageStudio（DIS）集成

工具可以直接生成 DIS 的 schema v4 预设，并合并进用户预设文件：

```bat
bluray-geometry-calibration calibrate --drive E: ^
  --dis-merge "%LOCALAPPDATA%\DiscImageStudio\disc-presets.json"
```

（程序名以实际构建产物为准：`bluray-geometry-calibration.exe`。）

- **自动备份**：合并前会在同目录生成带时间戳的 `.bak`；
- **保留已有预设**：只替换同 `id` 的条目，CD/DVD/BD 其他预设不动；
- 写完**重启 DIS** 才能在预设列表看到；
- 也可以只用 `--dis-preset bd-preset.json` 生成独立文件，再手动合并。

写入的字段与 DIS 内置预设完全一致：

| 字段 | 取值 |
|---|---|
| `innerRadiusMm` / `outerRadiusMm` | 拟合结果 |
| `totalSectors` / `usableSectors` | 读取到的容量（无备用区盘两者相同） |
| `invertMapping` | `false` |
| `pitchLinear/Quadratic/Cubic` | `0`（恒定螺距是已验证模型） |

注意：合并需要写 `%LOCALAPPDATA%`，请确保提权后的用户与运行 DIS 的用户一致。

## 参数

| 参数 | 默认 | 说明 |
|---|---|---|
| `--drive <盘符>` | 必填 | 例如 `E:` |
| `--points <n>` | 60 | 沿半径取多少个目标点 |
| `--angles <n>` | 6 | 每个半径取多少个角度（同一圈内 1/n 圈间隔） |
| `--reps <n>` | 16 | 每个角度测多少对读 |
| `--max-frac <f>` | 0.92 | 测到容量的百分比；部分刻录的盘可调低 |
| `--min-frac <f>` | 0.02 | 起始容量比例 |
| `--point-timeout <s>` | 0 | 单点超时秒数 |
| `--chunk-points <n>` | 0 | 每 n 点暂停 |
| `--cooldown <s>` | 0 | 暂停秒数 |
| `--allow-period-recovery` | 关闭 | 允许 >2P 恢复候选（诊断用） |
| `--speed <kbps>` | 0 | 读前设速；BD-RE 用 9000 = 2× CLV |
| `--cubic` | 关闭 | 额外拟合三次轨距（实验性，通常不可辨识） |
| `--json <file>` | — | 完整结果 JSON |
| `--csv <file>` | — | 实测点 `(LBA, 半径, 权重, period_ms, usable/dropped angles, elapsed_ms)` |
| `--dis-preset <file>` | — | 输出 DIS schema v4 预设文档 |
| `--dis-merge <file>` | — | 合并进 DIS `disc-presets.json`（自动备份） |

离线重拟合：

```bat
bluray-geometry-calibration fit --csv points.csv --json bd.json
```

`fit` 使用确定性算法，同一份 CSV 会得到与 `calibrate` 一致的结果；示例见 `examples/`。

## 当前审计结论（2026-12-10）

完整修正见 [docs/AUDIT-2026-12-10.md](docs/AUDIT-2026-12-10.md)。要点：

- 测试 BD-RE 必须 `--speed 9000`（2× CLV）；默认 6× CAV 的 RMS 约差 2.4 倍；
- 40 点重复加权 RMS 为 **0.009–0.015 mm**；0.0088 mm 只是该组最小值；
- 5×60 fixed/stratified/random 均值 0.0104/0.0110/0.0114 mm，没有显著模式差异；
  有效样本是每模式 5 个会话，只能排除 >25% 的差异；
- 40–47 mm 异方差真实存在，但单盘单驱**不可分离**为盘片或驱动；47 mm 处配对密度
  从 6 次变 12 次，贡献约 1.41 倍；
- 第二光驱是 USB2 桥，不能做 0.01 mm 级时序，只能在约 0.05 mm 级复核几何；
- c3 不可识别：cubic 系数全部撞 ±1e-3 夹紧，profile 平坦，未加权 RMS 仅改善约 2%；
- 绝对标度有约 0.55% 歧义（外圈约 0.32 mm），`--scale-tolerance` 是格式检查，不是绝对证明。

## 实测精度与限制

- 绝对误差：历史对照约 **0.02 mm**（相对社区照片预设）；该参考不是计量级真值。当前审计后的 40 点加权 RMS 重复范围为 **0.009–0.015 mm**，单次 0.0088 mm 不是典型值；
- 参考值是 DIS 的照片标定预设，**不是计量级真值**；
- 双速/双会话：60 点×12 角度下，1x 两次误差 +3.1/+11.0 µm（内，均值 +7.1，重复 SD 5.6）、+8.0/+4.0 µm（外，均值 +6.0，SD 2.8）；一次完整 4x 为 +10.1/+4.1 µm。4x−1x = +3.1/−1.9 µm，但 4x 只有 n=1，95% 区间约 ±15–20 µm，不能声称上界 9/5.5 µm；两次 4x 尝试因 READ 挂起中止，4x 样本是幸存者。详见 `analysis/speed60.md`；
- 固定 N 矩阵（新盘，60/120 各 3 次）：N120−N60 = −2.3±12.7 µm（内）、+2.4±7.6 µm（外），95% 区间跨 0；同 N 会话 SD 为 2.9–10.8 µm。N 效应不可分辨，+18–26 µm 的均值偏移属于盘片/参考/会话，不是点数。详见 `analysis/matrix3.md`；
- 点数/角度平台：`analysis/plateau.md` 与 `analysis/plateau.json` 给出总测量次数-误差表。接受点数是 59/59/58/118/128/177（354/354/696/708/1024/1062 次），不是名义的 360/720/1080；在 B 盘上 696 次之后端点误差基本平坦（内 +5.7±1.4、外 +6.3±1.8 µm，run-level 95%），但所有 >360 次的运行都是更晚的会话，测量次数与会话混杂，不能据此断言 720 是因果平台；12 个端点误差全为正（符号检验 p=4.9e-4），内/外误差强反相关（r=−0.85），更像螺距/尺度权衡而非单一共模；
- 三次轨距系数在 ~0.02 mm 噪声下不可辨识：局部协方差 SE(c1)≈0.05 是边界/共线性假象，profile/bootstrap 给出 |c1|≲3×10⁻³（1σ）；1e-5 只对应约 40 nm 形变，用 3e-3 上界估计 3σ 检测约需 1e8 个点；三次拟合撞 ±1e-3 边界，未加权 RMS 改善 <1%（F≈0.47，不显著），加权 RMS 反而略好（120 点 0.01804 vs 0.01814），此前“更差”的说法混用了加权/未加权；
- **惩罚螺距样条**（实验性）：`fit --csv points.csv --profile profile.json` 用带粗糙度惩罚的分段线性 `r²(n)` 给出 `p(r)` ± 误差带；它不是三个全局系数，能检测百分比级台阶。现有数据上 RMS 从 0.0212 降到 0.0176 mm（BD-RE）、0.0181 降到 0.0148 mm（B 盘 120 点），螺距仍为平坦的 0.3201/0.3200 µm；
- 权重是相对逆方差，整体尺度在拟合与标准误中抵消；`se(inner/outer)` 由加权残差方差给出，`chi2/dof` 归一到平均权重 1；`sigmaRad` 是单样本相位标准差，绝对权重尺度不是严格标定过的逆方差；
- JSON 里的 `reducedChiSquare` 实际是 `chi2/dof / meanWeight`，带 mm² 量纲，不是通常的 chi2/dof；timing σ 偏保守（隐含 σ 约为实测散差的 4–7 倍），中心值稳，但标准误依赖模型；
- **读速模式很关键**：参考 BD-RE 上 `--speed 9000` 为 2× CLV，是验证条件；默认 6× CAV 的 RMS 约差 2.4 倍。CAV 仍可测，所以 0 可用点要从模式、`--period-prior` 和读挂起三方面诊断，不能直接说“CAV 不支持”；
- 有备用区的 BD-RE（usable < total）尚未把“数据区半径”和“可用扇区”分开处理；
- BD-R 是写一次介质，仍需一张**已刻录**的盘才能测量；空白盘不可用；
- 读时序依赖 FUA；光驱不支持时结果会被标 `suspect`；
- 周期搜索范围 2–120 ms（约 1×–8× BD）。

## 替代与补充方法（实验性）

在半径拟合之外，新增了四条补充路线（详见 [docs/ALT_METHODS.md](docs/ALT_METHODS.md)）：

```bat
band    --drive E: --bands 20 --length 100000 --label session-A --json band-a.json
band    --drive E: --speed 18000 --label 4x --json band-4x.json
compare 2x.json 4x.json
info    --drive E: --json media.json
analyze band-a.json band-b.json 2x.json 4x.json --json summary.json
```

- `band`：顺序读连续带，直接给出**绝对绕圈数（winding）**，这才是刻图真正需要的量；
- `--speed` / `compare`：判断半径变化是完成延迟偏置还是几何；
- `info`：导出 INQUIRY、GET CONFIGURATION、READ DISC STRUCTURE、MODE SENSE 与 ATA SMART 尝试，主要是介质身份，不是半径；
- `analyze`：分组均值、合并 σ、控制图与收缩估计。

这些命令尚未在目标机上完成系统验证，首次使用请先跑小样本并检查 JSON。

## 与 DIS 三阶段标定的关系

DIS 的粗标 → 边界 → 精标，最终写入预设的几何是：内外半径、轨距三次项、容量/可用扇区、极性。

本工具在**几何结果**上等价：内外半径 + 平均轨距，精度 0.02 mm，一次读取即可，不需要三次刻盘和拍照。

但它**不能完全替代整个流程**：

- 不测量三次轨距项；
- 不区分可用扇区与数据区（备用区盘）；
- 不提供“刻出来、拍照、确认图案贴合”的视觉验证。

建议：用本工具给出几何参数，保留**一次**验收刻录与目视检查；若盘片螺距起伏明显或需要 <0.01 mm，再用 DIS 精标的照片拟合补足。

## 许可与归属

GPL-3.0。方法与实现参考了：

- [disc-probe](https://github.com/Ashley-QwQ/disc-probe)（GPL-3.0-or-later）
- [Discratcher](https://github.com/POPCORNBOOM/Discratcher)（GPL-3.0）
- [DiscImageStudio](https://github.com/JiaFeiMiao-K-Cat/DiscImageStudio)（GPL-3.0）

详见 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。
