import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';

const htmlBytes = readFileSync(new URL('./G4.5.2.html', import.meta.url));
const html = htmlBytes.toString('utf8');
const htmlSha256 = createHash('sha256').update(htmlBytes).digest('hex');
assert.equal(htmlSha256, 'ae8f837ee89c06eb5f09980070871caf6ab182e2c63431caa0eedfb66c8e11ba');

function section(start, end) {
    const from = html.indexOf(start);
    const to = html.indexOf(end, from + start.length);
    assert(from >= 0 && to > from, `Missing source boundary: ${start}`);
    return html.slice(from, to);
}

const source = [
    section('let cfg=', 'function diverse('),
    section('const FixedKernel=', 'const CelestialRenderer='),
];
const sourceSha256 = source.map(text => createHash('sha256').update(text).digest('hex'));
const bodyInputs = [
    { id: 'surface.rocky-earth', kind: 'rocky', seed: 42, massEarth: 1, gasFraction: 0, iceFraction: 0.02, radiusKm: 6000, temperatureK: 288, rotationHours: 24, tiltDegrees: 23.4 },
    { id: 'surface.icy-world', kind: 'icy', seed: 14, massEarth: 0.35, gasFraction: 0, iceFraction: 0.82, radiusKm: 4200, temperatureK: 125, rotationHours: 30, tiltDegrees: 5 },
    { id: 'surface.ocean-world', kind: 'ocean-bearing', seed: 31, massEarth: 1.2, gasFraction: 0, iceFraction: 0.35, radiusKm: 6500, temperatureK: 285, rotationHours: 19, tiltDegrees: 18 },
    { id: 'surface.dry-world', kind: 'dry', seed: 0, massEarth: 0.8, gasFraction: 0, iceFraction: 0, radiusKm: 5900, temperatureK: 500, rotationHours: 100, tiltDegrees: 1 },
    { id: 'surface.cratered-world', kind: 'cratered', seed: 99999, massEarth: 0.12, gasFraction: 0, iceFraction: 0, radiusKm: 1800, temperatureK: 210, rotationHours: 700, tiltDegrees: 2 },
    { id: 'surface.gas-world', kind: 'gas', seed: -1, massEarth: 95, gasFraction: 0.91, iceFraction: 0, radiusKm: 70000, temperatureK: 150, rotationHours: 10, tiltDegrees: 27 },
    { id: 'surface.seed-wrap-world', kind: 'rocky-boundary', seed: 100000, massEarth: 1, gasFraction: 0, iceFraction: 0.02, radiusKm: 6000, temperatureK: 288, rotationHours: 24, tiltDegrees: 23.4 },
];

function direction(latitudeDegrees, longitudeDegrees) {
    const lat = latitudeDegrees * Math.PI / 180;
    const lon = longitudeDegrees * Math.PI / 180;
    const q = [Math.sin(lon) * Math.cos(lat), Math.sin(lat), Math.cos(lon) * Math.cos(lat)];
    const length = Math.hypot(...q);
    return q.map(x => Math.fround(x / length));
}

const directions = [
    { id: 'equator-origin', latitudeDegrees: 0, longitudeDegrees: 0, q: direction(0, 0) },
    { id: 'north-pole', latitudeDegrees: 90, longitudeDegrees: 0, q: direction(90, 0) },
    { id: 'south-pole', latitudeDegrees: -90, longitudeDegrees: 0, q: direction(-90, 0) },
    { id: 'antimeridian-west', latitudeDegrees: 0, longitudeDegrees: -180, q: direction(0, -180) },
    { id: 'antimeridian-east', latitudeDegrees: 0, longitudeDegrees: 180, q: direction(0, 180) },
    { id: 'seam-west', latitudeDegrees: 12.5, longitudeDegrees: -179.999, q: direction(12.5, -179.999) },
    { id: 'seam-east', latitudeDegrees: 12.5, longitudeDegrees: 180.001, q: direction(12.5, 180.001) },
    ...Array.from({ length: 4 }, (_, i) => {
        const y = 1 - 2 * (i + 0.5) / 4;
        const lat = Math.asin(y) * 180 / Math.PI;
        const lon = (i * 2.39996323) * 180 / Math.PI;
        return { id: `fibonacci-${i}`, latitudeDegrees: lat, longitudeDegrees: lon, q: direction(lat, lon) };
    }),
];

const cases = runInNewContext(`${source.join('\n')}\n` + `
    ${JSON.stringify(bodyInputs)}.map(body => {
        const p = { m: body.massEarth, g: body.gasFraction, ice: body.iceFraction,
            radius: body.radiusKm / 6371, temp: body.temperatureK,
            rotation: { hours: body.rotationHours, tilt: body.tiltDegrees, locked: false } };
        const visual = resolve(p, body.seed);
        return { body, visual, samples: ${JSON.stringify(directions)}.map(point => ({
            point, output: FieldCPU.query(point.q, body.seed, visual, 0),
        })) };
    });
`, {}, { filename: 'G4.5.2 surface extraction', timeout: 10000 });

const finite = value => {
    if (typeof value === 'number') assert(Number.isFinite(value), 'Fixture contains a non-finite number');
    else if (Array.isArray(value)) value.forEach(finite);
    else if (value && typeof value === 'object') Object.values(value).forEach(finite);
};
finite(cases);
assert.equal(cases.length, bodyInputs.length);
for (const row of cases) {
    assert.equal(row.samples.length, directions.length);
    for (const sample of row.samples) {
        assert(Math.abs(Math.hypot(...sample.point.q) - 1) < 1e-6, 'Direction is not unit length');
        assert(sample.output.height >= -1 && sample.output.height <= 1, 'Relative height outside declared bound');
        assert(sample.output.temperature > -1000 && sample.output.temperature < 10000, 'Temperature outside sanity bounds');
        assert(sample.output.ocean >= 0 && sample.output.ocean <= 1, 'Ocean mask outside [0,1]');
    }
}
const byKind = new Map(cases.map(row => [row.body.kind, row]));
assert(byKind.get('icy').visual.iceCover > 0.5, 'Icy case does not exercise surface ice');
assert(byKind.get('ocean-bearing').visual.water > 0.5, 'Ocean case does not exercise extensive liquid coverage');
assert(byKind.get('dry').visual.water < 0.015, 'Dry case unexpectedly resolves an ocean');
assert(byKind.get('cratered').samples.some(sample => Math.abs(sample.output.craters) > 0), 'Cratered case does not exercise impact relief');
assert(byKind.get('gas').visual.gasCover > 0.5, 'Gas case does not exercise gas coverage');

const fixture = {
    schema: 'universeengine.surface-source-fixture.v1',
    provenance: {
        archive: 'G4.5.2.html', htmlSha256,
        extractedSlices: ['configuration + resolve', 'FixedKernel + FieldCPU'], sourceSha256,
        authority: 'CPU FieldCPU.query source reference; not a GPU observation',
        sourceFloat32: true,
        coordinateConvention: 'q is a normalized body-centered direction; +Y north, longitude 0 points +Z, longitude increases toward +X; radians are used internally',
        outputUnits: { height: 'body-radius fraction', temperature: 'kelvin', ocean: 'unitless mask', traceNoise: 'unitless source intermediates' },
        tolerances: { deterministicBytes: 'exact UTF-8 JSON', float32SourceReplay: 'exact for same JavaScript runtime and source bytes', cpuGpuParity: 'not measured by this fixture' },
    },
    seedBoundaries: { testedSeeds: [...new Set(bodyInputs.map(x => x.seed))], normalization: 'FieldCPU and resolve apply Math.fround(seed % 100000); 100000 maps to 0; -1 remains -1' },
    directionCount: directions.length,
    cases,
};
const output = JSON.stringify(fixture, null, 2) + '\n';
if (process.argv[2] === '--check') {
    const expectedPath = new URL('./surface-fixtures.v1.json', import.meta.url);
    assert.equal(output, readFileSync(expectedPath, 'utf8'), 'Surface fixtures are stale; regenerate with node reference/web/extract-surface-fixtures.mjs <path>');
} else {
    assert(process.argv[2], 'Usage: node reference/web/extract-surface-fixtures.mjs <output.json>');
    writeFileSync(process.argv[2], output);
}
