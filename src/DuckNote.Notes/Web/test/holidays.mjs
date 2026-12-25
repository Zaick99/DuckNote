// Le festivita' e la disposizione degli appuntamenti, senza browser: si impacchetta il codice della
// pagina e si confronta con date note. Uso: node test/holidays.mjs
import assert from 'node:assert/strict';
import { build } from 'esbuild';

const entry = `export * from './src/calendar/holidays.js'; export { layoutDay } from './src/calendar/week.js'; export { weekNumber } from './src/calendar/model.js';`;
const { outputFiles } = await build({
  stdin: { contents: entry, resolveDir: new URL('..', import.meta.url).pathname }, bundle: true, write: false, format: 'esm', define: { __WORDS__: '{}' },
});
const { easter, holidayOf, workDays, REGIONS, isRegion, layoutDay, weekNumber } = await import(`data:text/javascript;base64,${Buffer.from(outputFiles[0].contents).toString('base64')}`);

for (const day of ['2000-04-23', '2008-03-23', '2011-04-24', '2024-03-31', '2025-04-20', '2026-04-05', '2027-03-28', '2038-04-25']) {
  assert.equal(easter(Number(day.slice(0, 4))), day);
}

const days = (region, year) => {
  const out = [];
  for (let at = Date.UTC(year, 0, 1); new Date(at).getUTCFullYear() === year; at += 86400000) {
    const day = new Date(at).toISOString().slice(0, 10);
    if (holidayOf(region, day)) out.push(day.slice(5));
  }
  return out.join(' ');
};
assert.equal(days('IT', 2025), '01-01 01-06 04-20 04-21 04-25 05-01 06-02 08-15 11-01 12-08 12-25 12-26');
// San Francesco torna festa nazionale dal 2026
assert.equal(days('IT', 2026), '01-01 01-06 04-05 04-06 04-25 05-01 06-02 08-15 10-04 11-01 12-08 12-25 12-26');
assert.equal(days('FR', 2026), '01-01 04-06 05-01 05-08 05-14 05-25 07-14 08-15 11-01 11-11 12-25');
assert.equal(days('DE', 2026), '01-01 04-03 04-06 05-01 05-14 05-25 10-03 12-25 12-26');
assert.equal(days('AT', 2026), '01-01 01-06 04-06 05-01 05-14 05-25 06-04 08-15 10-26 11-01 12-08 12-25 12-26');
assert.equal(days('ES', 2026), '01-01 01-06 04-03 05-01 08-15 10-12 11-01 12-06 12-08 12-25');
// Inghilterra: Capodanno 2028 cade di sabato, Santo Stefano 2026 di sabato
assert.equal(days('GB', 2026), '01-01 04-03 04-06 05-04 05-25 08-31 12-25 12-28');
assert.equal(days('GB', 2028), '01-03 04-14 04-17 05-01 05-29 08-28 12-25 12-26');
assert.equal(days('US', 2026), '01-01 01-19 02-16 05-25 06-19 07-04 09-07 10-12 11-11 11-26 12-25');
assert.ok(REGIONS.every((one) => isRegion(one.id)));
assert.equal(holidayOf('', '2026-12-25'), '');
assert.equal(holidayOf('constructor', '2026-12-25'), '');

assert.equal(workDays('IT', '2026-12-21', '2027-01-06'), 10);
assert.equal(workDays('', '2026-12-21', '2027-01-06'), 13);
assert.deepEqual(['2027-01-03', '2027-01-04', '2026-12-31', '2024-12-30'].map(weekNumber), [53, 1, 53, 1]);

// tre alla stessa ora: un terzo ciascuna; chi resta solo a destra si allarga
const place = (...spans) => layoutDay(spans.map(([from, to], i) => ({ i, from, to }))).sort((a, b) => a.i - b.i).map(({ left, width }) => [left, width].map((n) => Math.round(n * 100)));
assert.deepEqual(place([0, 60], [0, 60], [0, 60]), [[0, 33], [33, 33], [67, 33]]);
assert.deepEqual(place([0, 60], [60, 120]), [[0, 100], [0, 100]]);
assert.deepEqual(place([0, 120], [0, 30], [30, 60]), [[0, 50], [50, 50], [50, 50]]);
assert.deepEqual(place([0, 60], [30, 90], [45, 60], [100, 130]), [[0, 33], [33, 33], [67, 33], [0, 100]]);
assert.deepEqual(place([0, 60], [0, 30], [0, 30], [30, 60]), [[0, 33], [33, 33], [67, 33], [33, 67]]);
console.log('festivita\' e settimana: tutto bene');
