import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { runInNewContext } from 'node:vm';
import { fileURLToPath } from 'node:url';
import { dirname, resolve } from 'node:path';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '../..');
const bytes=readFileSync(resolve(root,'reference/web/G4.5.2.html'));
assert.equal(createHash('sha256').update(bytes).digest('hex'),'ae8f837ee89c06eb5f09980070871caf6ab182e2c63431caa0eedfb66c8e11ba');
const html=bytes.toString('utf8');
function section(start,end){const a=html.indexOf(start),b=html.indexOf(end,a+start.length);assert(a>=0&&b>a,`missing archive section ${start}`);return html.slice(a,b);}
const generation=[section('let cfg=','function diverse('),section('const Orbital=(()=>{','const orbitalPanel='),
    section('const MinorBodies=(()=>{','const minorPanel=')].join('\n');
const stability=section('const Stability=(()=>{','const stabilityPanel=');
function canonicalize(value){if(typeof value==='number'&&!Number.isFinite(value)){assert.equal(value,Infinity);return 'Infinity';}if(Array.isArray(value))return value.map(canonicalize);if(value&&typeof value==='object')return Object.fromEntries(Object.keys(value).sort().filter(k=>value[k]!==undefined).map(k=>[k,canonicalize(value[k])]));return value;}
const parsed=Object.fromEntries(process.argv.slice(2).map((x,i,a)=>x.startsWith('--')?[x.slice(2),a[i+1]]:null).filter(Boolean));
const count=Number(parsed.count??100),start=Number(parsed.start??0);
assert(Number.isInteger(count)&&count>=1,'count must be a positive integer');
const canonical=JSON.parse(readFileSync(resolve(root,'reference/web/generation-fixtures.v1.json'),'utf8')).cases.map(x=>x.input);
const inputs=[];
function add(input){if(!inputs.some(x=>JSON.stringify(x)===JSON.stringify(input)))inputs.push(input);}
for(let seed=start;seed<start+count;seed++)add({seed,mass:1,metal:0,disk:3,life:3,population:'auto'});
for(const input of canonical)add(input);
for(const seed of [-2147483648,-1,0,2147483647,2147483648,4294967295])
    add({seed,mass:1,metal:0,disk:3,life:3,population:'auto'});
// Include deterministic corner sweeps and retain the reported input with any anomaly.
for(const mass of [.08,1,60])for(const metal of [-2,0,.5])for(const disk of [0,3,10])for(const life of [.1,3,20])for(const population of ['manual','auto'])
    add({seed:31,mass,metal,disk,life,population});

const sourceCode=`${generation}\n${stability}\nconst cases=${JSON.stringify(inputs)}; cases.map(input=>{const s=generate(input),minor=MinorBodies.build(s); return {
 input,stellar:s.stellar,multiple:s.multiple??null,
 formation:{solid:s.solid,gas:s.gas,snow:s.snow,initial:s.initial,merged:s.merged,ejected:s.ejected,lostSolid:s.lostSolid,lostGas:s.lostGas},
 history:s.history??null,planets:s.planets,orbits:Orbital.build(s),
 minorBodies:{host:minor.host,m:minor.m,budget:minor.budget,regions:minor.regions.map(({bins,...r})=>({...r,samples:[...new Set([0,r.count+r.dwarf-1])].filter(i=>i>=0&&i<r.count+r.dwarf).map(i=>MinorBodies.materialize(minor,r.id,i))}))},
 stability:Stability.audit(s)
};});`;
const expected=canonicalize(runInNewContext(sourceCode,{}, {filename:'G4.5.2 end-to-end parity',timeout:120000}));
const nativeInput=JSON.stringify(inputs.map(x=>({seed:x.seed,automatic:x.population==='auto',mass:x.mass,metal:x.metal,disk:x.disk,life:x.life})));
const nativeRaw=execFileSync('dotnet',['tools/Universe.Validation/bin/Release/net10.0/Universe.Validation.dll','--snapshots'],
    {cwd:root,input:nativeInput,encoding:'utf8',maxBuffer:512*1024*1024});
const actual=JSON.parse(nativeRaw);
assert.equal(actual.length,expected.length);
let worst={error:0,path:null},compared=0,failures=[];
function compare(a,e,path,scale=0){
    if(e===null||e===undefined){if(a!==null&&a!==undefined)failures.push(`${path}: expected null/omitted, got ${JSON.stringify(a)}`);return;}
    if(typeof e==='number'){
        if(typeof a!=='number'||!Number.isFinite(a)){failures.push(`${path}: expected ${e}, got ${a}`);return;}
        if(Number.isInteger(e)&&/\.(i|ordinal|count|dwarf|initial|merged|ejected|seed|planets|moons|preserved|moved|rejected)$/.test(path)){if(a!==e)failures.push(`${path}: expected exact ${e}, got ${a}`);}
        else {const error=Math.abs(a-e)/Math.max(1,Math.abs(e),scale);compared++;if(error>worst.error)worst={error,path};if(error>1e-12)failures.push(`${path}: ${a} vs ${e} (scaled ${error})`);}
        return;
    }
    if(typeof e==='string'||typeof e==='boolean'){if(a!==e)failures.push(`${path}: ${JSON.stringify(a)} vs ${JSON.stringify(e)}`);return;}
    if(Array.isArray(e)){if(!Array.isArray(a)||a.length!==e.length){failures.push(`${path}: array length ${a?.length} vs ${e.length}`);return;}for(let i=0;i<e.length;i++)compare(a[i],e[i],`${path}[${i}]`);return;}
    if(!a||typeof a!=='object'){failures.push(`${path}: expected object`);return;}
    const keys=new Set([...Object.keys(a),...Object.keys(e)]);
    for(const key of keys)compare(a[key],e[key],path?`${path}.${key}`:key,key==='residual'&&typeof e.mass==='number'?e.mass:0);
}
for(let i=0;i<expected.length;i++)compare(actual[i],expected[i],`case[${i}]`);
const replayIndexes=[0,31,42,100,inputs.findIndex(x=>x.seed===-1),inputs.findIndex(x=>x.seed===2147483648),inputs.findIndex(x=>x.seed===4294967295),inputs.findIndex(x=>x.mass===60)];
const replayInputs=[...new Set(replayIndexes.filter(i=>i>=0))].map(i=>inputs[i]);
const replayCode=sourceCode.replace(JSON.stringify(inputs),JSON.stringify(replayInputs));
const replayExpected=canonicalize(runInNewContext(replayCode,{}, {filename:'G4.5.2 replay subset',timeout:30000}));
const replayRaw=execFileSync('dotnet',['tools/Universe.Validation/bin/Release/net10.0/Universe.Validation.dll','--snapshots'],
    {cwd:root,input:JSON.stringify(replayInputs.map(x=>({seed:x.seed,automatic:x.population==='auto',mass:x.mass,metal:x.metal,disk:x.disk,life:x.life}))),encoding:'utf8',maxBuffer:128*1024*1024});
const replayActual=JSON.parse(replayRaw);
const inputKey=x=>[x.seed,x.population,x.mass,x.metal,x.disk,x.life].join('|');
const sourceByInput=new Map(expected.map(x=>[inputKey(x.input),x]));
const nativeByInput=new Map(actual.map(x=>[inputKey(x.input),x]));
assert.equal(JSON.stringify(replayExpected),JSON.stringify(canonicalize(replayInputs.map(x=>sourceByInput.get(inputKey(x))))));
assert.equal(JSON.stringify(canonicalize(replayActual)),JSON.stringify(canonicalize(replayInputs.map(x=>nativeByInput.get(inputKey(x))))));
const coverage={binarySystems:expected.filter(x=>(x.multiple?.stars?.length??1)>1).length,
    tripleSystems:expected.filter(x=>(x.multiple?.stars?.length??0)===3).length,
    evolvedSystems:expected.filter(x=>x.history!==null).length,
    rings:expected.reduce((n,x)=>n+x.planets.filter(p=>p.satellites.ring!==null).length,0),
    moonSystems:expected.filter(x=>x.planets.some(p=>p.satellites.moons.length>0)).length,
    stabilityRejects:expected.filter(x=>!x.stability.pass).length,
    stabilityWarnings:expected.reduce((n,x)=>n+x.stability.issues.filter(i=>i.severity==='warning').length,0),
    stellarStages:Object.fromEntries([...new Set(expected.map(x=>x.stellar.stage??'manual'))].map(stage=>[stage,expected.filter(x=>(x.stellar.stage??'manual')===stage).length])),
    zeroPlanetSystems:expected.filter(x=>x.planets.length===0).length};
const summary={archive:'G4.5.2',inputCount:inputs.length,requestedAutoSeeds:count,sourceNumericComparisons:compared,
    worstScaledError:worst.error,worstField:worst.path,failures:failures.length,examples:failures.slice(0,30),
    deterministicReplayInputs:replayInputs.length,coverage,
    seed42Procedural:{sourceStars:expected.find(x=>x.input.seed===42&&x.input.population==='auto')?.multiple?.stars?.length??1,
        nativeStars:actual.find(x=>x.input.seed===42&&x.input.population==='auto')?.multiple?.stars?.length??1}};
console.log(JSON.stringify(summary,null,2));
if(failures.length)process.exitCode=1;
