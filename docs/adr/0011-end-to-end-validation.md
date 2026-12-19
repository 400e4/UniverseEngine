# ADR 0011 — Validate N1 end to end against the archived source

Status: Accepted for N1.5.

Run the archived G4.5.2 generation functions in Node 20 and compare their
canonical output directly with a headless native validation executable. Use
canonical input records, preserve source ordering, compare discrete values
exactly, and compare floating fields in their source units at
`1e-12 * max(1, abs(expected))`. Scale minor-region residual error by the
region budget because the value subtracts two large masses.

Keep the 10,000-seed native run streaming: aggregate metrics and anomalies,
materialize only first/last indexed minor bodies and never enumerate a region.
Return a failing exit code for generator parity or invariant failures. Keep
the larger report opt-in and the CI batch and parity smoke bounded.

Treat source scientific-model behavior separately from port defects. In
particular, preserve the archived remnant temperature and spectral class
results; do not revise the physical model as part of a parity milestone.
