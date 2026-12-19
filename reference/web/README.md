# G4.5.2 web reference

The [archived HTML](G4.5.2.html) is the original standalone UniverseEngine web
prototype, version **G4.5.2**. It was supplied as `universe_g452.html` for
[issue #1](https://github.com/400e4/UniverseEngine/issues/1) and copied byte for
byte from the workspace original. The archive is the behavioral reference for
parity fixtures.

The source `Orbital.state` checkpoints in [orbital-probes.v1.json](orbital-probes.v1.json)
are regenerated from the archived module by [extract-orbit-probes.mjs](extract-orbit-probes.mjs).
CI verifies that the fixture is current with the archived HTML.

The N3.0 surface audit is documented in [N3-SURFACE-AUDIT.md](../../docs/N3-SURFACE-AUDIT.md).
Its bounded CPU source fixture is [surface-fixtures.v1.json](surface-fixtures.v1.json),
extracted with [extract-surface-fixtures.mjs](extract-surface-fixtures.mjs). It
does not contain GPU observations; the archive's interactive browser comparison
is described in the audit.

The targeted nonzero-season and climate-lock CPU probes are stored in
[surface-season-probes.v1.json](surface-season-probes.v1.json) and regenerated
with [extract-surface-season-probes.mjs](extract-surface-season-probes.mjs).
They use the same archived source slices and do not alter the N3.0 fixture.

SHA-256 (original and archive)

```text
ae8f837ee89c06eb5f09980070871caf6ab182e2c63431caa0eedfb66c8e11ba
```
