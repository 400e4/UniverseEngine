import { createHash } from 'node:crypto';
import { readFileSync, writeFileSync } from 'node:fs';
import vm from 'node:vm';

const htmlPath = new URL('./G4.5.2.html', import.meta.url);
const html = readFileSync(htmlPath, 'utf8');
const start = html.indexOf('const Orbital=(()=>');
const marker = 'return {AU,DAY,state,build,evaluate,elements};})();';
const markerIndex = html.indexOf(marker, start);
if (start < 0 || markerIndex < 0) throw new Error('Archived Orbital module not found.');
const moduleText = html.slice(start, markerIndex + marker.length).replace('const Orbital=(()=>', 'globalThis.Orbital=(()=>');
const context = { Math };
vm.runInNewContext(moduleText, context, { timeout: 1000 });
const cases = [
  { name: 'circular-quarter-period', a: 149597870700, e: 0, mu: 1.32712440018e20,
    i: 0, Omega: 0, omega: 0, M0: 0, time: Math.PI / 2 * Math.sqrt(149597870700 ** 3 / 1.32712440018e20) },
  { name: 'inclined-elliptic-epoch', a: 8.2e10, e: .73, mu: 1.32712440018e20,
    i: .4, Omega: 2.1, omega: .8, M0: 1.3, time: 0 },
  { name: 'inclined-elliptic-negative-time', a: 8.2e10, e: .73, mu: 1.32712440018e20,
    i: .4, Omega: 2.1, omega: .8, M0: 1.3, time: -123456.75 },
];
for (const item of cases) {
  const state = context.Orbital.state({ a: item.a, e: item.e, mu: item.mu, i: item.i,
    Omega: item.Omega, omega: item.omega, M0: item.M0 }, item.time);
  item.r = state.r;
  item.v = state.v;
}
const nearParabolic = { name: 'near-parabolic-source-newton-limit', a: 1.1e11, e: .999999,
  mu: 1.32712440018e20, i: .2, Omega: 1.1, omega: .7, M0: 1e-7, time: -1e8 };
const nearState = context.Orbital.state({ a: nearParabolic.a, e: nearParabolic.e, mu: nearParabolic.mu,
  i: nearParabolic.i, Omega: nearParabolic.Omega, omega: nearParabolic.omega, M0: nearParabolic.M0 }, nearParabolic.time);
const [si, ci] = [Math.sin(nearParabolic.i), Math.cos(nearParabolic.i)];
const [so, co] = [Math.sin(nearParabolic.Omega), Math.cos(nearParabolic.Omega)];
const [sw, cw] = [Math.sin(nearParabolic.omega), Math.cos(nearParabolic.omega)];
const p = [co * cw - so * sw * ci, so * cw + co * sw * ci, sw * si];
const q = [-co * sw - so * cw * ci, -so * sw + co * cw * ci, cw * si];
const x = nearState.r.reduce((sum, value, i) => sum + value * p[i], 0);
const y = nearState.r.reduce((sum, value, i) => sum + value * q[i], 0);
const E = Math.atan2(y / (nearParabolic.a * Math.sqrt(1 - nearParabolic.e ** 2)), x / nearParabolic.a + nearParabolic.e);
const n = Math.sqrt(nearParabolic.mu / nearParabolic.a ** 3);
const period = 2 * Math.PI / n;
const mean = (nearParabolic.M0 + n * (nearParabolic.time % period)) % (2 * Math.PI);
nearParabolic.r = nearState.r;
nearParabolic.v = nearState.v;
nearParabolic.sourceKeplerResidual = Math.atan2(Math.sin(E - nearParabolic.e * Math.sin(E) - mean), Math.cos(E - nearParabolic.e * Math.sin(E) - mean));
writeFileSync(new URL('./orbital-probes.v1.json', import.meta.url), JSON.stringify({
  source: 'G4.5.2.html Orbital.state',
  htmlSha256: createHash('sha256').update(html).digest('hex'),
  epochConvention: 'source M0 at t=0; time in seconds',
  cases,
  knownSourceLimit: nearParabolic,
}, null, 2) + '\n');
