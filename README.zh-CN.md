# bluray-geometry-calibration

**简体中文** | [English](README.md)

**把 Blu-ray 光驱变成几何探针 —— 不用相机，不用照片靶标。**

这是为 **DiscImageStudio（DIS）** 标定做的一个实验：用光驱自己的扇区完成时间，
恢复烧录盘的 inner radius、outer radius 和 pitch，而不依赖通常的照片标定流程。

## 核心结果

| 项目 | 结果 |
|---|---|
| 最好 60 点 fixed session | **0.00833 mm** 加权 RMS |
| 最好 40 点 session | **0.0107 mm** 加权 RMS |
| 40 次重复典型 | **0.011–0.016 mm** |
| 绝对尺度不确定度 | **约 0.55%**，纯 timing 无法消除 |

最好的一次 60 点结果与**社区 BD-RE preset** 的差为
**inner +0.0003 mm / outer +0.0097 mm**（单张盘）。该 preset 不是这张盘的实际
照片测量，也不是计量参考。

## 能替代照片标定吗？

**绝对几何：这份数据不能。** timing 的*相对*测量很精确，但“尺子错了”和
“盘非标准”会产生相同的 timing 特征。约 0.55% 的尺度歧义（外圈约 0.32 mm）
远大于约 0.01 mm 的重复性。

**逐盘照片流程：有条件可以。** 如果该 drive/disc family 已经有绝对锚点
（实际照片测量、已知盘或计量参考），timing 可以替代反复的逐盘照片 session：

- 约 0.01 mm 重复性；
- 一次得到 inner / outer / pitch；
- DIS 兼容 preset 和可离线 refit 的 CSV；
- 在 0.01 mm 级别发现盘间差异。

对 DIS 的实际路线是混合：保留照片标定作为绝对参考；timing 用于后续每张盘和
QC；两者差异大于约 0.02 mm 时回查。

## 原理

对相隔已知扇区数的两次读取：

```
r = dn * bit / theta
bit = 74.5 nm
SectorBits = 30066.75
```

`theta` 来自扇区完成时间戳。多个角度和 spacing 的点合并成半径；对 `r²` 与 LBA
做全局线性拟合，得到 inner radius、outer radius 和 pitch。

主要失效模式是锁到周期谐波（尤其 8×）。周期选择默认有 **2× 硬上限**，低锁点
直接丢弃，而不是静默平均。

## 快速开始

```bat
git clone <this repo>
cd bluray-geometry-calibration
dotnet build -c Release
dotnet run -c Release --project src\BluRayGeometryCalibration -- selftest

:: 40 点几何；这张 BD-RE 需要 2x CLV
dotnet run -c Release --project src\BluRayGeometryCalibration -- calibrate ^
  --drive E: --speed 9000 --points 40 --angles 6 --multi-spacing ^
  --json bd.json --csv bd.csv
```

需要 Windows、.NET 8、管理员 shell，以及一张可读的烧录盘。
使用 `--speed 9000` 时不要加 `--period-prior`，除非 prior 是在同一模式下测的。

## 仓库内容

| 路径 | 内容 |
|---|---|
| [docs/DATA.md](docs/DATA.md) | **全部 campaign 和详细结果表**（英文） |
| [docs/DATA.zh-CN.md](docs/DATA.zh-CN.md) | 详细数据（中文） |
| [docs/AUDIT-2026-12-10.md](docs/AUDIT-2026-12-10.md) | 当前技术审计 |
| [docs/WORKFLOW.md](docs/WORKFLOW.md) | 推荐标定流程 |
| [docs/DERIVATION.md](docs/DERIVATION.md) | 完整推导 |
| [analysis/](analysis/) | 历史分析笔记和方差脚本 |

详细数据包括：

- 15 × 60 点角度模式 session（fixed / stratified / random）；
- 40 × 40 点 2× CLV 重复 session；
- common-LBA 和 pairwise 方差，包括 40–44 mm；
- 1× vs 2×、strict spacing vote、period Monte Carlo、narrow-pulse；
- band/winding 验证与 paired radius model；
- 光驱/盘片范围和全部限制。

## 已经成立

- timing 权重宽 **3.5–6 倍**（k ≈ 0.17–0.28）；
- 40 点重复性 **0.011–0.016 mm**，最好 **0.0107 mm**；
- 60 点 fixed 可到 **0.00833 mm**；
- 2× CLV 是正确默认；1× 没有更好；
- strict spacing 投票**不提升**精度；
- band residual 用 paired radius model 从约 0.37 降到约 0.10 turns。

## 尚未成立

- 绝对半径/螺距标定；
- 每个半径带可分离的 session 方差（数值是上界）；
- 跨光驱/盘片的生产可用性；目前只有单光驱、单盘片系列；
- cubic 项收益；
- joint band+paired pipeline。

绝对尺度歧义仍约 **0.55%**（外圈约 0.32 mm）。完整证据和 caveat 见
[docs/DATA.zh-CN.md](docs/DATA.zh-CN.md)。

## 许可

GPL-3.0。致谢 disc-probe / Discratcher / DiscImageStudio。
