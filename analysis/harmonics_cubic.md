# High-order harmonics: what they do and do not contain

> **Historical analysis note.** Results predate the controlled 40-session 2× CLV
> study. Current results: 40 sessions × 40 points weighted RMS 0.011–0.016 mm,
> best 0.0107 mm; see `README.md` and `docs/AUDIT-2026-12-10.md`.

## Measurement

`harmonics --drive E: --radii 26,...,57 --count 64` measures the normalized
resultant coherence at `P0/k`, where `P0` is the fundamental once-per-revolution
period.

Mean ratio to the fundamental across ten radii:

| k | Pk/P1 |
|---|---|
| 2 | 0.9898 |
| 3 | 0.9860 |
| 4 | 0.9838 |
| 5 | 0.9768 |
| 6 | 0.9692 |
| 7 | 0.9651 |
| 8 | 0.9609 |

All values are far above the random baseline `1/sqrt(64) = 0.125`. The comb is
therefore a property of the read-completion pulse train, not a set of independent
noise sources. A period estimator can lock onto any tooth; the low `1/2` and
`1/5` locks observed earlier were simply the winning teeth at those radii.

A Gaussian phase-jitter fit to `Pk/P1` gives an equivalent pulse width of about
0.5–3.2 degrees, with no clear anomaly in the 32–48 mm band.

## Can harmonics improve the calibration?

### Period/fundamental validation: yes

`PhaseMath.ResolveFundamental` tests integer multiples of a candidate period and
prefers the longest multiple whose coherence is within 2 % of the candidate.
This rejects a lock at `P0/k` without requiring a hard-coded speed prior. The
expected-period prior remains the stronger constraint, but the comb test is
drive-independent and useful when the prior is unknown.

### Spindle/angular diagnostics: yes

The harmonic ratios measure pulse sharpness, which depends on focus, radial tilt
and servo state. A sudden change in `Pk/P1` at a radius is a diagnostic for the
32–48 mm variance; it is not currently used as a correction.

### Cubic track pitch: no direct information

The cubic coefficient `c3` describes how track pitch changes with radius. It is
encoded in the **fundamental phase as a function of radius**:

```
theta(r) = integral dr / (p(r) * ...)
```

The harmonics are all at multiples of the same once-per-revolution frequency;
their amplitudes describe the pulse shape, and their phases are locked to the
spindle index. They are common-mode with respect to radius and therefore cannot
separate `c3` from `c1`, `c2` or a radius offset. A synthetic change of `c3`
changes the radial mapping of the fundamental, not the harmonic comb.

Conclusion: use high harmonics for fundamental-period validation and pulse-shape
diagnostics; do not expect them to improve `c3`. Cubic remains limited by the
fundamental phase noise and the radius lever arm, not by harmonic information.

> Current audit: `docs/AUDIT-2026-12-10.md`.
