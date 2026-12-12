# Derivation

> **Audit note (2026-12-10).** Mode-sensitive examples in this document were collected
> before read-speed control. On the reference BD-RE, force `--speed 9000` (2x CLV) and
> do not reuse a period state or prior measured in CAV.

> **Current canonical results (2026-12-12).** 40 sessions × 40 points: weighted RMS
> 0.011–0.016 mm, best 0.0107 mm; 60-point fixed best 0.00833 mm. Absolute scale
> ambiguity remains ~0.55 %. See `README.md` and `docs/AUDIT-2026-12-10.md`.


**English** | [简体中文](DERIVATION.zh-CN.md)

This document derives every step the calibration performs, in the order the code executes it.
File references point at the implementation.

## 1. From completion time to angle

A Blu-ray drive reading CLV spins the disc so the track passes the head at constant linear
velocity `v`. The spindle period at radius `r` is

```
T(r) = 2*pi*r / v.                                                     (1)
```

A read of the cluster containing LBA `n` completes when the last channel bit of that cluster
passes the head. Let `s(n)` be the arc position of that point along the spiral, in millimetres.
If two reads complete in the same revolution, their completion-time difference is

```
dt = (s(n2) - s(n1)) / v.                                             (2)
```

With `T` known, the same difference expressed as an angle is

```
dtheta = 2*pi * frac(dt / T).                                         (3)
```

Equivalently, since arc length is radius times angle, `dtheta = ds / r`, and with
`ds = dn * bit` (channel-bit count times channel-bit length):

```
r = dn * bit / dtheta.                                                (4)
```

Equation (4) is the whole measurement. It is **local**: both reads are a few clusters apart, so
`T` is the same for both and any common completion offset cancels in `dt`. This is why the
method survives CLV/ZCLV drives, where an absolute-phase ladder referenced to a far-away LBA
would compare angles at two different spindle periods.

`dn` is computed from cluster ends (`CompletionBit` in `Calibration.cs`). The probe LBA itself
need not be cluster-aligned: the spacing `D` is 32 or 64 sectors, and `floor((n+D)/32) -
floor(n/32) = D/32` for any `n`, so `dn` is an exact multiple of `32 * SectorBits`.

Reads request one sector, while `CompletionBit` refers to the end of the containing 32-sector
cluster. Absolute positions are therefore offset by up to 31 sectors, but the difference
between two probes 32 or 64 sectors apart is an exact multiple of `32 * SectorBits`, which is
all equation (4) needs.

## 2. Choice of cluster spacing

With one sector occupying `L = SectorBits * bit` millimetres of track, a spacing of `D` sectors
gives

```
theta(D) = D * L / r   (radians).                                     (5)
```

The measured phase is `dt/T` modulo one turn. A spacing near a full turn can be confused with
a shorter one when the completion offset or the period estimate is slightly off, so the code
keeps `theta` below 175° as a conservative margin (the mathematical wrap is at 360°, not 180°):

```
D < (175/180) * pi * r / L.                                           (6)
```

At `r = 24 mm`, `L ≈ 2.24 mm`, so `D < 32.8`: one cluster (32) is the largest usable spacing.
At `r = 58 mm`, `D < 79`: two clusters (64) give `theta ≈ 141°`. The code therefore uses one
cluster below 47 mm and two above (`SlopeCalibration.Run`). The threshold is the smallest radius
where two clusters still pass the 175° gate:

```
D = 64  ->  theta = 175°  at  r = 46.94 mm,                           (7)
```

rounded up to 47 mm. There two clusters give `theta = 64*L/47 = 174.8°`.

## 3. Phase noise and radius noise

Let the host timestamp each completion with jitter `sigma_t`. From (3),

```
sigma_theta = 2*pi * sigma_t / T.                                     (8)
```

Differentiating (4) logarithmically,

```
sigma_r / r = sigma_theta / theta.                                    (9)
```

Two consequences drive the design:

- Longer spacing is better: doubling `theta` halves the relative radius error.
- The error grows with `r` both through `theta = D*L/r` and through `T`; the outer points are
  intrinsically noisier.

## 4. Multi-angle averaging and runout

Clamp eccentricity and disc radial runout displace the track by a once-per-revolution term.
To first order the apparent radius at angular position `phi` is

```
r_app(phi) = r0 + e1*cos(phi - phi1) + e2*cos(2*phi - phi2) + ...      (10)
```

For `k = 0 .. N-1` the code advances by `round(k*sectorsPerTurn/N)` sectors, i.e. by `1/N` of a
turn, then rounds to the nearest sector, so the positions are uniform to within one sector.
Measuring `N` positions `phi_k = phi0 + 2*pi*k/N` and averaging,

```
(1/N) * sum_k cos(m*phi_k) = 0  unless m is a multiple of N.          (11)
```

So `N = 6` cancels the first five harmonics, including the dominant eccentricity term, up to
the residual from the sector rounding. Random sample scatter averages down as `1/sqrt(N)`;
once-per-revolution runout cancels instead of being averaged into the radius.

## 5. Weighting the angles

For each angle, (9) gives a radius uncertainty `sigma_r`. The minimum-variance mean of the
angle samples is the inverse-variance weighted mean:

```
r = sum_k w_k r_k / sum_k w_k,     w_k = 1 / sigma_r,k^2
  = sum_k (theta_k / (r_k*sigma_theta,k))^2 r_k
    / sum_k (theta_k / (r_k*sigma_theta,k))^2.                                   (12)
```

The code stores `w_k = theta^2/(r^2*sigma^2)` and combines them this way. The global fit
regresses `y = r^2`, whose noise is `sigma_y = 2r*sigma_r`, so the weight passed to that fit is
`w_y = (sum_k w_k) / (4*r^2)`. A radius measured with a cleaner phase therefore dominates a
noisy one, and outer points are down-weighted consistently with their larger absolute error.

## 6. Trimmed circular mean

The circular mean direction of phases `alpha_i` is

```
alpha_bar = atan2( sum sin(alpha_i), sum cos(alpha_i) ).               (13)
```

The resultant length `R = |sum exp(i*alpha_i)| / n` gives the circular standard deviation

```
sigma = sqrt(-2*ln R).                                                 (14)
```

A single bad read drags both the mean and `sigma`. The code first computes (13), sorts samples by
angular distance to it, drops the farthest 10 %, and recomputes (13)–(14) on the rest. With
`n >= 6` this is a cheap robust estimator; it is not a full circular median.

## 7. Constant-pitch spiral fit

Let `p` be the track pitch and `L` the track length of one sector. One sector sweeps an area

```
dA = p * L.                                                            (15)
```

Since `A = pi*r^2`,

```
d(pi*r^2)/dn = p*L   =>   r^2(n) = r_i^2 + (p*L/pi) * n.              (16)
```

Fitting `r^2 = a + b*n` by weighted least squares therefore gives

```
r_i = sqrt(a),      r_o = sqrt(a + b*N),      p = b*pi / L.           (17)
```

With `b` in mm²/sector and `L = SectorBits*bit` in mm, `p` comes out in mm; the code reports
`b*pi/(SectorBits*bit)*1000` µm. Equation (15) assumes the pitch is constant along the track;
the cubic model below relaxes that.

## 8. Theil–Sen seeding and rejection

The slope of `y = r^2` against `n` is first estimated as the median of all pairwise slopes

```
b_seed = median_{i<j} (y_j - y_i) / (n_j - n_i).                       (18)
```

The median has a breakdown point of 29.3 %: fewer than 30 % arbitrary outliers cannot move it.
`a_seed` is the median of `y_i - b_seed*n_i`, and the pair list is sorted by LBA first so the
seed is independent of acquisition order. Points farther than 0.6 mm from that seed line are
dropped, then a weighted least-squares fit is iterated up to five times with a
`max(0.20 mm, 3*rms)` rejection threshold. The cut is capped at 0.30 mm so several moderate outliers cannot inflate it; it runs only
with at least 12 points and never trims below 9. A result is flagged `suspect` when fewer than
12 points survive or more than 25 % are rejected. This is what keeps a single zone-change point (which
can be several millimetres off) from tilting the final line.

## 9. Weighted least squares

Minimising `sum w_i (r_i^2 - a - b*n_i)^2` gives the normal equations

```
[ sum w   sum w*n ] [a]   [ sum w*r^2   ]
[ sum w*n sum w*n^2] [b] = [ sum w*n*r^2 ],                            (19)
```

solved directly in `RobustFit`. The reported `rms` is the weighted residual

```
rms = sqrt( sum w_i (r_i - sqrt(a + b*n_i))^2 / sum w_i ).             (20)
```

### 9.1 Parameter uncertainty

With weights treated as relative inverse variances, the weighted residual variance is

```
chi2 = sum w_i (y_i - a - b*n_i)^2,   sigma^2 = chi2/(n-2).            (20a)
```

The covariance of the slope and intercept is `sigma^2 (X'WX)^-1`; the overall weight scale
cancels because `sigma^2` scales inversely. For the endpoints,

```
se(r_i) = se(a)/(2*r_i)
var(r_o^2) = var(a) + N^2*var(b) + 2*N*cov(a,b)
se(r_o) = sqrt(var(r_o^2))/(2*r_o).                                     (20b)
```

The code reports `se(inner)`, `se(outer)`, `chi2/dof` normalised to mean weight 1, and the
unweighted RMS. `sigmaRad` is a per-sample phase sigma, not the standard error of the mean of
`reps` pairs, so the absolute weight scale is not a calibrated inverse variance; the SEs are
therefore model-based and should be read as lower bounds when the residuals are correlated.

### 9.2 Penalised pitch profile

Instead of three global coefficients, fit `r^2(n)` with a linear spline on `k` interior knots
and a roughness penalty `lambda * sum c_j^2`. For each `lambda` on a grid, solve

```
(X'WX + lambda*P) beta = X'Wy,                                        (20c)
```

select `lambda` by GCV, and report

```
p(r) = (pi/L) * d(r^2)/dn,   se(p) from the covariance of beta.        (20d)
```

This is a profile with a standard-error band, not a claim of 1e-5 coefficients; it can detect
percent-level steps.

## 10. Cubic pitch model

The general model used by DiscImageStudio, and implemented independently in
`SpiralGeometry.cs`, lets the pitch vary with normalized radius:

```
dr/dtheta = b * S(x),   S(x) = 1 + c1*x + c2*x^2 + c3*x^3,   x = (r-ri)/(ro-ri).   (21)
```

The arc-length element is

```
ds = sqrt(r^2 + (dr/dtheta)^2) dtheta
   = sqrt(r^2 + b^2 S^2) / (b S) dr.                                   (22)
```

The total track length fixes `b`:

```
L_track = integral_{ri}^{ro} sqrt(r^2 + b^2 S(r)^2) / (b S(r)) dr.    (23)
```

The left side decreases monotonically as `b` grows (larger pitch, fewer turns), so (23) is
solved by bisection. `SpiralGeometry` then tabulates `s(r)` with 4096 trapezoid nodes,
normalises the last node to `L_track`, and inverts the table to get `r(s)`. For constant pitch
(21) reduces to `dr/dtheta = b` and (23) to the usual Archimedean spiral.

`CubicPitchFit` minimises `sum (r_model(n_i) - r_i)^2` over `(ri, ro, c1, c2, c3)` with
Levenberg–Marquardt, a numerical Jacobian (step `1e-4` mm for radii, `1e-7` for coefficients),
and parameter clamps.

### Why the coefficients are not identifiable at this noise level

Differentiating (21) with respect to `c1` and integrating over the disc, a coefficient of
order `c` changes the radius; a finite-difference check with the same track length gives:

with `ri = 24 mm`, `ro = 58 mm` and `c1 = 1e-3`, the radius changes by about -0.0038 mm at
mid-disc, -0.0008 mm at 92 % of the track, and essentially zero at the outer endpoint (the
endpoints are fixed by construction). The sensitivity is therefore of order 4 mm per unit
`c1`, not 12 mm, and it peaks mid-disc rather than at the edge. At `c1 = 1e-5` the effect is
about 4e-5 mm, far below the per-point scatter of ~0.05 mm. With 60-120 points the standard
error of a fitted coefficient is of order 1e-3 or larger, so a 1e-5 coefficient is not
identifiable. The fit therefore runs to the +/-1e-3 clamp and its residual grows instead of
shrinking - observed in the measurements (see README). That the clamp is still reached with
120 points also points at model mismatch (systematic scatter), not only random noise. The
cubic model is only meaningful when point noise is at the micrometre level (photo calibration)
or the disc has a genuinely large pitch variation.

## 11. Absolute scale

Everything above measures radius in units of the channel-bit length. The code uses the fixed
physical constant

```
SectorBits = (2760 + 496*1932 + 1104) / 32 = 30066.75 channel bits per sector,   (24)
```

independent of the reported capacity. The nominal data-zone formula

```
SectorBits_nominal = pi*(r_o^2 - r_i^2) / (p_nominal * bit * N)         (25)
```

gives 30066.77 for a 25 GB disc, reproducing (24) to 7e-7; it is a cross-check, not the
implementation. Because `SectorBits` enters every radius linearly, a relative error `eps`
scales all radii and the reported pitch by `1 + eps`; it is a pure scale term.

The often-quoted `16384 * 66/36 = 30037.3` applies the 1x rates (66.0 MHz channel clock /
36.0 Mbps user rate); the 0.098 % gap to 30,066.75 is consistent with the rounded 36 Mbps
specification and run-in/out, so it is not a competing absolute scale. An early
run that used 30037 measured 23.935 mm, but that was a different session, not a controlled
comparison, and should not be read as a scale test. Without an independent reference the
absolute scale cannot be improved further from timing alone.

## 12. Error budget

Random contributions per point:

| Source | Estimate |
|---|---|
| host timestamp jitter | `sigma_theta = 2*pi*sigma_t/T`; a few degrees |
| finite angle samples | `sigma_r/sqrt(6)` after the weighted mean |
| fit slope uncertainty | scales as `sigma/sqrt(sum (n_i - n_bar)^2)` |

Systematic contributions:

| Source | Estimate |
|---|---|
| scale anchor (24) | 0.02–0.06 mm |
| runout harmonics not cancelled by 6 angles | < 0.01 mm |
| ZCLV zone completion offsets | mitigated by the 10 % period gate and Theil–Sen |
| constant-pitch model vs real pitch | up to 0.04 mm at the endpoints |

Measured with current controlled 2× CLV data: 40 sessions × 40 points give weighted
RMS **0.011–0.016 mm** (best 0.0107 mm); a 60-point fixed session reaches **0.00833 mm**.
The best geometry agreement with the community preset is inner +0.0003 mm / outer
+0.0097 mm (one disc); the preset is not an actual photo measurement of that disc.
The old `rms = 0.02 mm` figure is historical, from uncontrolled-speed data.

## 13. Assumptions and failure modes

- **Constant linear velocity within one measurement.** If the drive changes speed between the two
  reads of a pair, (3) is invalid. The pair spans 32–64 sectors (a fraction of a turn), and the
  10 % period gate rejects angles whose period differs from the first angle of that radius.
- **Completion timestamp tied to the sector passing the head.** Drives that report completion
  after a variable cache flush violate this; the observed coherence (`R` in (14)) drops and the
  point is rejected.
- **Spindle period within 2–120 ms** (about 1x–8x BD). Outside that window the period search
  cannot resolve the rotation; the phase gate rejects blocks whose angle disagrees with the
  nominal spacing by more than 35 degrees.
- **Readable data across 2–92 % of the disc.** A blank or partially burned disc is rejected.
- **Single-layer 25 GB capacity.** The `SectorBits` scale (24) uses the 24–58 mm data zone of a
  single-layer disc; a dual-layer 50 GB disc is rejected rather than silently mis-scaled.
- **Elevated raw device access.** `SPTI` requires administrator rights on Windows.