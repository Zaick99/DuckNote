// Le prove del calendario, in Chromium: si usa come una persona (mouse e tastiera veri) e si
// guardano i cambiamenti che la pagina manda alla finestra. Oggi e' fisso: mercoledi' 14 aprile
// 2027. Uso: node test/calendar.mjs  (screenshot dei fallimenti in test/out/)
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
import { calendarHtml } from './page.mjs';

const require = createRequire(import.meta.url);
const { chromium } = require('playwright');

const out = new URL('./out/', import.meta.url).pathname;
mkdirSync(out, { recursive: true });

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1240, height: 800 } });
// le prove cliccano subito dopo aver aperto: la cascata dei giorni diventa istantanea
await page.emulateMedia({ reducedMotion: 'reduce' });
const errors = [];
page.on('pageerror', (e) => errors.push(e.message));
await page.setContent(calendarHtml());

let failed = 0;
async function check(name, fn) {
  try {
    await fn();
    console.log(`ok   ${name}`);
  } catch (e) {
    failed++;
    console.log(`FAIL ${name}: ${e.message}`);
    await page.screenshot({ path: `${out}calendario_${name.replace(/\W+/g, '_')}.png` });
  }
}
const assert = (cond, msg) => { if (!cond) throw new Error(msg); };
const TODAY = '2027-04-14';
const messages = () => page.evaluate(() => dc.outbox());
const ops = async () => (await messages()).filter((m) => m.t === 'op').map((m) => m.op);
const doc = async () => JSON.parse(await page.evaluate(() => dc.doc));
const load = async (data = null, options = {}) => {
  await page.evaluate(([d, o]) => dc.load(d, o), [data, { today: TODAY, ...options }]);
  await messages();
  await page.mouse.move(5, 5);
};
const cell = (day) => `.dc-cell[data-day="${day}"]`;
const pills = (day) => page.$$eval(`${cell(day)} .dc-pill .dc-pill-title`, (els) => els.map((e) => e.textContent));

const item = (fields) => ({ id: `e${Math.random().toString(16).slice(2, 12)}`, kind: 'event', title: 'Voce', date: TODAY, ...fields });

await check('pagina pronta: aprile 2027, oggi segnato, giorno vuoto', async () => {
  await load();
  assert((await page.textContent('.dc-title')) === 'Aprile 2027', await page.textContent('.dc-title'));
  assert((await page.$$('.dc-cell')).length === 42, 'celle');
  assert(await page.getAttribute(cell(TODAY), 'class').then((c) => c.includes('today') && c.includes('selected')), 'oggi');
  assert((await page.textContent('.dc-day-name')) === 'mercoledì', 'giorno nel pannello');
  assert(await page.isVisible('.dc-empty'), 'invito del giorno vuoto');
  // la griglia comincia di lunedi': il 29 marzo
  assert((await page.getAttribute('.dc-cell >> nth=0', 'data-day')) === '2027-03-29', 'primo giorno della griglia');
});

await check('Nuovo apre l editor e Aggiungi manda la voce con ora e promemoria', async () => {
  await load();
  await page.click('.dc-new');
  assert(await page.isVisible('.dc-editor'), 'editor');
  await page.keyboard.type('Riunione con il fornitore');
  await page.click('.dc-editor .dm-button.primary');
  const [op] = await ops();
  assert(op?.op === 'put', JSON.stringify(op));
  assert(op.item.title === 'Riunione con il fornitore' && op.item.date === TODAY && op.item.time === '09:00' && op.item.kind === 'event', JSON.stringify(op.item));
  assert(JSON.stringify(op.item.remind) === '[15]', JSON.stringify(op.item.remind));
  assert((await pills(TODAY)).includes('Riunione con il fornitore'), 'voce nella griglia');
  assert(await page.isVisible('.dc-row:has-text("Riunione con il fornitore")'), 'voce nel pannello');
});

await check('doppio clic su un giorno e Scadenza: tutto il giorno con i suoi promemoria', async () => {
  await load();
  await page.dblclick(cell('2027-04-20'));
  await page.click('.dc-kinds .dc-kind:has-text("Scadenza")');
  assert(await page.isChecked('.dc-editor .dc-switch'), 'tutto il giorno');
  await page.fill('.dc-editor .dm-field.big', 'Scade il dominio');
  await page.keyboard.press('Enter');
  const [op] = await ops();
  assert(op.item.date === '2027-04-20' && op.item.kind === 'deadline' && !op.item.time, JSON.stringify(op.item));
  assert(JSON.stringify(op.item.remind) === '[10080,1440]', JSON.stringify(op.item.remind));
  const cls = await page.getAttribute(`${cell('2027-04-20')} .dc-pill`, 'class');
  assert(cls.includes('allday'), cls);
});

await check('tipo da tastiera: una sola tappa di Tab, frecce e Fine aggiornano la bozza', async () => {
  await load();
  await page.click('.dc-new');
  await page.keyboard.press('Shift+Tab');
  const kind = () => page.evaluate(() => document.querySelector('.dc-kind:focus[aria-checked="true"]')?.textContent);
  assert(await kind() === 'Appuntamento', 'Tab non torna al tipo scelto');
  await page.keyboard.press('End');
  assert(await kind() === 'Appunto', 'Fine');
  await page.keyboard.press('ArrowLeft');
  assert(await kind() === 'Scadenza' && await page.isChecked('.dc-editor .dc-switch'), 'Scadenza per tutto il giorno');
  await page.keyboard.press('Home');
  assert(await kind() === 'Appuntamento' && !(await page.isChecked('.dc-editor .dc-switch')), 'Inizio');
  assert((await ops()).length === 0, 'la bozza non va salvata');
});

await check('un titolo vuoto non si salva', async () => {
  await load();
  await page.click('.dc-new');
  await page.click('.dc-editor .dm-button.primary');
  assert(await page.isVisible('.dc-problem'), 'messaggio');
  assert((await ops()).length === 0, 'non deve mandare niente');
  await page.keyboard.press('Escape');
  assert(!(await page.isVisible('.dc-editor')), 'Esc chiude');
});

await check('ogni settimana: le volte nel mese e la spunta di una volta', async () => {
  await load({ items: [item({ kind: 'todo', title: 'Backup', date: '2027-04-01', repeat: 'week', remind: [0] })] });
  for (const day of ['2027-04-01', '2027-04-08', '2027-04-15', '2027-04-22', '2027-04-29', '2027-05-06']) {
    assert((await pills(day)).includes('Backup'), `manca il ${day}`);
  }
  assert(!(await pills('2027-03-29')).includes('Backup'), 'prima del primo giorno');
  await page.click(cell('2027-04-08'));
  await page.click('.dc-view > .dc-list .dc-row:has-text("Backup") .dc-check');
  const [op] = await ops();
  assert(op.op === 'done' && op.date === '2027-04-08' && op.on === true, JSON.stringify(op));
  const cls = await page.getAttribute(`${cell('2027-04-08')} .dc-pill`, 'class');
  assert(cls.includes('done'), cls);
});

await check('la scheda di una cosa da fare la segna come fatta', async () => {
  const todo = item({ kind: 'todo', title: 'Toner stampante', date: '2027-04-12' });
  await load({ items: [todo] });
  await page.click(`${cell('2027-04-12')} .dc-pill`);
  assert((await page.textContent('.dc-detail .dc-facts')).includes('2 giorni fa'), 'in ritardo');
  await page.click('.dc-detail .dm-button:has-text("Fatto")');
  const [op] = await ops();
  assert(op.op === 'done' && op.id === todo.id && op.date === '2027-04-12' && op.on === true, JSON.stringify(op));
  assert(await page.isVisible('.dc-detail-title.done') && await page.isVisible('.dc-detail .dm-button:has-text("Da fare di nuovo")'), 'segnata');
});

await check('ogni mese il 31: il 30 aprile e di nuovo il 31 maggio', async () => {
  await load({ items: [item({ title: 'Fattura', date: '2027-01-31', repeat: 'month' })] });
  assert((await pills('2027-03-31')).includes('Fattura'), '31 marzo');
  assert((await pills('2027-04-30')).includes('Fattura'), '30 aprile');
  await page.keyboard.press('PageDown');
  assert((await page.textContent('.dc-title')) === 'Maggio 2027', 'mese dopo');
  assert((await pills('2027-05-31')).includes('Fattura'), '31 maggio');
});

await check('eliminare una volta sola e poi annullare', async () => {
  const weekly = item({ title: 'Stand-up', date: '2027-04-05', time: '09:15', repeat: 'week' });
  await load({ items: [weekly] });
  await page.click(`${cell('2027-04-19')} .dc-pill`);
  await page.click('.dc-detail .dc-edit');
  await page.click('.dc-editor .dm-button.danger');
  assert((await page.textContent('.dm-ask .dm-pop-title')) === 'Eliminare «Stand-up»?', 'conferma');
  await page.click('.dm-ask .dm-button:has-text("Solo il 19 apr")');
  let [op] = await ops();
  assert(op.op === 'skip' && op.id === weekly.id && op.date === '2027-04-19', JSON.stringify(op));
  assert(!(await pills('2027-04-19')).includes('Stand-up') && (await pills('2027-04-26')).includes('Stand-up'), 'solo quella volta');
  await page.click('.dc-toast .dm-link-button');
  [op] = await ops();
  assert(op.op === 'put' && (op.item.skip ?? []).length === 0, JSON.stringify(op));
  assert((await pills('2027-04-19')).includes('Stand-up'), 'tornata');
});

await check('un clic su una voce mostra la scheda, la matita la modifica', async () => {
  const meeting = item({
    title: 'Manutenzione UPS', date: '2027-04-05', time: '18:00', repeat: 'week', remind: [60], notes: 'portare le batterie\nchiave della sala server',
    link: { kind: 'host', host: '192.168.40.10', name: 'Server' },
  });
  await load({ items: [meeting] }, { hosts: [{ key: '192.168.40.10', ip: '192.168.40.10', name: 'Server', state: 'up' }] });
  await page.click(`${cell('2027-04-19')} .dc-pill`);
  assert(await page.isVisible('.dc-detail') && !(await page.isVisible('.dc-editor')), 'scheda, non modifica');
  assert((await page.textContent('.dc-detail-title')) === 'Manutenzione UPS', 'titolo');
  const facts = await page.textContent('.dc-detail .dc-facts');
  assert(facts.includes('lunedì 19 aprile 2027, alle 18:00') && facts.includes('Ogni settimana') && facts.includes('1 ora prima'), facts);
  assert((await page.textContent('.dc-notes')) === 'portare le batterie\nchiave della sala server', 'appunti');
  assert(await page.isVisible('.dc-detail-link .dm-dot.st-up'), 'stato dell host');
  await page.click('.dc-detail-link');
  const reveal = (await messages()).find((m) => m.t === 'reveal');
  assert(reveal?.host === '192.168.40.10', JSON.stringify(reveal));
  // dalla tastiera: E apre la modifica, Annulla torna alla scheda
  await page.keyboard.press('e');
  assert(await page.isVisible('.dc-editor') && (await page.inputValue('.dc-editor .dm-field.big')) === 'Manutenzione UPS', 'modifica');
  await page.click('.dc-editor .dm-button:has-text("Annulla")');
  assert(await page.isVisible('.dc-detail') && !(await page.isVisible('.dc-editor')), 'di nuovo la scheda');
  // la matita, una modifica, Salva: si torna alla scheda aggiornata
  await page.click('.dc-detail .dc-edit');
  await page.fill('.dc-editor .dm-field.big', 'Manutenzione UPS sala server');
  await page.click('.dc-editor .dm-button.primary');
  const [op] = await ops();
  assert(op?.op === 'put' && op.item.title === 'Manutenzione UPS sala server', JSON.stringify(op));
  assert((await page.textContent('.dc-detail-title')) === 'Manutenzione UPS sala server', 'scheda aggiornata');
  await page.keyboard.press('Escape');
  assert(await page.isVisible('.dc-day-head'), 'Esc torna al giorno');
});

await check('Elimina nella scheda chiede sempre conferma', async () => {
  const call = item({ title: 'Chiamata fornitore', time: '11:00' });
  await load({ items: [call] });
  await page.click(`${cell(TODAY)} .dc-pill`);
  await page.click('.dc-detail .dc-delete');
  assert(await page.isVisible('.dm-ask') && (await ops()).length === 0, 'prima la domanda');
  // Annulla: resta tutto com'era
  await page.click('.dm-ask .dm-button:has-text("Annulla")');
  assert((await ops()).length === 0 && (await pills(TODAY)).includes('Chiamata fornitore'), 'annullato');
  // Elimina: sparisce, e l'avviso permette di tornare indietro
  await page.click('.dc-detail .dc-delete');
  await page.click('.dm-ask .dm-button.danger:has-text("Elimina")');
  let [op] = await ops();
  assert(op?.op === 'remove' && op.id === call.id, JSON.stringify(op));
  assert((await pills(TODAY)).length === 0 && await page.isVisible('.dc-day-head'), 'eliminata');
  await page.click('.dc-toast .dm-link-button');
  [op] = await ops();
  assert(op?.op === 'put' && op.item.id === call.id, JSON.stringify(op));
});

await check('avviso lungo: resta nella finestra e si chiude senza annullare', async () => {
  const viewport = page.viewportSize();
  try {
    await page.setViewportSize({ width: 440, height: 600 });
    const entry = item({ title: 'X'.repeat(160) });
    await load({ items: [entry] });
    await page.click(`${cell(TODAY)} .dc-pill`);
    await page.click('.dc-detail .dc-delete');
    await page.click('.dm-ask .dm-button.danger');
    assert(await page.$eval('.dc-toast', (el) => {
      const rect = el.getBoundingClientRect();
      return rect.left >= 0 && rect.right <= innerWidth && el.scrollWidth <= el.clientWidth;
    }), 'testo o comandi fuori dalla finestra');
    await page.getByRole('button', { name: 'Chiudi avviso' }).click();
    assert(!(await page.isVisible('.dc-toast')), 'avviso ancora aperto');
    assert((await ops()).map((op) => op.op).join() === 'remove', 'chiudere non deve annullare');
  } finally {
    await page.setViewportSize(viewport);
  }
});

await check('trascinare una voce la sposta a un altro giorno', async () => {
  const call = item({ title: 'Chiamata', time: '11:00' });
  await load({ items: [call] });
  const from = await page.locator(`${cell(TODAY)} .dc-pill`).boundingBox();
  const to = await page.locator(cell('2027-04-16')).boundingBox();
  await page.mouse.move(from.x + 20, from.y + 8);
  await page.mouse.down();
  await page.mouse.move(to.x + 40, to.y + 40, { steps: 10 });
  await page.mouse.up();
  const [op] = await ops();
  assert(op?.op === 'put' && op.item.id === call.id && op.item.date === '2027-04-16', JSON.stringify(op));
  assert((await pills('2027-04-16')).includes('Chiamata') && !(await pills(TODAY)).includes('Chiamata'), 'spostata');
});

await check('i certificati delle analisi: scheda, rinnovato, ignora e impostazioni', async () => {
  await load({ items: [], certs: { known: [{ host: 'www.example.com', date: '2027-04-20', subject: 'CN=www.example.com', issuer: 'Example CA' }] } });
  const cls = await page.getAttribute(`${cell('2027-04-20')} .dc-pill`, 'class');
  assert(cls.includes('cert'), cls);
  await page.click(`${cell('2027-04-20')} .dc-pill`);
  assert((await page.textContent('.dc-cert-title')) === 'Certificato di www.example.com', 'titolo');
  assert((await page.textContent('.dc-facts')).includes('Example CA'), 'emittente');
  await page.click('.dc-view .dm-button:has-text("Rinnovato")');
  let [op] = await ops();
  assert(op.op === 'done' && op.id === 'cert:www.example.com' && op.on === true, JSON.stringify(op));
  await page.click('.dc-view .dm-button:has-text("Ignora questo host")');
  [op] = await ops();
  assert(op.op === 'ignore' && op.host === 'www.example.com' && op.on === true, JSON.stringify(op));
  assert((await pills('2027-04-20')).length === 0, 'sparito dalla griglia');
  await page.click('.dc-toolbar .dm-tool:has-text("Certificati")');
  await page.click('.dc-cert-settings .dm-link-button:has-text("Riprendi")');
  [op] = await ops();
  assert(op.op === 'ignore' && op.on === false, JSON.stringify(op));
  await page.click('.dc-cert-settings .dc-switch');
  [op] = await ops();
  assert(op.op === 'certs' && op.off === true, JSON.stringify(op));
  await page.keyboard.press('Escape');
});

await check('Collega: dalle frecce ai risultati e con Esc di nuovo al pulsante', async () => {
  await load(null, { hosts: [{ key: 'uno' }, { key: 'due' }] });
  await page.click('.dc-new');
  const button = page.getByRole('button', { name: /Collega a un host/ });
  await button.press('Enter');
  await page.keyboard.press('ArrowDown');
  assert(await page.isVisible('.dc-pick-row:focus:has-text("uno")'), 'prima voce');
  await page.keyboard.press('End');
  assert(await page.isVisible('.dc-pick-row:focus:has-text("due")'), 'ultima voce');
  await page.keyboard.press('Home');
  assert(await page.isVisible('.dc-pick-row:focus:has-text("uno")'), 'ritorno alla prima voce');
  await page.keyboard.press('Escape');
  assert(await button.evaluate((el) => el === document.activeElement), 'il fuoco è uscito dalla scheda');
  assert((await ops()).length === 0, 'nessun salvataggio');
});

await check('il legame con un host o un apparato della mappa', async () => {
  await load(null, {
    hosts: [{ key: '192.168.40.10', ip: '192.168.40.10', name: 'server.example.local', state: 'up' }, { key: 'nas01.example.local', ip: '192.168.40.20', name: 'nas01.example.local', state: 'down' }],
    devices: [{ map: 'm1', mapName: 'Ufficio', node: 'ncore', name: 'Switch core', host: '192.168.10.2', kind: 'switch' }],
  });
  await page.click('.dc-new');
  await page.keyboard.type('Aggiornare il firmware');
  await page.click('.dc-editor .dm-button:has-text("Collega")');
  assert((await page.$$('.dc-pick-row')).length === 3, 'host e apparati');
  await page.keyboard.type('switch');
  await page.keyboard.press('Enter');
  assert((await page.textContent('.dc-link-name')) === 'Switch core', 'legame scelto');
  await page.click('.dc-link-text');
  const reveal = (await messages()).find((m) => m.t === 'node');
  assert(reveal?.node === 'ncore' && reveal.map === 'm1', JSON.stringify(reveal));
  await page.click('.dc-editor .dm-button.primary');
  const [op] = await ops();
  assert(op.item.link?.kind === 'node' && op.item.link.node === 'ncore' && op.item.link.host === '192.168.10.2', JSON.stringify(op.item.link));
  assert((await page.textContent('.dc-row .dc-row-bit.link')).includes('Switch core'), 'legame nella riga');
});

await check('la ricerca trova le voci e Esc la chiude', async () => {
  await load({ items: [item({ title: 'Rinnovo licenze', date: '2027-06-02', notes: 'firewall perimetrale' }), item({ title: 'Pranzo' })] });
  await page.click('.dm-search');
  await page.keyboard.type('firewall');
  assert((await page.textContent('.dc-section-title')).includes('Ricerca'), 'pannello della ricerca');
  const rows = await page.$$eval('.dc-row .dc-row-title', (els) => els.map((e) => e.textContent));
  assert(rows.join(',') === 'Rinnovo licenze', rows.join(','));
  await page.click('.dc-row:has-text("Rinnovo licenze")');
  assert((await page.textContent('.dc-title')) === 'Giugno 2027' && await page.isVisible('.dc-detail'), 'aperta al suo giorno');
  await page.keyboard.press('Escape');
  await page.click('.dm-search');
  await page.keyboard.press('Escape');
  assert(await page.isVisible('.dc-day-head'), 'di nuovo il giorno');
});

await check('in ritardo e in arrivo nel pannello', async () => {
  await load({ items: [
    item({ kind: 'todo', title: 'Toner stampante', date: '2027-04-10' }),
    item({ kind: 'todo', title: 'Gia fatto', date: '2027-04-11', done: ['2027-04-11'] }),
    item({ title: 'Riunione passata', date: '2027-04-12', time: '10:00' }),
    item({ title: 'Dentista', date: '2027-04-18', time: '16:30' }),
  ] });
  const late = await page.$$eval('.dc-section-title.late + .dc-list .dc-row-title', (els) => els.map((e) => e.textContent));
  assert(late.join(',') === 'Toner stampante', late.join(','));
  const ahead = await page.$$eval('.dc-sections .dc-list:last-child .dc-row-title', (els) => els.map((e) => e.textContent));
  assert(ahead.join(',') === 'Dentista', ahead.join(','));
});

await check('tastiera: frecce, pagine, T e N', async () => {
  await load();
  await page.click(cell(TODAY));
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('ArrowDown');
  assert(await page.getAttribute(cell('2027-04-22'), 'class').then((c) => c.includes('selected')), 'selezione spostata');
  await page.keyboard.press('PageUp');
  assert((await page.textContent('.dc-title')) === 'Marzo 2027', 'mese prima');
  await page.keyboard.press('t');
  assert((await page.textContent('.dc-title')) === 'Aprile 2027' && await page.getAttribute(cell(TODAY), 'class').then((c) => c.includes('selected')), 'oggi');
  await page.keyboard.press('n');
  assert(await page.isVisible('.dc-editor'), 'nuova voce');
  await page.keyboard.press('Escape');
});

await check('accessibile: ogni giorno ha data intera e voci, il fuoco segue le frecce', async () => {
  await load({ v: 1, items: [item({ title: 'Riunione fornitore', time: '09:30' }), item({ title: 'Tecnico fibra' })] });
  const name = await page.getAttribute(cell(TODAY), 'aria-label');
  assert(name.startsWith('mercoledì 14 aprile 2027, oggi, 2 voci: '), name);
  assert(name.includes('09:30 Riunione fornitore') && name.includes('Tecnico fibra'), name);
  assert((await page.getAttribute(cell('2027-04-15'), 'aria-label')) === 'giovedì 15 aprile 2027, nessuna voce', 'giorno vuoto');
  // un solo giorno nell'ordine di tabulazione: quello scelto
  assert((await page.$$eval('.dc-cell[tabindex="0"]', (els) => els.map((e) => e.dataset.day))).join() === TODAY, 'tabindex');
  await page.focus(cell(TODAY));
  await page.keyboard.press('ArrowRight');
  assert(await page.evaluate(() => document.activeElement?.dataset?.day) === '2027-04-15', 'il fuoco segue la freccia');
  await page.keyboard.press('PageDown');
  assert(await page.evaluate(() => document.activeElement?.dataset?.day) === '2027-05-15', 'e il cambio di mese');
  await page.keyboard.press('PageUp');
});

await check('una voce aperta da fuori: compose con il legame', async () => {
  await load();
  await page.evaluate(() => dc.compose({ kind: 'deadline', title: 'Rinnovare il certificato di www.example.com', date: '2027-05-03', link: { kind: 'host', host: 'www.example.com' } }));
  assert((await page.inputValue('.dc-editor .dm-field.big')) === 'Rinnovare il certificato di www.example.com', 'titolo');
  assert((await page.inputValue('.dc-editor input[type="date"]')) === '2027-05-03', 'giorno');
  assert((await page.textContent('.dc-title')) === 'Maggio 2027', 'mese');
  assert((await page.textContent('.dc-link-name')) === 'www.example.com', 'legame');
  await page.keyboard.press('Escape');
});

await check('il calendario aggiornato dalla finestra chiude l editor di una voce sparita', async () => {
  const gone = item({ title: 'Da togliere' });
  await load({ items: [gone] });
  await page.click(`${cell(TODAY)} .dc-pill`);
  await page.click('.dc-detail .dc-edit');
  assert(await page.isVisible('.dc-editor'), 'editor aperto');
  await page.evaluate(() => dc.data({ items: [] }));
  assert(!(await page.isVisible('.dc-editor')) && (await pills(TODAY)).length === 0, 'editor chiuso');
});

await check('sola lettura: niente si modifica', async () => {
  await load({ items: [item({ title: 'Ferma' })] }, { readonly: true });
  assert(await page.isVisible('.dm-chip:has-text("Sola lettura")') && await page.isDisabled('.dc-new'), 'Nuovo spento');
  await page.click(`${cell(TODAY)} .dc-pill`);
  assert(await page.isVisible('.dc-detail') && !(await page.isVisible('.dc-detail .dc-edit')) && !(await page.isVisible('.dc-detail .dc-delete')), 'la scheda senza matita e senza Elimina');
  await page.keyboard.press('e');
  assert(!(await page.isVisible('.dc-editor')), 'niente modifica');
  await page.dblclick(cell('2027-04-21'));
  assert((await ops()).length === 0, 'niente cambiamenti');
});

await check('documenti rovinati non rompono il calendario', async () => {
  await load({ items: [{ id: 'X', date: 'ieri' }, null, 5, { title: 'ok', date: '2027-04-14', kind: 'boh', remind: [-1, 'a', 30] }], certs: 'no' });
  assert((await pills(TODAY)).join() === 'ok', 'una voce buona');
  const d = await doc();
  assert(d.items[0].kind === 'event' && JSON.stringify(d.items[0].remind) === '[30]', JSON.stringify(d.items[0]));
  await load('{ non e json');
});

await check('dc.clear dimentica tutto', async () => {
  await load({ items: [item({ title: 'Segreto' })] }, { hosts: [{ key: 'a', ip: '10.0.0.1', name: 'a', state: 'up' }] });
  await page.evaluate(() => dc.clear());
  assert((await page.$$('.dc-pill')).length === 0 && (await doc()).items.length === 0, 'resta qualcosa');
  assert((await page.evaluate(() => dc.state.hosts.length)) === 0, 'host');
});

await check('il calendario arriva in cascata, anche quando era nascosto', async () => {
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  try {
    await page.evaluate(() => dc.shown(false));
    await load();
    const rising = await page.$$eval('.dc-cell.dm-rise', (cells) => cells.map((cell) => cell.style.getPropertyValue('--delay')));
    assert(rising.length === 42 && rising[0] === '0ms' && rising[41] === `${5 * 10 + 6 * 4}ms`, JSON.stringify(rising.slice(0, 3)));
    // breve: l'ultima cella parte a 74 ms e dura 150, la colonna del giorno parte a 40 e dura 180
    const last = await page.$eval('.dc-week:last-child > .dc-cell:last-child', (cell) => cell.style.getPropertyValue('--rise-ms'));
    const side = await page.$eval('.dc-panel', (el) => [el.style.getPropertyValue('--delay'), el.style.getPropertyValue('--rise-ms')]);
    assert(last === '150ms' && 74 + 150 <= 230 && side.join() === '40ms,180ms', JSON.stringify({ last, side }));
    assert(await page.evaluate(() => document.querySelector('.dc-panel').classList.contains('dm-rise')), 'la colonna del giorno non entra');
    // finita la cascata non resta niente di animato (fino a 3 secondi, per le macchine lente)
    const deadline = Date.now() + 3000;
    while ((await page.$$('.dm-rise')).length > 0 && Date.now() < deadline) await page.waitForTimeout(50);
    assert((await page.$$('.dm-rise')).length === 0, 'la cascata resta');
    // nascosto dalla finestra: la cascata aspetta che torni
    await page.evaluate(() => dc.hidden());
    await load();
    assert((await page.$$('.dm-rise')).length === 0, 'la cascata e\' partita a pagina nascosta');
    // Leggi entrambe le classi nello stesso fotogramma, prima che termini la breve animazione.
    assert(await page.evaluate(() => {
      dc.shown(true);
      return document.querySelectorAll('.dc-cell.dm-rise').length === 42 && document.querySelector('.dc-app').classList.contains('dm-arrive');
    }), 'al ritorno niente entrata');
    await page.waitForTimeout(800);
  } finally {
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await page.evaluate(() => dc.shown(false));
  }
});

await check('una voce in modifica non si perde in silenzio: prima chiede, Annulla la tiene', async () => {
  const other = item({ title: 'Altra voce', date: '2027-04-16' });
  await load({ items: [other] });
  await page.click('.dc-new');
  await page.keyboard.type('Cambio del firewall');
  // da Rete arriva una voce nuova: la bozza scritta non sparisce
  await page.evaluate(() => dc.compose({ kind: 'todo', title: 'Da Rete' }));
  assert(await page.isVisible('.dm-ask'), 'doveva chiedere');
  assert((await page.evaluate(() => document.activeElement?.textContent)) === 'Annulla', 'il fuoco doveva stare su Annulla');
  await page.click('.dm-ask .dm-button:has-text("Annulla")');
  assert((await page.inputValue('.dc-editor .dm-field.big')) === 'Cambio del firewall', 'la bozza doveva restare');
  // anche aprire un'altra voce chiede; Scarta la lascia andare
  await page.click(`${cell('2027-04-16')} .dc-pill`);
  assert(await page.isVisible('.dm-ask'), 'doveva chiedere anche aprendo un altra voce');
  await page.click('.dm-ask .dm-button.danger');
  assert(await page.isVisible('.dc-detail'), 'doveva aprirsi la scheda dell altra voce');
  assert((await ops()).length === 0, 'niente doveva essere salvato');
  // senza modifiche si va dritti
  await page.click('.dc-detail .dc-edit');
  await page.evaluate(() => dc.compose({ kind: 'todo', title: 'Da Rete' }));
  assert(!(await page.isVisible('.dm-ask')), 'senza modifiche non doveva chiedere');
  assert((await page.inputValue('.dc-editor .dm-field.big')) === 'Da Rete', 'doveva esserci la voce nuova');
});

await check('la voce in modifica tolta altrove: si chiude e lo dice', async () => {
  const gone = item({ title: 'Router di sede' });
  await load({ items: [gone] });
  await page.click(`${cell(TODAY)} .dc-pill`);
  await page.click('.dc-detail .dc-edit');
  await page.evaluate(() => dc.data({ items: [] }));
  assert(!(await page.isVisible('.dc-editor')), 'editor chiuso');
  assert((await page.textContent('.dc-toast-text')).includes('«Router di sede» è stata eliminata altrove'), await page.textContent('.dc-toast-text'));
});

await check('griglia vera per i lettori di schermo: settimane in righe, voce apribile e spuntabile a parte', async () => {
  const todo = item({ kind: 'todo', title: 'Cambiare il toner' });
  await load({ items: [todo] });
  const grid = await page.evaluate(() => ({
    rows: [...document.querySelectorAll('[role="grid"] > [role="row"]')].map((row) => row.querySelectorAll(':scope > [role="gridcell"]').length),
    loose: document.querySelectorAll('[role="grid"] > [role="gridcell"]').length,
  }));
  assert(JSON.stringify(grid.rows) === JSON.stringify([7, 7, 7, 7, 7, 7]) && grid.loose === 0, JSON.stringify(grid));
  // la riga della voce: niente controlli uno dentro l'altro; aprire e spuntare da tastiera
  const nested = await page.$$eval('.dc-row', (rows) => rows.filter((row) => row.matches('button, [role="button"]') && row.querySelector('button')).length);
  assert(nested === 0, `controlli annidati: ${nested}`);
  await page.focus('.dc-row:has-text("Cambiare il toner") .dc-check');
  await page.keyboard.press('Space');
  const [op] = await ops();
  assert(op?.op === 'done' && op.on === true, JSON.stringify(op));
  await page.focus('.dc-row:has-text("Cambiare il toner") .dc-row-open');
  await page.keyboard.press('Enter');
  assert(await page.isVisible('.dc-detail'), 'Invio sul titolo apre la voce');
});

await check('Esporta: un file .ics, di serie riservato', async () => {
  await load({ items: [item({ title: 'Riunione' })] });
  await page.click('[aria-label="Esporta il calendario"]');
  assert(await page.isVisible('.dm-ask'), 'doveva chiedere come esportare');
  assert((await page.evaluate(() => document.activeElement?.textContent)) === 'Riservato', 'di serie il file riservato');
  await page.keyboard.press('Enter');
  const sent = (await messages()).filter((m) => m.t === 'export');
  assert(sent.length === 1 && sent[0].format === 'ics' && sent[0].details === false, JSON.stringify(sent));
  await page.click('[aria-label="Esporta il calendario"]');
  await page.click('.dm-ask .dm-button:has-text("Con titoli e appunti")');
  const again = (await messages()).filter((m) => m.t === 'export');
  assert(again.length === 1 && again[0].details === true, JSON.stringify(again));
});

await check('una voce apre il suo intervento: il foglio per id resta nella voce, anche dopo una modifica', async () => {
  const fresh = item({ kind: 'todo', title: 'Controllare il NAS', date: TODAY, link: { kind: 'node', map: 'm1', node: 'n1', name: 'NAS', host: '10.0.0.5' } });
  await load({ items: [fresh] });
  await page.click(`${cell(TODAY)} .dc-pill`);
  await page.click('.dc-detail .dm-button:has-text("Apri intervento")');
  const asked = (await messages()).filter((m) => m.t === 'intervention');
  assert(asked.length === 1 && asked[0].id === fresh.id && asked[0].date === TODAY, JSON.stringify(asked));

  // la finestra lega il foglio: la voce lo dice col nome di adesso, e il pulsante diventa il foglio
  const linked = { ...fresh, sheet: 'abc123def456' };
  await load({ items: [linked] }, { sheets: { abc123def456: 'NAS · 14/04/2027' } });
  await page.click(`${cell(TODAY)} .dc-pill`);
  assert((await page.textContent('.dc-detail .dc-facts')).includes('NAS · 14/04/2027'), 'il foglio nella scheda');
  assert(!(await page.isVisible('.dc-detail .dm-button:has-text("Apri intervento")')), 'il pulsante resta anche col foglio');
  await page.click('.dc-detail .dc-facts button:has-text("NAS · 14/04/2027")');
  const opened = (await messages()).filter((m) => m.t === 'intervention');
  assert(opened.length === 1 && opened[0].id === fresh.id, JSON.stringify(opened));

  // modificata e salvata, la voce tiene il suo foglio
  await page.click('.dc-detail .dc-edit');
  await page.fill('.dc-editor input[aria-label="Titolo"]', 'Controllare il NAS (rinviato)');
  await page.click('.dc-editor .dm-button.primary');
  const [put] = (await ops()).filter((op) => op.op === 'put');
  assert(put && put.item.sheet === 'abc123def456' && put.item.title === 'Controllare il NAS (rinviato)', JSON.stringify(put));
});

await check('un attivita nata da una riga apre il suo foglio sulla riga e resta tale dopo una modifica', async () => {
  const task = item({ kind: 'todo', title: 'Cambiare il toner', date: TODAY, sheet: 'fff000aaa111', row: true });
  await load({ items: [task] }, { sheets: { fff000aaa111: 'Stampanti' } });
  await page.click(`${cell(TODAY)} .dc-pill`);
  const facts = await page.textContent('.dc-detail .dc-facts');
  assert(facts.includes('Dal foglio') && facts.includes('Stampanti') && !facts.includes('Intervento'), facts);
  assert(!(await page.isVisible('.dc-detail .dm-button:has-text("Apri intervento")')), 'non e un intervento');
  await page.click('.dc-detail .dc-facts button:has-text("Stampanti")');
  const sent = (await messages()).filter((m) => m.t === 'row');
  assert(sent.length === 1 && sent[0].id === task.id, JSON.stringify(sent));
  await page.click('.dc-detail .dc-edit');
  await page.click('.dc-editor .dm-button.primary');
  const [put] = (await ops()).filter((op) => op.op === 'put');
  assert(!put || (put.item.row === true && put.item.sheet === 'fff000aaa111'), JSON.stringify(put));
});

await check('mese compatto: Oggi, data e appuntamenti leggibili anche in sola lettura', async () => {
  const viewport = page.viewportSize();
  try {
    for (const width of [860, 680, 560, 440, 360]) {
      await page.setViewportSize({ width, height: 620 });
      await load({ items: [{ id: 'evt123', title: 'Riunione', date: '2027-09-15', time: '10:30', kind: 'event' }] },
        { today: '2027-09-15', readonly: true });
      const ok = await page.evaluate(() => {
        const bar = document.querySelector('.dc-toolbar');
        const pill = document.querySelector('.dc-pill');
        return bar.scrollWidth <= bar.clientWidth && bar.innerText.includes('Oggi') && pill.scrollWidth <= pill.clientWidth + 1
          && document.querySelector('.dc-cell.selected').clientWidth >= 30;
      });
      assert(ok, `barra o voce tagliata a ${width} px`);
    }
  } finally {
    await page.setViewportSize(viewport);
  }
});

await check('mese basso: le voci e +N restano dentro la lista, anche al limite delle due righe', async () => {
  const viewport = page.viewportSize();
  try {
    for (const [width, height, lines] of [[560, 360, 1], [680, 360, 1], [680, 482, 2]]) {
      await page.setViewportSize({ width, height });
      await load({ items: [item({}), item({}), item({ date: '2027-04-16' }),
        ...Array.from({ length: 3 }, () => item({ date: '2027-04-15' }))] });
      // Attende il ricalcolo di Month.fitLines dopo il ridimensionamento.
      await page.waitForSelector(`${cell(TODAY)} ${lines === 1 ? '.dc-more' : '.dc-pill'}`, { state: 'attached' });
      const clipped = await page.$$eval('.dc-items > button', (buttons) => buttons.filter((button) => {
        const box = button.getBoundingClientRect();
        const list = button.parentElement.getBoundingClientRect();
        const day = button.closest('.dc-cell').getBoundingClientRect();
        return box.top < list.top || box.bottom > list.bottom || list.top < day.top || list.bottom > day.bottom;
      }).map((button) => button.textContent));
      assert(!clipped.length, `tagliate a ${width}×${height}: ${clipped.join(', ')}`);
    }
  } finally {
    await page.setViewportSize(viewport);
  }
});

await check('mese basso: Tab raggiunge tutte le settimane e la rotella torna alla prima', async () => {
  const viewport = page.viewportSize();
  try {
    await page.setViewportSize({ width: 560, height: 360 });
    const days = ['2027-05-01', '2027-05-03', '2027-05-10', '2027-05-17', '2027-05-24', '2027-05-31'];
    await load({ items: [...days.map((date) => item({ date })), item({ date: days.at(-1) })] }, { today: days[0] });
    await page.waitForSelector('.dc-more', { state: 'attached' });
    await page.focus(cell(days[0]));
    for (const day of days) {
      await page.keyboard.press('Tab');
      const reached = await page.evaluate(() => {
        const button = document.activeElement;
        const r = button.getBoundingClientRect();
        const hit = document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2);
        return button.matches('.dc-items > button') && button.contains(hit) && button.closest('.dc-cell').dataset.day;
      });
      assert(reached === day, `pulsante fuori vista il ${day}`);
    }
    // A parità di righe il controllo resta lo stesso: il ridimensionamento non deve
    // riportare la griglia al giorno selezionato nascondendo il +2 che ha il fuoco.
    await page.setViewportSize({ width: 520, height: 360 });
    const visible = await page.evaluate(async () => {
      await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
      const button = document.activeElement;
      const r = button.getBoundingClientRect();
      return button.matches('.dc-more') && button.closest('.dc-cell').dataset.day === '2027-05-31'
        && button.contains(document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2));
    });
    assert(visible, '+2 fuori vista dopo il ridimensionamento');
    await page.keyboard.press('Enter');
    assert(await page.textContent('.dc-day-num') === '31', 'Invio su +2');
    await page.hover('.dc-grid');
    assert(await page.$eval('.dc-grid', (grid) => grid.scrollTop > 0), 'la griglia non è scorsa');
    await page.mouse.wheel(0, -500);
    await page.waitForFunction(() => document.querySelector('.dc-grid').scrollTop === 0, null, { timeout: 2000 });
    await page.click(`${cell(days[0])} .dc-pill`);
    assert(await page.isVisible('.dc-detail'), 'clic sulla prima voce');
  } finally {
    await page.setViewportSize(viewport);
  }
});

await check('mese senza titoli: spunta solo sulle voci fatte, con e senza orario', async () => {
  const viewport = page.viewportSize();
  try {
    await page.setViewportSize({ width: 680, height: 800 });
    await load({ items: [item({ kind: 'todo', title: 'A' }), item({ kind: 'todo', title: 'B', done: [TODAY] }),
      item({ time: '10:00' }), item({ time: '11:00', done: [TODAY] })] });
    await page.waitForSelector('.dc-pill.done .dc-pill-dot');
    const marks = await page.$$eval('.dc-pill', (buttons) => buttons.map((button) => {
      const mark = getComputedStyle(button, '::after');
      return !button.querySelector('.dc-pill-title').getClientRects().length && mark.display !== 'none' && mark.content.includes('✓');
    }));
    assert(marks.join() === 'false,true,false,true', `spunte: ${marks}`);
  } finally {
    await page.setViewportSize(viewport);
  }
});

await check('Oggi non lascia la griglia del mese prima se la data è già visibile', async () => {
  await load(null, { today: '2027-04-01' });
  await page.keyboard.press('PageUp');
  assert(await page.isVisible(cell('2027-04-01')), 'manca il giorno di confine');
  await page.keyboard.press('t');
  assert((await page.textContent('.dc-title')) === 'Aprile 2027' &&
    await page.getAttribute('.dc-cell', 'data-day') === '2027-03-29', 'è rimasto marzo');
});

await check('il fuoco dalla finestra raggiunge la data ma rispetta la ricerca', async () => {
  await load();
  await page.evaluate(() => dc.focus());
  assert(await page.evaluate(() => document.activeElement.dataset.day) === TODAY, 'giorno senza fuoco');
  await page.focus('.dm-search');
  await page.evaluate(() => dc.focus());
  assert(await page.evaluate(() => document.activeElement.matches('.dm-search')), 'fuoco rubato');
});

await check('Invio e spazio sulle voci del mese aprono la scheda, anche in sola lettura', async () => {
  for (const key of ['Enter', 'Space']) {
    await load({ items: [{ id: 'key001', title: 'Riunione', date: TODAY, kind: 'event' }] }, { readonly: key === 'Space' });
    await page.focus('.dc-pill');
    await page.keyboard.press(key);
    assert(await page.isVisible('.dc-detail-title'), key);
  }
});

await check('la fine di una cella non interrompe la pagina, mostrata senza dissolvenza si ferma', async () => {
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  try {
    const states = await page.evaluate(() => {
      dc.hidden();
      dc.shown(true);
      const app = document.querySelector('.dc-app');
      document.querySelector('.dc-cell').dispatchEvent(new AnimationEvent('animationend', { bubbles: true, animationName: 'dm-rise' }));
      const active = app.classList.contains('dm-arrive');
      dc.shown(true);
      dc.shown(false);
      return [active, app.classList.contains('dm-arrive')];
    });
    assert(states.join() === 'true,false', states.join());
  } finally {
    await page.emulateMedia({ reducedMotion: 'reduce' });
  }
});

await check('mese basso: Oggi e il richiamo dalla finestra rendono visibile anche l’ultima settimana', async () => {
  const viewport = page.viewportSize();
  try {
    await page.setViewportSize({ width: 560, height: 360 });
    const visible = () => page.$eval('.dc-cell.selected', (el) => {
      const r = el.getBoundingClientRect();
      const g = el.closest('.dc-grid').getBoundingClientRect();
      return r.top >= g.top && r.bottom <= g.bottom;
    });
    await load(null, { today: '2027-05-31' });
    assert(await visible(), 'oggi fuori vista all’apertura');
    await page.$eval('.dc-grid', (grid) => { grid.scrollTop = 0; });
    await page.evaluate(() => dc.focus());
    assert(await visible(), 'fuoco fuori vista');
    await page.evaluate(() => dc.show('2027-05-01'));
    await page.click('button[title="Torna a oggi (T)"]');
    assert(await visible(), 'Oggi ha lasciato la griglia in alto');
  } finally {
    await page.setViewportSize(viewport);
  }
});

await check('feedback dei pulsanti: identico alla mappa e fermo con movimento ridotto', async () => {
  const button = page.locator('.dc-new');
  await load();
  try {
    for (const reducedMotion of ['no-preference', 'reduce']) {
      await page.emulateMedia({ reducedMotion });
      await button.hover();
      await page.mouse.down();
      if (reducedMotion === 'reduce') {
        assert(await button.evaluate((el) => !el.style.transform), 'riduci movimento non rispettato');
      } else {
        await page.waitForFunction(() => Number(document.querySelector('.dc-new').dataset.pressScale) < 1, null, { timeout: 1000 });
      }
      await page.mouse.move(2, 2);
      await page.mouse.up();
      await page.waitForFunction(() => !document.querySelector('.dc-new').style.transform, null, { timeout: 1500 });
    }
  } finally {
    await page.mouse.up();
    await page.emulateMedia({ reducedMotion: 'reduce' });
  }
});

await check('Riduci movimento ferma anche un rimbalzo o una pressione già in corso', async () => {
  const button = page.locator('.dc-new');
  await load();
  try {
    for (const phase of ['rilascio', 'pressione']) {
      await page.emulateMedia({ reducedMotion: 'no-preference' });
      await button.hover();
      await page.mouse.down();
      await page.waitForFunction(() => Number(document.querySelector('.dc-new').dataset.pressScale) < 1, null, { timeout: 1000 });
      if (phase === 'rilascio') {
        await page.mouse.move(2, 2);
        await page.mouse.up();
      }
      await page.emulateMedia({ reducedMotion: 'reduce' });
      const stopped = await button.evaluate(async (el) => {
        await new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve)));
        return el.dataset.pressScale === '1' && !el.style.transform;
      });
      assert(stopped, `movimento residuo durante la fase di ${phase}`);
      await page.mouse.move(2, 2);
      await page.mouse.up();
    }
  } finally {
    await page.mouse.move(2, 2);
    await page.mouse.up();
    await page.emulateMedia({ reducedMotion: 'reduce' });
  }
});

await check('pannello del giorno: più spazio al mese senza perdere le voci o una bozza', async () => {
  await load({ items: [item({ title: 'Rinnovo' })] });
  const toggle = page.locator('[aria-controls="dc-day"]');
  assert(await toggle.count() === 1, 'comando del pannello assente');
  const width = async () => (await page.locator('.dc-month').boundingBox()).width;
  const initial = await width();
  await toggle.press('Space');
  assert(await page.isHidden('.dc-panel') && await width() > initial, 'il mese non si allarga');
  assert(await toggle.getAttribute('aria-expanded') === 'false', 'stato non annunciato');
  await page.click(`${cell(TODAY)} .dc-pill`);
  assert(await page.isVisible('.dc-detail'), 'scheda nascosta');
  await page.keyboard.press('Escape');
  assert(await page.isHidden('.dc-panel'), 'preferenza dimenticata');
  await page.fill('.dm-search', 'Rinnovo');
  assert(await page.isVisible('.dc-row-title'), 'risultati nascosti');
  await page.press('.dm-search', 'Escape');
  await page.click('.dc-new');
  await page.keyboard.type('Bozza');
  assert(await toggle.isDisabled() && await page.isVisible('.dc-editor'), 'bozza nascondibile');
  await page.click('.dc-editor .dm-button.primary');
  assert((await ops()).some((op) => op.item?.title === 'Bozza'), 'bozza persa');
  assert(await page.isHidden('.dc-panel'), 'mese non ripristinato');
  await toggle.press('Enter');
  assert(await page.isVisible('.dc-day-head'), 'giorno non riaperto');
  await toggle.click();
  await load({ items: Array.from({ length: 10 }, () => item()) });
  assert(await page.isHidden('.dc-panel'), 'giorno aperto senza richiesta');
  await page.press(`${cell(TODAY)} .dc-more`, 'Enter');
  assert(await page.isVisible('.dc-day-head'), 'le altre voci restano nascoste');
});

await check('sezioni del giorno: contatori visibili, scelta mantenuta cambiando giorno', async () => {
  await load({ items: [item({ kind: 'todo', date: '2027-04-12' }), item({ date: '2027-04-16' })] });
  const late = page.locator('.dc-section-title.late');
  const list = page.locator('.dc-section-title.late + .dc-list');
  assert(await late.getAttribute('aria-expanded') === 'true', 'sezione non richiudibile');
  await late.press('Enter');
  await page.click(cell('2027-04-15'));
  assert(await list.isHidden() && await late.innerText().then((s) => s.includes('1')), 'conteggio o scelta persi');
  assert(await page.isVisible('.dc-sections .dc-list:not([hidden])'), 'anche le prossime voci sono scomparse');
  await late.press('Space');
  assert(await list.isVisible(), 'sezione non riaperta');
});

await check('il ridimensionamento del mese conserva il fuoco sulla voce o sul suo +N', async () => {
  const viewport = page.viewportSize();
  const day = '2027-04-15';
  const entry = page.locator(`${cell(day)} .dc-pill`).last();
  const more = page.locator(`${cell(day)} .dc-more`);
  try {
    await load({ items: [item({ date: day, title: 'Alfa' }), item({ date: day, title: 'Beta' })] });
    await entry.focus();
    const key = await entry.getAttribute('data-key');
    await page.setViewportSize({ width: 980, height: 640 });
    await page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))));
    assert(await page.evaluate(() => document.activeElement.dataset.key) === key, 'persa la voce attiva');
    await page.setViewportSize({ width: 980, height: 360 });
    await more.waitFor();
    assert(await more.evaluate((el) => el === document.activeElement), 'il +N non ha il fuoco');
    await page.keyboard.press('Enter');
    assert(await page.isVisible(`${cell(day)}.selected`), 'Invio non apre il giorno');
  } finally {
    await page.setViewportSize(viewport);
  }
});

assert(errors.length === 0, `errori nella pagina: ${errors.join(' | ')}`);
await browser.close();
if (failed) {
  console.log(`${failed} prove fallite`);
  process.exit(1);
}
console.log('tutte le prove del calendario passate');
