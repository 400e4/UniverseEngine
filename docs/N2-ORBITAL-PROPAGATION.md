# N2 orbital propagation and reference frames

## Scope and source audit

The archived `reference/web/G4.5.2.html` contains the `Orbital` module and the
G3.20 frame labs. `Orbital.state` solves Kepler's equation and returns parent
relative position and velocity; `Orbital.evaluate` accumulates those states in
hierarchy order. The source also builds binary component barycentres and triple
outer barycentres. `Frames` composes parent-relative frames, while `Transforms`
adds pose, velocity, orientation and angular velocity conversions. `BodyFrames`
defines inertial and body-fixed rotations and the tidal-lock convention.

N1 generation stores planetary semimajor axes and binary separation/eccentricity,
but not a complete authored osculating element set. The archived source's
propagation builder supplies deterministic orientation and phase draws from
seed `seed XOR 0x173abc`, with circular planet and moon defaults and the binary
elements already in the generated multiple-star model. N2 reuses the exact
source-matched `OrbitalStability.BuildNodes` adapter output for propagation.
Those added angles and circular defaults are versioned propagation assumptions;
they do not alter N1 generation, formation checkpoints or stability rules.

## Conventions

- Length is metres, time seconds, velocity metres per second, gravitational
  parameter m^3/s^2, and angles radians.
- Epoch zero is the initial epoch. Mean anomaly advances from
  `MeanAnomalyAtEpochRadians` by `sqrt(mu/a^3) * (time - epoch)`; time may be
  negative. Only elliptic bound orbits (`0 <= e < 1`) are supported.
- Axes are right-handed. Orbital rotation applies argument of periapsis about
  +Z, inclination about +X, then ascending node about +Z to perifocal vectors.
  Child positions are parent-relative; hierarchy roots are system barycentres.
- Binary and triple component offsets use mass-weighted factors around their
  generated barycentres. The adapter uses the generated pair masses and binary
  separation/eccentricity; it does not propagate N-body interactions.
- Inertial body frames translate with their bodies and keep their parent axes.
  Body-fixed frames apply the documented base orientation then spin about local
  +Z. For non-locked generated bodies the pole tilt is a rotation about +Y from
  the orbital normal. Locked bodies track the source's periapsis-aligned frame
  with mean motion and a pi-radian facing offset.
- `SimulationTime` is independent of rendering. It supports pause, finite time
  scale (including reverse), and explicit seek. Orbit evaluation is a pure
  function of absolute time; it does not integrate or accumulate frame drift.
- `reference/web/orbital-probes.v1.json` is extracted from archived
  `Orbital.state` by `extract-orbit-probes.mjs`. Native probes match circular
  and moderate eccentric cases for positive and negative time. The archived
  fixed 16-step Newton iteration is not reliable near the parabolic limit for
  every phase: at `e=0.999999`, `M0=1e-7`, and `t=-1e8 s`, its residual is
  `1.355819444349159 rad` and its position differs by 0.6867 relative to the
  bracketed solution. Native propagation validates the Kepler residual there
  instead of preserving that numerical failure.
- Frame conversion subtracts branch terms in double precision using compensated
  summation before `CameraRelative` converts the result to float. Absolute
  barycentric coordinates remain limited by IEEE-754 double precision at very
  large magnitudes; local branch differences preserve nearby offsets.

## Reproduction and verification

```sh
dotnet restore UniverseEngine.slnx --locked-mode
node reference/web/extract-orbit-probes.mjs
dotnet build UniverseEngine.slnx -c Release --no-restore
dotnet test UniverseEngine.slnx -c Release --no-build --no-restore
```

`OrbitalSimulationTests` covers circular and eccentric propagation, period
closure, Kepler residuals, negative and repeat-time queries, binary barycentres,
hierarchical frame round trips, body-fixed rotation, camera-relative precision,
clock seek/pause/reverse, invalid input rejection, and adapter stability for a
native generated multiple-star system. Existing N1 fixtures and tests remain
unchanged and run in the same headless suite.

Measured on the Windows .NET 10 development host: maximum relative position
error against the three archived state probes was `2.1733279017314502e-16`,
maximum relative velocity error was `2.9850361436611896e-16`, and maximum
Kepler residual was `2.220446049250313e-16 rad`. The selected period closure
was exact at double precision. A moving frame round trip had `1.011233318660366e-8 m`
position error and `3.033742383969051e-10 m/s` velocity error. Synthetic binary
mass-weighted position and velocity residuals were each below `2e-16` after
normalization by system scale. The (10^{20}) m camera-relative precision case
retained the expected `0.125 m` offset after float conversion.

No source-authored planetary eccentricities or general perturbation model are
present in the current N1 data contract. Hyperbolic/parabolic orbits, N-body
interactions, long-term perturbation, renderer integration and population-sized
minor-body propagation remain out of scope.
