# 60×12 双速重复

参考：43614 23.987216 / 57.988779 mm

| speed | tag | inner (mm) | outer (mm) | inner err (µm) | outer err (µm) | RMS | SE inner/outer (µm) |
|---|---|---|---|---|---|---|---|
| 18000 | a | 23.9973 | 57.9928 | +10.1 | +4.1 | 0.0148 | 4.2/3.9 |
| 4500 | a | 23.9903 | 57.9967 | +3.1 | +8.0 | 0.0157 | 4.1/4.2 |
| 4500 | b | 23.9983 | 57.9928 | +11.0 | +4.0 | 0.0134 | 3.5/3.5 |

## 分组统计

| speed | n | inner mean ± SD (µm 偏差) | outer mean ± SD (µm 偏差) |
|---|---|---|---|
| 4500 | 2 | +7.1 ± 5.6 | +6.0 ± 2.8 |
| 18000 | 1 | +10.1 ± 0.0 | +4.1 ± 0.0 |

## 1x vs 4x

- inner: Δ = +3.1 ± 8.8 µm (95 % CI), SE 4.5
- outer: Δ = -1.9 ± 5.5 µm (95 % CI), SE 2.8

> 4x only has one complete run; its fit SE is used for the 4x mean. Two further 4x attempts hung in a READ (CPU idle, no result) and were abandoned, so the 4x repeat is missing for drive-level reasons. The 1x repeat SD enters the interval; a CI that spans 0 means the speed bias is below the session repeatability.
