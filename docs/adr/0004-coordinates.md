# ADR 0004 — SI frames and camera-relative rendering

Status: Accepted for N0.

Store distances in metres, durations in seconds or explicit tick counts, and
angles in radians. Frames are immutable, right-handed, with double-precision
translations and rotations. Every point is local to a frame. Evaluate relative
offsets through the common ancestor, subtracting shared or opposing origins at
that level before casting to float in Rendering.

Keep nearby geometry and observers in frames with a sufficiently local common
ancestor. Doubles cannot recover detail that was already rounded away in a
large absolute coordinate. The tests cover exact binary-fraction offsets in
frames nested under 10²⁰ m and one astronomical unit, and a rotated frame
comparison with a 10⁻¹² m tolerance.

Keep deterministic random streams independent from identity construction.
SplitMix64 v1 and StableId v1 have golden vectors. IDs are derived from a seed,
numeric domain, model version and canonical ordinal. Define those domains and
ordinals when introducing a versioned model.
