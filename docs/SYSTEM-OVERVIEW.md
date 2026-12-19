# N2.V native system overview

The desktop generates one deterministic `SecondarySystem` at startup. Its
physical state comes from N1 generation and N2 orbital evaluation. The render
snapshot includes generated stars, companions, planets, moons and rings when
present. No bodies are added to fill gaps, and minor-body populations remain
bounded metadata rather than per-frame allocations.

## Startup settings

The default seed is 42, with 1 solar mass, [Fe/H] 0, 3% disk fraction, 3 Myr
lifetime and procedural population. The title displays the effective settings
and generated stellar multiplicity.

```sh
dotnet run --project src/Universe.Desktop -c Release --no-build -- --seed 42 --mass 1 --metallicity 0 --disk-percent 3 --lifetime 3 --population procedural --view overview
dotnet run --project src/Universe.Desktop -c Release --no-build -- --seed 14 --view physical
```

| Option | Accepted values |
| --- | --- |
| `--seed` | Signed exact integer, ±9,007,199,254,740,991 |
| `--mass` | 0.08–60 solar masses |
| `--metallicity` | −2.5–0.7 dex |
| `--disk-percent` | 0.1–10 percent |
| `--lifetime` | 0.5–10 Myr |
| `--population` | `procedural` or `manual` |
| `--view` | `overview` (compressed) or `physical` |

The seed 42 generation discrepancy reported against the original HTML remains
deferred. The view reports actual generated multiplicity and input values; it
does not claim parity for that discrepancy.

## Controls

| Control | Action |
| --- | --- |
| Left drag | Orbit the camera |
| Right drag | Pan parallel to the image plane |
| Mouse wheel | Zoom |
| Tab / Shift+Tab | Select next / previous generated body |
| F | Focus selected body |
| T | Track selected body while time advances |
| Space | Pause / resume simulation time |
| `=` / `-` | Multiply / divide time scale by ten |
| Left / Right arrow | Seek by one simulation day |
| R | Seek to epoch zero |
| M | Toggle physical / compressed presentation |
| Home | Reset time and camera |
| Esc | Close |

Selection follows stable generated IDs across time and view changes. The title
shows the selected body's mass and temperature, and orbital distance when
applicable. The clock starts at 3 simulated days per real second; `=` and `-`
multiply or divide that rate by ten. Rotations use N2 spin models. Satellite positions use the same
hierarchical orbit evaluator as planets and stellar companions.

## Scale and rendering

Physical view presents SI metre coordinates without modifying the simulation
state. The camera subtracts its double-precision position from each double
precision body and guide center before conversion to renderer floats. Orbit
curves are generated from the supported bound Keplerian elements and are
transformed from the parent's frame. Projection near/far planes adapt to camera
distance. Compressed view applies a logarithmic presentation transform to each
parent-relative displacement and adjusts radii for legibility; it does not
change the physical snapshot. Compressed display radii are derived from the
generated physical radii, then magnified for visibility; use physical view when
comparing actual body sizes. Orbit guides retain their generated parent frame
and orbital elements, and use a thin viewport-scaled width.

The renderer remains backend-neutral at the `Universe.Rendering` boundary.
Desktop evaluates the simulation snapshot and submits it to the existing Vulkan
pass. The Vulkan backend retains explicit depth target, resize, synchronization
and resource lifetime handling. Headless restore, build and tests do not need a
GPU. On a supported desktop, run:

```sh
dotnet restore UniverseEngine.slnx --locked-mode
dotnet build UniverseEngine.slnx -c Release --no-restore
dotnet test UniverseEngine.slnx -c Release --no-build --no-restore
dotnet run --project src/Universe.Desktop -c Release --no-build -- --smoke --validate
```

The smoke run reports its Vulkan device and fails on validation warnings/errors,
resize or shutdown failures. Manual visible motion, focus and controls still
require an interactive graphical session.
