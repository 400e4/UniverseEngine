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
const stabilitySource = section('const Stability=(()=>{', 'const stabilityPanel=');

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
if (process.argv[2] === '--stability-probes') {
    const code = `${generation}\n${stabilitySource}\n` + `
        const stabilityInputs = ${JSON.stringify(inputs)};
        stabilityInputs.map(input => { const s=generate(input); return {input, report:Stability.audit(s),
            empty:Stability.audit({...s,planets:[]}), single:Stability.audit({...s,planets:s.planets.slice(0,1)})}; });`;
    writeFileSync(process.argv[3], JSON.stringify({version:'G3.19.2', config:{planetHill:3.464101615,moonHill:4,preferredHill:8,moonFraction:.35,resonanceTolerance:.015}, cases:runInNewContext(code,{}, {filename:'G4.5.2 stability',timeout:10000})},null,2)+'\n');
} else if (process.argv[2] === '--browser-probe') {
    const probe = `<script>
const inputsForFixtures = ${JSON.stringify(inputs)};
${canonicalize.toString()}
document.body.dataset.parity = btoa(unescape(encodeURIComponent(JSON.stringify(canonicalize(${capture})))));
</script>`;
    writeFileSync(process.argv[3], html + probe);
} else if (process.argv[2] === '--formation-probes') {
    const original = section('function generateBirth(p){', ' let planets=stable.map');
    let instrumented = original;
    const replace = (anchor, replacement) => {
        assert(instrumented.includes(anchor), `Missing formation boundary: ${anchor}`);
        assert.equal(instrumented.indexOf(anchor), instrumented.lastIndexOf(anchor), anchor);
        instrumented = instrumented.replace(anchor, replacement);
    };
    const before = (anchor, probe) => replace(anchor, probe + anchor);
    replace('const r=rng(p.seed)', 'const r=formationProbe.trace(rng(p.seed))');
    replace('return {stellar:star,p,solid:0,gas:0,snow,L,planets:[],zones:[]};',
        'formationProbe.finish([],[],0,[],0,0,0,0);');
    before(' let embryos=[];', 'formationProbe.pools(zones);\n');
    before(' const initial=embryos.length;', "formationProbe.capture('Nucleation',0,embryos,zones,[]);\n");
    before(' const dt=p.life/f.steps;', "formationProbe.capture('Isolation',0,embryos,zones,[]);\n");
    const decay = 'z.g*=Math.exp(-f.gasDecay*dt/p.life);';
    replace(decay, 'formationProbe.decay(z,()=>{' + decay + '});');
    before('\n }\n embryos=embryos.filter', `
        if ([1,32,f.steps].includes(step+1))
            formationProbe.capture('Growth',step+1,embryos,zones,criticalEvents);`);
    before(' embryos=embryos.filter', 'formationProbe.belowMinimum(embryos,f.minCore);\n');
    before(' embryos.sort', "formationProbe.capture('Migration',0,embryos,zones,criticalEvents);\n");
    before('merged++;', "formationProbe.encounter('Merge',e,y,e);");
    before('e=loser===e?y:e;', "formationProbe.encounter('Ejection',e,y,loser===e?y:e,loser);");
    replace('e.env-=loss;lostGas+=loss;', 'e.env-=loss;lostGas+=loss;formationProbe.escape(e,loss);');
    instrumented += 'formationProbe.finish(stable,zones,initial,criticalEvents,merged,ejected,lostSolid,lostGas);}\n';
    const probeCode = generation.replace(section('function generateBirth(p){', 'cfg.visual='), instrumented);
    const result = runInNewContext(probeCode + `
        const zoneRows = zones => zones.map((z,i) => [i,z.a,z.w,z.ice,z.s,z.g]);
        const precursorRows = embryos => embryos.map(e => [
            e.i,e.a,e.formationAU,e.core,e.iceMass,e.env,e.birth,e.isolation ?? 0,e.criticalTime ?? null,e.target ?? 0,
        ]);
        let formationProbe;
        const cases = [
            ...inputsForFixtures,
            {...inputsForFixtures[0], bounds:[36,40]},
            {...inputsForFixtures[0], metal:.65, disk:12, life:5},
            {...inputsForFixtures[0], disk:0},
            {...inputsForFixtures[0], seed:4, disk:.1},
            {...inputsForFixtures[0], metal:.65, disk:12, life:5, bounds:[.9,1.01]},
        ];
        const keys = [
            'nucleationRate','nucleationMass','seedCoreFraction','iceCoreFraction','isolationScale','isolationScatter',
            'feedingZones','steps','growthTime','orbitalGrowthExponent','coreThreshold','coolingTime',
            'coolingExponent','envelopeRate','gasDecay','minCore','migrationChance','migrationMin','hillSpacing',
            'mergeChance','escapeStrength','escapeExponent',
        ];
        ({
            catalog: { version:1, formation:Object.fromEntries(keys.map(key => [key,cfg.formation[key]])) },
            cases: cases.map((input,index) => {
                let peek, initialSolid = 0, initialGas = 0, decayedGas = 0, filteredSolid = 0, filteredGas = 0;
                const checkpoints = [], encounters = [], escapes = [], done = {};
                const state = (embryos,zones,criticalEvents) => ({
                    precursors:precursorRows(embryos), zones:zoneRows(zones),
                    criticalEvents:criticalEvents.slice(), next:peek(),
                });
                formationProbe = {
                    // Return the peeked sample on the next real draw. No sample is skipped or replayed.
                    trace(next) {
                        let buffered;
                        peek = () => buffered ??= next();
                        return () => {
                            const value = peek();
                            buffered = undefined;
                            return value;
                        };
                    },
                    pools(zones) {
                        for (const z of zones) { initialSolid += z.s; initialGas += z.g; }
                    },
                    capture(phase,steps,embryos,zones,events) {
                        checkpoints.push({phase,steps,...state(embryos,zones,events)});
                    },
                    decay(zone,decay) {
                        const before = zone.g;
                        decay();
                        decayedGas += before - zone.g;
                    },
                    belowMinimum(embryos,minCore) {
                        for (const e of embryos) if (!(e.core >= minCore)) {
                            filteredSolid += e.core;
                            filteredGas += e.env;
                        }
                    },
                    encounter(kind,incoming,neighbor,survivor,loser) {
                        encounters.push([kind,incoming.i,neighbor.i,survivor.i,loser?.core ?? 0,loser?.env ?? 0]);
                    },
                    escape(e,loss) { escapes.push([e.i,loss]); },
                    finish(embryos,zones,initial,events,merged,ejected,lostSolid,lostGas) {
                        throw {done, ...state(embryos,zones,events), initial, merged, ejected, lostSolid,lostGas,
                            decayedGas, filteredSolid, filteredGas, initialSolid, initialGas, encounters, escapes};
                    },
                };
                try {
                    if (input.bounds) generateBirth(input);
                    else generate(input);
                    throw new Error('Missing end-of-formation capture');
                } catch (capture) {
                    if (capture.done !== done) throw capture;
                    const {done: sentinel, ...final} = capture;
                    return {input, synthetic:index >= inputsForFixtures.length, checkpoints, final};
                }
            }),
        })
    `, { inputsForFixtures: inputs }, { timeout: 5000 });
    const write = (path, value) => {
        const json = JSON.stringify(canonicalize(value), null, 2)
            .replace(/\[\n(?:[ \t]+(?:[-\d.e+]+|null|true|false),?\n)+[ \t]*\]/g,
                row => '[' + JSON.parse(row).map(value => JSON.stringify(value)).join(', ') + ']');
        writeFileSync(path, json + '\n');
    };
    write(process.argv[3], result.catalog);
    write(process.argv[4], {schemaVersion:1, sourceSha256:sha256, cases:result.cases});
} else if (process.argv[2] === '--secondary-probes') {
    const result = runInNewContext(generation + `
    const canonicalBins = inputsForFixtures.map(input => {
        const pop = MinorBodies.build(generate(input));
        return pop.regions.map(({id,bins}) => ({id,bins}));
    });
    const inputFor = seed => ({...inputsForFixtures[0], seed, population:'auto'});
    const planetProbes = [
        {name:'tidal lock', input:inputFor(0), ordinal:14},
        {name:'retrograde', input:inputFor(4), ordinal:18},
        {name:'white dwarf ring and moons', input:inputFor(31), ordinal:27},
        {name:'moved moon', input:inputFor(36), ordinal:19},
        {name:'rejected moon', input:inputFor(406), ordinal:2},
        {name:'wide fractional seed', input:{...inputsForFixtures[0],seed:4294967338.75}},
    ].map(({name,input,ordinal}) => {
        const original = generateBirth;
        let born;
        generateBirth = p => {
            const s = original(p);
            born = s.planets.map(({i,rotation,satellites}) => ({i,rotation,satellites}));
            return s;
        };
        const system = generate(input);
        generateBirth = original;
        const {i,rotation,satellites} = ordinal === undefined ? system.planets[0] : system.planets.find(p => p.i === ordinal);
        return {name,input,current:{i,rotation,satellites},birth:born.find(p => p.i === i)};
    });
    const emptyPopulations = [
        {name:'multiple evolution', input:inputFor(32)},
        {name:'neutron star', input:inputFor(111)},
        {name:'black hole', input:inputFor(5061)},
        {name:'clipped multiple', input:inputFor(152)},
        {name:'synthetic zero disk', input:{...inputsForFixtures[0],disk:0}},
        {name:'synthetic clipped manual', input:{...inputsForFixtures[0],bounds:[36,40]}},
    ].map(({name,input}) => ({name,input,population:MinorBodies.build(generate(input))}));
    const pop = MinorBodies.build(generate(inputsForFixtures[0]));
    const selected = pop.regions.flatMap(g => [7, 2**32+7, 2**37+7, g.count-1, g.count+g.dwarf-1]
        .filter((i,k,all) => all.indexOf(i) === k).map(index => ({index,region:g.id,body:MinorBodies.materialize(pop,g.id,index)})));
    // A single synthetic bin isolates indexed RNG and the inclusive last safe index.
    const synthetic = {seed:4294967338.75,host:'AB',m:2,regions:[{
        id:'outer',kind:'outer',a:2,b:10,count:Number.MAX_SAFE_INTEGER,dwarf:1,
        dm:1e20,density:1200,seed:-123456789,
        bins:[{start:0,count:Number.MAX_SAFE_INTEGER,unit:1e10,radius:Math.cbrt(3e10/(4*Math.PI*1200))}]
    }]};
    const highIndices = [0,2**32,2**52,Number.MAX_SAFE_INTEGER-1,Number.MAX_SAFE_INTEGER]
        .map(index => ({index,body:MinorBodies.materialize(synthetic,'outer',index)}));
    const catalog = {version:1,rotation:cfg.rotation,satellites:cfg.satellites,minorBodies:MinorBodies.config};
    ({catalog,canonicalBins,planetProbes,emptyPopulations,selected,highIndices,synthetic})
    `, {inputsForFixtures:inputs}, {filename:'G4.5.2 secondaries',timeout:5000});
    const {catalog, ...probes} = result;
    const write = (path, value) => writeFileSync(path, JSON.stringify(canonicalize(value), null, 2) + '\n');
    write(process.argv[3], catalog);
    write(process.argv[4], {schemaVersion:1, sourceSha256:sha256, ...probes});
} else if (process.argv[2] === '--planet-probes') {
    // Inject only the synthetic precursors. The archive still computes the projection.
    const projection = ' let planets=stable.map';
    const afterProjection = ' for(const planet of planets)planet.rotation=';
    assert(generation.includes(projection) && generation.includes(afterProjection));
    const probeCode = generation
        .replace(projection, ' if(p.probePrecursors)stable=p.probePrecursors;\n' + projection)
        .replace(afterProjection, ' if(p.probePrecursors)return {planets};\n' + afterProjection);
    const result = runInNewContext(probeCode + `
    const intrinsic = ({rotation, satellites, ...planet}) => planet;
    const archiveBirth = generateBirth;
    let birth;
    generateBirth = input => {
        const system = archiveBirth(input);
        birth = system.planets.map(intrinsic);
        return system;
    };
    const canonicalBirth = inputsForFixtures.map(input => {
        const system = generate(input);
        return {input, birth, L:system.L, formationSnow:system.formationSnow};
    });
    const auto = seed => ({...inputsForFixtures[0], seed, population:'auto'});
    const options = [
        {name:'evolved multiple', input:auto(32)},
        {name:'giant orbital expansion', input:auto(38)},
        {name:'neutron star destruction', input:auto(111)},
        {name:'black hole destruction', input:auto(5061)},
        {name:'clipped multiple', input:auto(152)},
        {name:'synthetic clipped manual', input:{...inputsForFixtures[0], bounds:[36,40]}},
        {name:'synthetic zero-mass disk', input:{...inputsForFixtures[0], disk:0}},
        {name:'synthetic remnant survival', input:auto(5061), evolution:{supernovaSurvival:true}},
        {name:'synthetic engulfment before blast', input:auto(111), evolution:{engulfFactor:10}},
        {name:'synthetic thermal override', input:auto(1), thermal:{earthTemperature:400}},
        {name:'synthetic manual luminosity override', input:{...inputsForFixtures[0], mass:1.2},
            thermal:{luminosityExponent:2}},
    ];
    const originalEvolution = cfg.evolution, originalThermal = cfg.thermal;
    const additional = options.map(option => {
        cfg.evolution = {...originalEvolution, ...option.evolution};
        cfg.thermal = {...originalThermal, ...option.thermal};
        const system = generate(option.input);
        return {...option, birth, planets:system.planets.map(intrinsic), stellar:system.stellar,
            history:system.history ?? null, snow:system.snow, formationSnow:system.formationSnow,
            L:system.L, zones:system.zones.length};
    });
    cfg.evolution = originalEvolution;
    const projectionInputs = [
        {name:'below sub-Neptune and ice thresholds', core:49.000001, env:.999999, iceMass:12.499999, kelvin:169.999999},
        {name:'inclusive sub-Neptune and ice thresholds', core:49, env:1, iceMass:12.5, kelvin:170},
        {name:'below giant mass threshold', core:24, env:25, iceMass:0, kelvin:400},
        {name:'below giant gas threshold', core:25.000001, env:24.999999, iceMass:0, kelvin:400},
        {name:'inclusive giant thresholds', core:25, env:25, iceMass:0, kelvin:400.000001},
    ];
    const projectionBoundaries = projectionInputs.map(({name,kelvin,core,env,iceMass}) => {
        cfg.thermal = {...originalThermal, earthTemperature:kelvin};
        const embryo = {i:3,a:1,formationAU:1.5,core,env,iceMass,birth:.25,isolation:core,target:0};
        return {name, kelvin, embryo, planet:generateBirth({...inputsForFixtures[0], disk:0,
            probePrecursors:[embryo]}).planets[0]};
    });
    ({catalog:{version:1, materials:cfg.materials, classification:cfg.classification},
        canonicalBirth, additional, projectionBoundaries})
    `, { inputsForFixtures: inputs }, { filename: 'G4.5.2 intrinsic planets', timeout: 5000 });
    const {catalog, ...probes} = result;
    const write = (path, value) => writeFileSync(path, JSON.stringify(canonicalize(value), null, 2) + '\n');
    write(process.argv[3], catalog);
    write(process.argv[4], {schemaVersion:1, sourceSha256:sha256, ...probes});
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
