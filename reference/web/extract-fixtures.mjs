import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';

const source = new URL('./G4.5.2.html', import.meta.url);
const bytes = readFileSync(source);
const sha256 = createHash('sha256').update(bytes).digest('hex');
assert.equal(sha256, 'ae8f837ee89c06eb5f09980070871caf6ab182e2c63431caa0eedfb66c8e11ba');
const html = bytes.toString('utf8');

function section(start, end) {
    const from = html.indexOf(start);
    const to = html.indexOf(end, from + start.length);
    assert(from >= 0 && to > from, 'Missing source boundary');
    return html.slice(from, to);
}

const inputs = [
    { seed: 42, mass: 1, metal: 0, disk: 3, life: 3, population: 'manual' },
    ...[1, 14, 31, 42].map(seed => ({ seed, mass: 1, metal: 0, disk: 3, life: 3, population: 'auto' })),
];

const capture = `
inputsForFixtures.map(input => {
    const system = generate(input);
    const { stellar, multiple, planets, history, solid, gas, snow,
        initial, merged, ejected, lostSolid, lostGas } = system;
    const population = MinorBodies.build(system);
    return { input, stellar, multiple: multiple ?? null, planets, history: history ?? null,
        formation: { solid, gas, snow, initial, merged, ejected, lostSolid, lostGas },
        orbits: Orbital.build(system),
        minorBodies: { host: population.host, budget: population.budget,
            regions: population.regions.map(({ bins, ...region }) => ({
                ...region,
                samples: [...new Set([0, region.count + region.dwarf - 1])]
                    .map(index => MinorBodies.materialize(population, region.id, index)),
            })),
        },
    };
})`;

const generation = [
    section('let cfg=', 'function diverse('),
    section('const Orbital=(()=>{', 'const orbitalPanel='),
    section('const MinorBodies=(()=>{', 'const minorPanel='),
].join('\n');

function canonicalize(value) {
    if (typeof value === 'number' && !Number.isFinite(value)) {
        if (value !== Infinity) throw new Error('Unexpected nonfinite generation output');
        return 'Infinity';
    }
    if (Array.isArray(value)) return value.map(canonicalize);
    if (value && typeof value === 'object') {
        return Object.fromEntries(Object.keys(value).sort()
            .filter(key => value[key] !== undefined)
            .map(key => [key, canonicalize(value[key])]));
    }
    return value;
}

const cases = runInNewContext(generation + '\n' + capture, { inputsForFixtures: inputs },
    { filename: 'G4.5.2 generation', timeout: 5000 });

function compare(actual, expected, path, scale = 0) {
    const discrete = /\.(seed|count|dwarf|initial|merged|ejected|preserved|moved|rejected|subtype)$/.test(path)
        || (path.endsWith('.i') && !path.endsWith('.o.i'));
    if (typeof actual === 'number' && typeof expected === 'number' &&
        !discrete) {
        const tolerance = 1e-12 * Math.max(1, Math.abs(expected), scale);
        assert(Math.abs(actual - expected) <= tolerance, `${path}: ${actual} vs ${expected}`);
    } else if (actual && expected && typeof actual === 'object' && typeof expected === 'object') {
        assert.equal(Array.isArray(actual), Array.isArray(expected), path);
        assert.deepEqual(Object.keys(actual), Object.keys(expected), path);
        for (const key of Object.keys(actual)) {
            // A region residual subtracts two large masses. Scale by the budget.
            compare(actual[key], expected[key], `${path}.${key}`, key === 'residual' ? expected.mass : 0);
        }
    } else {
        assert.equal(actual, expected, path);
    }
}

// Optional probe appended to a temporary copy of the unmodified browser script.
if (process.argv[2] === '--browser-probe') {
    const probe = `<script>
const inputsForFixtures = ${JSON.stringify(inputs)};
${canonicalize.toString()}
document.body.dataset.parity = btoa(unescape(encodeURIComponent(JSON.stringify(canonicalize(${capture})))));
</script>`;
    writeFileSync(process.argv[3], html + probe);
} else if (process.argv[2] === '--disk-probes') {
    const original = section('function generateBirth(p){', ' let embryos=[];');
    const emptyReturn = 'return {stellar:star,p,solid:0,gas:0,snow,L,planets:[],zones:[]};';
    assert(original.includes(emptyReturn), 'Missing empty-disk return');
    // Throw a private sentinel to stop the outer generate() before stellar postprocessing.
    const instrumented = original.replace(emptyReturn,
        'throw { diskProbe, p, d, total, rawSolid:solid, rawGas:gas, solid:0, gas:0, snow, L, zones:[], next:r() };')
        + 'throw { diskProbe, p, d, total, rawSolid:solid, rawGas:gas, solid, gas, snow, L, scatter, zones, next:r() }; }\n';
    const probeCode = generation.replace(section('function generateBirth(p){', 'cfg.visual='), instrumented);
    const result = runInNewContext(probeCode + `
        const diskProbe = {};
        const cases = [...inputsForFixtures, {...inputsForFixtures[0], bounds:[36,40]}];
        ({
            catalog: { version:1, disk:cfg.disk, thermal:cfg.thermal,
                formation: Object.fromEntries(['zones','regionalScatter','systemScatter','iceBoost',
                    'snowTemperature','gasEfficiency'].map(key => [key,cfg.formation[key]])) },
            cases: cases.map(input => {
                try {
                    if (input.bounds) generateBirth(input);
                    else generate(input);
                    throw new Error('Missing disk capture');
                } catch (capture) {
                    if (capture.diskProbe !== diskProbe) throw capture;
                    const {p,d,total,rawSolid,rawGas,solid,gas,snow,L,scatter,zones,next} = capture;
                    return { input, synthetic: Boolean(input.bounds),
                        scattered: {mass:p.mass, metal:p.metal, disk:p.disk, life:p.life},
                        bounds: [d.innerAU,d.outerAU], total,rawSolid,rawGas,solid,gas,snow,L,
                        scatter:scatter ?? null, zones:zones.map((z,i)=>({...z,i})), next };
                }
            }),
        })
    `, { inputsForFixtures: inputs }, { timeout: 5000 });
    const write = (path, value) => writeFileSync(path, JSON.stringify(canonicalize(value), null, 2) + '\n');
    write(process.argv[3], result.catalog);
    write(process.argv[4], {schemaVersion: 1, sourceSha256: sha256, cases: result.cases});
} else if (process.argv[2] === '--stellar-probes') {
    const probes = runInNewContext(generation + `
        const input = seed => ({ seed, mass: 1, metal: 0, disk: 3, life: 3, population: 'auto' });
        const triple = { seed: 34, system: generate(input(34)) };
        if (triple.system.multiple?.stars.length !== 3) throw new Error('Expected a triple system');
        ({
            catalog: { version: 1, stellar: cfg.stellar, population: cfg.population,
                evolution: cfg.evolution, multiple: cfg.multiple,
                manualLuminosityExponent: cfg.thermal.luminosityExponent, manualAgeGyr: cfg.rotation.ageGyr },
            rng: [0, -1, 42, 4294967338].map(seed => {
                const next = rng(seed);
                return { seed, values: Array.from({length: 5}, () => next() * 4294967296) };
            }),
            triple: { seed: triple.seed, multiple: triple.system.multiple, stellar: triple.system.stellar, L: triple.system.L },
            syntheticEvolution: [[1, 1.06], [8, 2], [25, 2]].map(([mass, age]) => {
                const birth = {...companion(populationStar(input(42)), mass), age, lifetime: 1};
                return { birth, evolved: evolveStar(birth) };
            }),
        })
    `, {}, { timeout: 5000 });
    const {catalog, ...fixtures} = probes;
    const write = (path, value) => writeFileSync(path, JSON.stringify(canonicalize(value), null, 2) + '\n');
    write(process.argv[3], catalog);
    write(process.argv[4], { schemaVersion: 1, sourceSha256: sha256, ...fixtures });
} else if (process.argv[2] === '--compare-browser') {
    const match = readFileSync(process.argv[3], 'utf8').match(/\bdata-parity="([A-Za-z0-9+/=]+)"/);
    assert(match, 'Browser did not emit the parity probe');
    compare(canonicalize(cases), JSON.parse(Buffer.from(match[1], 'base64').toString('utf8')), 'cases');
    console.log(`Browser agrees for ${cases.length} cases`);
} else {
    const fixture = {
        schemaVersion: 1,
        source: { path: 'reference/web/G4.5.2.html', version: 'G4.5.2', sha256 },
        units: {
            stellar: 'solar mass, solar radius, solar luminosity, Gyr, K, metallicity in dex',
            formation: 'Earth masses, AU, disk percentage and Myr',
            planets: 'Earth masses, Earth radii, AU, K, rotation in hours and tilt in degrees',
            satellites: 'Earth masses and radii, orbit/ring limits in host radii, periods in hours',
            orbits: 'metres, radians, gravitational parameter in m^3/s^2, stellar masses in solar masses',
            minorBodies: 'region bounds in AU, mass in kg, density in kg/m^3, radii in metres',
        },
        cases,
    };
    const json = JSON.stringify(canonicalize(fixture), null, 2) + '\n';
    if (process.argv[2]) writeFileSync(process.argv[2], json);
    else process.stdout.write(json);
}
