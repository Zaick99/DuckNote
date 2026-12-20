// La cronologia di Annulla della mappa, senza browser: i gesti uniti non fotografano la mappa,
// e una mappa grande non fa crescere la cronologia senza fine. Uso: node test/history.mjs
import { History } from '../src/map/store.js';

let failed = 0;
const check = (name, fn) => {
  try {
    fn();
    console.log(`ok   ${name}`);
  } catch (e) {
    failed++;
    console.log(`FAIL ${name}: ${e.message}`);
  }
};
const assert = (cond, msg) => { if (!cond) throw new Error(msg); };

check('i passi dello stesso gesto non fotografano la mappa', () => {
  const history = new History();
  let taken = 0;
  const take = () => { taken++; return 'x'.repeat(1000); };
  for (let i = 0; i < 50; i++) history.push(take, 'name');
  assert(taken === 1 && history.undo.length === 1, `foto: ${taken}, passi: ${history.undo.length}`);
  history.cut();
  history.push(take, 'name');
  assert(taken === 2 && history.undo.length === 2, `dopo un taglio: ${taken} foto`);
});

check('una mappa grande tiene meno passi, entro il limite, e l ultimo resta', () => {
  const history = new History(10_000);
  for (let i = 0; i < 100; i++) history.push(() => String(i).padEnd(3000, '.'));
  assert(history.size <= 10_000, `peso ${history.size}`);
  assert(history.undo.length === 3, `passi: ${history.undo.length}`);
  assert(history.undo.at(-1).startsWith('99'), 'l ultimo passo doveva restare');
  // una foto sola piu' grande del limite resta lo stesso: Annulla funziona sempre una volta
  const huge = new History(100);
  huge.push(() => 'y'.repeat(500));
  assert(huge.undo.length === 1, 'l unico passo doveva restare');
});

check('cento passi piccoli restano tutti', () => {
  const history = new History();
  for (let i = 0; i < 120; i++) history.push(() => `{"n":${i}}`);
  assert(history.undo.length === 100, `passi: ${history.undo.length}`);
});

console.log(failed ? `${failed} prove fallite` : 'tutte le prove della cronologia passate');
process.exit(failed ? 1 : 0);
