# ADR 0008 — Extend intrinsic snapshots with indexed secondary bodies

Status: Accepted for N1.3.

Wrap the intrinsic planetary snapshot so existing generation callers can
retain their API and the formation RNG continuation. Preserve birth and
current projections with independent rotation and satellite draws. Recompute
only the current secondaries the archive recomputes.

Store minor-body budgets and bins per region with full-width counts. Reuse
Core's SplitMix64 with the archive's mixed unsigned seed and full index.
Materialize one body from an immutable region and bin table. Future spatial
queries and residency can use that API while managing their own working sets.
