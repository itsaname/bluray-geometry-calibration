# Scale ambiguity at 2× CLV

Measured period slope from the completed 40-point runs:

```
0.63542 ms/mm
```

A CLV period is `T = 2πr / v`, so:

```
v = 2π / 0.63542e-3 mm/s
  = 9.888 mm/ms
  = 9.888 m/s
  = 2.011× (1× = 4.917 m/s)
```

Nominal BD 2× is 9.834 m/s, so the timing-only estimate is 0.55 % high.

At the outer radius this is:

```
0.0055 × 58 mm = 0.32 mm
```

which is far larger than the 0.009 mm random scatter.

Consequence: timing alone cannot separate:

1. a wrong absolute time ruler (clock/definition of 1×);
2. a disc whose actual CLV speed differs by 0.55 % from nominal;
3. a real radial scale error.

The `scale` check in `fit` compares inner/outer/pitch consistency, not absolute truth, so it can only report "consistent with nominal within 0.5 %", not "absolute scale verified".

To resolve it one needs an independent absolute reference (e.g. a known-pitch disc, a metrology-standard BD, or a drives's documented linear velocity), not more timing points.

> Current audit: `docs/AUDIT-2026-12-10.md`.
