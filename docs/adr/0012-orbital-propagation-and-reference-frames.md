# ADR 0012 — Deterministic orbital propagation and kinematic frames

Status: Accepted for N2.

Keep propagation in `Universe.Simulation` as a pure, absolute-time evaluation
over immutable Core hierarchy definitions. Use a bracketed Kepler solve for
bound ellipses, explicit SI/radian units, epoch zero, and deterministic source
element ordering. Keep the simulation clock seekable and separate from render
ticks; do not integrate orbit positions frame-to-frame.

Adapt the exact archived G4.5.2 propagation node builder already represented by
N1's diagnostic `OrbitalStability.BuildNodes`. Its seeded orientation/phase
draws and circular planet/moon defaults are propagation assumptions only. Do
not write those elements into generated N1 state or change N1 parity behavior.
Preserve the generated binary elements and component mass factors for
barycentric evaluation.

Represent body-centered inertial and body-fixed frames with immutable
parent-relative kinematics. Preserve position and velocity conversions in
double precision; subtract branch terms before camera-relative float
conversion. Use compensated summation when removing large common ancestors.
Unsupported conics, N-body dynamics, renderer integration and minor-body
population propagation remain deferred.
