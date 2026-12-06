# Third-party notices

This project is licensed under GPL-3.0 (see `LICENSE`).

The read-timing calibration method and parts of the implementation follow published work:

- **disc-probe** — https://github.com/Ashley-QwQ/disc-probe — GPL-3.0-or-later.
  Drive-timing geometry calibration, the alternating reference/target read idea, and the
  observation that BD drives are CLV and need special handling.

- **Discratcher** — https://github.com/POPCORNBOOM/Discratcher — GPL-3.0.
  Read-timing ladder, block-based phase estimation, and the CAV/CLV discussion.

- **DiscImageStudio** — https://github.com/JiaFeiMiao-K-Cat/DiscImageStudio — GPL-3.0.
  This code was extracted from the DiscImageStudio read-timing integration (multi-angle
  averaging, SNR weighting, Theil–Sen seeding, cubic-pitch model).

The Verbatim BD-RE 43614 reference geometry used in the README comes from the
DiscImageStudio built-in preset `bd-re-verbatim-43614` (photo-calibrated by that project).

No code from these projects is copied verbatim except where the GPL-3.0 license permits;
attribution is provided as required.
