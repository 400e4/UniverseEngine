# ADR 0007 — Preserve birth and current intrinsic planet snapshots

Status: Accepted for N1.2c.

Project the ordered N1.2b precursors into immutable birth planets. Keep their
stable IDs and the complete formation checkpoint, including the RNG continuation.
Use the existing stellar result for the evolution pass. Keep the current
survivors and ordered evolutionary losses alongside the birth planets so a
removed planet remains identifiable without replaying formation.

Reuse the disk thermal and stellar evolution catalogs. Version the densities
and classifications in their own catalog. Isolate the intrinsic projection
before rotation, satellites, minor bodies, and appearance so those stages can
consume the corresponding birth or current state independently.
