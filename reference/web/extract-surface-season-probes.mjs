import assert from 'node:assert/strict';
import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import { runInNewContext } from 'node:vm';

const htmlBytes=readFileSync(new URL('./G4.5.2.html',import.meta.url));
const html=htmlBytes.toString('utf8');
const htmlSha256=createHash('sha256').update(htmlBytes).digest('hex');
assert.equal(htmlSha256,'ae8f837ee89c06eb5f09980070871caf6ab182e2c63431caa0eedfb66c8e11ba');
function section(start,end){const a=html.indexOf(start),b=html.indexOf(end,a+start.length);assert(a>=0&&b>a,`Missing source boundary ${start}`);return html.slice(a,b);}
const source=[section('let cfg=','function diverse('),section('const FixedKernel=','const CelestialRenderer=')];
const fixture=JSON.parse(readFileSync(new URL('./surface-fixtures.v1.json',import.meta.url),'utf8'));
const points=['equator-origin','north-pole','fibonacci-3'];
const seasons=[.125,.25,.5,1];
const input=fixture.cases.map(row=>({body:row.body,visual:row.visual,points:row.samples.filter(s=>points.includes(s.point.id)).map(s=>s.point)}));
const lockStates=[false,true];
const cases=runInNewContext(`${source.join('\n')}\n${JSON.stringify(input)}.flatMap(row=>row.points.flatMap(point=>${JSON.stringify(seasons)}.flatMap(season=>${JSON.stringify(lockStates)}.map(climateLocked=>({bodyId:row.body.id,seed:row.body.seed,pointId:point.id,season,climateLocked,output:FieldCPU.query(point.q,row.body.seed,{...row.visual,climateLocked:climateLocked?1:0},season)})))))`,{}, {filename:'G4.5.2 seasonal surface probes',timeout:10000});
const output=JSON.stringify({schema:'universeengine.surface-season-probes.v1',provenance:{archive:'G4.5.2.html',htmlSha256,baseFixture:'surface-fixtures.v1.json',baseFixtureSha256:createHash('sha256').update(readFileSync(new URL('./surface-fixtures.v1.json',import.meta.url))).digest('hex'),authority:'CPU FieldCPU.query source reference',seasons},cases},null,2)+'\n';
if(process.argv[2]==='--check')assert.equal(output,readFileSync(new URL('./surface-season-probes.v1.json',import.meta.url),'utf8'),'Season probes are stale.');
else {assert(process.argv[2],'Usage: node extract-surface-season-probes.mjs <output.json>');writeFileSync(process.argv[2],output);}
