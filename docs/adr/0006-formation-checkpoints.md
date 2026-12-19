# ADR 0006 — Continue planetary formation from the disk checkpoint

Status: Accepted for N1.2b.

Continue from the ordered N1.2a disk pools and copy their value-type legacy
RNG state. Keep the accretion defaults in a separate versioned catalog so the
N1.2a disk catalog and checkpoint remain usable by existing callers. Use
mutable, per-run intermediates in source units. Publish immutable SI
precursors and pool snapshots after gas escape.

Use the source zone ordinal as the persistent identity when processing
migration, merges and ejection. Keep encounter and escape history in
evaluation order and track budget sinks according to the archive's counters.
This preserves the input to the later planet projection.
