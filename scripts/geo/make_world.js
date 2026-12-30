// Genera src/IntExt.Core/Geo/world-dots.txt.gz e countries.txt dalla mappa Natural Earth 1:50m (pacchetto npm world-atlas, ISC;
// dati Natural Earth di pubblico dominio) e dai nomi italiani dei Paesi (i18n-iso-countries, MIT).
// Uso: npm i world-atlas@2 topojson-client@3 i18n-iso-countries && node make_world.js <cartella di uscita>
const topo = require('topojson-client');
const world = require('world-atlas/countries-50m.json');
const iso = require('i18n-iso-countries');
iso.registerLocale(require('i18n-iso-countries/langs/it.json'));
const zlib = require('zlib'), fs = require('fs'), path = require('path');
const out = process.argv[2] || '.';
// Ordine dei codici dei caratteri, lo stesso su ogni PC.
const byText = (a, b) => (a < b ? -1 : a > b ? 1 : 0);
const STEP = 0.5, LAT0 = 80, LAT1 = -58;
const fc = topo.feature(world, world.objects.countries);
const polys = [];
const extra = { Kosovo: 'XK', 'N. Cyprus': 'CY', Somaliland: 'SO' };
for (const f of fc.features) {
  const cc = f.id ? iso.numericToAlpha2(f.id) : extra[f.properties.name];
  if (!cc || !f.geometry) continue;
  const parts = f.geometry.type === 'Polygon' ? [f.geometry.coordinates] : f.geometry.coordinates;
  for (const p of parts) {
    let wrap = false;
    let b = bbox(p[0]);
    if (b[2] - b[0] > 180) { wrap = true; p.forEach(r => r.forEach(pt => { if (pt[0] < 0) pt[0] += 360; })); b = bbox(p[0]); }
    polys.push({ cc, p, b, wrap, area: Math.abs(area(p[0])) });
  }
}
function bbox(r) { let b = [1e9, 1e9, -1e9, -1e9]; for (const [x, y] of r) { b[0] = Math.min(b[0], x); b[1] = Math.min(b[1], y); b[2] = Math.max(b[2], x); b[3] = Math.max(b[3], y); } return b; }
function area(r) { let a = 0; for (let i = 0, j = r.length - 1; i < r.length; j = i++) a += (r[j][0] + r[i][0]) * (r[j][1] - r[i][1]); return a / 2; }
function inRing(x, y, r) { let c = false; for (let i = 0, j = r.length - 1; i < r.length; j = i++) { const [xi, yi] = r[i], [xj, yj] = r[j]; if (((yi > y) != (yj > y)) && (x < (xj - xi) * (y - yi) / (yj - yi) + xi)) c = !c; } return c; }
function find(lon, lat) {
  for (const q of polys) {
    const x = q.wrap && lon < 0 ? lon + 360 : lon;
    if (x < q.b[0] || x > q.b[2] || lat < q.b[1] || lat > q.b[3]) continue;
    if (inRing(x, lat, q.p[0]) && !q.p.slice(1).some(h => inRing(x, lat, h))) return q;
  }
  return null;
}
const rows = Math.round((LAT0 - LAT1) / STEP), cols = Math.round(360 / STEP);
const lines = [`step=${STEP};lat0=${LAT0};lon0=-180;rows=${rows};cols=${cols}`];
const sums = new Map(); // poligono -> somma lat/lon dei punti
let dots = 0;
for (let r = 0; r < rows; r++) {
  const lat = LAT0 - (r + 0.5) * STEP;
  const runs = [];
  let cur = null;
  for (let c = 0; c < cols; c++) {
    const lon = -180 + (c + 0.5) * STEP;
    const q = find(lon, lat);
    const cc = q ? q.cc : null;
    if (q) { dots++; const s = sums.get(q) || { n: 0, la: 0, lo: 0 }; s.n++; s.la += lat; s.lo += lon; sums.set(q, s); }
    if (cur && cur.cc === cc) cur.end = c;
    else { if (cur && cur.cc) runs.push(cur); cur = { cc, start: c, end: c }; }
  }
  if (cur && cur.cc) runs.push(cur);
  if (runs.length) lines.push(r + ':' + runs.map(x => `${x.start}-${x.end}${x.cc}`).join(','));
}
fs.writeFileSync(path.join(out, 'world-dots.txt.gz'), zlib.gzipSync(lines.join('\n') + '\n', { level: 9 }));
// Centro di ogni Paese: media dei punti del suo poligono più grande, o dei vertici se troppo piccolo per avere punti.
const best = new Map();
for (const q of polys) if (!best.has(q.cc) || q.area > best.get(q.cc).area) best.set(q.cc, q);
const NAMES = { US: 'Stati Uniti', GB: 'Regno Unito', KR: 'Corea del Sud', KP: 'Corea del Nord', RU: 'Russia', TW: 'Taiwan', VN: 'Vietnam', IR: 'Iran', SY: 'Siria', BO: 'Bolivia', VE: 'Venezuela', TZ: 'Tanzania', MD: 'Moldavia', LA: 'Laos', CD: 'Congo (RD)', CG: 'Congo' };
const nameOf = cc => NAMES[cc] || iso.getName(cc, 'it') || cc;
const cl = [];
for (const [cc, q] of [...best].sort((a, b) => byText(String(a), String(b)))) {
  const s = sums.get(q);
  let la, lo;
  if (s && s.n >= 3) { la = s.la / s.n; lo = s.lo / s.n; }
  else { const r = q.p[0]; la = r.reduce((a, p) => a + p[1], 0) / r.length; lo = r.reduce((a, p) => a + p[0], 0) / r.length; if (lo > 180) lo -= 360; }
  cl.push(`${cc};${nameOf(cc)};${la.toFixed(2)};${lo.toFixed(2)}`);
}
// Paesi senza forma sulla mappa 1:50m ma presenti nei database (centro approssimato).
const small = { SG: [1.35, 103.82], HK: [22.32, 114.17], MO: [22.2, 113.55], MT: [35.9, 14.45], MC: [43.73, 7.42], SM: [43.94, 12.46], VA: [41.9, 12.45], LI: [47.16, 9.55], AD: [42.51, 1.52], BH: [26.07, 50.55], GI: [36.14, -5.35], MV: [3.2, 73.22], GG: [49.45, -2.58], JE: [49.21, -2.13], IM: [54.24, -4.55] };
for (const [cc, [la, lo]] of Object.entries(small)) if (!best.has(cc)) cl.push(`${cc};${nameOf(cc)};${la};${lo}`);
// Nomi italiani anche dei codici senza centro (la tabella mostra il nome).
for (const cc of Object.keys(iso.getAlpha2Codes())) if (!best.has(cc) && !small[cc]) cl.push(`${cc};${nameOf(cc)};;`);
// Quinta colonna: nome inglese (britannico).
const EN = { HK: 'Hong Kong', MO: 'Macau', MM: 'Myanmar', PS: 'Palestine', CD: 'DR Congo', CG: 'Republic of the Congo', TR: 'Turkey', CI: 'Ivory Coast' };
const english = new Intl.DisplayNames('en-GB', { type: 'region' });
for (let i = 0; i < cl.length; i++) { const cc = cl[i].slice(0, 2); cl[i] += ';' + (EN[cc] || english.of(cc)).replace(' & ', ' and '); }
fs.writeFileSync(path.join(out, 'countries.txt'), cl.sort(byText).join('\n') + '\n');
console.log('punti', dots, 'righe', lines.length, 'paesi', cl.length);
