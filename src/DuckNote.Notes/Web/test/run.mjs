// Le prove della mappa, in Chromium: si usa come una persona (mouse e tastiera veri) e si
// guarda il documento che ne esce. Uso: npm test  (screenshot dei fallimenti in test/out/)
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
import { pageHtml, leftItalian } from './page.mjs';

const require = createRequire(import.meta.url);
const { chromium } = require('playwright');

const out = new URL('./out/', import.meta.url).pathname;
mkdirSync(out, { recursive: true });

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1200, height: 780 } });
// le prove misurano e trascinano subito dopo aver aperto: le entrate animate diventano istantanee
// ("riduci movimento"); le prove delle animazioni le riaccendono
await page.emulateMedia({ reducedMotion: 'reduce' });
const errors = [];
page.on('pageerror', (e) => errors.push(e.message));
await page.setContent(pageHtml());

let failed = 0;
// ONLY=testo: solo le prove col testo nel nome (per provarne una mentre si lavora)
const only = process.env.ONLY ?? '';
// PART=1/3: una parte delle prove, a blocchi di dieci, per farle girare in piu' processi insieme
const [part, parts] = (process.env.PART ?? '1/1').split('/').map(Number);
let seen = 0;
async function check(name, fn) {
  if (Math.floor(seen++ / 10) % parts !== part - 1) return;
  if (only && !name.includes(only)) return;
  try {
    await fn();
    console.log(`ok   ${name}`);
  } catch (e) {
    failed++;
    console.log(`FAIL ${name}: ${e.message}`);
    await page.screenshot({ path: `${out}${name.replace(/\W+/g, '_')}.png` });
  }
}
const assert = (cond, msg) => { if (!cond) throw new Error(msg); };
// aspetta che fn() dia qualcosa, fino a ms: una macchina lenta non fa fallire una prova giusta
const until = async (fn, ms = 10000) => {
  const deadline = Date.now() + ms;
  let value = await fn();
  while (!value && Date.now() < deadline) {
    await page.waitForTimeout(50);
    value = await fn();
  }
  return value;
};
// i messaggi alla finestra, aspettando che ne arrivi almeno uno
const nextMessages = async (ms) => (await until(async () => { const got = await messages(); return got.length ? got : null; }, ms)) ?? [];
const map = () => page.evaluate(() => JSON.parse(dm.doc()).maps.find((m, i, all) => m.id === JSON.parse(dm.doc()).current) ?? null);
const messages = () => page.evaluate(() => dm.outbox());
// il disegno si rifa' al fotogramma dopo: prima di guardare lo schermo se ne aspetta uno
const frame = () => page.evaluate(() => new Promise((resolve) => requestAnimationFrame(() => requestAnimationFrame(resolve))));
const mod = process.platform === 'darwin' ? 'Meta' : 'Control';
const reset = async (doc = null, options = {}) => {
  await page.evaluate(([d, o]) => dm.load(d, o), [doc, { mode: 'edit', ...options }]);
  await page.evaluate(() => dm.outbox());
  await page.mouse.move(5, 5);
};
// come reset, ma la coda dei messaggi si svuota prima di caricare: le letture che la mappa chiede
// da sola appena aperta (gli apparati in «Automatico») restano tutte da guardare. Svuotarla dopo,
// come fa reset, le perde quando il loro timer scatta fra il caricamento e lo svuotamento.
const resetKeepingReads = async (doc = null, options = {}) => {
  await page.evaluate(() => dm.outbox());
  await page.evaluate(([d, o]) => dm.load(d, o), [doc, { mode: 'edit', ...options }]);
  await page.mouse.move(5, 5);
};
// la scheda di un apparato e' a linguette: prima di usare (o guardare) un suo campo si apre la
// linguetta che lo contiene, come farebbe una persona; se la linguetta non c'e' (niente da
// mostrare), il campo resta nascosto e le prove lo vedono nascosto
const reveal = async (selector) => {
  const handle = await page.$(selector).catch(() => null);
  if (!handle) return;
  await handle.evaluate((el) => {
    const panel = el.closest('.dm-tab-panel');
    if (!panel || !panel.hidden) return;
    const tab = document.querySelector(`.dm-inspector .dm-tab[data-tab="${panel.dataset.tab}"]`);
    if (tab && !tab.hidden) tab.click();
  }).catch(() => {});
  await handle.dispose();
};
for (const name of ['click', 'dblclick', 'fill', 'selectOption', 'hover', 'check', 'uncheck', 'type', 'press', 'focus', 'isVisible', 'isHidden', 'waitForSelector']) {
  const original = page[name].bind(page);
  page[name] = async (selector, ...rest) => {
    if (typeof selector === 'string') await reveal(selector);
    return original(selector, ...rest);
  };
}
const center = async (selector) => {
  await reveal(selector);
  // la scena ridisegna una scheda al fotogramma dopo che e' cambiata (stato, porte): misurata
  // proprio mentre la sostituisce non ha misura. Si aspetta quel fotogramma e si riprova
  let box = await page.locator(selector).first().boundingBox();
  if (!box) {
    await frame();
    box = await page.locator(selector).first().boundingBox();
  }
  assert(box, `${selector} non c'e'`);
  return { x: box.x + box.width / 2, y: box.y + box.height / 2 };
};
// il clic su un apparato va sul suo corpo, all'altezza dell'icona: a destra c'e' il pannello
// delle porte, e ogni presa e' un bersaglio suo (il riquadro della porta col mouse sopra)
const body = (id) => center(`[data-id="${id}"] .dm-node-tile`);
const clickNode = async (id, { modifiers = [] } = {}) => {
  const at = await body(id);
  for (const key of modifiers) await page.keyboard.down(key);
  await page.mouse.click(at.x, at.y);
  for (const key of modifiers) await page.keyboard.up(key);
};
const dblclickNode = async (id) => {
  const at = await body(id);
  await page.mouse.dblclick(at.x, at.y);
};
const drag = async (from, to, { steps = 12, shift = false } = {}) => {
  if (shift) await page.keyboard.down('Shift');
  await page.mouse.move(from.x, from.y);
  await page.mouse.down();
  await page.mouse.move(to.x, to.y, { steps });
  await page.mouse.up();
  if (shift) await page.keyboard.up('Shift');
};

// i due pulsanti della sezione Lettura: «Leggi l'apparato» ed «Esplora la rete»
const readButton = '.dm-inspector [data-read="now"]';
const exploreButton = '.dm-inspector [data-read="explore"]';
const exploreHere = async () => {
  await page.click(exploreButton);
};
// 'on', o 'off' col perche': 'off: in corso' (da qui) o 'off: già in corso altrove'
const exploreState = async () => page.$eval(exploreButton, (el) => (el.disabled ? `off: ${el.classList.contains('busy') ? 'in corso' : 'già in corso altrove'}` : 'on'));
const two = {
  v: 1,
  current: 'mtest',
  maps: [{
    id: 'mtest',
    name: 'Prova',
    nodes: [
      { id: 'nrouter', kind: 'router', name: 'Router', host: '10.0.0.1', x: 0, y: 0 },
      { id: 'nswitch', kind: 'switch', name: 'Switch', x: 0, y: 200, ports: 8 },
    ],
    links: [],
    zones: [],
    view: { x: 300, y: 120, k: 1 },
  }],
};

await check('pagina pronta e mappa vuota con l invito', async () => {
  await reset();
  assert(await page.isVisible('.dm-empty'), 'invito della mappa vuota non visibile');
  const m = await map();
  assert(m.nodes.length === 0 && m.name === 'Rete', JSON.stringify(m));
});

await check('clic su un apparato della libreria lo mette al centro e lo salva', async () => {
  await reset();
  await page.click('.dm-kinds .dm-kind-tile:has-text("Router")');
  await page.waitForTimeout(500);
  const m = await map();
  assert(m.nodes.length === 1 && m.nodes[0].kind === 'router' && m.nodes[0].name === 'Router', JSON.stringify(m.nodes));
  const sent = (await messages()).filter((x) => x.t === 'changed');
  assert(sent.length >= 1 && sent.at(-1).doc.maps[0].nodes.length === 1, 'la finestra non ha ricevuto la mappa cambiata');
  assert(!(await page.isVisible('.dm-empty')), 'invito ancora visibile');
});

await check('trascinare dalla libreria posa l apparato dove si lascia', async () => {
  await reset();
  const tile = await center('.dm-kinds .dm-kind-tile:has-text("Switch")');
  await drag(tile, { x: 700, y: 400 }, { steps: 15 });
  const m = await map();
  assert(m.nodes.length === 1 && m.nodes[0].kind === 'switch', JSON.stringify(m.nodes));
  const box = await page.locator(`[data-id="${m.nodes[0].id}"] .dm-node-card`).boundingBox();
  assert(Math.abs(box.x + box.width / 2 - 700) < 12 && Math.abs(box.y + box.height / 2 - 400) < 12, JSON.stringify(box));
});

await check('un cavo tirato dalla maniglia collega due apparati', async () => {
  await reset(two);
  const router = await center('[data-id="nrouter"] .dm-node-card');
  await page.mouse.move(router.x, router.y);
  const handle = await center('[data-id="nrouter"] .dm-handle[data-side="b"]');
  const target = await center('[data-id="nswitch"] .dm-node-card');
  await drag(handle, target, { steps: 10 });
  const m = await map();
  assert(m.links.length === 1 && m.links[0].a === 'nrouter' && m.links[0].b === 'nswitch', JSON.stringify(m.links));
  assert(await page.isVisible('.dm-inspector .dm-chips'), 'la scheda del cavo non si e\' aperta');
});

await check('lo strumento Zona disegna una zona alla volta, poi si spegne', async () => {
  await reset(two);
  const zoning = () => page.evaluate(() => document.querySelector('.dm-app').classList.contains('zoning'));
  await page.click('.dm-tool:has-text("Zona")');
  assert(await zoning(), 'lo strumento non si e\' acceso');
  const router = await body('nrouter');
  // si disegna anche partendo sopra un apparato
  await drag({ x: router.x - 40, y: router.y - 40 }, { x: router.x + 380, y: router.y + 300 }, { steps: 14 });
  let m = await map();
  assert(m.zones.length === 1 && m.zones[0].w >= 380 && m.zones[0].h >= 300, JSON.stringify(m.zones));
  assert(!(await zoning()), 'lo strumento e\' rimasto acceso');
  await page.keyboard.type('Ufficio');
  await page.keyboard.press('Enter');
  m = await map();
  assert(m.zones[0].name === 'Ufficio', m.zones[0].name);
  // un altro trascinamento sul vuoto non disegna: per un'altra zona si ripreme lo strumento
  await page.keyboard.press('Escape');
  await drag({ x: router.x - 60, y: router.y + 340 }, { x: router.x + 260, y: router.y + 480 });
  assert((await map()).zones.length === 1, 'una seconda zona senza ripremere lo strumento');
  await page.click('.dm-tool:has-text("Zona")');
  await drag({ x: router.x - 60, y: router.y + 340 }, { x: router.x + 260, y: router.y + 500 });
  assert((await map()).zones.length === 2, 'ripremuto lo strumento, la seconda zona non c\'e\'');
  await page.click('.dm-canvas', { position: { x: 40, y: 600 } });
  await page.keyboard.press('z');
  assert(await zoning(), 'Z non accende lo strumento');
  await page.keyboard.press('Escape');
  assert(!(await zoning()), 'Esc non spegne lo strumento');
});

// i lati da cui il cavo esce dai due apparati, letti dal disegno
const exits = (linkId) => page.evaluate((id) => {
  const d = document.querySelector(`.dm-link[data-id="${id}"] path`).getAttribute('d');
  const nums = d.match(/-?\d+(\.\d+)?/g).map(Number);
  const pts = [];
  for (let i = 0; i < nums.length; i += 2) pts.push({ x: nums[i], y: nums[i + 1] });
  const doc = JSON.parse(dm.doc());
  const m = doc.maps.find((x) => x.id === doc.current);
  const link = m.links.find((l) => l.id === id);
  const side = (p, nodeId) => {
    const node = m.nodes.find((n) => n.id === nodeId);
    const box = document.querySelector(`[data-id="${nodeId}"] .dm-node-card`).getBBox();
    const left = node.x + box.x;
    const top = node.y + box.y;
    return [['left', Math.abs(p.x - left)], ['right', Math.abs(p.x - left - box.width)], ['top', Math.abs(p.y - top)], ['bottom', Math.abs(p.y - top - box.height)]]
      .sort((a, b) => a[1] - b[1])[0][0];
  };
  return `${side(pts[0], link.a)}>${side(pts[pts.length - 1], link.b)}`;
}, linkId);

const three = {
  v: 1,
  current: 'mside',
  maps: [{
    id: 'mside',
    name: 'Lati',
    nodes: [
      { id: 'nsrva', kind: 'server', name: 'Server A', x: 0, y: 0 },
      { id: 'nsrvb', kind: 'server', name: 'Server B', x: 380, y: 60 },
      { id: 'npcc', kind: 'pc', name: 'PC C', x: 0, y: 420 },
    ],
    links: [{ id: 'lsrv', a: 'nsrva', b: 'nsrvb', kind: 'eth' }],
    zones: [],
    view: { x: 60, y: 120, k: 0.8 },
  }],
};

await check('tutta la mappa inquadrata resta inquadrata se la finestra cambia, accanto ai riquadri; spostata a mano resta dov era', async () => {
  const wide = { v: 1, current: 'mfit', maps: [{ id: 'mfit', name: 'Larga', nodes: [
    { id: 'nleft', kind: 'server', name: 'Sinistra', x: 0, y: 0 },
    { id: 'nright', kind: 'server', name: 'Destra', x: 1400, y: 500 },
  ], links: [], zones: [{ id: 'zuno', name: 'Uffici', cidr: '10.6.0.0/24', x: -60, y: -60, w: 700, h: 300 }] }] };
  const inside = async (what) => {
    await frame();
    const canvas = await page.locator('.dm-canvas').boundingBox();
    const panel = await page.evaluate(() => {
      const el = document.querySelector('.dm-overview');
      return el && !el.hidden && getComputedStyle(el).opacity !== '0' ? el.getBoundingClientRect().left : null;
    });
    const right = panel ?? canvas.x + canvas.width;
    for (const id of ['nleft', 'nright']) {
      const box = await page.locator(`[data-id="${id}"] .dm-node-card`).boundingBox();
      assert(box.x >= canvas.x && box.x + box.width <= right && box.y + box.height <= canvas.y + canvas.height, `${what}: ${id} esce (${JSON.stringify(box)}, fino a ${right})`);
    }
  };
  try {
    await reset(wide, { mode: 'view' });
    await inside('appena aperta');
    await page.setViewportSize({ width: 1000, height: 640 });
    await until(async () => { try { await inside('più stretta'); return true; } catch { return false; } }, 2000);
    await inside('più stretta');
    // spostata a mano: il ridimensionamento non la tocca più
    await page.mouse.move(420, 520);
    await page.mouse.down();
    await page.mouse.move(360, 470, { steps: 4 });
    await page.mouse.up();
    const before = await page.locator('[data-id="nleft"] .dm-node-card').boundingBox();
    await page.setViewportSize({ width: 1200, height: 780 });
    await page.waitForTimeout(120);
    const after = await page.locator('[data-id="nleft"] .dm-node-card').boundingBox();
    assert(Math.abs(before.x - after.x) < 1 && Math.abs(before.y - after.y) < 1, `si è mossa: ${JSON.stringify([before, after])}`);
  } finally {
    await page.setViewportSize({ width: 1200, height: 780 });
  }
});

await check('la scheda non copre l apparato scelto: la mappa si fa da parte e poi torna dov era', async () => {
  const doc = { v: 1, current: 'maside', maps: [{ id: 'maside', name: 'Di lato', nodes: [
    { id: 'nfar', kind: 'server', name: 'In fondo', x: 700, y: 60 },
    { id: 'nnear', kind: 'pc', name: 'Vicino', x: 60, y: 60 },
  ], links: [], zones: [], view: { x: 40, y: 80, k: 1 } }] };
  await reset(doc);
  await frame();
  const card = (id) => page.locator(`[data-id="${id}"] .dm-node-card`).boundingBox();
  const was = await card('nfar');
  await clickNode('nfar');
  await until(async () => Math.abs((await card('nfar')).x - was.x) > 4, 2000);
  await page.waitForTimeout(500);
  const panel = await page.locator('.dm-inspector').boundingBox();
  const now = await card('nfar');
  assert(now.x + now.width <= panel.x, `ancora sotto la scheda: ${JSON.stringify([now, panel])}`);
  await page.keyboard.press('Escape');
  await until(async () => Math.abs((await card('nfar')).x - was.x) < 1, 2000);
  assert(Math.abs((await card('nfar')).x - was.x) < 1, 'chiusa la scheda la mappa non è tornata dov\'era');
  // chi non è coperto non sposta niente
  await clickNode('nnear');
  await page.waitForTimeout(700);
  assert(Math.abs((await card('nfar')).x - was.x) < 1, 'la mappa si è spostata senza motivo');
});

await check('gli apparati nuovi si affiancano; un host lasciato su un apparato gli dà il suo indirizzo', async () => {
  await reset();
  for (let i = 0; i < 5; i++) await page.click('.dm-kind-tile:has-text("Server")');
  let nodes = (await map()).nodes;
  assert(nodes.length === 5, `${nodes.length} apparati`);
  const clash = nodes.some((p, i) => nodes.some((q, j) => i < j && Math.abs(p.x - q.x) < 200 && Math.abs(p.y - q.y) < 78));
  assert(!clash, JSON.stringify(nodes.map(({ x, y }) => [x, y])));

  const doc = { v: 1, current: 'mhost', maps: [{ id: 'mhost', name: 'Host', nodes: [
    { id: 'nfw', kind: 'firewall', name: 'Firewall', x: 60, y: 60 },
    { id: 'nsrv', kind: 'server', name: 'Server', host: '10.6.0.9', x: 60, y: 260 },
  ], links: [], zones: [], view: { x: 40, y: 60, k: 1 } }] };
  await reset(doc);
  await page.evaluate((list) => dm.hosts(list), [
    { key: '10.6.0.1', ip: '10.6.0.1', name: 'fw-uno', type: 'Firewall', mac: '00:11:22:aa:06:01', vendor: 'Esempio', state: 'up' },
    { key: '10.6.0.7', ip: '10.6.0.7', name: 'srv-sette', type: 'Server', mac: '00:11:22:aa:06:07', state: 'up' },
  ]);
  await drag(await center('.dm-host:has-text("fw-uno")'), await body('nfw'));
  let m = await map();
  const fw = m.nodes.find((n) => n.id === 'nfw');
  assert(m.nodes.length === 2 && fw.host === '10.6.0.1' && fw.mac === '00:11:22:aa:06:01' && fw.name === 'Firewall', JSON.stringify(m.nodes));
  await page.keyboard.press(`${mod}+z`);
  assert(!(await map()).nodes.find((n) => n.id === 'nfw').host, 'Annulla non toglie l\'indirizzo dato');
  // ha già un indirizzo: si chiede
  await drag(await center('.dm-host:has-text("srv-sette")'), await body('nsrv'));
  assert((await map()).nodes.find((n) => n.id === 'nsrv').host === '10.6.0.9', 'indirizzo cambiato senza chiedere');
  await page.click('.dm-menu button:has-text("Un apparato nuovo, qui accanto")');
  m = await map();
  const beside = m.nodes.find((n) => n.host === '10.6.0.7');
  assert(m.nodes.length === 3 && beside && Math.hypot(beside.x - 60, beside.y - 260) > 70, JSON.stringify(m.nodes));
});

await check('un capo libero esce dal lato rivolto all altro apparato e cambia lato se l apparato si sposta', async () => {
  await reset(three);
  await frame();
  assert(await exits('lsrv') === 'right>left', `di fianco: ${await exits('lsrv')}`);
  await page.evaluate(() => {
    const doc = JSON.parse(dm.doc());
    doc.maps[0].nodes.find((n) => n.id === 'nsrvb').x = 40;
    doc.maps[0].nodes.find((n) => n.id === 'nsrvb').y = 420;
    doc.maps[0].nodes.find((n) => n.id === 'npcc').x = 700;
    dm.load(doc);
  });
  await frame();
  assert(await exits('lsrv') === 'bottom>top', `sotto: ${await exits('lsrv')}`);
  // vicini fino a toccarsi: il cavo si vede lo stesso
  await page.evaluate(() => {
    const doc = JSON.parse(dm.doc());
    Object.assign(doc.maps[0].nodes.find((n) => n.id === 'nsrvb'), { x: 30, y: 30 });
    dm.load(doc);
  });
  await frame();
  assert(await page.isVisible('.dm-link[data-id="lsrv"] path'), 'il cavo sparisce con le schede vicine');
});

await check('un capo lasciato sul bordo di un apparato resta su quel lato, e i capi si trascinano come su draw.io', async () => {
  await reset({ ...three, maps: [{ ...three.maps[0], links: [] }] });
  await frame();
  const a = await body('nsrva');
  await page.mouse.move(a.x, a.y);
  const handle = await center('[data-id="nsrva"] .dm-handle[data-side="r"]');
  const cardB = await page.locator('[data-id="nsrvb"] .dm-node-card').boundingBox();
  // lasciato sul bordo destro di B: entra da destra, e ci resta
  await drag(handle, { x: cardB.x + cardB.width - 5, y: cardB.y + cardB.height / 2 }, { steps: 14 });
  let m = await map();
  assert(m.links.length === 1 && m.links[0].sb === 'right' && !m.links[0].sa, JSON.stringify(m.links));
  const id = m.links[0].id;
  await frame();
  assert((await exits(id)).endsWith('>right'), await exits(id));
  // il cavo e' scelto: il capo b si porta sul bordo sinistro di B, poi nel mezzo (torna libero)
  let end = await center(`.dm-end[data-part="b"]`);
  assert(await page.isVisible('.dm-end.fixed[data-part="b"]'), 'il capo fissato non si vede pieno');
  await drag(end, { x: cardB.x + 4, y: cardB.y + cardB.height / 2 }, { steps: 14 });
  m = await map();
  assert(m.links[0].sb === 'left' && m.links[0].b === 'nsrvb', JSON.stringify(m.links[0]));
  await frame();
  end = await center(`.dm-end[data-part="b"]`);
  await drag(end, { x: cardB.x + cardB.width / 2, y: cardB.y + cardB.height / 2 }, { steps: 14 });
  m = await map();
  assert(m.links[0].sb === '' && m.links[0].b === 'nsrvb', JSON.stringify(m.links[0]));
  // su un altro apparato: il cavo ci va
  await frame();
  end = await center(`.dm-end[data-part="b"]`);
  await drag(end, await body('npcc'), { steps: 14 });
  m = await map();
  assert(m.links[0].b === 'npcc' && m.links[0].a === 'nsrva', JSON.stringify(m.links[0]));
  // lasciato nel vuoto resta dov'era
  await frame();
  end = await center(`.dm-end[data-part="a"]`);
  await drag(end, { x: 1100, y: 700 }, { steps: 10 });
  assert((await map()).links[0].a === 'nsrva', 'un capo lasciato nel vuoto si e\' staccato');
});

await check('spostando un riquadro i cavi passano da soli sul lato giusto, si scambiano di posto e tornano indietro', async () => {
  const pair = {
    v: 1,
    current: 'mswap',
    maps: [{
      id: 'mswap',
      name: 'Scambio',
      nodes: [
        { id: 'nsw', kind: 'switch', name: 'Switch', ports: 8, x: 420, y: 200 },
        { id: 'nsrv', kind: 'server', name: 'Server', x: 592, y: 480 },
        { id: 'nnas', kind: 'nas', name: 'NAS', x: 1040, y: 480 },
      ],
      links: [
        // le porte in disordine: il primo cavo va alla 5, il secondo alla 2
        { id: 'lfive', a: 'nsw', b: 'nsrv', kind: 'eth', pa: '5' },
        { id: 'ltwo', a: 'nsw', b: 'nsrv', kind: 'eth', pa: '2' },
        // fissato a mano: entra nel NAS da sinistra, dove adesso sta il server
        { id: 'lhand', a: 'nsrv', b: 'nnas', kind: 'eth', sa: 'right', sb: 'left', points: [{ x: 960, y: 560 }, { x: 960, y: 540 }] },
      ],
      zones: [],
      view: { x: 20, y: 20, k: 0.8 },
    }],
  };
  await reset(pair);
  await frame();
  const ends = (id) => page.evaluate((one) => {
    const entry = dm.scene.layout.entries.find((e) => e.link.id === one);
    return { points: entry.points.map((p) => ({ x: p.x, y: p.y })), a: entry.route.ends.a.side, b: entry.route.ends.b.side };
  }, id);
  const last = (one) => one.points[one.points.length - 1];

  // sotto lo switch: dritti dalle loro porte, la 2 a sinistra della 5
  let five = await ends('lfive');
  let two = await ends('ltwo');
  assert(five.a === 'bottom' && five.b === 'top' && last(two).x < last(five).x, `sul server i cavi si incrociano: ${JSON.stringify([two, five])}`);
  assert(five.points.length === 2 && two.points.length === 2, `sotto la porta il cavo non esce dritto: ${JSON.stringify([two, five])}`);

  // il NAS portato dall'altra parte del server: il lato e il percorso fissati a mano si sciolgono
  const nas = await body('nnas');
  await page.mouse.move(nas.x, nas.y);
  await page.mouse.down();
  await page.mouse.move(nas.x - 900 * 0.8, nas.y, { steps: 18 });
  await frame();
  let hand = (await map()).links.find((l) => l.id === 'lhand');
  assert(hand.sa === '' && hand.sb === '' && hand.points.length === 0, `il cavo resta fissato al lato di prima: ${JSON.stringify(hand)}`);
  assert(await exits('lhand') === 'left>right', `il NAS e' a sinistra: ${await exits('lhand')}`);
  // riportato dov'era senza lasciarlo: tornano il lato e il percorso scelti
  await page.mouse.move(nas.x, nas.y, { steps: 18 });
  await frame();
  hand = (await map()).links.find((l) => l.id === 'lhand');
  assert(hand.sa === 'right' && hand.sb === 'left' && hand.points.length === 2, `riportato indietro: ${JSON.stringify(hand)}`);
  await page.mouse.move(nas.x - 900 * 0.8, nas.y, { steps: 18 });
  await page.mouse.up();
  await frame();
  assert(await exits('lhand') === 'left>right', `lasciato a sinistra: ${await exits('lhand')}`);
  // un Annulla solo rimette l'apparato, il lato e il percorso
  await page.keyboard.press(`${mod}+z`);
  await frame();
  const back = await map();
  hand = back.links.find((l) => l.id === 'lhand');
  assert(back.nodes.find((n) => n.id === 'nnas').x === 1040 && hand.sa === 'right' && hand.points.length === 2, `Annulla: ${JSON.stringify(hand)}`);

  // il server a destra dello switch e poi a sinistra: i due cavi si scambiano di posto
  const crossing = () => page.evaluate(() => {
    const [p, q] = ['lfive', 'ltwo'].map((id) => dm.scene.layout.entries.find((e) => e.link.id === id).points);
    let n = 0;
    for (let i = 1; i < p.length; i++) {
      for (let j = 1; j < q.length; j++) {
        const flat = Math.abs(p[i].y - p[i - 1].y) < 0.5;
        if (flat === Math.abs(q[j].y - q[j - 1].y) < 0.5) continue;
        const [h, v] = flat ? [[p[i - 1], p[i]], [q[j - 1], q[j]]] : [[q[j - 1], q[j]], [p[i - 1], p[i]]];
        if (v[0].x > Math.min(h[0].x, h[1].x) + 0.5 && v[0].x < Math.max(h[0].x, h[1].x) - 0.5
          && h[0].y > Math.min(v[0].y, v[1].y) + 0.5 && h[0].y < Math.max(v[0].y, v[1].y) - 0.5) n++;
      }
    }
    return n;
  });
  const order = {};
  for (const [name, x] of [['destra', 1080], ['sinistra', 0]]) {
    await page.evaluate((to) => { dm.store.begin(); dm.store.moveTo(new Map([['nsrv', { x: to, y: 360 }], ['nnas', { x: 480, y: 760 }]])); dm.store.cut(); }, x);
    await frame();
    five = await ends('lfive');
    two = await ends('ltwo');
    assert(five.b === (name === 'destra' ? 'left' : 'right') && two.b === five.b, `a ${name}: entrano da ${five.b} e ${two.b}`);
    assert(await crossing() === 0, `a ${name} i cavi si incrociano: ${JSON.stringify([two, five])}`);
    order[name] = Math.sign(last(five).y - last(two).y);
  }
  assert(order.destra === -order.sinistra && order.destra !== 0, `i cavi non si scambiano di posto: ${JSON.stringify(order)}`);

  // con le frecce lo stesso: un passo che non cambia lato non tocca quello scelto a mano
  await reset(pair);
  await frame();
  await page.evaluate(() => { dm.store.select(['nnas']); dm.store.nudge(8, 0); });
  assert((await map()).links.find((l) => l.id === 'lhand').sb === 'left', 'un passo con le frecce ha sciolto il lato');
});

await check('cambiando lato il cavo passa dalla strada di prima alla nuova, senza saltarci', async () => {
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  try {
    await reset(three);
    await frame();
    await page.waitForTimeout(700);
    const seen = await page.evaluate(async () => {
      const path = document.querySelector('.dm-link[data-id="lsrv"] .dm-link-line');
      const read = () => path.getAttribute('d');
      const frames = [read()];
      const node = dm.store.node('nsrvb');
      // la scheda di fianco scende un poco e finisce sotto: il lato cambia a meta' strada
      dm.store.begin();
      dm.scene.quick = true;
      const from = { x: node.x, y: node.y };
      const steps = 30;
      for (let i = 1; i <= steps; i++) {
        dm.store.moveTo(new Map([['nsrvb', { x: from.x - (340 * i) / steps, y: from.y + (360 * i) / steps }]]));
        await new Promise((next) => { requestAnimationFrame(next); });
        frames.push(read());
      }
      dm.scene.quick = false;
      dm.scene.invalidate();
      for (let i = 0; i < 30; i++) {
        await new Promise((next) => { requestAnimationFrame(next); });
        frames.push(read());
      }
      dm.store.cut();
      return { frames, want: dm.scene.layout.entries.find((e) => e.link.id === 'lsrv').points };
    });
    const parse = (d) => { const n = d.match(/-?\d+(\.\d+)?/g).map(Number); return { x: n[0], y: n[1] }; };
    const starts = seen.frames.map(parse);
    const jump = Math.max(...starts.slice(1).map((p, i) => Math.hypot(p.x - starts[i].x, p.y - starts[i].y)));
    const whole = Math.hypot(starts.at(-1).x - starts[0].x, starts.at(-1).y - starts[0].y);
    assert(whole > 60 && jump < whole * 0.75, `il capo salta di ${jump.toFixed(0)} su ${whole.toFixed(0)}`);
    const end = parse(seen.frames.at(-1));
    assert(Math.abs(end.x - seen.want[0].x) < 0.2 && Math.abs(end.y - seen.want[0].y) < 0.2, 'alla fine il cavo non e\' sulla sua strada');
  } finally {
    await page.emulateMedia({ reducedMotion: 'reduce' });
  }
});

await check('Internet e ogni apparato si collegano direttamente a una porta', async () => {
  await reset({
    v: 1,
    current: 'mwan',
    maps: [{
      id: 'mwan',
      name: 'WAN',
      nodes: [
        { id: 'ninet', kind: 'internet', name: 'Internet', x: 0, y: 0 },
        { id: 'nfw', kind: 'firewall', name: 'Firewall', x: -20, y: 240, ports: 4 },
        { id: 'npc', kind: 'pc', name: 'PC', x: 60, y: 470 },
      ],
      links: [],
      zones: [],
      view: { x: 200, y: 70, k: 1 },
    }],
  });
  await frame();
  const cloud = await center('[data-id="ninet"] .dm-node-card');
  await page.mouse.move(cloud.x, cloud.y);
  const handle = await center('[data-id="ninet"] .dm-handle[data-side="b"]');
  const jack2 = await center('[data-id="nfw"] .dm-jack[data-kind="rj45"][data-port="2"]');
  await page.mouse.move(handle.x, handle.y);
  await page.mouse.down();
  await page.mouse.move(jack2.x, jack2.y, { steps: 16 });
  const lit = await page.evaluate(() => document.querySelector('[data-id="nfw"] .dm-jack.plug-ok')?.dataset.port);
  await page.mouse.up();
  assert(lit === '2', `presa evidenziata durante il gesto: ${lit}`);
  let m = await map();
  assert(m.links.length === 1 && m.links[0].a === 'ninet' && m.links[0].b === 'nfw' && m.links[0].pb, JSON.stringify(m.links));
  await frame();
  assert(await page.evaluate(() => !!document.querySelector('[data-id="nfw"] .dm-jack.used[data-kind="rj45"][data-port="2"]')), 'la porta 2 non risulta occupata');
  // lo stesso da un apparato qualsiasi (la maniglia del PC) alla porta 3
  const pc = await body('npc');
  await page.mouse.move(pc.x, pc.y);
  await drag(await center('[data-id="npc"] .dm-handle[data-side="l"]'), await center('[data-id="nfw"] .dm-jack[data-kind="rj45"][data-port="3"]'), { steps: 16 });
  m = await map();
  assert(m.links.length === 2 && m.links[1].a === 'npc' && m.links[1].b === 'nfw' && m.links[1].pb, JSON.stringify(m.links));
  // una porta gia' occupata dice di no
  await page.mouse.move(pc.x, pc.y);
  await drag(await center('[data-id="npc"] .dm-handle[data-side="t"]'), await center('[data-id="nfw"] .dm-jack[data-kind="rj45"][data-port="2"]'), { steps: 16 });
  assert((await map()).links.length === 2, 'un secondo cavo sulla porta occupata');
  await page.screenshot({ path: `${out}internet-porta.png` });
});

await check('nel modo Collega si collega trascinando dal corpo', async () => {
  await reset(two);
  await page.keyboard.press('c');
  await drag(await body('nswitch'), await body('nrouter'));
  const m = await map();
  assert(m.links.length === 1 && m.links[0].a === 'nswitch', JSON.stringify(m.links));
  await page.keyboard.press('Escape');
  assert(!(await page.evaluate(() => document.querySelector('.dm-app').classList.contains('connecting'))), 'ancora in modo Collega');
});

await check('la scheda del cavo cambia velocita VLAN e porte', async () => {
  await reset({ ...two, maps: [{ ...two.maps[0], links: [{ id: 'lone', a: 'nrouter', b: 'nswitch' }] }] });
  await page.click('[data-id="lone"] .dm-link-hit', { force: true });
  await page.click('.dm-inspector .dm-choice:has-text("Fibra")');
  await frame();
  // il cavo prende subito il colore del suo tipo, come il pulsante
  assert((await page.getAttribute('.dm-link[data-id="lone"] .dm-link-line', 'stroke')) === 'var(--k-fiber)', 'la fibra non ha il suo colore');
  await page.selectOption('.dm-inspector select', '10G');
  await page.fill('.dm-inspector [data-field="pa"]', 'sfp1');
  await page.fill('.dm-inspector [data-field="pb"]', 'Gi0/8');
  // le VLAN dal menu a tendina: "Nuova VLAN..." crea la 10 (la prima decina libera) col suo
  // nome e la mette sul cavo, poi la 20; il cavo le porta tutte e due
  for (const name of ['Uffici', 'Server']) {
    await page.click('.dm-inspector .dm-vlan-add');
    await page.click('.dm-menu-row:has-text("Nuova VLAN")');
    await page.fill('.dm-vlan-new [data-field="vlan-name"]', name);
    await page.keyboard.press('Enter');
  }
  const link = (await map()).links[0];
  assert(link.kind === 'fiber' && link.speed === '10G' && link.pa === 'sfp1' && link.pb === 'Gi0/8' && link.vlan === '10,20', JSON.stringify(link));
  const chips = await page.$$eval('.dm-inspector .dm-vlan-chip', (els) => els.map((el) => el.textContent));
  assert(chips.join('|') === '10Uffici|20Server', chips.join('|'));
  assert((await map()).vlans.map((v) => `${v.id}:${v.name}`).join() === '10:Uffici,20:Server', JSON.stringify((await map()).vlans));
  await frame();
  const label = await page.textContent('.dm-link-labels[data-id="lone"] .dm-link-speed');
  assert(label === '10G', label);
  // due VLAN: e' un trunk, con la seconda linea chiara sotto
  assert(await page.evaluate(() => document.querySelector('.dm-link[data-id="lone"]').classList.contains('trunk')), 'il cavo non e\' un trunk');
  // la porta 8 dello switch adesso e' occupata nel pannello frontale
  await clickNode('nswitch');
  const used = await page.$$eval('.dm-port-cell.on', (cells) => cells.map((c) => c.textContent));
  assert(used.join(',') === '8', used.join(','));
});

await check('spostare si aggancia alla griglia e Annulla lo rimette', async () => {
  await reset(two);
  // l'apparato si prende dal corpo: dalle prese del pannello parte un cavo
  const from = await body('nswitch');
  await drag(from, { x: from.x + 101, y: from.y + 37 });
  let node = (await map()).nodes.find((n) => n.id === 'nswitch');
  assert(node.x % 8 === 0 && node.y % 8 === 0 && node.x > 80, JSON.stringify(node));
  await page.keyboard.press(`${mod}+z`);
  node = (await map()).nodes.find((n) => n.id === 'nswitch');
  assert(node.x === 0 && node.y === 200, `dopo Annulla: ${JSON.stringify(node)}`);
  await page.keyboard.press(`${mod}+Shift+z`);
  node = (await map()).nodes.find((n) => n.id === 'nswitch');
  assert(node.x > 80, `dopo Ripeti: ${JSON.stringify(node)}`);
});

await check('le guide allineano al centro di un altro apparato', async () => {
  await reset(two);
  const from = await body('nswitch');
  // quasi sotto al router: 3 px di scarto, l'aggancio lo porta in colonna
  await drag(from, { x: from.x + 3, y: from.y + 40 });
  const node = (await map()).nodes.find((n) => n.id === 'nswitch');
  assert(node.x === 0, JSON.stringify(node));
});

await check('selezione col rettangolo e allinea a sinistra', async () => {
  await reset({ ...two, maps: [{ ...two.maps[0], nodes: [...two.maps[0].nodes, { id: 'nap', kind: 'ap', name: 'AP', x: 240, y: 104 }] }] });
  await drag({ x: 250, y: 90 }, { x: 900, y: 600 }, { shift: true });
  const selected = await page.evaluate(() => [...dm.store.sel].sort());
  assert(selected.join(',') === 'nap,nrouter,nswitch', selected.join(','));
  await page.click('.dm-inspector button[title="A sinistra"]');
  const xs = (await map()).nodes.map((n) => n.x);
  assert(xs.every((x) => x === 0), xs.join(','));
});

await check('Raggruppa in una zona fa una zona attorno agli apparati e la zona li porta con se', async () => {
  await reset(two);
  await clickNode('nrouter');
  await clickNode('nswitch', { modifiers: ['Shift'] });
  await page.click('.dm-inspector button:has-text("Raggruppa in una zona")');
  let m = await map();
  assert(m.zones.length === 1, JSON.stringify(m.zones));
  await page.keyboard.type('LAN');
  const typed = await page.evaluate(() => [document.activeElement.dataset.field, document.activeElement.value]);
  await page.keyboard.press('Enter');
  m = await map();
  assert(m.zones[0].name === 'LAN', `${m.zones[0].name} (scritto in ${typed.join(': ')})`);
  const head = await center(`[data-id="${m.zones[0].id}"] .dm-zone-chip`);
  await drag(head, { x: head.x + 160, y: head.y });
  m = await map();
  assert(m.nodes.every((n) => n.x === 160), JSON.stringify(m.nodes));
});

const hosts = [
  { key: '10.0.0.1', ip: '10.0.0.1', name: 'gw', type: 'Router / Gateway', state: 'up', rtt: '0.5 ms' },
  { key: '10.0.0.20', ip: '10.0.0.20', name: 'stampante.lan', type: 'Stampante', vendor: 'Brother', mac: 'AA:BB:CC:DD:EE:01', state: 'down' },
  { key: 'nas.casa.lan', ip: '10.0.0.30', name: 'nas.casa.lan', type: 'NAS', state: 'up' },
  { key: '172.16.0.9', ip: '172.16.0.9', name: '', type: '', state: 'unknown' },
];

await check('gli host della scansione colorano gli apparati', async () => {
  await reset(two);
  await page.evaluate((list) => dm.hosts(list), hosts);
  await frame();
  const cls = await page.getAttribute('[data-id="nrouter"]', 'class');
  assert(cls.includes('st-up'), cls);
  const rows = await page.$$eval('.dm-host', (els) => els.map((e) => e.className));
  assert(rows.length === 4 && rows.filter((c) => c.includes('placed')).length === 1, rows.join('|'));
});

await check('trascinare un host lo porta con tipo nome MAC e stato', async () => {
  await reset(two);
  await page.evaluate((list) => dm.hosts(list), hosts);
  await drag(await center('.dm-host:has-text("stampante.lan")'), { x: 800, y: 500 });
  const node = (await map()).nodes.find((n) => n.host === '10.0.0.20');
  assert(node && node.kind === 'printer' && node.name === 'stampante' && node.mac === 'AA:BB:CC:DD:EE:01' && node.model === 'Brother', JSON.stringify(node));
  await frame();
  const cls = await page.getAttribute(`[data-id="${node.id}"]`, 'class');
  assert(cls.includes('st-down'), cls);
});

await check('Aggiungi tutti mette gli host nella zona della loro rete', async () => {
  await reset({ ...two, maps: [{ ...two.maps[0], zones: [{ id: 'zlan', name: 'LAN', cidr: '10.0.0.0/24', x: -40, y: 400, w: 900, h: 300 }] }] });
  await page.evaluate((list) => dm.hosts(list), hosts);
  await page.click('.dm-library .dm-link-button:has-text("Aggiungi tutti")');
  const m = await map();
  assert(m.nodes.length === 5, `apparati: ${m.nodes.length}`);
  const zone = m.zones[0];
  const inZone = m.nodes.filter((n) => n.x >= zone.x && n.y >= zone.y && n.x + 176 <= zone.x + zone.w && n.y + 52 <= zone.y + zone.h).map((n) => n.host);
  assert(inZone.sort().join(',') === '10.0.0.20,nas.casa.lan', inZone.join(','));
  assert(m.nodes.find((n) => n.host === 'nas.casa.lan').kind === 'nas', 'tipo del NAS');
});

await check('i gruppi della libreria mostrano i loro host e Aggiungi tutti resta nel gruppo', async () => {
  await reset(two);
  const grouped = [
    { ...hosts[0], groups: ['nota', 'gufficio'] },
    { ...hosts[1], groups: ['gufficio'] },
    { ...hosts[2], groups: ['glab'] },
    { ...hosts[3], groups: [] },
  ];
  const groups = [{ id: 'gufficio', name: 'Ufficio', monitor: true }, { id: 'glab', name: 'Laboratorio' }];
  await page.evaluate(([list, g]) => dm.hosts(list, g), [grouped, groups]);
  await page.click('.dm-group-pick');
  const labels = await page.$$eval('.dm-menu .dm-menu-row', (els) => els.map((e) => e.textContent));
  assert(labels.some((t) => t.startsWith('Ufficio') && t.endsWith('2')) && labels.some((t) => t.startsWith('Nota') && t.endsWith('1')), labels.join('|'));
  await page.click('.dm-menu .dm-menu-row:has-text("Ufficio")');
  let rows = await page.$$eval('.dm-host .dm-host-name', (els) => els.map((e) => e.textContent));
  assert(rows.sort().join(',') === 'gw,stampante.lan', rows.join(','));
  assert((await page.textContent('.dm-group-label')) === 'Ufficio', 'etichetta del gruppo');
  await page.click('.dm-library .dm-link-button:has-text("Aggiungi tutti")');
  const m = await map();
  assert(m.nodes.length === 3 && m.nodes.some((n) => n.host === '10.0.0.20') && !m.nodes.some((n) => n.host === 'nas.casa.lan'), JSON.stringify(m.nodes.map((n) => n.host)));
  // "Ricerca": chi non sta nella nota e in nessun gruppo
  await page.click('.dm-group-pick');
  await page.click('.dm-menu .dm-menu-row:has-text("Ricerca")');
  rows = await page.$$eval('.dm-host .dm-host-name', (els) => els.map((e) => e.textContent));
  assert(rows.join(',') === '172.16.0.9', rows.join(','));
  // un gruppo che sparisce riporta a tutti gli host
  await page.click('.dm-group-pick');
  await page.click('.dm-menu .dm-menu-row:has-text("Laboratorio")');
  await page.evaluate((list) => dm.hosts(list, []), grouped);
  assert((await page.textContent('.dm-group-label')) === 'Tutti i gruppi', 'gruppo sparito');
  assert((await page.$$('.dm-host')).length === 4, 'tutti gli host');
});

await check('copia e incolla con la tastiera duplicano cavi compresi', async () => {
  await reset({ ...two, maps: [{ ...two.maps[0], links: [{ id: 'lone', a: 'nrouter', b: 'nswitch' }] }] });
  await page.click('.dm-canvas', { position: { x: 900, y: 650 } });
  await page.keyboard.press(`${mod}+a`);
  await page.keyboard.press(`${mod}+c`);
  await page.keyboard.press(`${mod}+v`);
  const m = await map();
  assert(m.nodes.length === 4 && m.links.length === 2, `${m.nodes.length} apparati, ${m.links.length} cavi`);
  const ids = new Set(m.nodes.map((n) => n.id));
  assert(ids.size === 4, 'identificativi doppi');
});

await check('Canc elimina l apparato e i suoi cavi', async () => {
  await reset({ ...two, maps: [{ ...two.maps[0], links: [{ id: 'lone', a: 'nrouter', b: 'nswitch' }] }] });
  await clickNode('nswitch');
  await page.keyboard.press('Delete');
  const m = await map();
  assert(m.nodes.length === 1 && m.links.length === 0, JSON.stringify(m));
});

await check('Disponi mette Internet in alto e gli apparati finali in basso', async () => {
  await reset({
    v: 1, current: 'mlay', maps: [{ id: 'mlay', name: 'L', nodes: [
      { id: 'npc', kind: 'pc', name: 'PC', x: 0, y: 0 },
      { id: 'nsw', kind: 'switch', name: 'SW', x: 500, y: 500 },
      { id: 'ninet', kind: 'internet', name: 'Internet', x: 300, y: 900 },
      { id: 'nrt', kind: 'router', name: 'R', x: 900, y: 100 },
      { id: 'nlone', kind: 'printer', name: 'Sola', x: 50, y: 50 },
    ], links: [{ id: 'la', a: 'npc', b: 'nsw' }, { id: 'lb', a: 'nsw', b: 'nrt' }, { id: 'lc', a: 'nrt', b: 'ninet' }], zones: [] }],
  });
  await page.click('button:has-text("Disponi")');
  const y = Object.fromEntries((await map()).nodes.map((n) => [n.id, n.y]));
  assert(y.ninet < y.nrt && y.nrt < y.nsw && y.nsw < y.npc && y.npc < y.nlone, JSON.stringify(y));
  await page.keyboard.press(`${mod}+z`);
  const back = Object.fromEntries((await map()).nodes.map((n) => [n.id, n.y]));
  assert(back.ninet === 900 && back.npc === 0, `Annulla: ${JSON.stringify(back)}`);
});

await check('il nome si scrive nella scheda e si vede sulla mappa', async () => {
  await reset(two);
  await dblclickNode('nrouter');
  await page.keyboard.press(`${mod}+a`);
  await page.keyboard.type('Router principale con spazi');
  await page.keyboard.press('Enter');
  const node = (await map()).nodes.find((n) => n.id === 'nrouter');
  assert(node.name === 'Router principale con spazi', node.name);
  await frame();
  const shown = await page.textContent('[data-id="nrouter"] .dm-node-tabname');
  assert(shown.startsWith('Router princip'), shown);
});

await check('la scheda dell apparato: gruppi, il tipo si cambia dal pulsante con i nomi', async () => {
  await reset(two);
  await clickNode('nswitch');
  const heads = await page.$$eval('.dm-inspector .dm-sect-head > span:first-child', (els) => els.map((el) => el.textContent));
  assert(['Rete', 'Apparato', 'Porte', 'Note'].every((name) => heads.includes(name)), heads.join(','));
  assert((await page.textContent('.dm-kind-button')).includes('Switch'), await page.textContent('.dm-kind-button'));
  await page.click('.dm-kind-button');
  assert(await page.isVisible('.dm-picker .dm-kind-tile.on:has-text("Switch")'), 'il tipo attuale non e\' acceso nella griglia');
  await page.click('.dm-picker .dm-kind-tile:has-text("NAS")');
  const m = await map();
  assert(m.nodes.find((n) => n.id === 'nswitch').kind === 'nas', JSON.stringify(m.nodes));
  assert((await page.textContent('.dm-kind-button')).includes('NAS'), 'il pulsante non dice il tipo nuovo');
  // i comandi restano in fondo alla scheda
  assert(await page.isVisible('.dm-inspector .dm-insp-actions button:has-text("Elimina")'), 'Elimina non si vede');
  // senza indirizzo niente comandi rapidi
  assert(!(await page.isVisible('.dm-inspector .dm-quick')), 'comandi rapidi senza indirizzo');

  // con l'indirizzo: sotto il nome i comandi rapidi; i gruppi sempre nello stesso ordine; in fondo
  // Promemoria, Duplica, Nascondi, Elimina (per ultimo)
  await clickNode('nrouter');
  const quick = await page.$$eval('.dm-inspector .dm-quick .dm-quick-button', (els) => els.map((el) => el.textContent));
  assert(quick.join(',') === 'Controlla,In Rete', quick.join(','));
  await messages();
  await page.click('.dm-inspector .dm-quick-button:has-text("Controlla")');
  await page.click('.dm-inspector .dm-quick-button:has-text("In Rete")');
  const sent = (await messages()).filter((x) => x.t === 'check' || x.t === 'reveal');
  assert(JSON.stringify(sent) === '[{"t":"check","host":"10.0.0.1"},{"t":"reveal","host":"10.0.0.1"}]', JSON.stringify(sent));
  const order = await page.$$eval('.dm-inspector .dm-sect:not([hidden]) > .dm-sect-head > span:first-child', (els) => els.map((el) => el.textContent));
  // i gruppi per linguetta: Generale (le Proposte quando servono, prima di Rete; in fondo gli
  // Interventi), Porte (e Collegamenti), Lettura, Avvisi (sempre, anche senza avvisi)
  assert(order.filter((name) => name !== 'Proposte').join(',') === 'Rete,Apparato,Note,Interventi,Porte,Collegamenti,Lettura,Avvisi', order.join(','));
  assert(!order.includes('Proposte') || order.indexOf('Proposte') < order.indexOf('Rete'), order.join(','));
  const tabs = await page.$$eval('.dm-inspector .dm-tab:not([hidden]) .dm-tab-label', (els) => els.map((el) => el.textContent));
  assert(tabs.join(',') === 'Generale,Porte,Lettura,Avvisi', tabs.join(','));
  const last = await page.$$eval('.dm-inspector .dm-node-actions button', (els) => els.map((el) => el.textContent));
  assert(last.join(',') === 'Promemoria,Duplica,Nascondi,Elimina', last.join(','));
});

// la scheda, fotogramma per fotogramma, da quando si clicca un apparato
const filmCard = async (id) => {
  await page.evaluate(() => {
    const el = document.querySelector('.dm-inspector');
    const steps = [];
    window.film = new Promise((done) => {
      let start = 0;
      const look = el.textContent;
      const step = () => {
        if (!start && !el.hidden && el.textContent !== look) start = performance.now();
        if (start) {
          const box = el.getBoundingClientRect();
          steps.push({ at: performance.now() - start, left: box.left, tall: box.height, ink: Number(getComputedStyle(el).opacity), rising: el.querySelectorAll('.dm-rise').length });
        }
        if (start && steps.at(-1).at > 900) done(steps); else requestAnimationFrame(step);
      };
      step();
    });
  });
  await clickNode(id);
  return page.evaluate(() => window.film);
};

await check('la scheda arriva da destra e le sue parti una dopo l altra; da un apparato all altro cambia misura senza saltare', async () => {
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  // in una finestra alta le due schede stanno per intero, ognuna con la sua misura
  const size = page.viewportSize();
  await page.setViewportSize({ width: size.width, height: 1500 });
  const notes = Array.from({ length: 14 }, (_, i) => `riga ${i + 1}`).join('\n');
  await reset({ ...two, maps: [{ ...two.maps[0], nodes: two.maps[0].nodes.map((n) => (n.id === 'nrouter' ? { ...n, notes } : n)) }] });
  await page.waitForTimeout(400);
  const open = await filmCard('nswitch');
  const still = open.at(-1);
  const flat = (steps, key) => JSON.stringify(steps.map((x) => [Math.round(x.at), Math.round(x[key])]));
  assert(open[0].left > still.left + 15 && open[0].ink < 0.4, `non arriva da destra: ${flat(open, 'left')}`);
  assert(open.every((x, i) => i === 0 || x.left <= open[i - 1].left + 0.5), `torna indietro: ${flat(open, 'left')}`);
  assert(Math.max(...open.map((x) => x.rising)) >= 3 && still.rising === 0, `le parti non entrano: ${open.map((x) => x.rising)}`);
  const other = await filmCard('nrouter');
  const [from, to] = [still.tall, other.at(-1).tall];
  assert(await page.$eval('.dm-inspector .dm-field.notes', (el) => el.scrollHeight <= el.clientHeight + 2), 'le note non si vedono per intero');
  assert(Math.abs(from - to) > 4, `la prova vuole due schede di altezza diversa: ${from} e ${to}`);
  assert(other.every((x) => Math.abs(x.left - still.left) < 0.6 && x.ink > 0.99), 'cambiando apparato la scheda resta dov\'e\'');
  assert(new Set(other.map((x) => Math.round(x.tall))).size >= 4 && other.every((x) => x.tall >= Math.min(from, to) - 1 && x.tall <= Math.max(from, to) + 1), `l'altezza salta: ${flat(other, 'tall')}`);
  assert(await page.evaluate(() => { const el = document.querySelector('.dm-inspector'); return !el.style.height && !el.style.transform && !el.classList.contains('settling'); }), 'resta qualcosa addosso alla scheda');
  await page.setViewportSize(size);
  await page.emulateMedia({ reducedMotion: 'reduce' });
});

await check('lo stato nella scheda ha un alone che non si ferma, e resta fermo con movimento ridotto', async () => {
  await reset(two);
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  const up = [{ key: '10.0.0.1', ip: '10.0.0.1', name: 'gw', type: 'Router / Gateway', state: 'up', rtt: '0.5 ms' }];
  await page.evaluate((list) => dm.hosts(list), up);
  await clickNode('nrouter');
  const halo = () => page.evaluate(() => {
    const dot = document.querySelector('.dm-insp-state .dm-dot');
    return dot && ['::before', '::after'].map((side) => { const css = getComputedStyle(dot, side); return { name: css.animationName, times: css.animationIterationCount, tint: css.backgroundColor === getComputedStyle(dot).backgroundColor }; });
  });
  const live = await halo();
  assert(live?.every((x) => x.name === 'dm-halo' && x.times === 'infinite' && x.tint), JSON.stringify(live));
  // un aggiornamento che non cambia lo stato non lo fa ripartire
  const same = await page.evaluate((list) => { const dot = document.querySelector('.dm-insp-state .dm-dot'); dm.hosts(list); return dot.isConnected; }, up);
  assert(same, 'il pallino si rifa\' a ogni aggiornamento');
  await page.emulateMedia({ reducedMotion: 'reduce' });
  const calm = await halo();
  assert(calm?.every((x) => x.name === 'none'), JSON.stringify(calm));
});

await check('la scheda dell apparato apre quello che la scansione ha trovato (web, SSH), e chiede all app', async () => {
  await reset(two);
  await page.evaluate(() => dm.hosts([{ key: '10.0.0.1', ip: '10.0.0.1', name: 'gw', state: 'up', rtt: '1 ms',
    doors: [{ kind: 'web', label: 'https://10.0.0.1:8443/' }, { kind: 'ssh', label: 'Terminale SSH' }, { kind: 'sconosciuta', label: 'x' }] }]));
  await clickNode('nrouter');
  const doors = await page.$$eval('.dm-inspector .dm-door', (els) => els.map((el) => el.textContent));
  assert(doors.join('|') === 'https :8443|SSH', doors.join('|'));
  await messages();
  await page.click('.dm-inspector .dm-door[data-door="web"]');
  const sent = (await messages()).filter((m) => m.t === 'open');
  assert(sent.length === 1 && sent[0].host === '10.0.0.1' && sent[0].kind === 'web' && sent[0].label === 'https://10.0.0.1:8443/', JSON.stringify(sent));
  // senza aperture conosciute niente riga Apri
  await clickNode('nswitch');
  assert(!(await page.isVisible('.dm-inspector .dm-door')), 'aperture su un apparato che non ne ha');
});

await check('nella scheda del cavo la porta si sceglie sul pannello: libere si, occupate no', async () => {
  await reset({
    v: 1,
    current: 'mpick',
    maps: [{
      id: 'mpick',
      name: 'Porte',
      nodes: [
        { id: 'nsw', kind: 'switch', name: 'Switch', x: 0, y: 0, ports: 8 },
        { id: 'npc1', kind: 'pc', name: 'PC uno', x: 0, y: 320, ports: 1 },
        { id: 'npc2', kind: 'pc', name: 'PC due', x: 420, y: 320, ports: 1 },
      ],
      links: [{ id: 'luno', a: 'nsw', b: 'npc1', kind: 'eth', pa: '3', pb: '1' }, { id: 'ldue', a: 'nsw', b: 'npc2', kind: 'eth', pa: '5' }],
      zones: [],
      view: { x: 140, y: 120, k: 1 },
    }],
  });
  await frame();
  // un clic sulla presa occupata sceglie il suo cavo
  await page.click('[data-id="nsw"] .dm-jack[data-kind="rj45"][data-port="3"]');
  await page.click('.dm-inspector .dm-port-open[data-end="a"]');
  assert(await page.isVisible('.dm-port-pop .dm-port-cell.here[data-port="3"]'), 'la porta del cavo non e\' accesa');
  assert(await page.isDisabled('.dm-port-pop .dm-port-cell[data-port="5"]'), 'la porta 5, di un altro cavo, si puo\' scegliere');
  await page.click('.dm-port-pop .dm-port-cell[data-port="6"]');
  const m = await map();
  assert(m.links.find((l) => l.id === 'luno').pa === '6', JSON.stringify(m.links));
  await frame();
  const used = await page.$$eval('[data-id="nsw"] .dm-jack.used', (els) => els.map((el) => el.dataset.port).sort().join(','));
  assert(used === '5,6', `prese occupate: ${used}`);
});

await check('Completa dalla rete riempie solo i campi vuoti e si annulla', async () => {
  await reset({
    v: 1,
    current: 'mfill',
    maps: [{ id: 'mfill', name: 'Completa', nodes: [
      { id: 'nprn', kind: 'other', name: 'Altro', host: '10.0.0.20', x: 0, y: 0 },
      { id: 'nnas', kind: 'nas', name: 'Archivio', host: 'nas.casa.lan', model: 'scritto a mano', x: 400, y: 0 },
    ], links: [], zones: [], view: { x: 200, y: 160, k: 1 } }],
  });
  await page.evaluate((list) => dm.hosts(list), hosts);
  await frame();
  await clickNode('nprn');
  // la proposta della scansione sta con le altre, in «Proposte»: cosa e i valori
  const offer = '.dm-inspector .dm-offers-sect .dm-snmp-offer[data-key="net"]';
  const title = await page.textContent(`${offer} .dm-snmp-offer-title`);
  assert(title === 'Dalla scansione: MAC, marca e modello, tipo, nome', title);
  const values = await page.textContent(`${offer} .dm-snmp-offer-detail`);
  assert(values === 'AA:BB:CC:DD:EE:01 · Brother · Stampante · stampante', values);
  await page.click(`${offer} button:has-text("Completa")`);
  let node = (await map()).nodes.find((n) => n.id === 'nprn');
  assert(node.mac === 'AA:BB:CC:DD:EE:01' && node.model === 'Brother' && node.kind === 'printer' && node.name === 'stampante', JSON.stringify(node));
  assert(!(await page.isVisible(offer)), 'la proposta resta anche a campi pieni');
  await page.keyboard.press(`${mod}+z`);
  node = (await map()).nodes.find((n) => n.id === 'nprn');
  assert(node.mac === '' && node.kind === 'other', `Annulla non torna indietro: ${JSON.stringify(node)}`);
  // un campo scritto a mano non si tocca: il NAS ha gia' il modello e un nome suo, la rete non aggiunge niente
  await clickNode('nnas');
  assert(!(await page.isVisible('.dm-inspector .dm-offers-sect')), 'proposta su un apparato che non ha niente da completare');
});

await check('Collega a dalla scheda: si cerca, Invio, e il cavo va sulla prima porta libera', async () => {
  await reset(two);
  await clickNode('nrouter');
  await page.click('.dm-inspector button:has-text("Collega a…")');
  assert(await page.isVisible('.dm-connect-pop'), 'l\'elenco non si apre');
  await page.keyboard.type('swi');
  const items = await page.$$eval('.dm-connect-item', (els) => els.map((el) => el.dataset.id));
  assert(items.join(',') === 'nswitch', items.join(','));
  await page.keyboard.press('Enter');
  const m = await map();
  assert(m.links.length === 1 && m.links[0].a === 'nrouter' && m.links[0].b === 'nswitch' && m.links[0].pb === '1' && m.links[0].pa === '', JSON.stringify(m.links));
  assert((await page.textContent('.dm-inspector .dm-insp-title')).includes('Cavo'), 'il cavo nuovo non e\' scelto');
  // un solo passo di Annulla
  await page.keyboard.press(`${mod}+z`);
  assert((await map()).links.length === 0, 'Annulla non toglie il cavo');
});

await check('Collega tutti a: i PC scelti vanno sulle porte libere dello switch, in ordine e in un passo', async () => {
  await reset({
    v: 1,
    current: 'mall',
    maps: [{ id: 'mall', name: 'Tutti', nodes: [
      { id: 'nsw', kind: 'switch', name: 'Switch', x: 0, y: 0, ports: 8 },
      { id: 'npcc', kind: 'pc', name: 'PC tre', x: 600, y: 320, ports: 1 },
      { id: 'npca', kind: 'pc', name: 'PC uno', x: 0, y: 320, ports: 1 },
      { id: 'npcb', kind: 'pc', name: 'PC due', x: 300, y: 320, ports: 1 },
      { id: 'nsrv', kind: 'server', name: 'Server', x: 900, y: 0, ports: 2 },
    ], links: [{ id: 'lsrv', a: 'nsw', b: 'nsrv', kind: 'eth', pa: '1', pb: '1' }], zones: [], view: { x: 60, y: 120, k: 0.7 } }],
  });
  await clickNode('npcc');
  await clickNode('npca', { modifiers: ['Shift'] });
  await clickNode('npcb', { modifiers: ['Shift'] });
  await page.click('.dm-inspector button:has-text("Collega tutti a…")');
  await page.keyboard.type('switch');
  await page.keyboard.press('Enter');
  const m = await map();
  const to = (id) => m.links.find((l) => l.a === id && l.b === 'nsw');
  assert(m.links.length === 4 && to('npca')?.pb === '2' && to('npcb')?.pb === '3' && to('npcc')?.pb === '4' && to('npca')?.pa === '1', JSON.stringify(m.links));
  await page.keyboard.press(`${mod}+z`);
  assert((await map()).links.length === 1, 'Annulla non toglie tutti i cavi in un passo');
  // il nome di un capo nella scheda del cavo porta all'apparato
  await page.keyboard.press(`${mod}+y`).catch(() => {});
  await page.click('[data-id="nsw"] .dm-jack[data-kind="rj45"][data-port="1"]');
  await page.click('.dm-inspector .dm-end-name >> nth=1');
  assert((await page.textContent('.dm-inspector .dm-insp-head')).includes('Server'), 'il nome del capo non porta all\'apparato');
});

await check('la scheda della zona analizza la sua sottorete (e non una rete enorme)', async () => {
  await reset({
    v: 1,
    current: 'mzs',
    maps: [{ id: 'mzs', name: 'Zone', nodes: [], links: [], zones: [
      { id: 'zlan', name: 'LAN', x: 0, y: 0, w: 420, h: 260, tone: 'Blue', cidr: '192.168.10.0/24' },
      { id: 'zbig', name: 'Tutto', x: 600, y: 0, w: 420, h: 260, tone: 'Green', cidr: '10.0.0.0/8' },
    ], view: { x: 100, y: 160, k: 0.8 } }],
  });
  await messages();
  const chip = async (id) => { const b = await page.locator(`[data-id="${id}"] .dm-zone-chip`).first().boundingBox(); return { x: b.x + 10, y: b.y + 8 }; };
  let at = await chip('zlan');
  await page.mouse.click(at.x, at.y);
  await page.click('.dm-inspector button:has-text("Analizza la rete")');
  const sent = (await messages()).filter((m) => m.t === 'scan');
  assert(sent.length === 1 && sent[0].range === '192.168.10.0/24', JSON.stringify(sent));
  at = await chip('zbig');
  await page.mouse.click(at.x, at.y);
  assert(!(await page.isVisible('.dm-inspector button:has-text("Analizza la rete")')), 'si offre di analizzare un /8');
});

await check('UPS, virtualizzatore, VM e container: logo della piattaforma, collegamento virtuale, sistema, linea', async () => {
  await reset({
    v: 1,
    current: 'mvirt',
    maps: [{ id: 'mvirt', name: 'Laboratorio', nodes: [
      { id: 'ninet', kind: 'internet', name: 'Internet', x: 0, y: -240, down: 1000, up: 300, isp: 'Fibra FTTH' },
      { id: 'npve', kind: 'hypervisor', name: 'pve01', x: 0, y: 0, platform: 'proxmox' },
      { id: 'nvm1', kind: 'vm', name: 'vm-web', x: -160, y: 260, os: 'debian' },
      { id: 'nct1', kind: 'container', name: 'nginx', x: 200, y: 260 },
      { id: 'nups', kind: 'ups', name: 'UPS rack', x: 420, y: 0, va: 1500, runtime: 12 },
      { id: 'npc1', kind: 'pc', name: 'PC0001', x: 420, y: 260, os: 'windows' },
    ], links: [], zones: [], view: { x: 300, y: 300, k: 0.6 } }],
  });
  await frame();
  const kinds = await page.$$eval('.dm-kinds .dm-kind-tile', (els) => els.map((el) => el.textContent.trim()));
  assert(['UPS', 'Virtualizzatore', 'Macchina virtuale', 'Container'].every((k) => kinds.some((t) => t.startsWith(k.slice(0, 6)))), kinds.join(','));
  assert(await page.evaluate(() => !!document.querySelector('[data-id="npve"] .dm-node-logo')), 'il virtualizzatore non mostra il logo della piattaforma');
  assert(await page.evaluate(() => !!document.querySelector('[data-id="npc1"] .dm-node-os') && !!document.querySelector('[data-id="nvm1"] .dm-node-os')), 'manca il logo del sistema');
  const cloud = await page.textContent('[data-id="ninet"]');
  assert(/1000/.test(cloud) && /300 Mbit\/s/.test(cloud) && /Fibra FTTH/.test(cloud), cloud);
  const ups = await page.textContent('[data-id="nups"]');
  assert(/1500 VA/.test(ups) && /12 min/.test(ups), ups);
  // dalla scheda del virtualizzatore: «Collega a…» la VM e il container, collegamenti virtuali col logo
  await clickNode('npve');
  for (const target of ['vm-web', 'nginx']) {
    await page.click('.dm-inspector button:has-text("Collega a…")');
    await page.keyboard.type(target);
    await page.keyboard.press('Enter');
    await clickNode('npve');
  }
  const m = await map();
  assert(m.links.length === 2 && m.links.every((l) => l.kind === 'virt' && !l.pa && !l.pb), JSON.stringify(m.links));
  await frame();
  const badges = await page.$$eval('.dm-link-badge', (els) => els.filter((el) => el.innerHTML.length > 0).length);
  assert(badges === 2, `loghi sui collegamenti virtuali: ${badges}`);
  // la piattaforma si cambia dalla scheda: il campo col logo apre l'elenco, VMware
  assert((await page.textContent('.dm-inspector [data-field="platform"]')).trim() === 'Proxmox VE', await page.textContent('.dm-inspector [data-field="platform"]'));
  await page.click('.dm-inspector [data-field="platform"]');
  await page.click('.dm-brand-pop button[data-brand="vmware"]');
  assert(!(await page.isVisible('.dm-brand-pop')), 'l elenco resta aperto dopo la scelta');
  assert((await map()).nodes.find((n) => n.id === 'npve').platform === 'vmware', 'la piattaforma non cambia');
  assert((await page.textContent('.dm-inspector [data-field="platform"]')).trim() === 'VMware ESXi', 'il campo non segue la scelta');
  await frame();
  assert(await page.evaluate(() => document.querySelector('[data-id="npve"]').textContent.includes('VMware')), 'la scheda non mostra la piattaforma nuova');
  // il sistema di un PC: Linux dalla scheda
  await clickNode('npc1');
  await page.click('.dm-inspector [data-field="os"]');
  await page.click('.dm-brand-pop button[data-brand="linux"]');
  assert((await map()).nodes.find((n) => n.id === 'npc1').os === 'linux', 'il sistema non cambia');
  await frame();
  assert(await page.evaluate(() => document.querySelector('[data-id="npc1"] .dm-node-os title')?.textContent === 'Linux'), 'la scheda non mostra il sistema nuovo');
  await page.screenshot({ path: `${out}virtualizzazione.png` });
});

await check('esposto su Internet: interruttore, porte esposte, URL apribile, segno sulla tessera e in legenda', async () => {
  await reset({ v: 1, current: 'mexp', maps: [{ id: 'mexp', name: 'Esposti', nodes: [
    { id: 'ninet', kind: 'internet', name: 'Internet', x: 0, y: -240 },
    { id: 'nnas1', kind: 'nas', name: 'NAS', host: '10.0.0.5', x: 0, y: 0 },
  ], links: [], zones: [], view: { x: 300, y: 300, k: 1 } }] });
  await page.evaluate(() => dm.hosts([{ key: '10.0.0.5', ip: '10.0.0.5', name: 'nas.lan', state: 'up', rtt: '0.4 ms' }]));
  await frame();
  assert(!(await page.evaluate(() => !!document.querySelector('[data-id="nnas1"] .dm-node-exposed'))), 'segno prima del tempo');
  // Internet non si espone: niente interruttore nella sua scheda
  const cloud = await center('[data-id="ninet"] .dm-node-cloud');
  await page.mouse.click(cloud.x, cloud.y);
  assert(!(await page.isVisible('.dm-inspector .dm-switch')), 'Internet ha l interruttore');
  await clickNode('nnas1');
  assert(!(await page.isVisible('.dm-inspector [data-field="expose"]')), 'i campi si vedono a interruttore spento');
  await page.click('.dm-inspector .dm-expose .dm-switch');
  assert((await page.getAttribute('.dm-inspector .dm-expose .dm-switch', 'aria-checked')) === 'true', 'l interruttore non si accende');
  await page.fill('.dm-inspector [data-field="expose"]', '443 8443/TCP, 443; 70000 51820/udp');
  await page.keyboard.press('Enter');
  await frame();
  await clickNode('nnas1');
  await page.fill('.dm-inspector [data-field="url"]', 'nas.example.com:5001');
  await page.keyboard.press('Enter');
  await frame();
  let node = (await map()).nodes.find((n) => n.id === 'nnas1');
  assert(node.exposed === true && node.expose === '443, 8443/tcp, 51820/udp' && node.url === 'nas.example.com:5001', JSON.stringify(node));
  await frame();
  const title = await page.textContent('[data-id="nnas1"] .dm-node-exposed title');
  assert(title.includes('443, 8443/tcp, 51820/udp') && title.includes('nas.example.com:5001'), title);
  assert((await page.textContent('[data-id="nnas1"] .dm-node-info')).includes('Esposto'), await page.textContent('[data-id="nnas1"] .dm-node-info'));
  // la legenda sta sotto la scheda aperta (la scheda la copre): c'e' la sua riga
  const legend = await page.$$eval('.dm-legend-row', (els) => els.map((el) => el.dataset.legend));
  assert(legend.includes('exposed'), legend.join(' '));
  // l'URL si apre dall'app (che lo ricontrolla): la pagina chiede solo
  await messages();
  await frame();
  await clickNode('nnas1');
  await page.click('.dm-inspector .dm-expose button[aria-label="Apri l\'indirizzo pubblico"]');
  const sent = (await messages()).filter((m) => m.t === 'url');
  assert(sent.length === 1 && sent[0].href === 'https://nas.example.com:5001/', JSON.stringify(sent));
  // un URL che non e' una pagina web non si apre
  await page.fill('.dm-inspector [data-field="url"]', 'javascript:alert(1)');
  await page.keyboard.press('Enter');
  await frame();
  await clickNode('nnas1');
  assert(await page.isDisabled('.dm-inspector .dm-expose button[aria-label="Apri l\'indirizzo pubblico"]'), 'si puo aprire un indirizzo non web');
  await page.screenshot({ path: `${out}esposto.png` });
  // spento: il segno sparisce, i dati restano per quando si riaccende
  await page.click('.dm-inspector .dm-expose .dm-switch');
  node = (await map()).nodes.find((n) => n.id === 'nnas1');
  assert(node.exposed === false && node.expose === '443, 8443/tcp, 51820/udp', JSON.stringify(node));
  await frame();
  assert(!(await page.evaluate(() => !!document.querySelector('[data-id="nnas1"] .dm-node-exposed'))), 'il segno resta a interruttore spento');
});

await check('bolle: i figli di uno switch in una bolla (clic centrale, menu, soglia) e le sue prese restano accese', async () => {
  const pcs = Array.from({ length: 10 }, (_, i) => ({ id: `npcb${i}`, kind: 'pc', name: `PC ${i + 1}`, x: -400 + (i % 5) * 260, y: 420 + Math.floor(i / 5) * 160 }));
  await reset({ v: 1, current: 'mfold', maps: [{ id: 'mfold', name: 'Bolle', nodes: [
    { id: 'nswf', kind: 'switch', name: 'Switch', x: 0, y: 150, ports: 16 },
    { id: 'ninetf', kind: 'internet', name: 'Internet', x: 40, y: -120 },
    ...pcs,
  ], links: [
    { id: 'lupf', a: 'ninetf', b: 'nswf', kind: 'wan' },
    ...pcs.map((pc, i) => ({ id: `lpcb${i}`, a: 'nswf', b: pc.id, kind: 'eth', pa: `Gi1/0/${i + 1}` })),
  ], zones: [], view: { x: 520, y: 80, k: 0.55 } }] });
  await frame();
  const jacks = async () => page.$$eval('[data-id="nswf"] .dm-jack.used', (els) => els.length);
  const litBefore = await jacks();
  assert(litBefore === 10, `prese accese: ${litBefore}`);
  // clic centrale sullo switch: i figli in una bolla
  const at = await body('nswf');
  await page.mouse.click(at.x, at.y, { button: 'middle' });
  await frame();
  assert(await page.isVisible('.dm-bubble'), 'nessuna bolla');
  assert((await page.textContent('.dm-bubble')).includes('10 apparati'), await page.textContent('.dm-bubble'));
  assert(!(await page.evaluate(() => !!document.querySelector('[data-id="npcb0"]'))), 'i PC sono ancora sulla mappa');
  assert((await jacks()) === 10, 'le prese dei PC compressi si sono spente');
  assert((await page.textContent('.dm-statusline')).includes('1 bolla'), await page.textContent('.dm-statusline'));
  await page.screenshot({ path: `${out}bolla.png` });
  // la bolla si riapre con un clic
  await page.click('.dm-bubble');
  await frame();
  assert(!(await page.isVisible('.dm-bubble')) && await page.evaluate(() => !!document.querySelector('[data-id="npcb0"]')), 'la bolla non si riapre');
  // dal menu del destro, e la scelta resta (in questo computer) a mappa ricaricata
  await page.mouse.click(at.x, at.y, { button: 'right' });
  await page.click('.dm-menu-row:has-text("Comprimi i figli (10)")');
  await page.evaluate((d) => dm.load(d, { mode: 'view' }), await page.evaluate(() => dm.doc()));
  await frame();
  assert(await page.isVisible('.dm-bubble'), 'la bolla non e\' stata ricordata');
  await page.click('.dm-bubble');
  // la soglia automatica: piu' di 8 apparati finali sotto lo switch vanno da soli in una bolla
  await page.mouse.click(5, 300, { button: 'right' });
  await page.click('.dm-menu-row:has-text("Comprimi i gruppi grandi")');
  await frame();
  assert(await page.isVisible('.dm-bubble'), 'la soglia automatica non comprime');
  await page.mouse.click(5, 300, { button: 'right' });
  await page.click('.dm-menu-row:has-text("Espandi tutti i gruppi")');
  await frame();
  assert(!(await page.isVisible('.dm-bubble')), 'Espandi tutti i gruppi non riapre');
  // la soglia si rispegne: le prove dopo non devono trovarsi bolle da sole
  await page.mouse.click(5, 300, { button: 'right' });
  await page.click('.dm-menu-row:has-text("Comprimi i gruppi grandi")');
});

await check('nascondi un apparato con quello che ha sotto, e «Mostra i nascosti» li fa rivedere sbiaditi', async () => {
  await reset({ v: 1, current: 'mhide', maps: [{ id: 'mhide', name: 'Nascosti', nodes: [
    { id: 'nfwh', kind: 'firewall', name: 'Firewall', x: 0, y: 0 },
    { id: 'nswh', kind: 'switch', name: 'Switch lab', x: 0, y: 220 },
    { id: 'npch', kind: 'pc', name: 'PC lab', x: 0, y: 420 },
  ], links: [{ id: 'lfwh', a: 'nfwh', b: 'nswh', kind: 'eth' }, { id: 'lswh', a: 'nswh', b: 'npch', kind: 'eth' }], zones: [], view: { x: 300, y: 60, k: 0.8 } }] });
  await frame();
  const at = await body('nswh');
  await page.mouse.click(at.x, at.y, { button: 'right' });
  await page.click('.dm-menu-row:has-text("Nascondi")');
  await frame();
  const m = await map();
  assert(m.nodes.find((n) => n.id === 'nswh').hide === true && !m.nodes.find((n) => n.id === 'npch').hide, JSON.stringify(m.nodes));
  assert(!(await page.evaluate(() => !!document.querySelector('[data-id="nswh"]') || !!document.querySelector('[data-id="npch"]'))), 'restano sulla mappa');
  assert((await page.textContent('.dm-statusline')).includes('2 nascosti'), await page.textContent('.dm-statusline'));
  await page.click('.dm-status-link:has-text("2 nascosti")');
  await frame();
  assert(await page.evaluate(() => document.querySelector('[data-id="nswh"]')?.classList.contains('ghost') && document.querySelector('[data-id="npch"]')?.classList.contains('ghost')), 'i nascosti non tornano sbiaditi');
  // dalla scheda: Rimetti
  await clickNode('nswh');
  await page.click('.dm-inspector button:has-text("Rimetti")');
  assert(!(await map()).nodes.find((n) => n.id === 'nswh').hide, 'non si rimette');
  await frame();
  assert(!(await page.evaluate(() => document.querySelector('[data-id="nswh"]').classList.contains('ghost'))), 'resta sbiadito');
});

await check('Disponi da sinistra a destra, e ritorno dall\'alto in basso', async () => {
  await reset({ v: 1, current: 'mrt', maps: [{ id: 'mrt', name: 'Verso', nodes: [
    { id: 'nint', kind: 'internet', name: 'Internet', x: 0, y: 0 },
    { id: 'nfwr', kind: 'firewall', name: 'Firewall', x: 900, y: 600 },
    { id: 'npcr', kind: 'pc', name: 'PC', x: -300, y: 900 },
  ], links: [{ id: 'lir', a: 'nint', b: 'nfwr', kind: 'wan' }, { id: 'lfr', a: 'nfwr', b: 'npcr', kind: 'eth' }], zones: [], view: { x: 300, y: 200, k: 0.5 } }] });
  await page.click('.dm-tool.dm-split');
  await page.click('.dm-menu-row:has-text("Da sinistra a destra")');
  let m = await map();
  const pos = (id) => m.nodes.find((n) => n.id === id);
  assert(m.orient === 'right', `verso: ${m.orient}`);
  assert(pos('nint').x < pos('nfwr').x && pos('nfwr').x < pos('npcr').x, JSON.stringify(m.nodes.map((n) => [n.id, n.x, n.y])));
  await page.click('.dm-tool.dm-split');
  await page.click('.dm-menu-row:has-text("Dall\'alto in basso")');
  m = await map();
  assert(m.orient === 'down' && pos('nint').y < pos('nfwr').y && pos('nfwr').y < pos('npcr').y, JSON.stringify(m.nodes.map((n) => [n.id, n.x, n.y])));
});

await check('esporta in draw.io e in JSON; nota sulla scheda; Wi-Fi con rete e banda; cavi aggregati', async () => {
  await reset({ v: 1, current: 'mdio', maps: [{ id: 'mdio', name: 'Export & co', nodes: [
    { id: 'nindio', kind: 'internet', name: 'Internet', x: 0, y: -200 },
    { id: 'nswdio', kind: 'switch', name: 'Core', host: '10.0.0.2', x: 0, y: 0, notes: 'Nel rack, U12 <grande>' },
    { id: 'napdio', kind: 'ap', name: 'AP', x: 400, y: 0 },
    { id: 'nphdio', kind: 'phone', name: 'Telefono', x: 400, y: 260 },
    { id: 'nsvdio', kind: 'server', name: 'Server', x: -400, y: 260 },
    { id: 'nhiddio', kind: 'pc', name: 'Nascosto', x: 0, y: 500, hide: true },
  ], links: [
    { id: 'lwdio', a: 'nindio', b: 'nswdio', kind: 'wan' },
    { id: 'lapdio', a: 'nswdio', b: 'napdio', kind: 'eth', speed: '1G' },
    { id: 'lwfdio', a: 'napdio', b: 'nphdio', kind: 'wifi', ssid: 'IOT', band: '5' },
    { id: 'llagdio', a: 'nswdio', b: 'nsvdio', kind: 'eth', speed: '10G', lag: 2, pa: 'Te1/0/1', pb: 'bond0' },
  ], zones: [{ id: 'zdio', name: 'Ufficio', x: -500, y: -60, w: 1100, h: 520, cidr: '10.0.0.0/24', vlan: '10', tone: 'Blue' }], view: { x: 500, y: 300, k: 0.6 } }] });
  await frame();
  // la nota si legge col mouse sopra il segno
  assert((await page.textContent('[data-id="nswdio"] .dm-node-note title')).startsWith('Nel rack, U12'), 'manca il segno della nota');
  // le scritte dei collegamenti: rete e banda del Wi-Fi, «2 × 10G» per l'aggregato
  const labels = await page.$$eval('.dm-link-labels', (els) => Object.fromEntries(els.map((el) => [el.dataset.id, el.textContent])));
  assert(labels.lwfdio === 'IOT · 5 GHz' && labels.llagdio === '2 × 10G', JSON.stringify(labels));
  // nella scheda del cavo si cambiano
  await page.click('[data-id="lwfdio"] .dm-link-hit', { force: true });
  await page.click('.dm-inspector [data-band="2.4"]');
  assert((await map()).links.find((l) => l.id === 'lwfdio').band === '2.4', 'la banda non cambia');
  await page.click('[data-id="llagdio"] .dm-link-hit', { force: true });
  await page.click('.dm-inspector [data-lag="4"]');
  assert((await map()).links.find((l) => l.id === 'llagdio').lag === 4, 'l aggregato non cambia');
  // draw.io: zone, apparati (senza il nascosto), cavi con porte e velocita'
  await messages();
  await page.click('.dm-tool:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Diagramma draw.io")');
  let sent = (await messages()).filter((x) => x.t === 'export');
  assert(sent.length === 1 && sent[0].format === 'drawio' && sent[0].name.endsWith('.drawio'), JSON.stringify(sent.map((x) => [x.format, x.name])));
  const xml = sent[0].text;
  assert(xml.startsWith('<?xml') && xml.includes('<mxfile host="DuckNote"') && xml.includes('id="z-zdio"') && xml.includes('shape=cloud'), xml.slice(0, 400));
  assert(xml.includes('value="Core&#xa;10.0.0.2"') && !xml.includes('Nascosto'), 'apparati sbagliati nel diagramma');
  assert(xml.includes('Te1/0/1 ↔ bond0 | 4 × 10G') && xml.includes('source="n-nswdio" target="n-nsvdio"'), 'cavo sbagliato nel diagramma');
  const parsed = await page.evaluate((text) => new DOMParser().parseFromString(text, 'application/xml').querySelector('parsererror') === null, xml);
  assert(parsed, 'il diagramma non e\' XML valido');
  // JSON: gli stessi dati degli appunti della mappa
  await page.click('.dm-tool:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Dati della mappa (JSON)")');
  sent = (await messages()).filter((x) => x.t === 'export');
  const data = JSON.parse(sent[0].text);
  assert(sent[0].format === 'json' && data.ducknoteMap === 1 && data.nodes.length === 6 && data.links.length === 4 && data.zones.length === 1, sent[0].text.slice(0, 200));
});

await check('persone: aggiunte nella libreria, «Di chi» nella scheda, a casa col telefono, filtro, rinomina e annulla', async () => {
  await reset({ v: 1, current: 'mppl', maps: [{ id: 'mppl', name: 'Persone', nodes: [
    { id: 'nphppl', kind: 'phone', name: 'iPhone di Marta', host: '10.0.0.31', x: 0, y: 0 },
    { id: 'nlpppl', kind: 'laptop', name: 'Portatile', host: '10.0.0.32', x: 320, y: 0 },
    { id: 'nsvppl', kind: 'server', name: 'Server', host: '10.0.0.2', x: 640, y: 0 },
  ], links: [], zones: [], view: { x: 200, y: 260, k: 0.8 } }] });
  await page.evaluate(() => dm.hosts([{ key: '10.0.0.31', ip: '10.0.0.31', state: 'up' }, { key: '10.0.0.32', ip: '10.0.0.32', state: 'up' }, { key: '10.0.0.2', ip: '10.0.0.2', state: 'up' }]));
  await page.click('.dm-library-tabs button:has-text("Persone")');
  for (const name of ['Marta', 'Luca']) {
    await page.fill('[data-field="person-name"]', name);
    await page.keyboard.press('Enter');
  }
  let m = await map();
  assert(m.people.map((one) => one.name).join(',') === 'Marta,Luca', JSON.stringify(m.people));
  // «Di chi» nella scheda: una persona che c'e', e una nuova scritta li'
  await clickNode('nphppl');
  await page.click('.dm-inspector .dm-owner');
  await page.fill('[data-field="owner-search"]', 'mar');
  await page.keyboard.press('Enter');
  await clickNode('nlpppl');
  await page.click('.dm-inspector .dm-owner');
  await page.fill('[data-field="owner-search"]', 'Giulia');
  await page.keyboard.press('Enter');
  m = await map();
  const marta = m.people.find((one) => one.name === 'Marta');
  const giulia = m.people.find((one) => one.name === 'Giulia');
  assert(giulia && m.nodes.find((n) => n.id === 'nphppl').owner === marta.id && m.nodes.find((n) => n.id === 'nlpppl').owner === giulia.id, JSON.stringify(m));
  // a casa: il telefono di Marta risponde; Giulia ha solo un portatile (non si sa); Luca nessun apparato
  await page.click('.dm-library-tabs button:has-text("Persone")');
  const dots = await page.$$eval('.dm-people .dm-person', (els) => Object.fromEntries(els.map((el) => [el.querySelector('.dm-person-name')?.textContent, el.querySelector('.dm-person-dot').className])));
  assert(dots.Marta.includes('home') && dots.Giulia.includes('unknown') && dots.Luca.includes('unknown'), JSON.stringify(dots));
  // un clic su Marta: solo i suoi apparati accesi, e l'elenco sotto di lei
  await page.click(`.dm-person[data-person="${marta.id}"] .dm-person-head`);
  await frame();
  const dim = await page.$$eval('.dm-node', (els) => Object.fromEntries(els.map((el) => [el.dataset.id, el.classList.contains('dim')])));
  assert(!dim.nphppl && dim.nlpppl && dim.nsvppl, JSON.stringify(dim));
  assert((await page.textContent(`.dm-person[data-person="${marta.id}"]`)).includes('iPhone di Marta'), 'manca l elenco dei suoi apparati');
  assert((await page.textContent('.dm-statusline')).includes('Solo di Marta'), await page.textContent('.dm-statusline'));
  await page.click('.dm-status-link:has-text("Solo di Marta")');
  await frame();
  assert(!(await page.evaluate(() => document.querySelector('[data-id="nsvppl"]').classList.contains('dim'))), 'il filtro resta');
  // rinomina e togli (i suoi apparati restano, di nessuno); Annulla la riporta
  await page.hover(`.dm-person[data-person="${giulia.id}"]`);
  await page.click(`.dm-person[data-person="${giulia.id}"] button[aria-label="Rinomina Giulia"]`);
  await page.fill('[data-field="person-rename"]', 'Giulia R.');
  await page.keyboard.press('Enter');
  assert((await map()).people.some((one) => one.name === 'Giulia R.'), 'non si rinomina');
  await page.hover(`.dm-person[data-person="${giulia.id}"]`);
  await page.click(`.dm-person[data-person="${giulia.id}"] button[aria-label="Togli Giulia R."]`);
  await page.click('.dm-ask button:has-text("Togli")');
  m = await map();
  assert(!m.people.some((one) => one.id === giulia.id) && m.nodes.find((n) => n.id === 'nlpppl').owner === '', JSON.stringify(m));
  await page.keyboard.press(`${mod}+z`);
  m = await map();
  assert(m.people.some((one) => one.id === giulia.id) && m.nodes.find((n) => n.id === 'nlpppl').owner === giulia.id, 'Annulla non la riporta');
  // in vista: il riquadro Persone a destra
  await page.click('.dm-edit-toggle');
  await frame();
  assert(await page.isVisible('.dm-over-people'), 'manca il riquadro Persone in vista');
  assert((await page.textContent('.dm-over-people')).includes('Marta'), await page.textContent('.dm-over-people'));
  // l'inventario CSV dice di chi e'
  await messages();
  await page.click('.dm-tool:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Inventario apparati")');
  const csv = (await messages()).find((x) => x.t === 'export');
  const col = csv.header.indexOf('Di chi');
  assert(col >= 0 && csv.rows.find((row) => row[0] === 'iPhone di Marta')[col] === 'Marta', JSON.stringify(csv));
  assert(csv.header.indexOf('Seriale') === csv.header.indexOf('Marca e modello') + 1 && csv.header.includes('Firmware'), JSON.stringify(csv.header));
});

await check('Wake-on-LAN: il tasto di accensione per un apparato col MAC che non risponde', async () => {
  await reset({ v: 1, current: 'mwol', maps: [{ id: 'mwol', name: 'Accendi', nodes: [
    { id: 'npcwol', kind: 'pc', name: 'PC ufficio', host: '10.0.0.40', mac: '00:11:22:aa:bb:40', x: 0, y: 0 },
    { id: 'nupwol', kind: 'pc', name: 'PC acceso', host: '10.0.0.41', mac: '00:11:22:aa:bb:41', x: 320, y: 0 },
    { id: 'nnomac', kind: 'pc', name: 'Senza MAC', host: '10.0.0.42', x: 0, y: 260 },
  ], links: [], zones: [], view: { x: 200, y: 260, k: 0.8 } }] });
  await page.evaluate(() => dm.hosts([{ key: '10.0.0.40', ip: '10.0.0.40', state: 'down' }, { key: '10.0.0.41', ip: '10.0.0.41', state: 'up' }, { key: '10.0.0.42', ip: '10.0.0.42', state: 'down' }]));
  await clickNode('nupwol');
  assert(!(await page.isVisible('.dm-inspector .dm-wake')), 'il tasto c\'e\' per un apparato acceso');
  await clickNode('nnomac');
  assert((await page.inputValue('.dm-inspector [data-field="host"]')) === '10.0.0.42', 'la scheda non e\' quella di «Senza MAC»');
  assert(!(await page.isVisible('.dm-inspector .dm-wake')), 'il tasto c\'e\' senza MAC');
  await clickNode('npcwol');
  await messages();
  await page.click('.dm-inspector .dm-wake');
  const sent = (await messages()).filter((x) => x.t === 'wake');
  assert(sent.length === 1 && sent[0].mac === '00:11:22:aa:bb:40' && sent[0].host === '10.0.0.40' && sent[0].name === 'PC ufficio', JSON.stringify(sent));
});

await check('avvisi: segno giallo o rosso sulle schede, motivo e consiglio, Usa e Ignora, elenco in basso', async () => {
  await reset({ v: 1, current: 'mwarn', maps: [{ id: 'mwarn', name: 'Avvisi', vlans: [{ id: 10, name: 'Server' }], nodes: [
    { id: 'nrtw', kind: 'router', name: 'Router', host: '10.1.0.1', x: 300, y: -240 },
    { id: 'nswa', kind: 'switch', name: 'Switch A', host: '10.1.0.2', x: 300, y: 0 },
    { id: 'nnasw', kind: 'nas', name: 'NAS', host: '10.1.0.10', exposed: true, expose: '443, 23', url: 'http://nas.example.com', x: -60, y: 260 },
    { id: 'ncamw', kind: 'camera', name: 'Telecamera', host: '10.1.0.20', x: 300, y: 260 },
    { id: 'npcw', kind: 'pc', name: 'PC', host: '10.1.0.30', mac: '00:11:22:aa:bb:30', x: 660, y: 260 },
    { id: 'ndupw', kind: 'server', name: 'Doppione', host: '10.1.0.10', x: 1020, y: 260 },
  ], links: [
    { id: 'lw1', a: 'nrtw', b: 'nswa', kind: 'eth', speed: '100M' },
    { id: 'lw2', a: 'nswa', b: 'npcw', kind: 'eth', speed: '100M' },
    { id: 'lw3', a: 'nswa', b: 'ncamw', kind: 'eth', speed: '100M' },
  ], zones: [{ id: 'zw1', name: 'Casa', cidr: '10.1.0.0/24', x: -120, y: -320, w: 1440, h: 760 }], view: { x: 160, y: 300, k: 0.55 } }] });
  const soon = new Date(Date.now() + 6 * 86400000);
  const day = `${soon.getFullYear()}-${String(soon.getMonth() + 1).padStart(2, '0')}-${String(soon.getDate()).padStart(2, '0')}`;
  await page.evaluate((tls) => dm.hosts([
    { key: '10.1.0.1', ip: '10.1.0.1', state: 'up', ports: [53, 80], tls },
    { key: '10.1.0.2', ip: '10.1.0.2', state: 'up', ports: [22, 23] },
    { key: '10.1.0.10', ip: '10.1.0.10', state: 'up', ports: [23, 443], tls: '2020-01-31' },
    { key: '10.1.0.20', ip: '10.1.0.20', state: 'up', ports: [554] },
    { key: '10.1.0.30', ip: '10.1.0.30', state: 'down' },
    { key: '10.1.0.57', ip: '10.1.0.57', state: 'up', mac: '00-11-22-AA-BB-30' },
  ]), day);
  await frame();
  // i segni: rosso sul NAS (esposto con Telnet, certificato scaduto), gialli altrove, col numero se piu' d'uno
  assert(await page.isVisible('[data-id="nnasw"] .dm-node-warn.red'), 'manca il segno rosso sul NAS');
  assert((await page.textContent('[data-id="nswa"] .dm-node-warn.yellow text')).trim() === '2', 'lo switch ha Telnet e il cavo lento');
  // il doppione ha lo stesso indirizzo del NAS: della scansione eredita Telnet e il certificato
  assert((await page.textContent('[data-id="ndupw"] .dm-node-warn.red text')).trim() === '3', 'il doppione');
  assert(await page.isVisible('[data-id="ncamw"] .dm-node-warn.yellow'), 'la telecamera nella rete dei server');
  assert(!(await page.isVisible('[data-id="ncamw"] .dm-node-warn.red')), 'la telecamera non e da rosso');
  const status = (await page.textContent('.dm-status-warn.red')).trim();
  assert(status === '14 avvisi', status);

  // la scheda del PC: cavo a 100 e indirizzo cambiato, con «Usa ...»
  await clickNode('npcw');
  assert(await page.isVisible('.dm-inspector .dm-alert[data-rule="moved"]'), 'manca l avviso dell indirizzo cambiato');
  assert((await page.textContent('.dm-inspector .dm-alert[data-rule="slow-link"]')).includes('Cavo a 100 Mbit/s'), 'manca il cavo lento');
  await page.click('.dm-inspector .dm-alert[data-rule="moved"] button:has-text("Usa 10.1.0.57")');
  assert((await map()).nodes.find((n) => n.id === 'npcw').host === '10.1.0.57', 'Usa non ha cambiato l indirizzo');
  await frame();
  assert(!(await page.isVisible('.dm-inspector .dm-alert[data-rule="moved"]')), 'l avviso resta dopo Usa');

  // la scheda del NAS: i rossi prima, il consiglio, poi Ignora (scritto nella mappa) e Annulla
  await clickNode('nnasw');
  const rules = await page.$$eval('.dm-inspector .dm-alert', (els) => els.map((el) => `${el.dataset.rule}:${el.classList.contains('red') ? 'red' : 'yellow'}`));
  assert(rules.join(',') === 'exposed-insecure:red,cert-expired:red,public-http:yellow,same-host:yellow', rules.join(','));
  assert((await page.textContent('.dm-inspector .dm-alert[data-rule="exposed-insecure"]')).includes('Esposto su Internet con Telnet'), 'il motivo');
  assert((await page.textContent('.dm-inspector .dm-alert[data-rule="same-host"]')).includes('«Doppione»'), 'con chi ha lo stesso indirizzo');
  await page.click('.dm-inspector .dm-alert[data-rule="cert-expired"] .dm-alert-mute');
  assert((await map()).nodes.find((n) => n.id === 'nnasw').mute.join() === 'cert-expired', 'Ignora non e scritto');
  assert(await page.isVisible('.dm-inspector .dm-alert.muted[data-rule="cert-expired"]'), 'l ignorato non resta sbiadito');
  await frame();
  assert((await page.textContent('.dm-status-warn')).trim() === '12 avvisi', 'gli avvisi contano ancora gli ignorati o l indirizzo cambiato');
  await page.keyboard.press(`${mod}+z`);
  assert((await map()).nodes.find((n) => n.id === 'nnasw').mute.length === 0, 'Annulla non toglie Ignora');

  // l'elenco in basso: i rossi prima; un clic porta all'apparato e ne apre la scheda
  await page.click('.dm-status-warn');
  const first = await page.$$eval('.dm-warn-pop .dm-warn-row', (els) => els.map((el) => `${el.classList.contains('red') ? 'R' : 'Y'} ${el.querySelector('.dm-warn-name').textContent}`));
  assert(first.slice(0, 3).join() === 'R Doppione,R NAS,R NAS' && first.slice(3).every((row) => row.startsWith('Y')), first.join(' | '));
  await page.click('.dm-warn-pop .dm-warn-row:has-text("Telecamera")');
  assert(await page.isVisible('.dm-inspector .dm-alert[data-rule="iot-servers"]'), 'l elenco non ha aperto la telecamera');
  assert((await page.textContent('.dm-inspector .dm-alert[data-rule="iot-servers"]')).includes('Nella stessa rete di «NAS», «PC» e un altro'), await page.textContent('.dm-inspector .dm-alert[data-rule="iot-servers"]'));

  // in sola vista: niente Ignora e niente Usa, gli ignorati spariscono
  await clickNode('nnasw');
  await page.click('.dm-inspector .dm-alert[data-rule="public-http"] .dm-alert-mute');
  await page.click('.dm-edit-toggle');
  await clickNode('nnasw');
  assert(!(await page.isVisible('.dm-inspector .dm-alert-mute')), 'Ignora in sola vista');
  assert(!(await page.isVisible('.dm-inspector .dm-alert[data-rule="public-http"]')), 'l ignorato si vede in sola vista');
  assert(await page.isVisible('.dm-inspector .dm-alert[data-rule="exposed-insecure"]'), 'gli avvisi spariscono in sola vista');
  await page.click('.dm-edit-toggle');
});

await check('SNMP: lettura nella scheda, proposte di collegamento, Applica tutte in un Annulla, traffico sui cavi', async () => {
  // la mappa sbaglia: il NAS sta sotto il router, ma LLDP lo vede sulla Gi1/0/2 dello switch; il PC
  // non e' collegato e la tabella MAC lo vede sulla Gi1/0/3; il cavo router-switch non ha porte
  await reset({ v: 1, current: 'msnmp', maps: [{ id: 'msnmp', name: 'SNMP', nodes: [
    { id: 'nrts', kind: 'router', name: 'Router', host: '10.2.0.1', x: 300, y: -260 },
    { id: 'nsws', kind: 'switch', name: 'Switch', host: '10.2.0.2', snmp: true, x: 300, y: 0 },
    { id: 'nnass', kind: 'nas', name: 'NAS', host: '10.2.0.20', x: -60, y: 260 },
    { id: 'npcs', kind: 'pc', name: 'PC', host: '10.2.0.30', mac: '00:11:22:aa:bb:31', x: 560, y: 260 },
  ], links: [
    { id: 'ls1', a: 'nrts', b: 'nsws', kind: 'eth' },
    { id: 'ls2', a: 'nrts', b: 'nnass', kind: 'eth' },
  ], zones: [], view: { x: 140, y: 260, k: 0.7 } }] });

  // la lettura parte da sola per gli apparati con l'interruttore acceso
  const asked = [];
  for (let i = 0; i < 30 && !asked.some((x) => x.t === 'snmp'); i++) {
    asked.push(...await messages());
    await page.waitForTimeout(100);
  }
  const first = asked.filter((x) => x.t === 'snmp');
  assert(first.length === 1 && first[0].host === '10.2.0.2', JSON.stringify(first));
  await clickNode('nsws');
  assert((await page.textContent('.dm-inspector .dm-snmp-text')).trim() === 'Lettura in corso…', await page.textContent('.dm-inspector .dm-snmp-text'));

  const report = {
    ok: true, address: '10.2.0.2', name: 'sw-core', version: 'v2c', window: 120,
    interfaces: [
      { index: 1, name: 'Gi1/0/1', descr: 'GigabitEthernet1/0/1', alias: 'uplink', type: 6, speed: 1000, up: true, inBps: 1e6, outBps: 1e7 },
      { index: 2, name: 'Gi1/0/2', descr: 'GigabitEthernet1/0/2', type: 6, speed: 1000, up: true, inBps: 2e7, outBps: 3e8 },
      { index: 3, name: 'Gi1/0/3', descr: 'GigabitEthernet1/0/3', type: 6, speed: 100, up: true, inBps: 5e5, outBps: 95e6 },
      { index: 4, name: 'Gi1/0/4', descr: 'GigabitEthernet1/0/4', type: 6, speed: 1000, up: false },
      { index: 49, name: 'Te1/1/1', descr: 'TenGigabitEthernet1/1/1', type: 6, speed: 10000, up: false },
      { index: 100, name: 'Vlan1', descr: 'Vlan1', type: 53, speed: 1000, up: true },
    ],
    neighbors: [{ ifIndex: 2, port: 'Gi1/0/2', protocol: 'lldp', name: 'nas.example.local', mac: '', address: '10.2.0.20', remotePort: 'eth0' }],
    macs: { 1: ['00:11:22:aa:bb:01'], 3: ['00:11:22:aa:bb:31'] },
    arp: { '10.2.0.1': '00:11:22:aa:bb:01' },
  };
  await page.evaluate((r) => dm.snmp('10.2.0.2', r), report);
  await frame();
  const title = (await page.textContent('.dm-inspector .dm-snmp-title')).trim();
  assert(/^Letta alle \d\d:\d\d$/.test(title), title);
  const detail = (await page.textContent('.dm-inspector .dm-snmp-detail')).trim();
  assert(detail === 'sw-core · 6 interfacce · 1 vicino · 2 MAC', detail);

  // le proposte, tutte in un posto sopra Rete: il nome, il pannello, i due cavi che mancano (con
  // dove sta il NAS ora), le porte del cavo che c'e'. Il nome una volta sola, non anche nella scheda
  const offers = () => page.$$eval('.dm-inspector .dm-snmp-offer', (els) => els.map((el) => [
    el.querySelector('.dm-snmp-offer-title').textContent,
    el.querySelector('.dm-snmp-offer-detail').textContent,
    el.querySelector('.dm-snmp-offer-hint')?.textContent ?? '',
    el.querySelector('button').textContent,
  ].join(' | ')));
  const all = await offers();
  assert(all.join('\n') === [
    'Nome: «sw-core» | Lo dice SNMP |  | Rinomina',
    'Pannello: 4 porte e 1 SFP | Dalle interfacce lette via SNMP |  | Usa',
    'Collega «NAS» | Gi1/0/2 ↔ eth0 · LLDP | Sulla mappa sta sotto «Router» | Collega',
    'Collega «PC» | Gi1/0/3 · tabella MAC |  | Collega',
    'Cavo con «Router» | Gi1/0/1 · 1G · tabella MAC |  | Completa',
  ].join('\n'), all.join('\n'));
  assert((await page.textContent('.dm-inspector .dm-offers-sect .dm-offers-count')).trim() === '5', 'manca il conto delle proposte');
  const sections = await page.$$eval('.dm-inspector .dm-sect:not([hidden]) > .dm-sect-head > span:first-child', (els) => els.map((el) => el.textContent));
  assert(sections.join(' | ').startsWith('Proposte | Rete | Apparato') && sections.includes('Lettura'), sections.join(' | '));
  const ports = await page.$$eval('.dm-inspector .dm-snmp-port', (els) => els.map((el) => `${el.querySelector('.dm-snmp-port-name').textContent}: ${el.querySelector('.dm-snmp-port-rate').textContent}`));
  // la porta verso il router (sta sopra) si legge come il suo cavo: ↓ entra nello switch
  assert(ports.join(' | ') === 'Gi1/0/2: ↓ 300 ↑ 20 Mbit/s | Gi1/0/3: ↓ 95 Mbit/s ↑ 500 kbit/s | Gi1/0/1uplink: ↓ 1 ↑ 10 Mbit/s', ports.join(' | '));

  // il traffico sul cavo router-switch, visto dallo switch (che sta sotto): ↓ entra nella sua porta
  assert((await page.textContent('.dm-link-labels[data-id="ls1"] .dm-link-traffic')).trim() === '↓ 1 ↑ 10 Mbit/s', 'traffico sul cavo router-switch');
  assert((await page.textContent('.dm-link[data-id="ls1"] > title')).includes('sulla porta Gi1/0/1 di «Switch»'), 'il titolo del cavo non racconta il traffico');
  assert(!(await page.isVisible('.dm-link-labels[data-id="ls2"] .dm-link-traffic')), 'traffico su un cavo che nessuno misura');

  // una proposta sola, poi Annulla
  await page.click('.dm-inspector .dm-snmp-offer[data-key="link:npcs"] button');
  let m = await map();
  const pc = m.links.find((l) => [l.a, l.b].includes('npcs'));
  assert(pc && pc.a === 'nsws' && pc.pa === 'Gi1/0/3' && pc.speed === '100M' && pc.kind === 'eth', JSON.stringify(m.links));
  assert((await offers()).length === 4, 'la proposta applicata resta');
  await page.keyboard.press(`${mod}+z`);
  assert((await map()).links.length === 2, 'Annulla non toglie il cavo proposto');

  // Applica tutte: un passo solo di Annulla
  await page.click('.dm-inspector .dm-offers-sect button:has-text("Applica tutte")');
  m = await map();
  const sw = m.nodes.find((n) => n.id === 'nsws');
  const nas = m.links.find((l) => l.a === 'nsws' && l.b === 'nnass');
  const uplink = m.links.find((l) => l.id === 'ls1');
  assert(sw.ports === 4 && sw.sfp === 1 && sw.name === 'sw-core', JSON.stringify(sw));
  assert(nas && nas.pa === 'Gi1/0/2' && nas.pb === 'eth0' && nas.speed === '1G', JSON.stringify(m.links));
  assert(m.links.some((l) => l.a === 'nsws' && l.b === 'npcs' && l.pa === 'Gi1/0/3'), JSON.stringify(m.links));
  assert(uplink.pb === 'Gi1/0/1' && uplink.speed === '1G' && !uplink.pa, JSON.stringify(uplink));
  assert(m.links.some((l) => l.id === 'ls2'), 'il cavo vecchio del NAS lo toglie chi guarda, non la proposta');
  assert((await page.textContent('.dm-statusline')).includes('Fatto: 2 cavi nuovi e 3 correzioni'), await page.textContent('.dm-statusline'));
  await frame();
  assert((await offers()).length === 0 && !(await page.isVisible('.dm-inspector .dm-offers-sect')), 'restano proposte dopo Applica tutte');
  // ora le porte sono scritte sui cavi: il traffico di ognuno dalla sua porta, rosso il PC al 95% dei suoi 100 Mbit/s
  const flows = await page.$$eval('.dm-link-labels .dm-link-traffic', (els) => els.filter((el) => el.style.display !== 'none' && el.textContent).map((el) => `${el.textContent}${el.classList.contains('red') ? ' red' : ''}`).sort());
  assert(flows.join(' | ') === '↓ 1 ↑ 10 Mbit/s | ↓ 300 ↑ 20 Mbit/s | ↓ 95 Mbit/s ↑ 500 kbit/s red', flows.join(' | '));
  await page.keyboard.press(`${mod}+z`);
  m = await map();
  assert(m.links.length === 2 && !m.nodes.find((n) => n.id === 'nsws').ports && !m.links.find((l) => l.id === 'ls1').pb && m.nodes.find((n) => n.id === 'nsws').name === 'Switch', 'un Annulla non toglie tutto');

  // una lettura andata male: il motivo in rosso, niente proposte e niente traffico; «Leggi adesso» richiede
  await page.evaluate(() => dm.snmp('10.2.0.2', { ok: false, error: 'Nessuna risposta SNMP: controlla la community.', failure: 'noanswer' }));
  await frame();
  assert(await page.isVisible('.dm-inspector .dm-snmp-state.bad'), 'l errore non e in rosso');
  assert((await page.textContent('.dm-inspector .dm-snmp-title')).trim() === 'La lettura non è riuscita', 'non dice che la lettura non e riuscita');
  assert((await page.textContent('.dm-inspector .dm-snmp-detail')).trim() === 'Nessuna risposta SNMP: controlla la community. Chiesta con l\'SNMP predefinito delle Impostazioni (v2c).', await page.textContent('.dm-inspector .dm-snmp-detail'));
  assert((await offers()).length === 0 && !(await page.isVisible('.dm-link-labels[data-id="ls1"] .dm-link-traffic')), 'proposte o traffico da una lettura fallita');
  await messages();
  assert((await page.getAttribute(readButton, 'title')) === 'Legge adesso l\'apparato via SNMP e completa la scheda con quello che dice: porte e SFP, modello, firmware e seriale', await page.getAttribute(readButton, 'title'));
  await page.click(readButton);
  assert(JSON.stringify((await messages()).filter((x) => x.t === 'snmp')) === '[{"t":"snmp","host":"10.2.0.2"}]', 'Leggi l apparato non chiede la lettura');
  assert((await page.textContent('.dm-inspector .dm-snmp-text')).trim() === 'Lettura in corso…', 'non dice che sta leggendo');
  assert(await page.isDisabled(readButton) && (await page.textContent(readButton)).trim() === 'Lettura in corso…', 'una seconda lettura mentre la prima e in giro');

  // l'interruttore: spento dice cosa fa, acceso chiede subito la lettura; il PC non ha la sezione
  await clickNode('nnass');
  assert((await page.textContent('.dm-inspector .dm-snmp-title')).trim() === 'Spenta', 'spento non lo dice');
  assert((await page.textContent('.dm-inspector .dm-snmp-detail')).includes('LLDP e CDP'), 'spento non dice cosa fa');
  assert(!(await page.isVisible(readButton)), 'Leggi l apparato con la lettura spenta');
  await page.click('.dm-inspector button[aria-label="Lettura ogni 10 minuti"]');
  assert((await map()).nodes.find((n) => n.id === 'nnass').snmp === true, 'l interruttore non e scritto');
  assert(JSON.stringify((await messages()).filter((x) => x.t === 'snmp')) === '[{"t":"snmp","host":"10.2.0.20"}]', 'acceso non chiede la lettura');
  await clickNode('npcs');
  assert(!(await page.isVisible('.dm-inspector .dm-snmp')), 'un PC non si legge via SNMP');

  // in sola vista: la lettura si vede, le proposte no
  await page.evaluate((r) => dm.snmp('10.2.0.2', r), report);
  await page.click('.dm-edit-toggle');
  await clickNode('nsws');
  assert((await page.textContent('.dm-inspector .dm-snmp-detail')).startsWith('sw-core'), 'in sola vista la lettura non si vede');
  assert(!(await page.isVisible('.dm-inspector .dm-snmp-offer')), 'proposte in sola vista');
  assert(await page.isDisabled('.dm-inspector button[aria-label="Lettura ogni 10 minuti"]'), 'l interruttore si tocca in sola vista');
  assert((await page.textContent('.dm-inspector .dm-read-via')).trim() === 'Automatico' && !(await page.isVisible('.dm-inspector .dm-proto')), 'in sola vista l accesso si dice, il protocollo non si sceglie');
  await page.click('.dm-edit-toggle');
});

await check('SNMP: la UDM SE con le sue 11 porte (non 48), scheda, VLAN, cavi sulle prese giuste', async () => {
  // una UDM SE messa sulla mappa con 48 porte (le interfacce virtuali contate come prese), uno
  // switch UniFi su eth3 (LLDP, con modello e seriale), un NAS sulla SFP+ LAN (tabella MAC), un
  // access point gia' collegato a eth5 senza VLAN
  await reset({ v: 1, current: 'mudm', maps: [{ id: 'mudm', name: 'Casa', nodes: [
    { id: 'nudm', kind: 'other', name: 'Apparato', host: '10.3.0.1', snmp: true, ports: 48, x: 0, y: 0 },
    { id: 'nusw', kind: 'switch', name: 'Switch', host: '10.3.0.2', x: -300, y: 300 },
    { id: 'nnas3', kind: 'nas', name: 'Archivio', host: '10.3.0.20', x: 0, y: 300 },
    { id: 'nap3', kind: 'ap', name: 'AP', host: '10.3.0.5', x: 300, y: 300 },
  ], links: [
    { id: 'lap3', a: 'nudm', b: 'nap3', kind: 'eth', pa: 'eth5' },
  ], zones: [], view: { x: 300, y: 200, k: 0.6 } }] });
  for (let i = 0; i < 30 && !(await messages()).some((x) => x.t === 'snmp'); i++) await page.waitForTimeout(100);
  await clickNode('nudm');

  const eth = (n) => ({ index: n + 2, name: `eth${n}`, descr: `eth${n}`, type: 6, speed: n >= 9 ? 10000 : 1000, up: n === 3 || n === 5 || n === 10 });
  const report = {
    ok: true, address: '10.3.0.1', name: 'UDM-SE', version: 'v3', window: 120, location: 'Sitting on the Dock of the Bay',
    vendor: 'Ubiquiti', model: 'UDM-SE', serial: '245A4C000001', firmware: '4.0.6', kind: 'router', capabilities: ['router'],
    portsFrom: 'catalog',
    ports: [
      ...[0, 1, 2, 3, 4, 5, 6, 7].map((n) => ({ index: n + 2, kind: 'rj45', number: n + 1, label: String(n + 1), role: 'lan' })),
      { index: 10, kind: 'rj45', number: 9, label: 'WAN', role: 'wan' },
      { index: 11, kind: 'sfp', number: 1, label: 'SFP+ WAN', role: 'wan' },
      { index: 12, kind: 'sfp', number: 2, label: 'SFP+ LAN', role: 'lan' },
    ],
    interfaces: [
      { index: 1, name: 'lo', descr: 'lo', type: 24, speed: 10, up: true },
      ...[0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10].map(eth),
      { index: 13, name: 'br0', descr: 'br0', type: 6, speed: 1000, up: true },
      { index: 14, name: 'switch0', descr: 'switch0', type: 6, speed: 1000, up: true },
    ],
    neighbors: [{ ifIndex: 5, port: 'eth3', protocol: 'lldp', name: 'USW-24-PoE', mac: '', address: '10.3.0.2', remotePort: 'Port 25',
      capabilities: ['bridge'], vendor: 'Ubiquiti', model: 'USW-24-PoE', serial: '245A4C000002', firmware: '7.0.50' }],
    macs: { 12: ['00:11:22:aa:cc:20'] },
    arp: { '10.3.0.20': '00:11:22:aa:cc:20' },
    vlans: [{ id: 1, name: 'default' }, { id: 10, name: 'Uffici' }, { id: 20, name: 'VLAN0020' }],
    portVlans: { 5: { untagged: 1, tagged: [10, 20] }, 7: { untagged: 30, tagged: [] }, 12: { untagged: 10, tagged: [] } },
  };
  report.interfaces.find((one) => one.index === 12).inBps = 4e8;
  report.interfaces.find((one) => one.index === 12).outBps = 2e7;
  await page.evaluate((r) => dm.snmp('10.3.0.1', r), report);
  await frame();
  const title = (await page.textContent('.dm-inspector .dm-snmp-title')).trim();
  assert(/^Letta alle \d\d:\d\d \(SNMPv3\)$/.test(title), title);
  const detail = (await page.textContent('.dm-inspector .dm-snmp-detail')).trim();
  assert(detail === 'UDM-SE · Ubiquiti UDM-SE · 11 porte · 1 vicino · 1 MAC · 3 VLAN', detail);

  const offers = () => page.$$eval('.dm-inspector .dm-snmp-offer', (els) => els.map((el) => [
    el.querySelector('.dm-snmp-offer-title').textContent,
    el.querySelector('.dm-snmp-offer-detail').textContent,
    el.querySelector('.dm-snmp-offer-hint')?.textContent ?? '',
    el.querySelector('button').textContent,
  ].join(' | ')));
  const all = await offers();
  assert(all.join('\n') === [
    'Nome: «UDM-SE» | Lo dice SNMP |  | Rinomina',
    'Scheda: modello, tipo, seriale, firmware | Ubiquiti UDM-SE · Router · S/N 245A4C000001 · firmware 4.0.6 · SNMP |  | Completa',
    'Scheda di «Switch»: modello, nome, seriale, firmware | Ubiquiti USW-24-PoE · USW-24-PoE · S/N 245A4C000002 · firmware 7.0.50 · LLDP |  | Completa',
    'Pannello: 9 porte e 2 SFP (ora 48) | Dal modello Ubiquiti UDM-SE | I cavi sulle porte che non ci sono più restano, col loro nome | Usa',
    '2 VLAN nella mappa | 10 Uffici · 20 · configurate sull\'apparato |  | Aggiungi',
    'Collega «Archivio» | sfp2 (SFP+ LAN) · VLAN 10 · tabella MAC |  | Collega',
    'Collega «Switch» | eth3 (4) ↔ Port 25 · VLAN 1,10,20 · LLDP |  | Collega',
    'VLAN sul cavo con «AP» | eth5 30 · SNMP |  | Completa',
  ].join('\n'), all.join('\n'));

  await page.click('.dm-inspector .dm-offers-sect button:has-text("Applica tutte")');
  const m = await map();
  const udm = m.nodes.find((n) => n.id === 'nudm');
  assert(udm.kind === 'router' && udm.name === 'UDM-SE' && udm.model === 'Ubiquiti UDM-SE' && udm.serial === '245A4C000001' && udm.firmware === '4.0.6', JSON.stringify(udm));
  assert(udm.ports === 9 && udm.sfp === 2 && udm.place === '', JSON.stringify(udm));
  const usw = m.nodes.find((n) => n.id === 'nusw');
  assert(usw.kind === 'switch' && usw.name === 'USW-24-PoE' && usw.model === 'Ubiquiti USW-24-PoE' && usw.serial === '245A4C000002' && usw.firmware === '7.0.50', JSON.stringify(usw));
  assert(JSON.stringify(m.vlans.map((v) => [v.id, v.name])) === '[[10,"Uffici"],[20,""]]', JSON.stringify(m.vlans));
  const toSwitch = m.links.find((l) => l.a === 'nudm' && l.b === 'nusw');
  const toNas = m.links.find((l) => l.a === 'nudm' && l.b === 'nnas3');
  assert(toSwitch && toSwitch.pa === 'eth3' && toSwitch.pb === 'Port 25' && toSwitch.vlan === '1,10,20' && toSwitch.speed === '1G', JSON.stringify(toSwitch));
  assert(toNas && toNas.pa === 'sfp2' && toNas.vlan === '10' && toNas.speed === '10G', JSON.stringify(toNas));
  assert(m.links.find((l) => l.id === 'lap3').vlan === '30', 'la VLAN del cavo dell AP');
  assert((await page.textContent('.dm-statusline')).includes('Fatto: 2 cavi nuovi, 2 VLAN nuove e 5 correzioni'), await page.textContent('.dm-statusline'));

  // i cavi stanno sulle prese giuste: eth3 la 4, eth5 la 6, sfp2 la seconda gabbia
  await frame();
  const asides = await page.$$eval('.dm-inspector .dm-sect-aside', (els) => els.map((el) => el.textContent));
  assert(asides.includes('8 libere su 11'), JSON.stringify(asides));
  const taken = await page.$$eval('.dm-inspector .dm-port-cell.on', (els) => els.map((el) => el.title).sort());
  // con lo stato letto via SNMP: accese, con la velocita' vera
  assert(JSON.stringify(taken) === JSON.stringify(['Porta 4: USW-24-PoE · VLAN 1,10,20 · 1G · accesa · 1 Gbit/s', 'Porta 6: AP · VLAN 30 · accesa · 1 Gbit/s', 'SFP 2: Archivio · VLAN 10 · 10G · accesa · 10 Gbit/s']), JSON.stringify(taken));
  // il traffico sul cavo del NAS si legge dalla SFP+ LAN (eth10), anche se il cavo dice sfp2
  assert((await page.textContent('.dm-link-labels[data-id="' + toNas.id + '"] .dm-link-traffic')).trim() === '↓ 20 ↑ 400 Mbit/s', 'traffico sul cavo del NAS');
  assert((await offers()).length === 0, 'restano proposte dopo Applica tutte');

  // la lettura dopo: il modello scritto sulla scheda va all'app, per riconoscere quello vero
  await messages();
  await page.click(readButton);
  assert(JSON.stringify((await messages()).filter((x) => x.t === 'snmp')) === '[{"t":"snmp","host":"10.3.0.1","model":"Ubiquiti UDM-SE"}]', 'il modello non va all app');

  // Annulla: tutto in un passo
  await page.keyboard.press(`${mod}+z`);
  const back = await map();
  assert(back.nodes.find((n) => n.id === 'nudm').ports === 48 && back.links.length === 1 && (back.vlans ?? []).length === 0 && !back.links[0].vlan, 'un Annulla non toglie tutto');
});

await check('SNMP: porte accese, spente, disattivate, con errori e in half duplex (prese, riquadro, sezione Porte, avvisi, esportazione)', async () => {
  // uno switch letto con 8 porte e 2 SFP; sulla mappa: il PC sulla 1 (errori), il portatile sulla 2
  // (spenta), la stampante sulla 3 (disattivata), l'AP sulla 4 (half duplex), il router sulla SFP 1
  // (errori vecchi, nessuno nuovo). La 5 e' accesa senza cavo e con tanti errori, la SFP 2 non ha
  // il modulo. Il router si legge senza pannello: le sue prese si trovano dai nomi sui cavi.
  await reset({ v: 1, current: 'mports', maps: [{ id: 'mports', name: 'Porte', nodes: [
    { id: 'nsws', kind: 'switch', name: 'Switch', host: '10.4.0.2', snmp: true, ports: 8, sfp: 2, x: 0, y: 0 },
    { id: 'nrt4', kind: 'router', name: 'Router', host: '10.4.0.1', snmp: true, ports: 5, x: 0, y: -250 },
    { id: 'npc4', kind: 'pc', name: 'PC', host: '10.4.0.11', x: -330, y: 250 },
    { id: 'nlap4', kind: 'laptop', name: 'Portatile', host: '10.4.0.12', x: -110, y: 250 },
    { id: 'nprn4', kind: 'printer', name: 'Stampante', host: '10.4.0.13', x: 110, y: 250 },
    { id: 'nap4', kind: 'ap', name: 'AP', host: '10.4.0.14', x: 330, y: 250 },
    { id: 'nnas4', kind: 'nas', name: 'NAS', host: '10.4.0.20', x: 330, y: -250 },
  ], links: [
    { id: 'l41', a: 'nsws', b: 'npc4', kind: 'eth', pa: 'Gi1/0/1' },
    { id: 'l42', a: 'nsws', b: 'nlap4', kind: 'eth', pa: 'Gi1/0/2' },
    { id: 'l43', a: 'nsws', b: 'nprn4', kind: 'eth', pa: 'Gi1/0/3' },
    { id: 'l44', a: 'nsws', b: 'nap4', kind: 'eth', pa: 'Gi1/0/4' },
    { id: 'l45', a: 'nsws', b: 'nrt4', kind: 'eth', pa: 'Te1/0/1', pb: 'ether1' },
    { id: 'l46', a: 'nrt4', b: 'nnas4', kind: 'eth', pa: 'ether2' },
  ], zones: [], view: { x: 100, y: 330, k: 1 } }] });
  for (let i = 0; i < 30 && !(await messages()).some((x) => x.t === 'snmp'); i++) await page.waitForTimeout(100);

  const gi = (n, extra = {}) => ({ index: n, name: `Gi1/0/${n}`, descr: `GigabitEthernet1/0/${n}`, type: 6, speed: 1000, up: false, status: 2, admin: 1, ...extra });
  const switchReport = (fifth) => ({
    ok: true, address: '10.4.0.2', name: 'SW-PIANO1', version: 'v2c', window: 120, errorWindow: 120,
    vendor: 'Cisco', model: 'C9200L-8P', kind: 'switch', capabilities: ['bridge'],
    portsFrom: 'interfaces',
    ports: [
      ...[1, 2, 3, 4, 5, 6, 7, 8].map((n) => ({ index: n, kind: 'rj45', number: n, label: `Gi1/0/${n}` })),
      { index: 9, kind: 'sfp', number: 1, label: 'Te1/0/1' },
      { index: 10, kind: 'sfp', number: 2, label: 'Te1/0/2' },
    ],
    interfaces: [
      gi(1, { up: true, status: 1, since: 3 * 86400, duplex: 'full', inErrors: 40, outErrors: 0, newInErrors: 12, newOutErrors: 0 }),
      gi(2, { since: 1800 }),
      gi(3, { admin: 2, since: 40 }),
      gi(4, { up: true, status: 1, speed: 100, since: 600, duplex: 'half', inErrors: 0, outErrors: 0, newInErrors: 0, newOutErrors: 0 }),
      gi(5, { up: true, status: 1, since: 7200, duplex: 'full', inErrors: 240, outErrors: 0, newInErrors: fifth, newOutErrors: 0 }),
      gi(6), gi(7), gi(8, { status: 7 }),
      { index: 9, name: 'Te1/0/1', descr: 'TenGigabitEthernet1/0/1', type: 6, speed: 10000, up: true, status: 1, admin: 1, since: 12 * 86400, duplex: 'full', inErrors: 5000, outErrors: 0, newInErrors: 0, newOutErrors: 0 },
      { index: 10, name: 'Te1/0/2', descr: 'TenGigabitEthernet1/0/2', type: 6, speed: 0, up: false, status: 6, admin: 1, since: 0 },
      { index: 100, name: 'Vl1', descr: 'Vlan1', type: 53, speed: 1000, up: true, status: 1, admin: 1 },
    ],
  });
  const routerReport = {
    ok: true, address: '10.4.0.1', name: 'gw', version: 'v2c', window: 120, errorWindow: 120,
    vendor: 'MikroTik', kind: 'router', capabilities: ['router'],
    interfaces: [1, 2, 3, 4, 5].map((n) => ({ index: n, name: `ether${n}`, descr: `ether${n}`, type: 6, speed: 1000, up: n === 1, status: n === 1 ? 1 : 2, admin: 1, duplex: n === 1 ? 'full' : '' })),
  };
  await page.evaluate(([a, b]) => { dm.snmp('10.4.0.2', a); dm.snmp('10.4.0.1', b); }, [switchReport(240), routerReport]);
  await frame();

  // le prese: accese, spente (rossa solo col cavo), disattivate, con errori o in half duplex
  const jacks = async (id) => Object.fromEntries(await page.$$eval(`[data-id="${id}"] .dm-jack`, (els) => els.map((el) => [`${el.dataset.kind}:${el.dataset.port}`, [...el.classList].filter((c) => c !== 'dm-jack').join(' ')])));
  const wanted = {
    'rj45:1': 'used st-up errors issue-crit', 'rj45:2': 'used down st-down issue-crit', 'rj45:3': 'used st-disabled issue-warn', 'rj45:4': 'used st-up half issue-warn',
    'rj45:5': 'st-up errors issue-crit', 'rj45:6': 'st-down', 'rj45:7': 'st-down', 'rj45:8': 'st-down', 'cage:1': 'used st-up', 'cage:2': 'st-absent',
  };
  const got = await jacks('nsws');
  assert(JSON.stringify(got) === JSON.stringify(Object.fromEntries(Object.keys(got).map((key) => [key, wanted[key]]))) && Object.keys(got).length === 10, JSON.stringify(got));
  const fills = (port, kind = 'rj45') => page.$eval(`[data-id="nsws"] .dm-jack[data-kind="${kind}"][data-port="${port}"]`, (el) => [el.querySelector('.dm-jack-led').getAttribute('fill'), el.querySelector('.dm-jack-alert').getAttribute('fill')].join(' '));
  assert(await fills(1) === 'var(--vt-ok) var(--vt-crit)', `porta 1: ${await fills(1)}`);
  assert(await fills(2) === 'var(--vt-crit) var(--vt-port-off)', `porta 2: ${await fills(2)}`);
  assert(await fills(4) === 'var(--vt-ok) var(--vt-port-warn)', `porta 4: ${await fills(4)}`);
  const ledClasses = await page.$$eval('[data-id="nsws"] .dm-jack[data-kind="rj45"] .dm-jack-alert', (els) => els.map((el) => el.getAttribute('class')).join(' | '));
  assert(ledClasses === 'dm-jack-alert crit | dm-jack-alert | dm-jack-alert warn | dm-jack-alert warn | dm-jack-alert crit | dm-jack-alert | dm-jack-alert | dm-jack-alert', ledClasses);
  assert(await fills(6) === 'var(--vt-port-off) var(--vt-port-off)', `porta 6: ${await fills(6)}`);
  assert(await fills(1, 'cage') === 'var(--vt-ok) var(--vt-port-off)', `SFP 1: ${await fills(1, 'cage')}`);
  assert(await page.isVisible('[data-id="nsws"] .dm-jack[data-port="3"] .dm-jack-bar'), 'la porta disattivata non e barrata');
  // il router senza pannello: le prese coi cavi, dai nomi (ether1, ether2); le altre non si sanno
  const router = await jacks('nrt4');
  assert(JSON.stringify(router) === JSON.stringify({ 'rj45:1': 'used st-up', 'rj45:2': 'used down st-down issue-crit', 'rj45:3': '', 'rj45:4': '', 'rj45:5': '' }), JSON.stringify(router));

  // il riquadro col mouse sopra: com'e' la porta, da quando, velocita' e duplex, gli errori
  const tip = async (port, kind = 'rj45', id = 'nsws') => {
    await page.mouse.move(5, 5);
    await page.hover(`[data-id="${id}"] .dm-jack[data-kind="${kind}"][data-port="${port}"]`);
    await page.waitForSelector('.dm-port-tip:not([hidden])');
    return page.$$eval('.dm-port-tip > span', (els) => els.map((el) => el.textContent));
  };
  const lines = async (...args) => (await tip(...args)).join(' | ');
  assert(await lines(1) === 'Porta 1 · Gi1/0/1 · accesa | Collegata a PC | Nessuna VLAN non taggata | Accesa da 3 giorni | 1 Gbit/s · full duplex | 12 errori negli ultimi 2 minuti', await lines(1));
  assert(await page.isVisible('.dm-port-tip .dm-tip-head .ok') && await page.isVisible('.dm-port-tip .dm-tip-line.crit'), 'colori del riquadro');
  assert(await lines(2) === 'Porta 2 · Gi1/0/2 · spenta | Collegata a Portatile | Nessuna VLAN non taggata | Spenta da 30 minuti', await lines(2));
  assert(await page.isVisible('.dm-port-tip .dm-tip-head .crit'), 'la porta spenta col cavo non e rossa');
  assert(await lines(3) === 'Porta 3 · Gi1/0/3 · disattivata | Collegata a Stampante | Nessuna VLAN non taggata | Disattivata da 40 secondi (spenta da chi gestisce l\'apparato)', await lines(3));
  assert(await lines(4) === 'Porta 4 · Gi1/0/4 · accesa | Collegata a AP | Nessuna VLAN non taggata | Accesa da 10 minuti | 100 Mbit/s · half duplex', await lines(4));
  assert(await page.isVisible('.dm-port-tip .warn'), 'half duplex non e in arancione');
  assert(await lines(5) === 'Porta 5 · Gi1/0/5 · accesa | Collegata, ma sulla mappa non c\'è il cavo | Accesa da 2 ore | 1 Gbit/s · full duplex | 240 errori negli ultimi 2 minuti', await lines(5));
  assert(await lines(6) === 'Porta 6 · Gi1/0/6 · spenta | Libera | Spenta | Nessun problema', await lines(6));
  assert(await lines(1, 'cage') === 'SFP 1 · Te1/0/1 · accesa | Collegata a Router · ether1 | Nessuna VLAN non taggata | Accesa da 12 giorni | 10 Gbit/s · full duplex | Nessun errore nuovo (5.000 in tutto) | Nessun problema', await lines(1, 'cage'));
  assert(await page.isVisible('.dm-port-tip [data-verdict="ok"].ok'), 'nessun problema, in verde');
  assert(await lines(2, 'cage') === 'SFP 2 · Te1/0/2 · senza modulo | Libera | Nessun modulo nella gabbia', await lines(2, 'cage'));
  assert(await lines(2, 'rj45', 'nrt4') === 'Porta 2 · ether2 · spenta | Collegata a NAS | Nessuna VLAN non taggata | Spenta', await lines(2, 'rj45', 'nrt4'));
  await page.mouse.move(5, 5);

  // gli avvisi sulla scheda: errori (rossi: tanti), half duplex, cavi su porte spente o disattivate
  const warns = () => page.$$eval('.dm-inspector .dm-alert[data-rule^="port-"]', (els) => els.map((el) => `${el.classList.contains('red') ? 'R' : 'Y'} ${el.dataset.rule}: ${el.querySelector('.dm-alert-title').textContent}`));
  await clickNode('nrt4');
  assert((await warns()).join() === 'Y port-down: Porta 2 spenta, ma sulla mappa c\'è il cavo per «NAS»', (await warns()).join());
  await clickNode('nsws');
  const sw = await warns();
  assert(sw.join('\n') === [
    'R port-errors: Errori su 2 porte: 1 e 5',
    'Y port-half: Porta 4 in half duplex',
    'Y port-down: Porta 2 spenta, ma sulla mappa c\'è il cavo per «Portatile»',
    'Y port-disabled: Porta 3 disattivata, ma sulla mappa c\'è il cavo per «Stampante»',
  ].join('\n'), sw.join('\n'));
  assert((await page.textContent('.dm-inspector .dm-alert[data-rule="port-errors"] .dm-alert-hint')).includes('cavo o un connettore rovinato'), 'il consiglio sugli errori');

  // la sezione Porte: quante accese, spente, disattivate; le porte che non vanno; il puntino di ogni cella
  const summary = (await page.textContent('.dm-inspector .dm-port-summary')).trim();
  assert(summary === '4 accese · 4 spente · 1 disattivata · 1 senza modulo', summary);
  const issues = () => page.$$eval('.dm-inspector .dm-port-issue', (els) => els.map((el) => `${el.classList.contains('crit') ? 'R' : 'Y'} ${el.dataset.port} ${el.querySelector('.dm-port-issue-name').textContent}: ${el.querySelector('.dm-port-issue-text').textContent}`));
  // l'esito, sempre detto; le porte da guardare dalla piu' grave
  const verdict = () => page.$eval('.dm-inspector [data-verdict="ports"]', (el) => `${el.className}: ${el.textContent}`);
  assert(await verdict() === 'dm-verdict crit: 5 porte con problemi', await verdict());
  assert((await issues()).join('\n') === [
    'R rj45:1 Porta 1Gi1/0/1: 12 errori negli ultimi 2 minuti',
    'R rj45:2 Porta 2Gi1/0/2: spenta, ma c\'è il cavo per «Portatile»',
    'R rj45:5 Porta 5Gi1/0/5: 240 errori negli ultimi 2 minuti',
    'Y rj45:3 Porta 3Gi1/0/3: disattivata, ma c\'è il cavo per «Stampante»',
    'Y rj45:4 Porta 4Gi1/0/4: in half duplex',
  ].join('\n'), (await issues()).join('\n'));
  const cells = await page.$$eval('.dm-inspector .dm-port-cell', (els) => els.map((el) => `${el.textContent}${[...el.classList].filter((c) => c.startsWith('st-') || c === 'errors' || c === 'half').map((c) => `.${c}`).join('')}`));
  assert(cells.join(' ') === '1.st-up.errors 2.st-down 3.st-disabled 4.st-up.half 5.st-up.errors 6.st-down 7.st-down 8.st-down S1.st-up S2.st-absent', cells.join(' '));
  const titles = await page.$$eval('.dm-inspector .dm-port-cell', (els) => els.map((el) => el.title));
  assert(titles[0] === 'Porta 1: PC · accesa da 3 giorni · 1 Gbit/s full duplex · 12 errori negli ultimi 2 minuti', titles[0]);
  assert(titles[4] === 'Porta 5: libera · accesa da 2 ore · 1 Gbit/s full duplex · 240 errori negli ultimi 2 minuti', titles[4]);
  assert(titles[9] === 'SFP 2: libera · senza modulo', titles[9]);

  // la lettura dopo: sulla 5 niente errori nuovi; tutto si aggiorna, l'avviso diventa giallo
  await page.evaluate((r) => dm.snmp('10.4.0.2', r), switchReport(0));
  await frame();
  assert((await jacks('nsws'))['rj45:5'] === 'st-up', JSON.stringify(await jacks('nsws')));
  assert((await issues()).length === 4 && !(await issues()).some((one) => one.includes('rj45:5')), (await issues()).join('\n'));
  assert(await verdict() === 'dm-verdict crit: 4 porte con problemi', await verdict());
  assert((await warns())[0] === 'Y port-errors: 12 errori negli ultimi 2 minuti sulla porta 1', (await warns())[0]);

  // l'esportazione SVG porta lo stato delle prese, coi colori veri
  await page.keyboard.press('Escape');
  await messages();
  await page.click('button:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Disegno SVG")');
  const svg = (await messages()).find((x) => x.t === 'export' && x.format === 'svg')?.text ?? '';
  assert(svg.includes('class="dm-jack used st-up errors issue-crit"') && svg.includes('class="dm-jack used st-disabled issue-warn"') && svg.includes('class="dm-jack st-absent"') && svg.includes('dm-jack-bar'), 'stato delle prese nell esportazione');
  assert(svg.includes('<title>Porta 1: Gi1/0/1 → PC · accesa da 3 giorni · 1 Gbit/s full duplex · 12 errori negli ultimi 2 minuti</title>') && !svg.includes('var(--'), 'titoli o colori nell esportazione');
});

await check('Salute: processore e memoria con le ultime letture, sensori, PoE, Spanning Tree, riavvio, avvisi e «Copia diagnostica»', async () => {
  await reset({ v: 1, current: 'mhealth', maps: [{ id: 'mhealth', name: 'Salute', nodes: [
    { id: 'ncore6', kind: 'switch', name: 'core-sw', host: '10.6.0.2', snmp: true, ports: 8, x: 0, y: 0 },
  ], links: [], zones: [], view: { x: 300, y: 260, k: 1 } }] });
  for (let i = 0; i < 30 && !(await messages()).some((x) => x.t === 'snmp'); i++) await page.waitForTimeout(100);
  // appunti finti: «Copia diagnostica» ci scrive il testo
  await page.evaluate(() => {
    window.copied = [];
    Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async (text) => { window.copied.push(text); } } });
  });
  const sensors = [
    { kind: 'temperature', name: 'CPU', value: 71, unit: '°C', state: 'ok' },
    { kind: 'temperature', name: 'Inlet', value: 82, unit: '°C', high: 85 },
    { kind: 'fan', name: 'Fan 1', value: 4200, unit: 'rpm', state: 'ok' },
    { kind: 'fan', name: 'Fan 2', value: 0, unit: 'rpm', state: 'failed' },
    { kind: 'power', name: 'PS1', state: 'ok' },
    { kind: 'power', name: 'PS2', state: 'critical' },
    { kind: 'voltage', name: '12V', value: 12.1, unit: 'V' },
    { kind: 'watts', name: 'power-consumption', value: 78.5, unit: 'W' },
  ];
  const reading = (cpu, memory, extra = {}) => ({
    ok: true, address: '10.6.0.2', name: 'core-sw', version: 'v2c', window: 120, errorWindow: 120,
    vendor: 'Cisco', model: 'C9300-24P', kind: 'switch', capabilities: ['bridge'], interfaces: [], uptime: 40 * 86400,
    health: { cpu, memory, memoryBytes: 8589934592, sensors, poe: { budget: 370, used: 350, state: 'on' }, topologyChanges: 12, newTopologyChanges: 4, sinceTopologyChange: 600 },
    ...extra,
  });
  // tre letture: la linea delle ultime letture si disegna dalla terza
  for (const [cpu, memory, extra] of [[40, 60], [55, 61], [91, 62, { uptime: 1800, rebooted: true }]]) {
    await page.evaluate((r) => dm.snmp('10.6.0.2', r), reading(cpu, memory, extra));
  }
  await frame();
  await clickNode('ncore6');
  const sect = '.dm-inspector .dm-health';
  assert(await page.isVisible(sect), 'manca la sezione Salute');
  const titles = await page.$$eval('.dm-inspector .dm-sect', (els) => els.filter((el) => !el.hidden).map((el) => el.querySelector('.dm-sect-head > span').textContent));
  assert(titles.indexOf('Salute') === titles.indexOf('Lettura') + 1, JSON.stringify(titles));
  const aside = await page.$eval(`${sect} .dm-sect-aside`, (el) => `${el.className}: ${el.textContent}`);
  assert(aside === 'dm-sect-aside red: 7 problemi', aside);
  const verdict = await page.$eval(`${sect} [data-verdict="health"]`, (el) => `${el.className}: ${el.textContent}`);
  assert(verdict === 'dm-verdict crit: 7 problemi da guardare', verdict);
  const issues = await page.$$eval(`${sect} .dm-port-issue`, (els) => els.map((el) => `${el.className.replace('dm-port-issue ', '')}|${el.dataset.what}|${el.textContent}`));
  assert(JSON.stringify(issues) === JSON.stringify([
    'crit|sensor:3|Ventola 2: 0 giri/min, non funziona',
    'crit|sensor:5|Alimentatore PS2: critico',
    'warn|uptime|Si è riavviato dalla lettura di prima: acceso da 30 minuti',
    'warn|cpu|Processore al 91%',
    'warn|sensor:1|Temperatura inlet: 82 °C (soglia 85 °C)',
    'warn|poe|PoE quasi esaurito: 350 W di 370 W (95%)',
    'warn|stp|Spanning Tree: la rete è cambiata 4 volte dalla lettura di prima',
  ]), JSON.stringify(issues));
  // processore e memoria: la barra, il valore e la linea delle ultime tre letture
  const meters = await page.$$eval(`${sect} .dm-meter`, (els) => els.map((el) => `${el.className}|${el.querySelector('.dm-meter-label').textContent}|${el.querySelector('.dm-meter-value').textContent}|${el.querySelector('.dm-meter-bar > span').style.width}|${el.querySelector('polyline')?.getAttribute('points').split(' ').length ?? 0}`));
  assert(JSON.stringify(meters) === JSON.stringify(['dm-meter warn|Processore|91%|91%|3', 'dm-meter|Memoria8 GB|62%|62%|3']), JSON.stringify(meters));
  const spark = await page.getAttribute(`${sect} .dm-meter[data-what="cpu"] .dm-spark`, 'aria-label');
  assert(spark === 'Processore: da 40% a 91% nelle ultime 3 letture', spark);
  // i sensori per tipo, coi guai colorati
  const list = await page.$$eval(`${sect} .dm-sensor`, (els) => els.map((el) => `${el.className.replace('dm-sensor', '').trim() || '-'}|${el.dataset.kind}|${el.querySelector('.dm-sensor-name').textContent}|${el.querySelector('.dm-sensor-value').textContent}`));
  assert(JSON.stringify(list) === JSON.stringify([
    '-|temperature|Temperatura CPU|71 °C',
    'warn|temperature|Temperatura inlet|82 °C',
    '-|fan|Ventola 1|4.200 giri/min',
    'crit|fan|Ventola 2|0 giri/min',
    '-|power|Alimentatore PS1|Funziona',
    'crit|power|Alimentatore PS2|Critico',
    '-|watts|Consumo apparato|78,5 W',
    '-|voltage|Tensione 12V|12,1 V',
  ]), JSON.stringify(list));
  const facts = await page.$$eval(`${sect} .dm-fact`, (els) => els.map((el) => `${el.className}|${el.querySelector('.dm-fact-label').textContent}|${el.querySelector('.dm-fact-value').textContent}`));
  assert(JSON.stringify(facts) === JSON.stringify([
    'dm-fact warn|PoE|350 W di 370 W (95%)',
    'dm-fact warn|Spanning Tree|12 cambi di topologia, l\'ultimo 10 minuti fa (4 dalla lettura di prima)',
    'dm-fact warn|Acceso da|30 minuti, riavviato dalla lettura di prima',
  ]), JSON.stringify(facts));
  // gli avvisi sulla scheda della mappa
  const mark = await page.textContent('[data-id="ncore6"] .dm-node-warn.red title');
  for (const said of ['Ventola 2: 0 giri/min, non funziona', 'Alimentatore PS2: critico', 'Processore al 91%', 'PoE quasi esaurito', 'Spanning Tree: la rete è cambiata 4 volte', 'Si è riavviato']) assert(mark.includes(said), `${said} | ${mark}`);

  // «Copia diagnostica»: il testo negli appunti, e la riga di stato lo dice
  await page.click(`${sect} [data-tool="diagnostics"]`);
  await page.waitForFunction(() => window.copied.length === 1);
  const copied = await page.evaluate(() => window.copied[0]);
  for (const said of ['DuckNote · diagnostica di core-sw', 'Indirizzo: 10.6.0.2', 'Modello: Cisco C9300-24P', 'Esito: 7 problemi', '[!!] Ventola 2: 0 giri/min, non funziona', '[!] Processore al 91%', 'Memoria: 62% di 8 GB', 'Spanning Tree: 12 cambi di topologia']) assert(copied.includes(said), `manca «${said}»: ${copied}`);
  assert((await page.textContent('.dm-statusline')).includes('Diagnostica di core-sw copiata negli appunti'), await page.textContent('.dm-statusline'));

  // tutto a posto: l'esito lo dice con quello che si e' guardato, niente avvisi; la ventola ferma
  // senza stato si dice ma non e' un guaio
  const calm = sensors.map((one) => (one.name === 'Fan 2' ? { kind: 'fan', name: 'Fan 2', value: 0, unit: 'rpm' } : one.name === 'PS2' ? { ...one, state: 'ok' } : one.name === 'Inlet' ? { ...one, value: 31 } : one));
  await page.evaluate((r) => dm.snmp('10.6.0.2', r), reading(20, 40, { health: { cpu: 20, memory: 40, memoryBytes: 8589934592, sensors: calm, poe: { budget: 370, used: 46, state: 'on' }, topologyChanges: 12, newTopologyChanges: 0, sinceTopologyChange: 86400 } }));
  await frame();
  const fine = await page.$eval(`${sect} [data-verdict="health"]`, (el) => `${el.className}: ${el.querySelector('.dm-verdict-text').textContent} · ${el.querySelector('.dm-verdict-sub').textContent}`);
  assert(fine === 'dm-verdict ok: Nessun problema · processore, memoria, 8 sensori, PoE e Spanning Tree nella norma', fine);
  const calmAside = await page.$eval(`${sect} .dm-sect-aside`, (el) => `${el.className}: ${el.textContent}`);
  assert(calmAside === 'dm-sect-aside green: tutto bene', calmAside);
  assert(await page.textContent(`${sect} .dm-sensor[data-what="sensor:3"] .dm-sensor-value`) === 'ferma', 'ventola ferma senza stato');
  assert(await page.$$eval(`${sect} .dm-port-issue`, (els) => els.length) === 0 && !(await page.$('[data-id="ncore6"] .dm-node-warn')), 'avvisi con tutto a posto');
  const cpuSpark = await page.getAttribute(`${sect} .dm-meter[data-what="cpu"] .dm-spark`, 'aria-label');
  assert(cpuSpark === 'Processore: da 20% a 91% nelle ultime 4 letture', cpuSpark);

  // in sola vista la salute si vede uguale
  await page.evaluate(() => dm.mode('view'));
  await clickNode('ncore6');
  assert(await page.isVisible(`${sect} [data-verdict="health"]`) && await page.isVisible(`${sect} [data-tool="diagnostics"]`), 'Salute in sola vista');
  await page.evaluate(() => dm.mode('edit'));
});

await check('Porte: PoE in errore, Spanning Tree, scarti, porte che cadono e lente (esito, riquadro, avvisi)', async () => {
  // AP sulla 1 col PoE, telecamera sulla 2 (PoE in errore), un altro switch sulla 3 (porta di
  // riserva dello Spanning Tree) e sulla 6 (Spanning Tree rotto), il NAS sulla 4 a 100 Mbit/s,
  // il PC sulla 5 (cavo da 1G a 100 Mbit/s, caduta e tornata), il server sulla 7 (scarti), la
  // stampante sulla 8 a 10 Mbit/s
  await reset({ v: 1, current: 'mprob', maps: [{ id: 'mprob', name: 'Problemi', nodes: [
    { id: 'nsw8', kind: 'switch', name: 'Switch', host: '10.6.1.2', snmp: true, ports: 8, x: 0, y: 0 },
    { id: 'nap8', kind: 'ap', name: 'AP', x: -420, y: 260 },
    { id: 'ncam8', kind: 'camera', name: 'Telecamera', x: -300, y: 260 },
    { id: 'nsw8b', kind: 'switch', name: 'Switch 2', x: -180, y: 260 },
    { id: 'nnas8', kind: 'nas', name: 'NAS', x: -60, y: 260 },
    { id: 'npc8', kind: 'pc', name: 'PC', x: 60, y: 260 },
    { id: 'nsw8c', kind: 'switch', name: 'Switch 3', x: 180, y: 260 },
    { id: 'nsrv8', kind: 'server', name: 'Server', x: 300, y: 260 },
    { id: 'nprn8', kind: 'printer', name: 'Stampante', x: 420, y: 260 },
  ], links: [
    { id: 'l81', a: 'nsw8', b: 'nap8', kind: 'eth', pa: 'Gi1/0/1' },
    { id: 'l82', a: 'nsw8', b: 'ncam8', kind: 'eth', pa: 'Gi1/0/2' },
    { id: 'l83', a: 'nsw8', b: 'nsw8b', kind: 'eth', pa: 'Gi1/0/3' },
    { id: 'l84', a: 'nsw8', b: 'nnas8', kind: 'eth', pa: 'Gi1/0/4' },
    { id: 'l85', a: 'nsw8', b: 'npc8', kind: 'eth', pa: 'Gi1/0/5', speed: '1G' },
    { id: 'l86', a: 'nsw8', b: 'nsw8c', kind: 'eth', pa: 'Gi1/0/6' },
    { id: 'l87', a: 'nsw8', b: 'nsrv8', kind: 'eth', pa: 'Gi1/0/7' },
    { id: 'l88', a: 'nsw8', b: 'nprn8', kind: 'eth', pa: 'Gi1/0/8' },
  ], zones: [], view: { x: 520, y: 220, k: 0.8 } }] });
  for (let i = 0; i < 30 && !(await messages()).some((x) => x.t === 'snmp'); i++) await page.waitForTimeout(100);
  const gi = (n, extra = {}) => ({ index: n, name: `Gi1/0/${n}`, descr: `GigabitEthernet1/0/${n}`, type: 6, speed: 1000, up: true, status: 1, admin: 1, since: 86400, duplex: 'full', inErrors: 0, outErrors: 0, newInErrors: 0, newOutErrors: 0, ...extra });
  await page.evaluate((r) => dm.snmp('10.6.1.2', r), {
    ok: true, address: '10.6.1.2', name: 'SW-PROBLEMI', version: 'v2c', window: 120, errorWindow: 120,
    vendor: 'Cisco', model: 'C9200L-8P', kind: 'switch', capabilities: ['bridge'], portsFrom: 'interfaces',
    ports: [1, 2, 3, 4, 5, 6, 7, 8].map((n) => ({ index: n, kind: 'rj45', number: n, label: `Gi1/0/${n}` })),
    interfaces: [
      gi(1, { poe: 'on', poeWatts: 6.4 }),
      gi(2, { poe: 'fault' }),
      gi(3, { stp: 'blocking' }),
      gi(4, { speed: 100 }),
      gi(5, { speed: 100, flapped: true, since: 300 }),
      gi(6, { stp: 'broken' }),
      gi(7, { inDiscards: 5000, newInDiscards: 300, outDiscards: 0, newOutDiscards: 0 }),
      gi(8, { speed: 10 }),
    ],
  });
  await frame();

  // le prese: la seconda spia dice il problema (la 3 e' solo da sapere)
  const classes = Object.fromEntries(await page.$$eval('[data-id="nsw8"] .dm-jack', (els) => els.map((el) => [el.dataset.port, [...el.classList].filter((c) => c.startsWith('issue-')).join(' ') || '-'])));
  assert(JSON.stringify(classes) === JSON.stringify({ 1: '-', 2: 'issue-crit', 3: '-', 4: 'issue-warn', 5: 'issue-warn', 6: 'issue-crit', 7: 'issue-warn', 8: 'issue-warn' }), JSON.stringify(classes));

  // il riquadro della porta (prima di aprire la scheda, che copre lo switch): PoE, problemi, «Nessun problema»
  const tip = async (port) => {
    await page.mouse.move(5, 5);
    await page.hover(`[data-id="nsw8"] .dm-jack[data-kind="rj45"][data-port="${port}"]`);
    await page.waitForSelector('.dm-port-tip:not([hidden])');
    return (await page.$$eval('.dm-port-tip > span', (els) => els.map((el) => el.textContent))).join(' | ');
  };
  const one = await tip(1);
  assert(one.includes('PoE: dà corrente (6,4 W)') && one.endsWith('Nessun problema'), one);
  const two = await tip(2);
  assert(two.includes('| PoE in errore: chi è collegato chiede troppa corrente') && !two.includes('Nessun problema'), two);
  const three = await tip(3);
  assert(three.includes('| Bloccata dallo Spanning Tree: è un percorso di riserva |') && three.endsWith('Nessun problema'), three);
  const five = await tip(5);
  assert(five.includes('| Va a 100 Mbit/s, ma il cavo è da 1G') && five.includes('| È caduta e tornata su dalla lettura di prima'), five);
  const eight = await tip(8);
  assert(eight.includes('10 Mbit/s') && await page.isVisible('.dm-port-tip .warn'), eight);
  await page.mouse.move(5, 5);

  // la sezione Porte: l'esito e i problemi dal piu' grave
  await clickNode('nsw8');
  const verdict = await page.$eval('.dm-inspector [data-verdict="ports"]', (el) => `${el.className}: ${el.querySelector('.dm-verdict-text').textContent}`);
  assert(verdict === 'dm-verdict crit: 6 porte con problemi', verdict);
  // una riga per porta, coi suoi problemi uno sotto l'altro
  const issues = await page.$$eval('.dm-inspector .dm-port-issue[data-port]', (els) => els.map((el) => `${el.className.replace('dm-port-issue ', '')}|${el.dataset.port}|${[...el.querySelectorAll('.dm-issue-line')].map((line) => line.textContent).join(' / ')}`));
  assert(JSON.stringify(issues) === JSON.stringify([
    'crit|rj45:2|PoE in errore: chi è collegato chiede troppa corrente, o il cavo è in corto',
    'crit|rj45:6|Spanning Tree: porta rotta (un anello, o una configurazione che non torna)',
    'warn|rj45:4|va a 100 Mbit/s verso «NAS», che regge almeno 1 Gbit/s',
    'warn|rj45:5|va a 100 Mbit/s, ma il cavo è da 1G / è caduta e tornata su dalla lettura di prima',
    'warn|rj45:7|300 pacchetti scartati negli ultimi 2 minuti',
    'warn|rj45:8|collegata a 10 Mbit/s',
    'info|rj45:3|bloccata dallo Spanning Tree: è un percorso di riserva',
  ]), JSON.stringify(issues));

  // gli avvisi della scheda: PoE e Spanning Tree rossi, il resto giallo
  const mark = await page.textContent('[data-id="nsw8"] .dm-node-warn.red title');
  for (const said of ['PoE in errore sulla porta 2', 'Spanning Tree: porta 6 rotta', '3 porte più lente del previsto', '300 pacchetti scartati negli ultimi 2 minuti sulla porta 7', 'Porta 5 caduta e tornata dalla lettura di prima']) assert(mark.toLowerCase().includes(said.toLowerCase()), `${said} | ${mark}`);
  assert(!mark.includes('bloccata'), `la porta di riserva non e un avviso: ${mark}`);
});

await check('Esplora la rete da qui: UDM SE, switch e access point a cascata, host sulle porte, un passo di Annulla', async () => {
  // le letture delle prove di prima (stessi indirizzi) valgono 10 minuti: si riparte senza
  await page.evaluate(() => dm.clear());
  // sulla mappa solo la UDM SE (letta via SNMP) e il NAS gia' disegnato senza cavi
  await reset({ v: 1, current: 'mexp', maps: [{ id: 'mexp', name: 'Casa', nodes: [
    { id: 'nudm', kind: 'router', name: 'UDM-SE', host: '10.3.0.1', model: 'Ubiquiti UDM-SE', snmp: true, ports: 9, sfp: 2, x: 0, y: 0 },
    { id: 'nnas', kind: 'nas', name: 'Archivio', host: '10.3.0.20', x: 400, y: 0 },
  ], links: [], zones: [], view: { x: 300, y: 200, k: 0.6 } }] });
  for (let i = 0; i < 30 && !(await messages()).some((x) => x.t === 'snmp'); i++) await page.waitForTimeout(100);
  await clickNode('nudm');
  // la lettura chiesta all'apertura non e' ancora tornata: «Leggi l'apparato» aspetta, esplorare si puo'
  const buttons = await page.$$eval('.dm-inspector .dm-read-actions button', (els) => els.map((el) => `${el.textContent.trim()}${el.disabled ? ' (spento)' : ''}`));
  assert(JSON.stringify(buttons) === '["Lettura in corso… (spento)","Esplora la rete"]', JSON.stringify(buttons));
  await page.click(exploreButton);
  const asked = (await messages()).filter((x) => x.t === 'snmp-explore');
  assert(JSON.stringify(asked) === '[{"t":"snmp-explore","host":"10.3.0.1","model":"Ubiquiti UDM-SE"}]', JSON.stringify(asked));

  const mac = (n) => `00:11:22:aa:00:${n.toString(16).padStart(2, '0')}`;
  const udm = {
    ok: true, address: '10.3.0.1', name: 'UDM-SE', version: 'v3', window: 0, vendor: 'Ubiquiti', model: 'UDM-SE', serial: '245A4C000001',
    firmware: '4.0.6', kind: 'router', capabilities: ['router'], portsFrom: 'catalog',
    ports: [
      ...[0, 1, 2, 3, 4, 5, 6, 7].map((n) => ({ index: n + 2, kind: 'rj45', number: n + 1, label: String(n + 1), role: 'lan' })),
      { index: 10, kind: 'rj45', number: 9, label: 'WAN', role: 'wan' },
      { index: 11, kind: 'sfp', number: 1, label: 'SFP+ WAN', role: 'wan' },
      { index: 12, kind: 'sfp', number: 2, label: 'SFP+ LAN', role: 'lan' },
    ],
    interfaces: [{ index: 1, name: 'lo', descr: 'lo', type: 24, speed: 10, up: true },
      ...[0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10].map((n) => ({ index: n + 2, name: `eth${n}`, descr: `eth${n}`, type: 6, speed: n >= 9 ? 10000 : 1000, up: n === 3 || n === 10, mac: mac(0x10 + n) }))],
    neighbors: [{ ifIndex: 5, port: 'eth3', protocol: 'lldp', name: 'USW-24-PoE', mac: mac(0x20), address: '10.3.0.2', remotePort: 'Port 25', capabilities: ['bridge'], vendor: 'Ubiquiti', model: 'USW-24-PoE', serial: '245A4C000002', firmware: '7.0.50' }],
    // eth3 vede tutto quello che sta dietro allo switch, la SFP+ LAN il NAS
    macs: { 5: [mac(0x20), mac(0x30), mac(0x40), mac(0x41), mac(0x50), mac(0x51), mac(0x52), mac(0x60), mac(0x70), mac(0x71), mac(0x72)], 12: [mac(0x80)] },
    arp: { '10.3.0.2': mac(0x20), '10.3.0.5': mac(0x30), '10.3.0.40': mac(0x40), '10.3.0.41': mac(0x41), '10.3.0.50': mac(0x50), '10.3.0.51': mac(0x51), '10.3.0.52': mac(0x52), '10.3.0.60': mac(0x60), '10.3.0.70': mac(0x70), '10.3.0.71': mac(0x71), '10.3.0.20': mac(0x80) },
    vlans: [{ id: 1, name: 'default' }, { id: 10, name: 'Uffici' }, { id: 20, name: 'Ospiti' }],
    portVlans: { 5: { untagged: 1, tagged: [10, 20] } },
  };
  const usw = {
    ok: true, address: '10.3.0.2', name: 'USW-24-PoE', version: 'v3', window: 0, vendor: 'Ubiquiti', model: 'USW-24-PoE', serial: '245A4C000002',
    firmware: '7.0.50', kind: 'switch', capabilities: ['bridge'], portsFrom: 'catalog',
    ports: [...Array.from({ length: 24 }, (_, i) => ({ index: i + 1, kind: 'rj45', number: i + 1, label: String(i + 1), role: '' })),
      { index: 25, kind: 'sfp', number: 1, label: 'SFP+ 1', role: '' }, { index: 26, kind: 'sfp', number: 2, label: 'SFP+ 2', role: '' }],
    interfaces: Array.from({ length: 26 }, (_, i) => ({ index: i + 1, name: `Port ${i + 1}`, descr: `Port ${i + 1}`, type: 6, speed: i >= 24 ? 10000 : 1000, up: [5, 7, 10, 12, 25].includes(i + 1), mac: mac(0x20) })),
    neighbors: [
      { ifIndex: 25, port: 'Port 25', protocol: 'lldp', name: 'UDM-SE', mac: mac(0x13), address: '10.3.0.1', remotePort: 'eth3', capabilities: ['router'] },
      { ifIndex: 5, port: 'Port 5', protocol: 'lldp', name: 'U6-Pro', mac: mac(0x30), address: '10.3.0.5', remotePort: 'eth0', capabilities: ['ap', 'bridge'] },
      // un telefono: «bridge» per la porta del PC, ma resta un telefono (col PC dietro)
      { ifIndex: 7, port: 'Port 7', protocol: 'lldp', name: 'SIP-T46U', mac: mac(0x40), address: '10.3.0.40', remotePort: 'WAN PORT', capabilities: ['bridge', 'phone'], vendor: 'Yealink', model: 'SIP-T46U' },
    ],
    macs: { 25: [mac(0x13)], 5: [mac(0x30), mac(0x70), mac(0x71), mac(0x72)], 7: [mac(0x40), mac(0x41)], 10: [mac(0x50), mac(0x51), mac(0x52)], 12: [mac(0x60)] },
    vlans: [{ id: 1, name: 'default' }, { id: 10, name: 'Uffici' }],
    portVlans: { 25: { untagged: 1, tagged: [10, 20] }, 7: { untagged: 10, tagged: [] } },
  };
  const ap = {
    ok: true, address: '10.3.0.5', name: 'U6-Pro', version: 'v3', window: 0, vendor: 'Ubiquiti', model: 'U6-Pro', serial: '245A4C000005',
    firmware: '6.6.55', kind: 'ap', capabilities: ['ap', 'bridge'],
    interfaces: [
      { index: 2, name: 'eth0', descr: 'eth0', type: 6, speed: 1000, up: true, mac: mac(0x30) },
      { index: 3, name: 'ra0', descr: 'ra0', type: 6, speed: 0, up: true, mac: mac(0x31) },
      { index: 4, name: 'rai0', descr: 'rai0', type: 6, speed: 0, up: true, mac: mac(0x32) },
    ],
    neighbors: [{ ifIndex: 2, port: 'eth0', protocol: 'lldp', name: 'USW-24-PoE', mac: mac(0x20), address: '10.3.0.2', remotePort: 'Port 5', capabilities: ['bridge'] }],
    macs: { 2: [mac(0x20), mac(0x13), mac(0x60)], 3: [mac(0x70), mac(0x71)], 4: [mac(0x72)] },
  };
  const vendors = { [mac(0x50)]: 'Brother Industries, Ltd.', [mac(0x51)]: 'Hangzhou Hikvision Digital Technology Co.,Ltd.', [mac(0x52)]: 'Dell Inc.', [mac(0x60)]: 'Super Micro Computer, Inc.', [mac(0x41)]: 'Dell Inc.', [mac(0x70)]: 'Apple, Inc.', [mac(0x71)]: 'Samsung Electronics Co.,Ltd' };

  // l'app: ogni lettura con dm.snmp, poi il passo
  const step = (report, done, waiting, silent) => page.evaluate(([r, s]) => {
    dm.snmp(r.address, r);
    dm.snmpExplore(s);
  }, [report, { state: 'running', seed: '10.3.0.1', address: report.address, first: report === udm, done, waiting, silent, name: report.name, vendors }]);
  await step(udm, 1, 1, 0);
  await frame();
  const running = (await page.textContent('.dm-inspector .dm-snmp-explore-text')).trim();
  assert(running === 'Esplorazione in corso: 1 apparato letto · 1 in coda…', running);
  const busy = await exploreState();
  assert(busy === 'off: in corso', `si riparte mentre esplora: ${busy}`);
  assert((await page.textContent('.dm-statusline')).includes('Esplorazione SNMP: 1 letto…'), await page.textContent('.dm-statusline'));
  assert(await page.$eval('.dm-statusline .dm-explore-spin', (el) => getComputedStyle(el).animationName === 'none'), 'rotazione con movimento ridotto');
  await step(usw, 2, 2, 0);
  await page.evaluate(() => dm.snmpExplore({ state: 'running', seed: '10.3.0.1', address: '10.3.0.40', done: 2, waiting: 1, silent: 1, name: '', vendors: {} }));
  await step(ap, 3, 0, 1);
  // un passo di un'altra esplorazione (un altro apparato) non conta
  await page.evaluate(() => dm.snmpExplore({ state: 'done', seed: '10.9.9.9', read: ['10.9.9.9'], silent: 0, cut: false }));
  assert(!(await page.isVisible('.dm-explore-pop')), 'la fine di un altra esplorazione apre il riepilogo');
  await page.evaluate(() => dm.snmpExplore({ state: 'done', seed: '10.3.0.1', address: '10.3.0.1', read: ['10.3.0.1', '10.3.0.2', '10.3.0.5'], silent: 1, cut: false }));

  // finita: il riepilogo si apre da solo, coi gruppi (i client Wi-Fi non scelti)
  await page.waitForSelector('.dm-explore-pop');
  const groups = await page.$$eval('.dm-explore-pop .dm-explore-row', (els) => els.map((el) => `${el.getAttribute('aria-checked')} ${el.querySelector('.dm-explore-title').textContent} | ${el.querySelector('.dm-explore-detail').textContent}`));
  assert(groups.join('\n') === [
    'true Apparati di rete2 | USW-24-PoE (10.3.0.2) · U6-Pro (10.3.0.5)',
    'true Cavi fra gli apparati3 | UDM-SE eth3 ↔ USW-24-PoE sfp1 · USW-24-PoE Port 5 ↔ U6-Pro eth0 · UDM-SE sfp2 ↔ Archivio',
    'true Host sulle porte6 | SIP-T46U (10.3.0.40) · Super Micro Computer (10.3.0.60) · Dell (10.3.0.41) · Brother Industries (10.3.0.50) · e altri 2',
    'true Switch non gestiti1 | porta 10 di «USW-24-PoE»: 3 apparati',
    'false Client Wi-Fi3 | Apple (10.3.0.70) · Samsung (10.3.0.71) · Host 0072',
    'true Schede e cavi già sulla mappa1 | UDM-SE',
    'true VLAN2 | 10 Uffici · 20 Ospiti',
  ].join('\n'), groups.join('\n'));
  assert((await page.textContent('.dm-explore-pop .dm-notice-said')).startsWith('3 apparati letti · 1 non ha risposto.'), await page.textContent('.dm-explore-pop .dm-notice-said'));
  // prima di cosa manca, tutto quello che sanno le letture: apparati, client (i Wi-Fi), reti
  const knownRows = () => page.$$eval('.dm-explore-pop .dm-know-row', (els) => els.map((el) => `${el.dataset.know}|${el.querySelector('.dm-know-title').firstChild.textContent}|${el.querySelector('.dm-know-count').textContent}|${el.querySelector('.dm-know-detail').textContent}`));
  assert(JSON.stringify(await knownRows()) === JSON.stringify([
    'devices|Apparati di rete|2|USW-24-PoE, U6-Pro · nessuno sulla mappa',
    'clients|Client|10|3 in Wi-Fi · 1 sulla mappa',
    'vlans|Reti (VLAN)|3|1 default, 10 Uffici, 20 Ospiti',
  ]), JSON.stringify(await knownRows()));
  assert((await page.textContent('.dm-explore-pop .dm-notice-title')).trim() === 'Quello che sa UDM-SE', await page.textContent('.dm-explore-pop .dm-notice-title'));
  const go = '.dm-explore-pop .dm-pop-buttons .dm-button.primary';
  const before = (await page.textContent(go)).trim();
  await page.click('.dm-explore-pop .dm-explore-row:has-text("Client Wi-Fi")');
  const after = (await page.textContent(go)).trim();
  assert(before === 'Aggiungi (22)' && after === 'Aggiungi (28)', `${before} → ${after}`);
  await page.click(go);
  assert(!(await page.isVisible('.dm-explore-pop')), 'il riepilogo resta aperto');

  const m = await map();
  const by = (name) => m.nodes.find((n) => n.name === name);
  const between = (a, b) => m.links.find((l) => (l.a === a.id && l.b === b.id) || (l.a === b.id && l.b === a.id));
  const end = (link, node) => (link.a === node.id ? link.pa : link.pb);
  const udmNode = m.nodes.find((n) => n.id === 'nudm');
  const sw = by('USW-24-PoE');
  const u6 = by('U6-Pro');
  assert(sw && sw.kind === 'switch' && sw.host === '10.3.0.2' && sw.model === 'Ubiquiti USW-24-PoE' && sw.serial === '245A4C000002' && sw.ports === 24 && sw.sfp === 2 && sw.snmp === true, JSON.stringify(sw));
  assert(u6 && u6.kind === 'ap' && u6.ports === 1 && u6.snmp === true, JSON.stringify(u6));
  assert(udmNode.serial === '245A4C000001' && udmNode.firmware === '4.0.6', JSON.stringify(udmNode));
  // il cavo fra la UDM e lo switch: eth3 da una parte, la prima SFP+ (Port 25) dall'altra
  const uplink = between(udmNode, sw);
  assert(uplink && end(uplink, udmNode) === 'eth3' && end(uplink, sw) === 'sfp1' && uplink.kind === 'eth' && uplink.vlan === '1,10,20' && uplink.speed === '1G', JSON.stringify(uplink));
  const toAp = between(sw, u6);
  assert(toAp && end(toAp, sw) === 'Port 5' && end(toAp, u6) === 'eth0' && toAp.kind === 'eth', JSON.stringify(toAp));
  // il NAS che c'era: un cavo sulla SFP+ LAN, nessun doppione
  const nas = between(udmNode, m.nodes.find((n) => n.id === 'nnas'));
  assert(nas && end(nas, udmNode) === 'sfp2' && nas.speed === '10G' && m.nodes.filter((n) => n.host === '10.3.0.20').length === 1, JSON.stringify(nas));
  // il telefono sulla porta 7 col PC dietro
  const phone = by('SIP-T46U');
  const pc = m.nodes.find((n) => n.host === '10.3.0.41');
  assert(phone && phone.kind === 'phone' && end(between(sw, phone), sw) === 'Port 7' && between(sw, phone).vlan === '10', JSON.stringify(phone));
  assert(pc && pc.kind === 'pc' && between(phone, pc)?.kind === 'eth' && !between(sw, pc), JSON.stringify(pc));
  // sulla porta 10 tre apparati che nessuno presenta: uno switch non gestito da 5 porte
  const hub = by('Switch non gestito');
  assert(hub && hub.kind === 'switch' && hub.ports === 5 && /porta 10 di «USW-24-PoE»/.test(hub.notes) && end(between(sw, hub), sw) === 'Port 10', JSON.stringify(hub));
  const behind = m.links.filter((l) => l.a === hub.id || l.b === hub.id).map((l) => m.nodes.find((n) => n.id === (l.a === hub.id ? l.b : l.a)));
  assert(JSON.stringify(behind.map((n) => n.kind).sort()) === '["camera","pc","printer","switch"]', JSON.stringify(behind.map((n) => [n.name, n.kind])));
  const server = m.nodes.find((n) => n.host === '10.3.0.60');
  assert(server && server.kind === 'server' && end(between(sw, server), sw) === 'Port 12', JSON.stringify(server));
  // i client Wi-Fi sull'access point, senza porte
  const wifi = m.links.filter((l) => (l.a === u6.id || l.b === u6.id) && l.kind === 'wifi');
  assert(wifi.length === 3 && wifi.every((l) => !l.pa && !l.pb), JSON.stringify(wifi));
  assert(JSON.stringify((m.vlans ?? []).map((v) => [v.id, v.name])) === '[[10,"Uffici"],[20,"Ospiti"]]', JSON.stringify(m.vlans));
  assert(m.nodes.length === 14 && m.links.length === 13, `${m.nodes.length} apparati, ${m.links.length} cavi`);
  // la UDM resta dov'era; nessuno sopra a un altro
  assert(udmNode.x === 0 && udmNode.y === 0, JSON.stringify([udmNode.x, udmNode.y]));
  const boxes = await page.$$eval('.dm-node', (els) => els.map((el) => { const r = el.getBoundingClientRect(); return [el.dataset.id, r.left, r.top, r.right, r.bottom]; }));
  for (const [i, p] of boxes.entries()) {
    for (const q of boxes.slice(i + 1)) {
      assert(p[3] <= q[1] + 1 || q[3] <= p[1] + 1 || p[4] <= q[2] + 1 || q[4] <= p[2] + 1, `${p[0]} sopra a ${q[0]}`);
    }
  }
  assert((await page.textContent('.dm-statusline')).includes('Esplorazione: 12 apparati, 13 cavi, 2 VLAN e 1 scheda completata'), await page.textContent('.dm-statusline'));

  // rivedere dopo: quello che e' gia' sulla mappa non si propone di nuovo
  await clickNode('nudm');
  assert((await page.textContent('.dm-inspector .dm-snmp-explore-text')).includes('3 apparati letti · 1 non ha risposto'), await page.textContent('.dm-inspector .dm-snmp-explore-text'));
  await page.click('.dm-inspector .dm-snmp-explore button:has-text("Rivedi")');
  // niente da aggiungere: si vede lo stesso tutto quello che sanno, ormai tutto sulla mappa
  await page.waitForSelector('.dm-explore-pop');
  assert((await page.$$('.dm-explore-pop .dm-explore-row')).length === 0, 'si ripropone quello che c e gia');
  assert((await page.textContent('.dm-explore-pop .dm-notice-said')).trim() === 'La mappa ha già tutto: niente da aggiungere.', await page.textContent('.dm-explore-pop .dm-notice-said'));
  assert(JSON.stringify(await knownRows()) === JSON.stringify([
    'devices|Apparati di rete|2|USW-24-PoE, U6-Pro · tutti già sulla mappa',
    'clients|Client|10|3 in Wi-Fi · tutti sulla mappa',
    'vlans|Reti (VLAN)|3|1 default, 10 Uffici, 20 Ospiti',
  ]), JSON.stringify(await knownRows()));
  assert((await page.textContent('.dm-statusline')).includes('La mappa ha già tutto'), await page.textContent('.dm-statusline'));
  await page.click('.dm-explore-pop .dm-pop-buttons .dm-button:has-text("Chiudi")');
  assert(!(await page.isVisible('.dm-explore-pop')), 'Chiudi non chiude');

  // un'altra esplorazione, una settimana dopo: un apparato nuovo sulla porta 10 va dietro allo
  // switch non gestito di prima (non ne nasce un altro), il resto non si ripropone
  await exploreHere();
  usw.macs[10] = [...usw.macs[10], mac(0x53)];
  udm.macs[5] = [...udm.macs[5], mac(0x53)];
  udm.arp['10.3.0.53'] = mac(0x53);
  await step(udm, 1, 1, 0);
  await step(usw, 2, 1, 0);
  await step(ap, 3, 0, 0);
  await page.evaluate(() => dm.snmpExplore({ state: 'done', seed: '10.3.0.1', address: '10.3.0.1', read: ['10.3.0.1', '10.3.0.2', '10.3.0.5'], silent: 0, cut: false }));
  await page.waitForSelector('.dm-explore-pop');
  const again = await page.$$eval('.dm-explore-pop .dm-explore-row', (els) => els.map((el) => `${el.querySelector('.dm-explore-title').textContent} | ${el.querySelector('.dm-explore-detail').textContent}`));
  assert(JSON.stringify(again) === '["Host sulle porte1 | 10.3.0.53"]', JSON.stringify(again));
  await page.click(go);
  const later = await map();
  const added = later.nodes.find((n) => n.host === '10.3.0.53');
  const hubLater = later.nodes.find((n) => n.name === 'Switch non gestito');
  assert(added && later.nodes.filter((n) => n.name.startsWith('Switch non gestito')).length === 1, JSON.stringify(later.nodes.map((n) => n.name)));
  assert(later.links.some((l) => (l.a === hubLater.id && l.b === added.id) || (l.b === hubLater.id && l.a === added.id)), 'il nuovo non sta dietro allo switch non gestito');
  await page.keyboard.press(`${mod}+z`);
  assert((await map()).nodes.length === 14, 'Annulla della seconda esplorazione');

  // un Annulla toglie tutto
  await page.keyboard.press(`${mod}+z`);
  const back = await map();
  assert(back.nodes.length === 2 && back.links.length === 0 && (back.vlans ?? []).length === 0 && !back.nodes.find((n) => n.id === 'nudm').serial, JSON.stringify(back.nodes.map((n) => n.name)));
  await clickNode('nudm');
  await page.click('.dm-inspector .dm-snmp-explore button:has-text("Rivedi")');
  await page.waitForSelector('.dm-explore-pop');
  assert((await page.$$('.dm-explore-pop .dm-explore-row')).length === 7, 'dopo Annulla il riepilogo non torna intero');
  await page.keyboard.press('Escape');

  // in sola vista l'esplorazione non c'e'
  await page.evaluate(() => dm.mode('view'));
  await clickNode('nudm');
  assert(!(await page.isVisible('.dm-inspector .dm-snmp-explore')) && !(await page.isVisible(exploreButton)), 'Esplora in sola vista');
  assert((await page.textContent(readButton)).trim() === 'Leggi ora', 'Leggi ora in sola vista');
  await page.evaluate(() => dm.mode('edit'));
});

await check('Esplora: due switch Cisco dietro uno switch che non si presenta (LLDP e CDP sulla stessa porta)', async () => {
  await reset({ v: 1, current: 'mexp3', maps: [{ id: 'mexp3', name: 'Sede', nodes: [
    { id: 'ncore', kind: 'switch', name: 'core', host: '10.5.0.1', snmp: true, x: 0, y: 0 },
    { id: 'nold', kind: 'pc', name: 'Vecchio', x: 300, y: 0 },
    { id: 'nold2', kind: 'pc', name: 'Vecchio 2', x: 600, y: 0 },
    { id: 'nold3', kind: 'pc', name: 'Vecchio 3', x: 900, y: 0 },
  ], links: [], zones: [], view: { x: 300, y: 200, k: 0.7 } }] });
  await clickNode('ncore');
  await exploreHere();
  const mac = (n) => `00:11:22:bb:00:${n.toString(16).padStart(2, '0')}`;
  const core = {
    ok: true, address: '10.5.0.1', name: 'core', vendor: 'Cisco', model: 'C9300-24T', serial: 'FOC1', capabilities: ['bridge', 'router'], kind: 'switch',
    interfaces: Array.from({ length: 6 }, (_, i) => ({ index: i + 1, name: `Gi1/0/${i + 1}`, descr: `GigabitEthernet1/0/${i + 1}`, type: 6, speed: 1000, up: true, mac: mac(0x10 + i) })),
    neighbors: [
      { ifIndex: 4, port: 'Gi1/0/4', protocol: 'lldp', name: 'sw-a', mac: mac(0x20), address: '10.5.0.2', remotePort: 'Gi0/1', capabilities: ['bridge'] },
      { ifIndex: 4, port: 'Gi1/0/4', protocol: 'cdp', name: 'sw-b.example.local', address: '10.5.0.3', remotePort: 'GigabitEthernet0/2', capabilities: ['bridge'], model: 'cisco WS-C2960-8TC-L' },
    ],
    macs: { 4: [mac(0x20), mac(0x30)] },
    arp: { '10.5.0.2': mac(0x20), '10.5.0.3': mac(0x30) },
  };
  const swa = {
    ok: true, address: '10.5.0.2', name: 'sw-a', vendor: 'Cisco', model: 'C1000-8T', serial: 'FOC2', capabilities: ['bridge'], kind: 'switch',
    interfaces: Array.from({ length: 8 }, (_, i) => ({ index: i + 1, name: `Gi0/${i + 1}`, descr: `GigabitEthernet0/${i + 1}`, type: 6, speed: 1000, up: i === 0, mac: mac(0x20) })),
    neighbors: [{ ifIndex: 1, port: 'Gi0/1', protocol: 'lldp', name: 'core', mac: mac(0x13), address: '10.5.0.1', remotePort: 'Gi1/0/4', capabilities: ['bridge', 'router'] }],
    macs: { 1: [mac(0x13), mac(0x30)] },
  };
  await page.evaluate(([a, b]) => {
    dm.snmp(a.address, a);
    dm.snmpExplore({ state: 'running', seed: '10.5.0.1', address: a.address, done: 1, waiting: 2, silent: 0, name: a.name, vendors: {} });
    dm.snmp(b.address, b);
    dm.snmpExplore({ state: 'running', seed: '10.5.0.1', address: b.address, done: 2, waiting: 0, silent: 1, name: b.name, vendors: {} });
    dm.snmpExplore({ state: 'done', seed: '10.5.0.1', address: '10.5.0.1', read: ['10.5.0.1', '10.5.0.2'], silent: 1, cut: true });
  }, [core, swa]);
  await page.waitForSelector('.dm-explore-pop');
  assert((await page.textContent('.dm-explore-pop .dm-explore-cut')).includes('64 apparati'), 'non dice che si e fermata');
  await page.click('.dm-explore-pop .dm-pop-buttons .dm-button.primary');
  const m = await map();
  const by = (name) => m.nodes.find((n) => n.name === name);
  const hub = by('Switch non gestito');
  const swaNode = by('sw-a');
  const swbNode = by('sw-b');
  const between = (a, b) => m.links.find((l) => (l.a === a.id && l.b === b.id) || (l.a === b.id && l.b === a.id));
  const coreNode = m.nodes.find((n) => n.id === 'ncore');
  assert(hub && swaNode && swbNode && swaNode.model === 'Cisco C1000-8T' && swaNode.ports === 8, JSON.stringify(m.nodes.map((n) => n.name)));
  const up = between(coreNode, hub);
  assert(up && (up.a === coreNode.id ? up.pa : up.pb) === 'Gi1/0/4', JSON.stringify(up));
  const toA = between(hub, swaNode);
  const toB = between(hub, swbNode);
  assert(toA && (toA.a === swaNode.id ? toA.pa : toA.pb) === 'Gi0/1', JSON.stringify(toA));
  assert(toB && (toB.a === swbNode.id ? toB.pa : toB.pb) === 'GigabitEthernet0/2', JSON.stringify(toB));
  // sw-a vede core via LLDP attraverso lo switch muto: non e' un cavo diretto
  assert(!between(coreNode, swaNode) && m.links.length === 3, JSON.stringify(m.links));
  // su una mappa gia' piena gli apparati che c'erano restano dove sono
  assert(JSON.stringify(['ncore', 'nold', 'nold2', 'nold3'].map((id) => m.nodes.find((n) => n.id === id)).map((n) => [n.x, n.y])) === '[[0,0],[300,0],[600,0],[900,0]]', JSON.stringify(m.nodes.map((n) => [n.name, n.x, n.y])));
  await page.keyboard.press(`${mod}+z`);
  assert((await map()).nodes.length === 4 && (await map()).links.length === 0, 'Annulla');
});

await check('Esplora: una per volta, l app occupata o una UDM che non risponde', async () => {
  await reset({ v: 1, current: 'mexp2', maps: [{ id: 'mexp2', name: 'Casa', nodes: [
    { id: 'nr1', kind: 'router', name: 'R1', host: '10.4.0.1', snmp: true, x: 0, y: 0 },
    { id: 'nr2', kind: 'switch', name: 'S2', host: '10.4.0.2', snmp: true, x: 400, y: 0 },
  ], links: [], zones: [], view: { x: 300, y: 200, k: 0.8 } }] });
  await clickNode('nr1');
  await exploreHere();
  // un altro apparato non parte finche' questa non finisce
  await clickNode('nr2');
  const other = await exploreState();
  assert(other === 'off: già in corso altrove', `due esplorazioni insieme: ${other}`);
  // l'apparato non risponde: lo dice, e niente riepilogo
  await page.evaluate(() => dm.snmpExplore({ state: 'done', seed: '10.4.0.1', address: '10.4.0.1', read: [], silent: 1, cut: false }));
  assert(!(await page.isVisible('.dm-explore-pop')), 'riepilogo senza letture');
  assert((await page.textContent('.dm-statusline')).includes('R1 non ha risposto via SNMP'), await page.textContent('.dm-statusline'));
  assert(await exploreState() === 'on', 'finita, non si riparte');
  // l'app ne ha gia' una in corso (un'altra finestra): lo dice
  await exploreHere();
  await page.evaluate(() => dm.snmpExplore({ state: 'busy', seed: '10.4.0.2', read: [], silent: 0, cut: false }));
  assert((await page.textContent('.dm-statusline')).includes('già un\'esplorazione in corso'), await page.textContent('.dm-statusline'));
  assert(await exploreState() === 'on', 'occupata, non si riparte');
  const alert = page.locator('.dm-statusline [role="status"]');
  assert(await alert.isVisible(), 'avviso non annunciato');
  // con la scheda aperta sta nella parte libera della tela, non sotto di lei
  const note = await page.locator('.dm-status-pass').boundingBox();
  const card = await page.locator('.dm-inspector').boundingBox();
  assert(note.x + note.width <= card.x, `avviso sotto la scheda: ${note.x + note.width} > ${card.x}`);
  await alert.getByRole('button', { name: 'Chiudi avviso' }).click();
  assert(!(await page.isVisible('.dm-status-pass')), 'avviso rimasto dopo la chiusura');
});

await check('Accesso della scheda (solo il nome), le proposte dalle letture, Rinomina e Collega da SNMP in un passo di Annulla', async () => {
  // gli accessi delle Impostazioni arrivano senza credenziali; i doppioni, quelli senza nome e
  // quelli che si spacciano per gli accessi gia' pronti (@v2c) no
  await reset({ v: 1, current: 'macc', maps: [{ id: 'macc', name: 'Accessi', nodes: [
    { id: 'nudm', kind: 'router', name: 'Router', host: '10.7.0.1', snmp: true, x: 0, y: -260 },
    { id: 'nsw5', kind: 'switch', name: 'Switch 2', host: '10.7.0.2', snmp: true, x: 0, y: 0 },
    { id: 'npc5', kind: 'pc', name: 'PC', host: '10.7.0.30', mac: '00:11:22:aa:cc:30', x: -300, y: 260 },
    { id: 'nap5', kind: 'ap', name: 'AP', host: '10.7.0.40', mac: '00:11:22:aa:cc:40', x: 300, y: 260 },
  ], links: [{ id: 'l51', a: 'nudm', b: 'nsw5', kind: 'eth' }], zones: [], view: { x: 420, y: 330, k: 0.7 } }] }, {
    access: [
      { name: 'Console UniFi', kind: 'unifi', label: 'API UniFi · 10.7.0.1' },
      { name: 'Switch v3', kind: 'snmp', version: '3', label: 'SNMPv3 · SHA/AES-128' },
      { name: 'console unifi', kind: 'snmp', version: '2c', label: 'doppione' },
      { name: '  ', kind: 'snmp', version: '2c', label: 'senza nome' },
      { name: '@v2c', kind: 'snmp', version: '1', label: 'finto' },
    ],
  });
  let asked = [];
  for (let i = 0; i < 30 && asked.filter((x) => x.t === 'snmp').length < 2; i++) {
    asked.push(...await messages());
    await page.waitForTimeout(100);
  }
  assert(asked.filter((x) => x.t === 'snmp').map((x) => JSON.stringify(x)).sort().join(' ') === '{"t":"snmp","host":"10.7.0.1"} {"t":"snmp","host":"10.7.0.2"}', JSON.stringify(asked));

  await clickNode('nsw5');
  // Lettura: il protocollo (Auto), poi l'accesso; con Auto tutti quelli che ci sono, divisi per protocollo
  const options = () => page.$$eval('.dm-inspector select[data-field="access"] option', (els) => els.map((el) => `${el.value}=${el.textContent}`).join(' | '));
  const groups = () => page.$$eval('.dm-inspector select[data-field="access"] optgroup', (els) => els.map((el) => el.label).join(' | '));
  const proto = () => page.$$eval('.dm-inspector .dm-proto .dm-segment-item.on', (els) => els.map((el) => el.textContent).join(','));
  const note = async () => (await page.textContent('.dm-inspector .dm-access-row .dm-fbelow')).trim();
  assert((await page.textContent('.dm-inspector .dm-snmp > .dm-sect-head > span')).trim() === 'Lettura', 'titolo della sezione');
  assert(await proto() === 'Auto', await proto());
  assert(await options() === '=Automatico | @v1=Community predefinita | @v2c=Community predefinita | @v3=Utente v3 predefinito · manca | Switch v3=Switch v3 | Console UniFi=Console UniFi · UniFi', await options());
  assert(await groups() === 'SNMP v1 | SNMP v2c | SNMPv3 | API della marca', await groups());
  assert(await note() === 'L\'accesso delle Impostazioni che copre questo indirizzo; se nessuno, l\'SNMP predefinito (v2c).', await note());

  // la console UniFi con l'API: il suo nome e quelli dei client; lo switch in SNMPv3 vede il PC
  // nella tabella MAC, l'AP e la console con LLDP
  const udm = {
    ok: true, address: '10.7.0.1', name: 'UDM Casa', version: 'API UniFi', source: 'unifi', access: 'Console UniFi', window: 0,
    vendor: 'Ubiquiti', model: 'UDM-Pro', interfaces: [], neighbors: [], macs: {}, arp: {},
    names: { '00:11:22:aa:cc:30': 'PC di Anna', '00:11:22:AA:CC:40': 'AP Salotto', 'non-un-mac': 'niente' },
    ports: [{ index: 1, kind: 'rj45', number: 1, label: '', poe: 'at', powered: true }, { index: 9, kind: 'sfp', number: 1, label: 'SFP+', poe: '<script>' }],
    disks: [{ slot: 1, name: 'Disco 1', model: 'WD Red', state: 'ok', kind: 'hdd', bytes: 4e12, celsius: 36 }, { slot: 2, state: 'strano', kind: 'floppy', bytes: -5 }],
    volumes: [{ name: 'Volume 1', level: 'RAID 1', state: 'ok', bytes: 4e12, free: 1e12 }],
    bays: 4,
  };
  const sw = {
    ok: true, address: '10.7.0.2', name: 'sw-piano1.example.local', version: 'v3', access: 'Switch v3', window: 0,
    interfaces: [1, 2, 3].map((index) => ({ index, name: `Port ${index}`, descr: `Port ${index}`, type: 6, speed: 1000, up: true })),
    neighbors: [
      { ifIndex: 1, port: 'Port 1', protocol: 'lldp', name: 'udm-casa', mac: '', address: '10.7.0.1', remotePort: 'Port 9' },
      { ifIndex: 3, port: 'Port 3', protocol: 'lldp', name: 'ap-salotto', mac: '00:11:22:aa:cc:40', address: '10.7.0.40', remotePort: 'eth0' },
    ],
    macs: { 2: ['00:11:22:aa:cc:30'] },
    arp: {},
  };
  await page.evaluate(([a, b]) => { dm.snmp('10.7.0.1', a); dm.snmp('10.7.0.2', b); }, [udm, sw]);
  await frame();
  const kept = await page.evaluate(() => {
    const r = dm.store.snmp.get('10.7.0.1');
    return JSON.stringify({ source: r.source, version: r.version, access: r.access, names: [...r.names], poe: r.ports.map((p) => [p.poe, p.powered]), disks: r.disks.map((d) => [d.slot, d.state, d.kind, d.bytes, d.celsius]), volumes: r.volumes.map((v) => [v.name, v.level, v.free]), bays: r.bays });
  });
  assert(kept === JSON.stringify({ source: 'unifi', version: 'API UniFi', access: 'Console UniFi', names: [['00:11:22:aa:cc:30', 'PC di Anna'], ['00:11:22:aa:cc:40', 'AP Salotto']], poe: [['at', true], ['', false]], disks: [[1, 'ok', 'hdd', 4e12, 36], [2, 'ok', '', 0, 0]], volumes: [['Volume 1', 'RAID 1', 1e12]], bays: 4 }), kept);
  const title = (await page.textContent('.dm-inspector .dm-snmp-title')).trim();
  assert(/^Letta alle \d\d:\d\d \(SNMPv3\) con «Switch v3»$/.test(title), title);
  assert((await page.textContent('.dm-inspector .dm-snmp-detail')).trim() === 'sw-piano1.example.local · 3 interfacce · 2 vicini · 1 MAC', await page.textContent('.dm-inspector .dm-snmp-detail'));

  // la scelta dell'accesso: solo il nome sulla mappa, e la lettura riparte con quello; il protocollo lo segue
  await page.selectOption('.dm-inspector select[data-field="access"]', 'Console UniFi');
  let node = (await map()).nodes.find((n) => n.id === 'nsw5');
  assert(node.access === 'Console UniFi', JSON.stringify(node));
  assert(!JSON.stringify(await map()).includes('API UniFi · 10.7.0.1'), 'il riassunto dell accesso e\' finito nella mappa');
  asked = (await messages()).filter((x) => x.t === 'snmp');
  assert(asked.length === 1 && asked[0].host === '10.7.0.2' && asked[0].access === 'Console UniFi', JSON.stringify(asked));
  assert(await proto() === 'API', 'il protocollo non segue l accesso');
  assert(await options() === 'Console UniFi=Console UniFi · UniFi | +unifi=Nuovo accesso API UniFi… | +mikrotik=Nuovo accesso API MikroTik…', await options());
  assert(await note() === 'API UniFi · 10.7.0.1', await note());
  // cambiato di nuovo mentre la lettura e' in giro (dal protocollo: v3 prende l'unico accesso v3): si rilegge appena torna
  await page.click('.dm-inspector .dm-proto .dm-segment-item span:text-is("v3")');
  assert((await map()).nodes.find((n) => n.id === 'nsw5').access === 'Switch v3', 'v3 non prende l accesso v3');
  assert(await options() === '@v3=Utente v3 predefinito · manca | Switch v3=Switch v3 | +snmp:3=Nuovo accesso SNMPv3…', await options());
  assert((await messages()).filter((x) => x.t === 'snmp').length === 0, 'due letture insieme per lo stesso apparato');
  await page.evaluate((b) => dm.snmp('10.7.0.2', b), { ...sw, access: 'Console UniFi', ok: false, error: 'La console non conosce 10.7.0.2' });
  asked = (await messages()).filter((x) => x.t === 'snmp');
  assert(asked.length === 1 && asked[0].access === 'Switch v3', JSON.stringify(asked));
  await page.evaluate((b) => dm.snmp('10.7.0.2', b), sw);
  // la cassaforte si chiude: gli accessi spariscono, quello scelto resta scritto e si dice
  await page.evaluate(() => dm.access([]));
  assert((await options()) === '=Automatico | Switch v3=Switch v3 · non c\'è più nelle Impostazioni | @v1=Community predefinita | @v2c=Community predefinita | @v3=Utente v3 predefinito · manca', await options());
  assert(await groups() === 'SNMP v1 | SNMP v2c | SNMPv3', 'un gruppo vuoto nel menu: ' + await groups());
  assert(await proto() === '', 'un protocollo scelto per un accesso che non c\'e\' piu\'');
  assert((await note()).includes('non c\'è più'), 'manca il perche\'');
  await page.evaluate(() => dm.access([{ name: 'Console UniFi', kind: 'unifi', label: 'API UniFi · 10.7.0.1' }, { name: 'Switch v3', kind: 'snmp', version: '3', label: 'SNMPv3 · SHA/AES-128' }]));
  assert(await proto() === 'v3' && await note() === 'SNMPv3 · SHA/AES-128', 'l accesso tornato non si rivede');

  // la scheda del PC: tutto tra le proposte, il nome dalla console e il cavo dalla tabella MAC dello
  // switch (con chi lo dice); le letture degli altri non hanno piu' una striscia a parte
  await clickNode('npc5');
  const offers = () => page.$$eval('.dm-inspector .dm-offers-sect .dm-snmp-offer', (els) => els.map((el) => [
    el.querySelector('.dm-snmp-offer-title').textContent,
    el.querySelector('.dm-snmp-offer-seen')?.textContent ?? '',
    el.querySelector('.dm-snmp-offer-detail').textContent,
    el.querySelector('button').textContent,
  ].join(' | ')));
  assert((await offers()).join('\n') === [
    'Nome: «PC di Anna» |  | Lo dice l\'API UniFi | Rinomina',
    'Collega «Switch 2» | Dalla lettura di «Switch 2» | Port 2 · tabella MAC | Collega',
  ].join('\n'), (await offers()).join('\n'));
  assert(!(await page.isVisible('.dm-inspector .dm-from-snmp')), 'la striscia Da SNMP su un apparato solo');
  await page.click('.dm-inspector .dm-snmp-offer[data-key="name"] button');
  assert((await map()).nodes.find((n) => n.id === 'npc5').name === 'PC di Anna', 'Rinomina dalla proposta');
  assert((await offers()).length === 1, 'il nome e\' gia\' quello: la proposta resta');
  await page.keyboard.press(`${mod}+z`);
  assert((await map()).nodes.find((n) => n.id === 'npc5').name === 'PC', 'Annulla non torna al nome di prima');
  // il cavo, proposto dalla scheda del PC: le porte le dice lo switch che lo legge
  await page.click('.dm-inspector .dm-snmp-offer[data-key="nsw5/link:npc5"] button');
  const fromPc = (await map()).links.find((l) => [l.a, l.b].includes('npc5'));
  assert(fromPc && fromPc.a === 'nsw5' && fromPc.pa === 'Port 2', JSON.stringify(fromPc));
  await page.keyboard.press(`${mod}+z`);
  assert(!(await map()).links.some((l) => [l.a, l.b].includes('npc5')), 'Annulla non toglie il cavo');

  // tutti insieme: quattro nomi e tre cavi (due nuovi, uno con le porte), un Annulla ciascuno
  await page.evaluate(() => dm.store.select(['nudm', 'nsw5', 'npc5', 'nap5']));
  await frame();
  assert((await page.textContent('.dm-inspector .dm-from-snmp-text')).trim() === 'Secondo SNMP: 4 nomi nuovi, 3 cavi', await page.textContent('.dm-inspector .dm-from-snmp-text'));
  await page.click('.dm-inspector .dm-from-snmp button:has-text("Rinomina da SNMP")');
  let m = await map();
  const names = Object.fromEntries(m.nodes.map((n) => [n.id, n.name]));
  assert(JSON.stringify(names) === JSON.stringify({ nudm: 'UDM Casa', nsw5: 'sw-piano1', npc5: 'PC di Anna', nap5: 'ap-salotto' }), JSON.stringify(names));
  await page.keyboard.press(`${mod}+z`);
  m = await map();
  assert(m.nodes.map((n) => n.name).join(',') === 'Router,Switch 2,PC,AP', 'un Annulla solo per tutti i nomi');

  await page.click('.dm-inspector .dm-from-snmp button:has-text("Collega da SNMP")');
  m = await map();
  const pcLink = m.links.find((l) => [l.a, l.b].includes('npc5'));
  const apLink = m.links.find((l) => [l.a, l.b].includes('nap5'));
  const up = m.links.find((l) => l.id === 'l51');
  assert(m.links.length === 3 && pcLink?.a === 'nsw5' && pcLink.pa === 'Port 2' && apLink?.pa === 'Port 3' && apLink.pb === 'eth0', JSON.stringify(m.links));
  assert(up.pa === 'Port 9' && up.pb === 'Port 1' && up.speed === '1G', JSON.stringify(up));
  assert((await page.textContent('.dm-statusline')).includes('Da SNMP: 2 cavi nuovi e 1 cavo sistemato'), await page.textContent('.dm-statusline'));
  await page.keyboard.press(`${mod}+z`);
  m = await map();
  assert(m.links.length === 1 && !m.links[0].pa && !m.links[0].pb, 'un Annulla solo per tutti i cavi');

  // tutti quelli che si leggono insieme: la lettura accesa e lo stesso accesso, un Annulla ciascuno
  assert((await page.textContent('.dm-inspector .dm-many-read-text')).trim() === 'Se ne leggono 2 su 3.', await page.textContent('.dm-inspector .dm-many-read-text'));
  assert(await page.inputValue('.dm-inspector select[data-field="access-many"]') === '*', 'accessi diversi: niente scelto');
  await messages();
  await page.click('.dm-inspector button[aria-label="Leggi tutti gli apparati scelti"]');
  m = await map();
  assert(m.nodes.filter((n) => n.snmp).map((n) => n.id).join(',') === 'nudm,nsw5,nap5', JSON.stringify(m.nodes));
  assert((await messages()).some((x) => x.t === 'snmp' && x.host === '10.7.0.40' && x.mac === '00:11:22:aa:cc:40'), 'l AP acceso non si legge');
  await page.selectOption('.dm-inspector select[data-field="access-many"]', 'Console UniFi');
  m = await map();
  assert(m.nodes.filter((n) => n.access === 'Console UniFi').map((n) => n.id).join(',') === 'nudm,nsw5,nap5', JSON.stringify(m.nodes.map((n) => [n.id, n.access])));
  await page.keyboard.press(`${mod}+z`);
  m = await map();
  assert(m.nodes.map((n) => n.access).join(',') === ',Switch v3,,', JSON.stringify(m.nodes.map((n) => [n.id, n.access])));
  await page.keyboard.press(`${mod}+z`);
  assert(!(await map()).nodes.find((n) => n.id === 'nap5').snmp, 'Annulla non spegne la lettura accesa');

  // il menu del destro: le stesse due voci, per l'apparato sotto il mouse
  await page.evaluate(() => dm.store.deselect());
  const at = await body('nap5');
  await page.mouse.click(at.x, at.y, { button: 'right' });
  assert(await page.isEnabled('.dm-menu-row:has-text("Collega da SNMP")'), 'Collega da SNMP nel menu');
  await page.click('.dm-menu-row:has-text("Rinomina da SNMP")');
  assert((await map()).nodes.find((n) => n.id === 'nap5').name === 'ap-salotto', 'Rinomina da SNMP dal menu');
});

await check('la scheda di un apparato elenca i suoi interventi e ne apre uno nuovo, anche in sola vista', async () => {
  const doc = { v: 1, current: 'mint', maps: [{ id: 'mint', name: 'Interventi', nodes: [
    { id: 'nint1', kind: 'nas', name: 'NAS', host: '10.4.2.5', x: 0, y: 0 },
    { id: 'nint2', kind: 'switch', name: 'Switch', host: '10.4.2.2', x: 300, y: 0 },
  ], links: [], zones: [], view: { x: 200, y: 160, k: 0.8 } }] };
  await reset(doc, { interventions: [
    { map: 'mint', node: 'nint1', sheet: 'aaa111', name: 'NAS · 10/12/2026', date: '2026-12-10', done: true },
    { map: 'mint', node: 'nint1', sheet: 'bbb222', name: 'NAS · 20/12/2026', date: '2026-12-20', done: false },
    { map: 'altra', node: 'nint1', sheet: 'ccc333', name: 'di un\'altra mappa', date: '2026-12-21', done: false },
    { map: 'mint', node: 'nint2', sheet: 'ddd444', name: 'Switch · 01/12/2026', date: '2026-12-01', done: false },
  ] });
  await clickNode('nint1');
  await reveal('.dm-inspector .dm-intervention-new');
  const names = await page.$$eval('.dm-inspector .dm-intervention .dm-intervention-name', (els) => els.map((el) => el.textContent));
  assert(JSON.stringify(names) === JSON.stringify(['NAS · 20/12/2026', 'NAS · 10/12/2026']), JSON.stringify(names));
  assert(await page.$$eval('.dm-inspector .dm-intervention.done', (els) => els.length) === 1, 'quello concluso');
  await page.click('.dm-inspector .dm-intervention:has-text("NAS · 20/12/2026")');
  let sent = await messages();
  assert(sent.some((m) => m.t === 'sheet' && m.id === 'bbb222'), JSON.stringify(sent));
  await page.click('.dm-inspector .dm-intervention-new');
  sent = await messages();
  const asked = sent.find((m) => m.t === 'intervention');
  assert(asked && asked.map === 'mint' && asked.node === 'nint1' && asked.name === 'NAS' && asked.host === '10.4.2.5', JSON.stringify(sent));

  // arriva un intervento nuovo: la scheda aperta lo mostra
  await page.evaluate(() => dm.interventions([{ map: 'mint', node: 'nint1', sheet: 'eee555', name: 'NAS · 21/12/2026', date: '2026-12-21', done: false }]));
  assert((await page.$$eval('.dm-inspector .dm-intervention-name', (els) => els.map((el) => el.textContent))).join() === 'NAS · 21/12/2026', 'non si aggiorna');

  // in sola vista si apre lo stesso: si scrive nella nota, non nella mappa
  await reset(doc, { mode: 'view' });
  await clickNode('nint2');
  await page.click('.dm-inspector .dm-intervention-new');
  assert((await messages()).some((m) => m.t === 'intervention' && m.node === 'nint2'), 'in sola vista');
});

await check('per ticket: alias stabili, niente dati riservati in CSV, JSON, SVG, PNG e testo copiato, e la mappa non cambia', async () => {
  const secret = { v: 1, current: 'mtk', maps: [{ id: 'mtk', name: 'SEGRETO-cliente', nodes: [
    { id: 'ntk1', kind: 'router', name: 'SEGRETO-router', host: '192.168.7.1', mac: 'aa:bb:cc:00:11:22', model: 'Ubiquiti UDM', place: 'SEGRETO-ufficio', serial: 'SEGRETO-SN', notes: 'SEGRETO-nota', owner: 'ptk1', access: 'SEGRETO-accesso', url: 'https://segreto.example.local', isp: 'SEGRETO-isp', x: 0, y: 0 },
    { id: 'ntk2', kind: 'switch', name: 'SEGRETO-switch', host: '192.168.7.2', model: 'USW-24', ports: 24, x: 300, y: 0 },
    { id: 'ntk3', kind: 'nas', name: 'SEGRETO-nas', host: 'nas.segreto.lan', x: 300, y: 260 },
    { id: 'ntk4', kind: 'pc', name: 'SEGRETO-pc', host: '192.168.8.20', x: 0, y: 260 },
  ], links: [
    { id: 'ltk1', a: 'ntk1', b: 'ntk2', kind: 'eth', speed: '1G', pa: '2', pb: '1', vlan: '10 SEGRETO-vlan', notes: 'SEGRETO-cavo' },
    { id: 'ltk2', a: 'ntk2', b: 'ntk3', kind: 'eth', speed: '10G' },
    { id: 'ltk3', a: 'ntk2', b: 'ntk4', kind: 'wifi', ssid: 'SEGRETO-wifi', band: '5' },
  ], zones: [{ id: 'ztk1', x: -60, y: -60, w: 500, h: 220, name: 'SEGRETO-zona', cidr: '192.168.7.0/24', vlan: '10', notes: 'SEGRETO-zona-nota' }],
  vlans: [{ id: 10, name: 'SEGRETO-vlan-nome', cidr: '192.168.7.0/24' }],
  people: [{ id: 'ptk1', name: 'SEGRETO-persona' }], view: { x: 200, y: 160, k: 0.7 } }] };
  await reset(secret);
  const before = await page.evaluate(() => dm.doc());
  await page.evaluate(() => {
    window.copiedForTicket = null;
    Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async (text) => { window.copiedForTicket = text; } } });
  });

  await page.click('.dm-tool:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Per ticket")');
  const preview = await page.textContent('.dm-ticket');
  assert(preview.includes('4 apparati con un alias') && preview.includes('«SEGRETO-router» →') && preview.includes('1 persone') && preview.includes('1 seriali'), preview);

  const sent = [];
  for (const format of ['Immagine PNG', 'Disegno SVG', 'Apparati (CSV)', 'Cavi (CSV)', 'Dati (JSON)', 'Copia come testo']) {
    if (!(await page.isVisible('.dm-ticket'))) {
      await page.click('.dm-tool:has-text("Esporta")');
      await page.click('.dm-menu-row:has-text("Per ticket")');
    }
    await page.click(`.dm-ticket .dm-button:has-text("${format}")`);
    await page.waitForTimeout(format === 'Immagine PNG' ? 400 : 50);
    sent.push(...(await messages()).filter((m) => m.t === 'export'));
  }
  const copied = await page.evaluate(() => window.copiedForTicket);
  assert(['png', 'svg', 'csv', 'json'].every((format) => sent.some((m) => m.format === format)) && sent.length === 5, JSON.stringify(sent.map((m) => m.format)));
  // il PNG nasce dallo stesso SVG ripulito: e' un PNG vero
  assert(Buffer.from(sent.find((m) => m.format === 'png').data, 'base64').subarray(1, 4).toString() === 'PNG', 'png');
  const everything = JSON.stringify(sent.filter((m) => m.format !== 'png')) + copied;
  for (const leak of ['SEGRETO', '192.168.', 'aa:bb:cc', 'segreto']) {
    assert(!everything.includes(leak), `nel ticket c'e' ${leak}: ${everything.slice(everything.indexOf(leak) - 80, everything.indexOf(leak) + 80)}`);
  }
  // la rete si capisce: gli alias, la stessa sottorete per router e switch, i cavi, i modelli
  assert(copied.includes('Router 1 (Router · 10.99.1.1 · Ubiquiti UDM') && copied.includes('Router 1 [2] — Switch 1 [1]'), copied);
  assert(copied.includes('10.99.1.2') && copied.includes('10.99.2.20') && copied.includes('host-1.example.invalid'), copied);
  assert(copied.includes('VLAN 10') && copied.includes('Wi-Fi 1'), copied);
  const json = JSON.parse(sent.find((m) => m.format === 'json').text);
  assert(json.nodes.length === 4 && json.links.length === 3 && json.zones[0].name === 'Zona 1' && json.zones[0].cidr === '10.99.1.0/24' && json.vlans[0].name === '', JSON.stringify(json));
  assert(json.nodes.find((n) => n.id === 'ntk1').mac.startsWith('00:00:5e:00:53:'), 'mac');

  // col consenso il testo libero esce, i dati personali no
  await page.click('.dm-tool:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Per ticket")');
  await page.click('.dm-ticket-consent input');
  assert((await page.textContent('.dm-ticket')).includes('inclusi'), 'il consenso non cambia l anteprima');
  await page.click('.dm-ticket .dm-button:has-text("Dati (JSON)")');
  const withText = (await messages()).find((m) => m.t === 'export').text;
  assert(withText.includes('SEGRETO-nota') && withText.includes('SEGRETO-zona') && !withText.includes('SEGRETO-persona') && !withText.includes('SEGRETO-SN') && !withText.includes('SEGRETO-router') && !withText.includes('192.168.'), withText);

  assert((await page.evaluate(() => dm.doc())) === before, 'la mappa e cambiata');
});

await check('un apparato che cambia stato accende un anello per un attimo, un cavo nuovo si traccia; non all apertura, non con riduci il movimento', async () => {
  const doc = { v: 1, current: 'mfx', maps: [{ id: 'mfx', name: 'Effetti', nodes: [
    { id: 'nfx1', kind: 'router', name: 'Router', host: '10.7.0.1', x: 0, y: 0 },
    { id: 'nfx2', kind: 'switch', name: 'Switch', host: '10.7.0.2', x: 320, y: 0 },
  ], links: [], zones: [], view: { x: 200, y: 160, k: 0.8 } }] };
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  try {
    await reset(doc, { hosts: [{ key: '10.7.0.1', ip: '10.7.0.1', state: 'up' }, { key: '10.7.0.2', ip: '10.7.0.2', state: 'unknown' }] });
    await frame();
    const classes = () => page.evaluate(() => ['nfx1', 'nfx2'].map((id) => document.querySelector(`[data-id="${id}"].dm-node`).getAttribute('class')));
    assert((await classes()).every((c) => !c.includes('flash')), `all'apertura: ${await classes()}`);
    // il router si spegne, lo switch e' controllato per la prima volta: solo il router
    await page.evaluate(() => dm.hosts([{ key: '10.7.0.1', ip: '10.7.0.1', state: 'down' }, { key: '10.7.0.2', ip: '10.7.0.2', state: 'up' }]));
    await frame();
    const [router, sw] = await classes();
    assert(router.includes('flash-down') && !sw.includes('flash'), `${router} | ${sw}`);
    const ring = await page.$eval('[data-id="nfx1"] .dm-node-ring', (el) => getComputedStyle(el).animationName);
    assert(ring === 'dm-flash', ring);

    // un cavo nuovo sulla mappa aperta si traccia (all'apertura no: ci pensa l'onda)
    await clickNode('nfx1');
    await page.click('.dm-inspector button:has-text("Collega a…")');
    await page.keyboard.type('swi');
    await page.keyboard.press('Enter');
    await page.waitForSelector('.dm-links .dm-link-line', { state: 'attached', timeout: 3000 });
    const drawing = await page.evaluate(() => [...document.querySelectorAll('.dm-links .dm-link-line')].map((el) => el.getAnimations().map((a) => a.effect?.getKeyframes?.()[0]?.strokeDashoffset ?? '').join()));
    assert(drawing.length === 1 && drawing[0] !== '', `il cavo non si traccia: ${JSON.stringify(drawing)}`);
    await reset(JSON.parse(await page.evaluate(() => dm.doc())));
    const opened = await page.evaluate(() => [...document.querySelectorAll('.dm-links .dm-link-line')].map((el) => el.getAnimations().length));
    assert(opened.every((n) => n === 0), `all'apertura il cavo si traccia: ${opened}`);
  } finally {
    await page.emulateMedia({ reducedMotion: 'reduce' });
  }
});

await check('senza Monitoraggio la mappa non legge da sola: le letture partono solo quando il modo lo consente', async () => {
  const doc = { v: 1, current: 'mquiet', maps: [{ id: 'mquiet', name: 'Quieta', nodes: [
    { id: 'nqsw', kind: 'switch', name: 'Switch', host: '10.4.1.3', snmp: true, x: 0, y: 0 },
  ], links: [], zones: [], view: { x: 200, y: 160, k: 0.7 } }] };
  await resetKeepingReads(doc, { automatic: false });
  await page.waitForTimeout(1500);
  const quiet = (await messages()).filter((x) => x.t === 'snmp');
  assert(quiet.length === 0, `letture senza Monitoraggio: ${JSON.stringify(quiet)}`);
  // il modo diventa Monitoraggio: la lettura parte senza riaprire la mappa
  await page.evaluate(() => dm.automatic(true));
  const asked = await until(async () => (await messages()).find((x) => x.t === 'snmp' && x.host === '10.4.1.3') ?? null, 15000);
  assert(asked, 'col Monitoraggio la lettura non parte');
  // e una mappa riaperta senza dirlo legge come sempre
  await page.evaluate(() => dm.automatic(false));
  const other = JSON.parse(JSON.stringify(doc));
  other.maps[0].nodes[0].host = '10.4.1.4';
  await resetKeepingReads(other);
  assert(await until(async () => (await messages()).some((x) => x.t === 'snmp' && x.host === '10.4.1.4'), 15000), 'riaperta senza opzione non legge');
});

await check('un apparato in Automatico porta con la lettura le console UniFi della mappa, e una lettura fallita dice come è stata chiesta', async () => {
  // la Dream Machine si legge con un accesso API UniFi senza indirizzo (la console e' lei); l'AP e il
  // NAS sono appena aggiunti, in «Automatico» e con un accesso SNMP v3; il MikroTik e' un'altra API
  // Altre prove usano lo stesso indirizzo: load conserva letture e richieste in corso.
  await page.evaluate(() => dm.clear());
  await resetKeepingReads({ v: 1, current: 'mcons', maps: [{ id: 'mcons', name: 'Console', nodes: [
    { id: 'ncudm', kind: 'router', name: 'Dream Machine', host: '10.4.0.1', access: 'UniFi casa', snmp: true, x: 0, y: 0 },
    { id: 'ncap', kind: 'ap', name: 'AP', host: '10.4.0.20', mac: '00:11:22:aa:00:20', model: 'Ubiquiti Inc.', snmp: true, x: 320, y: 0 },
    { id: 'ncnas', kind: 'nas', name: 'NAS', host: '10.4.0.30', access: 'NAS v3', snmp: true, x: 0, y: 300 },
    { id: 'ncprn', kind: 'printer', name: 'Stampante', host: '10.4.0.40', access: '@v1', snmp: true, x: 320, y: 300 },
    { id: 'ncmk', kind: 'router', name: 'MikroTik', host: '10.4.0.2', access: 'Router MikroTik', x: 640, y: 0 },
    { id: 'ncsw', kind: 'switch', name: 'Switch', host: '10.4.0.3', access: 'Switch casa', snmp: true, x: 640, y: 300 },
  ], links: [], zones: [], view: { x: 200, y: 160, k: 0.7 } }] }, {
    access: [
      { name: 'UniFi casa', kind: 'unifi', label: 'API UniFi' },
      { name: 'Router MikroTik', kind: 'mikrotik', label: 'API MikroTik · 10.4.0.2' },
      { name: 'NAS v3', kind: 'snmp', version: '3', label: 'SNMP v3' },
      { name: 'Switch casa', kind: 'snmp', version: '2c', label: 'SNMP v2c' },
    ],
    snmpDefault: { version: '3+2c', v3: true },
  });
  const asked = [];
  // fino a 15 secondi: le letture partono una dopo l'altra, e su una macchina lenta ci mettono di piu'
  for (const deadline = Date.now() + 15000; Date.now() < deadline && asked.filter((x) => x.t === 'snmp').length < 5;) {
    asked.push(...await messages());
    await page.waitForTimeout(100);
  }
  const reads = Object.fromEntries(asked.filter((x) => x.t === 'snmp').map((x) => [x.host, x]));
  // solo l'AP in «Automatico» porta le console: la Dream Machine col suo accesso UniFi (non il MikroTik)
  assert(JSON.stringify(reads['10.4.0.20']) === '{"t":"snmp","host":"10.4.0.20","model":"Ubiquiti Inc.","mac":"00:11:22:aa:00:20","consoles":[{"access":"UniFi casa","host":"10.4.0.1"}]}', JSON.stringify(reads['10.4.0.20']));
  assert(['10.4.0.1', '10.4.0.3', '10.4.0.30', '10.4.0.40'].every((host) => reads[host] && !('consoles' in reads[host])), JSON.stringify(reads));

  // letture non riuscite: a chi, in che modo e con quali credenziali (solo i nomi)
  const detail = async (id) => {
    await clickNode(id);
    return (await page.textContent('.dm-inspector .dm-snmp-detail')).trim();
  };
  await page.evaluate(() => {
    dm.snmp('10.4.0.3', { ok: true, address: '10.4.0.3', name: 'sw-casa', version: 'v2c', source: 'snmp', access: 'Switch casa', interfaces: [] });
    dm.snmp('10.4.0.20', { ok: false, error: 'Nessuna risposta SNMP.', failure: 'noanswer', address: '10.4.0.20', version: 'v2c', source: 'snmp' });
    dm.snmp('10.4.0.30', { ok: false, error: 'Nessuna risposta SNMP.', failure: 'noanswer', address: '10.4.0.30', version: 'v3', source: 'snmp', access: 'NAS v3' });
    dm.snmp('10.4.0.40', { ok: false, error: 'Nessuna risposta SNMP.', failure: 'noanswer', address: '10.4.0.40', version: 'v1', source: 'snmp' });
    dm.snmp('10.4.0.1', { ok: false, error: 'La chiave API non va bene.', failure: 'apikey', address: '10.4.0.1', version: 'API UniFi', source: 'unifi', access: 'UniFi casa' });
  });
  await frame();
  let text = await detail('ncap');
  // muto con le credenziali predefinite, mentre lo switch risponde con «Switch casa»: lo si dice, non si prova
  assert(text === 'Nessuna risposta SNMP. Chiesta a 10.4.0.20 con l\'SNMP predefinito delle Impostazioni (v3, poi v2c). Altri apparati della mappa rispondono con «Switch casa»: se vale anche per questo, sceglilo in Accesso.', text);
  text = await detail('ncnas');
  assert(text === 'Nessuna risposta SNMP. Chiesta a 10.4.0.30 in SNMP v3 con l\'accesso «NAS v3».', text);
  text = await detail('ncprn');
  assert(text === 'Nessuna risposta SNMP. Chiesta a 10.4.0.40 con la community predefinita, in SNMP v1. Altri apparati della mappa rispondono con «Switch casa»: se vale anche per questo, sceglilo in Accesso.', text);
  text = await detail('ncudm');
  assert(text === 'La chiave API non va bene. Chiesta a 10.4.0.1 all\'API UniFi con «UniFi casa».', text);
  // fuori dalla rete locale non si chiede niente: non si dice come
  await page.evaluate(() => dm.snmp('10.4.0.30', { ok: false, error: 'Indirizzo non locale.', failure: 'notlocal', address: '10.4.0.30', source: 'snmp', access: 'NAS v3' }));
  text = await detail('ncnas');
  assert(text === 'Indirizzo non locale.', text);

  // l'AP letto dalla console: come e da chi, e il perche' sotto
  await page.evaluate(() => dm.snmp('10.4.0.20', {
    ok: true, address: '10.4.0.20', name: 'AP Ufficio', kind: 'ap', version: 'API UniFi', source: 'unifi', access: 'UniFi casa',
    hint: 'Non risponde in SNMP: l\'ha letto la console UniFi, con le porte e l\'uplink che conosce lei.', interfaces: [],
  }));
  await frame();
  await clickNode('ncap');
  const title = (await page.textContent('.dm-inspector .dm-snmp-title')).trim();
  assert(/^Letta alle \d\d:\d\d dall'API UniFi con «UniFi casa»$/.test(title), title);
  assert(await page.isVisible('.dm-inspector .dm-read-hint'), 'il perche\' della console non si vede');
  assert((await page.textContent('.dm-inspector .dm-read-hint')).trim() === 'Non risponde in SNMP: l\'ha letto la console UniFi, con le porte e l\'uplink che conosce lei.', await page.textContent('.dm-inspector .dm-read-hint'));
});

await check('Lettura dalla scheda: il protocollo (Auto, v1, v2c, v3, API) sceglie l\'accesso, «Nuovo accesso…» lo chiede all\'app', async () => {
  // un router MikroTik spento, un firewall che si legge, una stampante senza indirizzo; gli
  // accessi delle Impostazioni: due API (UniFi prima) e un SNMP v1; l'SNMP predefinito senza utente v3
  await reset({ v: 1, current: 'mproto', maps: [{ id: 'mproto', name: 'Protocolli', nodes: [
    { id: 'nmk', kind: 'router', name: 'Router', host: '10.9.0.1', model: 'MikroTik hEX', x: 0, y: 0 },
    { id: 'nfw', kind: 'firewall', name: 'Firewall', host: '10.9.0.2', snmp: true, x: 300, y: 0 },
    { id: 'npr', kind: 'printer', name: 'Stampante', x: 0, y: 300 },
  ], links: [], zones: [], view: { x: 300, y: 200, k: 0.8 } }] }, {
    access: [
      { name: 'Console UniFi', kind: 'unifi', label: 'API UniFi · 10.9.0.10' },
      { name: 'Router MikroTik', kind: 'mikrotik', label: 'API MikroTik · 10.9.0.1' },
      { name: 'Stampanti', kind: 'snmp', version: '1', label: 'SNMP v1 · community personalizzata' },
    ],
    snmpDefault: { version: '3+2c', v3: false },
  });
  const options = () => page.$$eval('.dm-inspector select[data-field="access"] option', (els) => els.map((el) => `${el.value}=${el.textContent}`).join(' | '));
  const proto = () => page.$$eval('.dm-inspector .dm-proto .dm-segment-item.on', (els) => els.map((el) => el.textContent).join(','));
  const note = async () => (await page.textContent('.dm-inspector .dm-access-row .dm-fbelow')).trim();
  const warned = () => page.$eval('.dm-inspector .dm-access-row .dm-fbelow span', (el) => el.classList.contains('warn'));
  const pick = (label) => page.click(`.dm-inspector .dm-proto .dm-segment-item span:text-is("${label}")`);
  const access = async (id) => (await map()).nodes.find((n) => n.id === id).access ?? '';
  const asks = async (host) => (await messages()).filter((x) => (x.t === 'snmp' && x.host === host) || x.t === 'access-new');

  await clickNode('nmk');
  assert(await proto() === 'Auto', await proto());
  assert(await note() === 'L\'accesso delle Impostazioni che copre questo indirizzo; se nessuno, l\'SNMP predefinito (v3, poi v2c).', await note());
  assert((await page.textContent('.dm-inspector .dm-snmp-title')).trim() === 'Spenta', 'la lettura spenta non lo dice');

  // v1 e v2c: la community delle Impostazioni con quella versione (gli accessi gia' pronti @v1, @v2c)
  await pick('v1');
  assert(await access('nmk') === '@v1' && await proto() === 'v1', await access('nmk'));
  assert(await options() === '@v1=Community predefinita | Stampanti=Stampanti | +snmp:1=Nuovo accesso SNMP v1…', await options());
  assert(await note() === 'La community delle Impostazioni › Accessi, SNMP predefinito, in SNMP v1.' && !(await warned()), await note());
  await page.selectOption('.dm-inspector select[data-field="access"]', 'Stampanti');
  assert(await access('nmk') === 'Stampanti' && await proto() === 'v1' && await note() === 'SNMP v1 · community personalizzata', await note());
  await pick('v2c');
  assert(await access('nmk') === '@v2c' && await proto() === 'v2c', await access('nmk'));
  assert(await options() === '@v2c=Community predefinita | +snmp:2c=Nuovo accesso SNMP v2c…', await options());
  assert((await asks('10.9.0.1')).length === 0, 'una lettura con l interruttore spento');

  // v3 senza utente predefinito e senza accessi v3: niente cambia sulla mappa, il menu chiede di crearne uno
  await pick('v3');
  assert(await access('nmk') === '@v2c' && await proto() === 'v3', 'v3 senza utente ha scritto un accesso');
  assert(await options() === '?=Scegli o crea un accesso SNMPv3 | @v3=Utente v3 predefinito · manca | +snmp:3=Nuovo accesso SNMPv3…', await options());
  assert(await page.inputValue('.dm-inspector select[data-field="access"]') === '?', 'il menu non chiede di scegliere');
  assert((await note()).startsWith('Nessun utente SNMPv3') && await warned(), await note());
  // di nuovo v2c: si torna a quello scritto
  await pick('v2c');
  assert(await proto() === 'v2c' && await note() === 'La community delle Impostazioni › Accessi, SNMP predefinito, in SNMP v2c.', await note());
  await pick('v3');

  // «Nuovo accesso SNMPv3…»: lo chiede all'app (tipo, versione, indirizzo; mai credenziali), il menu resta com'era
  await messages();
  await page.selectOption('.dm-inspector select[data-field="access"]', '+snmp:3');
  assert(JSON.stringify(await asks('10.9.0.1')) === '[{"t":"access-new","node":"nmk","kind":"snmp","version":"3","host":"10.9.0.1","name":""}]', 'la richiesta all app');
  assert(await page.inputValue('.dm-inspector select[data-field="access"]') === '?' && await access('nmk') === '@v2c', 'il menu non torna com era');

  // l'app l'ha creato: arriva con gli altri, l'apparato lo prende e si legge subito (un passo di Annulla)
  await page.evaluate(() => {
    dm.access([
      { name: 'Console UniFi', kind: 'unifi', label: 'API UniFi · 10.9.0.10' },
      { name: 'Router MikroTik', kind: 'mikrotik', label: 'API MikroTik · 10.9.0.1' },
      { name: 'Stampanti', kind: 'snmp', version: '1', label: 'SNMP v1 · community personalizzata' },
      { name: 'Router v3', kind: 'snmp', version: '3', label: 'SNMPv3 · SHA/AES-128' },
    ], { version: '3+2c', v3: false });
  });
  assert(await page.evaluate(() => dm.accessMade('nmk', 'Router v3')) === true, 'accessMade');
  let node = (await map()).nodes.find((n) => n.id === 'nmk');
  assert(node.access === 'Router v3' && node.snmp === true, JSON.stringify(node));
  assert(JSON.stringify(await asks('10.9.0.1')) === '[{"t":"snmp","host":"10.9.0.1","model":"MikroTik hEX","access":"Router v3"}]', 'non si legge col nuovo accesso');
  assert(await proto() === 'v3' && await note() === 'SNMPv3 · SHA/AES-128' && !(await warned()), await note());
  assert((await page.textContent('.dm-statusline')).includes('«Router v3» per Router: si legge con questo accesso'), await page.textContent('.dm-statusline'));
  // gli accessi gia' pronti e gli apparati che non ci sono non si prendono da li'
  assert(await page.evaluate(() => [dm.accessMade('nmk', '@v1'), dm.accessMade('nessuno', 'Router v3'), dm.accessMade('nmk', '  ')].every((one) => one === false)), 'accessMade accetta di tutto');
  await page.evaluate((r) => dm.snmp('10.9.0.1', r), { ok: false, error: 'Nessuna risposta SNMPv3: controlla utente e chiavi.' });
  await frame();
  assert((await page.textContent('.dm-inspector .dm-snmp-detail')).trim() === 'Nessuna risposta SNMPv3: controlla utente e chiavi.', 'il motivo');

  // API: quello della marca riconosciuta (MikroTik), anche se UniFi viene prima; si rilegge con quello
  await pick('API');
  assert(await access('nmk') === 'Router MikroTik' && await proto() === 'API', await access('nmk'));
  assert(await options() === 'Console UniFi=Console UniFi · UniFi | Router MikroTik=Router MikroTik · MikroTik | +unifi=Nuovo accesso API UniFi… | +mikrotik=Nuovo accesso API MikroTik…', await options());
  assert(JSON.stringify(await asks('10.9.0.1')) === '[{"t":"snmp","host":"10.9.0.1","model":"MikroTik hEX","access":"Router MikroTik"}]', 'non si rilegge con l API');
  assert((await page.getAttribute(readButton, 'title')).startsWith('Legge adesso l\'apparato via API MikroTik e completa la scheda'), 'Leggi l apparato non dice come legge');
  await page.selectOption('.dm-inspector select[data-field="access"]', '+mikrotik');
  assert(JSON.stringify(await asks('10.9.0.1')) === '[{"t":"access-new","node":"nmk","kind":"mikrotik","version":"","host":"10.9.0.1","name":""}]', 'Nuovo accesso API MikroTik');
  assert(await access('nmk') === 'Router MikroTik', 'Nuovo accesso ha cambiato l accesso');
  await pick('Auto');
  assert(await access('nmk') === '' && await proto() === 'Auto', await access('nmk'));

  // con l'utente v3 predefinito, v3 prende quello
  await page.evaluate(() => dm.access(dm.store.access, { version: '2c', v3: true }));
  await clickNode('nfw');
  assert(await note() === 'L\'accesso delle Impostazioni che copre questo indirizzo; se nessuno, l\'SNMP predefinito (v2c).', await note());
  await pick('v3');
  assert(await access('nfw') === '@v3' && await proto() === 'v3', await access('nfw'));
  assert(await options() === '@v3=Utente v3 predefinito | Router v3=Router v3 | +snmp:3=Nuovo accesso SNMPv3…', await options());
  assert(await note() === 'L\'utente v3 delle Impostazioni › Accessi, SNMP predefinito.' && !(await warned()), await note());

  // senza indirizzo: l'accesso si sceglie lo stesso, la lettura no; un passo di Annulla
  await clickNode('npr');
  assert((await page.textContent('.dm-inspector .dm-snmp-title')).trim() === 'Manca l\'indirizzo', 'senza indirizzo non lo dice');
  assert(await page.isDisabled('.dm-inspector button[aria-label="Lettura ogni 10 minuti"]'), 'l interruttore senza indirizzo');
  await messages();
  assert(await page.evaluate(() => dm.accessMade('npr', 'Stampanti')) === true, 'accessMade senza indirizzo');
  node = (await map()).nodes.find((n) => n.id === 'npr');
  assert(node.access === 'Stampanti' && !node.snmp && (await messages()).every((x) => x.t !== 'snmp' || x.host !== ''), JSON.stringify(node));
  await page.evaluate(() => document.activeElement?.blur());
  await page.keyboard.press(`${mod}+z`);
  assert(await access('npr') === '', 'un Annulla non toglie l accesso creato');

  // piu' apparati: gli accessi gia' pronti anche per tutti insieme
  await page.evaluate(() => dm.store.select(['nmk', 'nfw']));
  await frame();
  const many = await page.$$eval('.dm-inspector select[data-field="access-many"] option', (els) => els.map((el) => el.value).join(' | '));
  assert(many === '* |  | @v1 | Stampanti | @v2c | @v3 | Router v3 | Console UniFi | Router MikroTik', many);
  await page.selectOption('.dm-inspector select[data-field="access-many"]', '@v1');
  assert(JSON.stringify((await map()).nodes.map((n) => n.access ?? '')) === '["@v1","@v1",""]', 'lo stesso accesso a tutti');
  assert(await page.inputValue('.dm-inspector select[data-field="access-many"]') === '@v1', 'il menu non dice quello di tutti');

  // in sola vista: l'accesso in breve accanto all'interruttore, il protocollo non si sceglie
  await page.evaluate(() => dm.store.deselect());
  await page.click('.dm-edit-toggle');
  await clickNode('nmk');
  assert((await page.textContent('.dm-inspector .dm-read-via')).trim() === 'SNMP v1', await page.textContent('.dm-inspector .dm-read-via'));
  assert(!(await page.isVisible('.dm-inspector .dm-proto')) && await page.isDisabled('.dm-inspector select[data-field="access"]'), 'il protocollo o l accesso si scelgono in sola vista');
  await page.click('.dm-edit-toggle');
});

await check('NAS: gli alloggiamenti sulla scheda, i dischi e i volumi letti, la proposta degli alloggiamenti', async () => {
  await reset({ v: 1, current: 'mnas', maps: [{ id: 'mnas', name: 'NAS', nodes: [
    { id: 'nnas', kind: 'nas', name: 'NAS', host: '10.8.0.5', snmp: true, bays: 4, ports: 2, x: 0, y: 0 },
    { id: 'nnas2', kind: 'nas', name: 'NAS 2', host: '10.8.0.6', snmp: true, x: 0, y: 300 },
  ], links: [], zones: [], view: { x: 420, y: 300, k: 0.8 } }] });
  await page.evaluate(() => dm.hosts([
    { key: '10.8.0.5', ip: '10.8.0.5', name: 'nas', type: 'NAS', state: 'up' },
    { key: '10.8.0.6', ip: '10.8.0.6', name: 'nas2', type: 'NAS', state: 'up' },
  ]));
  await frame();
  // finche' non si legge: 4 cassetti, senza sapere cosa c'e' dentro
  const bays = () => page.$$eval('[data-id="nnas"] .dm-bay', (els) => els.map((el) => `${el.dataset.bay}:${el.getAttribute('class').replace('dm-bay', '').trim() || '-'}`).join(' '));
  assert(await bays() === '1:- 2:- 3:- 4:-', await bays());
  assert(await page.$$eval('[data-id="nnas2"] .dm-bay', (els) => els.length) === 0, 'alloggiamenti su un NAS che non li ha');

  const report = {
    ok: true, address: '10.8.0.5', name: 'nas', version: 'v2c', window: 0, vendor: 'Synology', model: 'DS923+', kind: 'nas',
    interfaces: [], neighbors: [], macs: {}, arp: {},
    disks: [
      { slot: 1, name: 'Disk 1', model: 'WD Red Plus', state: 'ok', kind: 'hdd', bytes: 4e12, celsius: 35, detail: 'Normal' },
      { slot: 2, name: 'Disk 2', model: 'WD Red Plus', state: 'failed', kind: 'hdd', bytes: 4e12, celsius: 41, detail: 'Crashed' },
      { slot: 3, name: 'Disk 3', model: 'IronWolf', state: 'warning', kind: 'ssd', bytes: 8e12, celsius: 39, detail: '' },
    ],
    volumes: [{ name: 'volume1', level: 'SHR', state: 'warning', bytes: 12e12, free: 3e12, detail: 'Degraded' }],
    bays: 4,
  };
  await page.evaluate((r) => {
    dm.snmp('10.8.0.5', r);
    dm.snmp('10.8.0.6', { ...r, address: '10.8.0.6', disks: r.disks.slice(0, 1), volumes: [], bays: 2 });
  }, report);
  await frame();
  assert(await bays() === '1:ok 2:failed issue-crit 3:warning issue-warn 4:empty', await bays());
  // due spie per cassetto come per le porte: lo stato che dice il NAS e i problemi
  const leds = await page.$$eval('[data-id="nnas"] .dm-bay', (els) => els.map((el) => `${el.querySelector('.dm-bay-led')?.getAttribute('fill') ?? '-'} ${el.querySelector('.dm-bay-alert')?.getAttribute('fill') ?? '-'}`).join(' | '));
  assert(leds === 'var(--vt-ok) var(--vt-port-off) | var(--vt-crit) var(--vt-crit) | var(--vt-warn) var(--vt-warn) | - -', leds);
  // sopra un cassetto, il riquadro come per le porte (niente titolo SVG sulla mappa)
  assert(!(await page.$('[data-id="nnas"] .dm-bay title')), 'titolo SVG sui cassetti');
  const bayTip = async (n) => {
    await page.mouse.move(5, 5);
    await page.hover(`[data-id="nnas"] .dm-bay[data-bay="${n}"]`);
    await page.waitForSelector('.dm-port-tip:not([hidden])');
    return (await page.$$eval('.dm-port-tip > span', (els) => els.map((el) => el.textContent))).join(' | ');
  };
  const tip2 = await bayTip(2);
  assert(tip2 === 'Alloggiamento 2 · guasto | WD Red Plus | 4 TB · HDD | Temperatura 41 °C | Il NAS dice: Crashed', tip2);
  assert(await page.isVisible('.dm-port-tip .dm-tip-head .crit'), 'il disco guasto non e rosso');
  const tip1 = await bayTip(1);
  assert(tip1 === 'Alloggiamento 1 · funziona | WD Red Plus | 4 TB · HDD | Temperatura 35 °C | Nessun problema', tip1);
  assert(await page.isVisible('.dm-port-tip [data-verdict="ok"].ok'), 'nessun problema, in verde');
  const tip4 = await bayTip(4);
  assert(tip4 === 'Alloggiamento 4 · vuoto | Nessun disco nell\'alloggiamento', tip4);
  await page.mouse.move(5, 5);
  await page.waitForSelector('.dm-port-tip', { state: 'hidden' });
  const info = (await page.textContent('[data-id="nnas"] .dm-node-info')).replace(/\s+/g, ' ');
  assert(info.startsWith('Dischi 3/4 · Libero 3 TB'), info);
  // gli avvisi: il disco guasto (rosso), quello da controllare e il volume degradato (gialli)
  const mark = await page.textContent('[data-id="nnas"] .dm-node-warn.red title');
  assert(mark.includes('Disco guasto nell\'alloggiamento 2') && mark.includes('Disco da controllare nell\'alloggiamento 3') && mark.includes('Volume «volume1» degradato'), mark);

  // la scheda: la sezione Dischi coi dischi, lo stato e il volume con la barra
  await clickNode('nnas');
  const head = (await page.textContent('.dm-inspector .dm-sect:has(.dm-disks) .dm-sect-aside')).trim();
  assert(head === '3 dischi su 4, 1 guasto', head);
  const rows = await page.$$eval('.dm-inspector .dm-disk', (els) => els.map((el) => `${el.className.replace('dm-disk ', '')}|${el.querySelector('.dm-disk-slot').textContent}|${el.querySelector('.dm-disk-name').textContent}|${el.querySelector('.dm-disk-detail')?.textContent ?? ''}`));
  assert(JSON.stringify(rows) === JSON.stringify([
    'ok|1|WD Red Plus|4 TB · HDD · 35 °C · Normal',
    'failed issue-crit|2|WD Red Plus|4 TB · HDD · 41 °C · Crashed',
    'warning issue-warn|3|IronWolf|8 TB · SSD · 39 °C · Da controllare',
    'dm-volume warning|||volume1 · SHR|9 TB usati di 12 TB · Degraded',
  ].map((row) => row.replace('|||', '||'))), JSON.stringify(rows));
  // l'esito come per le porte: quanti dischi hanno problemi, e quali, dal piu' grave
  const verdict = await page.$eval('.dm-inspector [data-verdict="disks"]', (el) => `${el.className}: ${el.querySelector('.dm-verdict-text').textContent}`);
  assert(verdict === 'dm-verdict crit: 2 dischi con problemi', verdict);
  const diskIssues = await page.$$eval('.dm-inspector .dm-disk-states .dm-port-issue', (els) => els.map((el) => `${el.className.replace('dm-port-issue ', '')}|${el.querySelector('.dm-port-issue-name').firstChild.textContent}|${el.querySelector('.dm-port-issue-port')?.textContent ?? ''}|${el.querySelector('.dm-port-issue-text').textContent}`));
  assert(JSON.stringify(diskIssues) === JSON.stringify([
    'crit|Alloggiamento 2|WD Red Plus|guasto',
    'warn|Alloggiamento 3|IronWolf|da controllare',
    'warn|volume1|SHR|degradato',
  ]), JSON.stringify(diskIssues));
  const bar = await page.$eval('.dm-inspector .dm-volume-bar', (el) => [el.getAttribute('aria-label'), el.firstChild.style.width]);
  assert(JSON.stringify(bar) === JSON.stringify(['75% usato', '75%']), JSON.stringify(bar));
  // la proposta non c'e': gli alloggiamenti tornano
  assert(!(await page.$('.dm-inspector .dm-snmp-offer.bays')), 'proposta degli alloggiamenti con quelli giusti');
  // le scelte rapide scrivono gli alloggiamenti (e si annulla)
  await page.click('.dm-inspector [data-pick="bays-8"]');
  assert((await map()).nodes.find((n) => n.id === 'nnas').bays === 8, 'scelta rapida degli alloggiamenti');
  await frame();
  assert(await page.$$eval('[data-id="nnas"] .dm-bay', (els) => els.length) === 8, 'gli alloggiamenti non seguono');
  await page.keyboard.press(`${mod}+z`);
  assert((await map()).nodes.find((n) => n.id === 'nnas').bays === 4, 'annulla della scelta rapida');

  // l'altro NAS: la lettura dice 2 alloggiamenti, la proposta li mette (un passo di Annulla)
  await clickNode('nnas2');
  const offer = await page.$('.dm-inspector .dm-snmp-offer.bays');
  assert(offer, 'manca la proposta degli alloggiamenti');
  const offerText = (await offer.textContent()).replace(/\s+/g, ' ').trim();
  assert(offerText.startsWith('Alloggiamenti: 2') && offerText.includes('1 disco in 2 alloggiamenti · SNMP'), offerText);
  await page.click('.dm-inspector .dm-snmp-offer.bays button');
  assert((await map()).nodes.find((n) => n.id === 'nnas2').bays === 2, 'la proposta non scrive gli alloggiamenti');
  await frame();
  assert(await page.$$eval('[data-id="nnas2"] .dm-bay', (els) => els.map((el) => el.getAttribute('class')).join(' ')) === 'dm-bay ok dm-bay empty', 'cassetti del secondo NAS');
  await page.keyboard.press(`${mod}+z`);
  assert(!(await map()).nodes.find((n) => n.id === 'nnas2').bays, 'annulla della proposta');

  // l'esportazione SVG porta i cassetti con lo stato
  await messages();
  await page.click('button:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Disegno SVG")');
  const svg = (await messages()).find((x) => x.t === 'export' && x.format === 'svg')?.text ?? '';
  assert((svg.match(/class="dm-bay /g) ?? []).length === 4 && svg.includes('Alloggiamento 2: WD Red Plus') && !svg.includes('var(--'), 'cassetti nell esportazione');
});

await check('NAS: dischi come le porte (salute SMART, settori danneggiati, caldo, vita residua, tentativi): spie, riquadro, esito e avvisi', async () => {
  await reset({ v: 1, current: 'msmart', maps: [{ id: 'msmart', name: 'NAS', nodes: [
    { id: 'nnas9', kind: 'nas', name: 'Archivio', host: '10.8.1.5', snmp: true, bays: 4, ports: 2, x: 0, y: 0 },
  ], links: [], zones: [], view: { x: 300, y: 300, k: 1 } }] });
  for (let i = 0; i < 30 && !(await messages()).some((x) => x.t === 'snmp'); i++) await page.waitForTimeout(100);
  const disks = (newBad) => [
    { slot: 1, name: 'Disk 1', model: 'WD Red Plus', state: 'ok', kind: 'hdd', bytes: 4e12, celsius: 36, detail: 'Normal', health: 'ok', badSectors: 0, retries: 0, role: 'data' },
    { slot: 2, name: 'Disk 2', model: 'IronWolf Pro', state: 'ok', kind: 'hdd', bytes: 4e12, celsius: 58, detail: 'Normal', health: 'warning', badSectors: 12, newBadSectors: newBad, retries: 4, newRetries: newBad ? 1 : 0, role: 'data' },
    { slot: 3, name: 'Disk 3', model: 'Samsung 870 EVO', state: 'ok', kind: 'ssd', bytes: 1e12, celsius: 40, detail: 'Normal', life: 4, role: 'cache' },
    { slot: 4, name: 'Disk 4', model: 'WD Red Plus', state: 'ok', kind: 'hdd', bytes: 4e12, celsius: 38, detail: 'Normal', health: 'ok', badSectors: 0, role: 'spare' },
  ];
  const reading = (newBad) => ({
    ok: true, address: '10.8.1.5', name: 'archivio', version: 'v2c', window: 300, vendor: 'Synology', model: 'DS923+', kind: 'nas',
    interfaces: [], neighbors: [], macs: {}, arp: {}, bays: 4, disks: disks(newBad), uptime: 9 * 86400,
    volumes: [{ name: 'volume1', level: 'SHR', state: 'ok', bytes: 12e12, free: 6e12, detail: 'Normal' }],
  });
  await page.evaluate((r) => dm.snmp('10.8.1.5', r), reading(2));
  await frame();

  // i cassetti: la spia dello stato (verde: il NAS dice che funziona) e quella dei problemi
  const bays = await page.$$eval('[data-id="nnas9"] .dm-bay', (els) => els.map((el) => `${el.dataset.bay}:${el.getAttribute('class').replace('dm-bay', '').trim()}:${el.querySelector('.dm-bay-alert').getAttribute('fill')}`).join(' '));
  assert(bays === '1:ok:var(--vt-port-off) 2:ok issue-crit:var(--vt-crit) 3:ok issue-crit:var(--vt-crit) 4:ok:var(--vt-port-off)', bays);
  const bayTip = async (n) => {
    await page.mouse.move(5, 5);
    await page.hover(`[data-id="nnas9"] .dm-bay[data-bay="${n}"]`);
    await page.waitForSelector('.dm-port-tip:not([hidden])');
    return (await page.$$eval('.dm-port-tip > span', (els) => els.map((el) => el.textContent))).join(' | ');
  };
  const two = await bayTip(2);
  assert(two === 'Alloggiamento 2 · funziona | IronWolf Pro | 4 TB · HDD | Temperatura 58 °C | Salute SMART: da controllare | Settori danneggiati: 12 (2 nuovi) | Tentativi di lettura: 4 (1 nuovo) | 4 problemi: 2 settori danneggiati nuovi (12 in tutto), salute SMART da controllare, caldo (58 °C), 1 tentativo di lettura nuovo', two);
  assert(await page.isVisible('.dm-port-tip .dm-tip-line.wrap.crit'), 'i settori nuovi non sono rossi');
  const three = await bayTip(3);
  assert(three === 'Alloggiamento 3 · funziona | Samsung 870 EVO | 1 TB · SSD · cache | Temperatura 40 °C | Vita residua: 4% | Un problema: vita residua 4%', three);
  const four = await bayTip(4);
  assert(four === 'Alloggiamento 4 · funziona | WD Red Plus | 4 TB · HDD · di riserva | Temperatura 38 °C | Salute SMART: buona | Settori danneggiati: 0 | Nessun problema', four);
  await page.mouse.move(5, 5);

  // gli avvisi: un disco per regola si dice con l'alloggiamento
  const mark = await page.textContent('[data-id="nnas9"] .dm-node-warn.red title');
  for (const said of ['Alloggiamento 2: 2 settori danneggiati nuovi (12 in tutto)', 'Alloggiamento 2: salute SMART da controllare', 'Alloggiamento 2: caldo (58 °C)', 'Alloggiamento 3: vita residua 4%', 'Alloggiamento 2: 1 tentativo di lettura nuovo']) assert(mark.includes(said), `${said} | ${mark}`);

  // la scheda: la riga SMART sotto il disco, l'esito e i problemi dal piu' grave
  await clickNode('nnas9');
  const smart = await page.$$eval('.dm-inspector .dm-disk[data-slot]', (els) => els.map((el) => `${el.dataset.slot}|${el.querySelector('.dm-disk-smart')?.textContent ?? '-'}|${el.querySelector('.dm-disk-alert').className}`));
  assert(JSON.stringify(smart) === JSON.stringify([
    '1|SMART buona · nessun settore danneggiato|dm-disk-alert',
    '2|SMART da controllare · 12 settori danneggiati|dm-disk-alert crit',
    '3|vita residua 4% · cache|dm-disk-alert crit',
    '4|SMART buona · nessun settore danneggiato · di riserva|dm-disk-alert',
  ]), JSON.stringify(smart));
  const verdict = await page.$eval('.dm-inspector [data-verdict="disks"]', (el) => `${el.className}: ${el.querySelector('.dm-verdict-text').textContent}`);
  assert(verdict === 'dm-verdict crit: 2 dischi con problemi', verdict);
  // una riga per disco: i suoi problemi uno sotto l'altro, dal piu' grave
  const issues = await page.$$eval('.dm-inspector .dm-disk-states .dm-port-issue', (els) => els.map((el) => `${el.className.replace('dm-port-issue ', '')}|${el.dataset.slot}|${[...el.querySelectorAll('.dm-issue-line')].map((line) => line.textContent).join(' / ')}`));
  assert(JSON.stringify(issues) === JSON.stringify([
    'crit|2|2 settori danneggiati nuovi (12 in tutto) / salute SMART da controllare / caldo (58 °C) / 1 tentativo di lettura nuovo',
    'crit|3|vita residua 4%',
  ]), JSON.stringify(issues));
  const aside = await page.$eval('.dm-inspector .dm-sect:has(.dm-disks) .dm-sect-aside', (el) => el.className);
  assert(aside.includes('red'), aside);

  // la lettura dopo: i settori sono gli stessi (gialli), niente tentativi nuovi
  await page.evaluate((r) => dm.snmp('10.8.1.5', r), reading(0));
  await frame();
  const later = await page.$$eval('.dm-inspector .dm-disk-states .dm-port-issue', (els) => els.map((el) => `${el.className.replace('dm-port-issue ', '')}|${el.dataset.slot}|${[...el.querySelectorAll('.dm-issue-line')].map((line) => line.textContent).join(' / ')}`));
  assert(JSON.stringify(later) === JSON.stringify([
    'crit|3|vita residua 4%',
    'warn|2|salute SMART da controllare / 12 settori danneggiati / caldo (58 °C)',
  ]), JSON.stringify(later));
  // la salute dice solo da quanto e' acceso; la diagnostica copiata dice anche i dischi
  const health = await page.$eval('.dm-inspector .dm-health [data-verdict="health"]', (el) => el.textContent);
  assert(health === 'Nessun problemaacceso da 9 giorni', health);
  await page.evaluate(() => {
    window.copied = [];
    Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async (text) => { window.copied.push(text); } } });
  });
  await page.click('.dm-inspector .dm-health [data-tool="diagnostics"]');
  await page.waitForFunction(() => window.copied.length === 1);
  const copied = await page.evaluate(() => window.copied[0]);
  for (const said of ['Esito: 4 problemi', '[!!] Alloggiamento 3 (Samsung 870 EVO): vita residua 4%', '[!] Alloggiamento 2 (IronWolf Pro): 12 settori danneggiati', '\nDischi\n', 'Alloggiamento 2: IronWolf Pro · 4 TB · HDD · 58 °C · funziona · SMART da controllare · 12 settori danneggiati · 4 tentativi di lettura', 'Alloggiamento 1: WD Red Plus · 4 TB · HDD · 36 °C · funziona · SMART buona · 0 settori danneggiati · 0 tentativi di lettura', 'Volume volume1 (SHR): 6 TB usati di 12 TB · funziona']) assert(copied.includes(said), `manca «${said}»: ${copied}`);
});

await check('UPS: la batteria sulla scheda, la sezione Batteria e gli avvisi quando va a batteria', async () => {
  await reset({ v: 1, current: 'mups', maps: [{ id: 'mups', name: 'UPS', nodes: [
    { id: 'nups9', kind: 'ups', name: 'UPS rack', host: '10.9.0.5', snmp: true, ports: 1, x: 0, y: 0 },
  ], links: [], zones: [], view: { x: 420, y: 300, k: 1 } }] });
  await page.evaluate(() => dm.hosts([{ key: '10.9.0.5', ip: '10.9.0.5', name: 'ups', type: 'UPS', state: 'up' }]));
  await frame();
  // finche' non si legge: la pila tratteggiata, senza percentuale
  assert(await page.textContent('[data-id="nups9"] .dm-battery.unknown text') === '–', 'pila prima della lettura');

  const base = {
    ok: true, address: '10.9.0.5', name: 'ups', version: 'v2c', window: 0, vendor: 'Eaton', model: '5PX 1500', kind: 'ups',
    interfaces: [], neighbors: [], macs: {}, arp: {},
  };
  const online = {
    vendor: 'EATON', model: '5PX 1500', firmware: '1.14', va: 1500, charge: 87, minutes: 42, onBattery: false, load: 23,
    battery: 'ok', replace: false, source: 'line', celsius: 27, inputVolts: 231, outputVolts: 230, watts: 465, secondsOnBattery: 0, test: 'pass', alarms: [],
  };
  await page.evaluate((r) => dm.snmp('10.9.0.5', r), { ...base, ups: online });
  await frame();
  const pile = () => page.$eval('[data-id="nups9"] .dm-battery', (el) => ({
    cls: el.getAttribute('class'),
    text: el.querySelector('text').textContent,
    fill: el.querySelector('.dm-battery-fill')?.getAttribute('width') ?? '',
    mains: !!el.querySelector('.dm-battery-mains'),
    title: el.querySelector('title').textContent,
  }));
  let got = await pile();
  assert(got.cls === 'dm-battery line' && got.text === '87%' && got.fill === '33.1' && got.mains, JSON.stringify(got));
  assert(got.title === 'Batteria 87% · 42 min di autonomia · carico 23% · dalla rete elettrica', got.title);
  const info = (await page.textContent('[data-id="nups9"] .dm-node-info')).replace(/\s+/g, ' ');
  // scene.js sceglie la variante che entra nella scheda in base al font disponibile.
  // In ogni formato devono restare visibili sia l'autonomia sia il carico.
  const formats = ['Autonomia 42 min · Carico 23%', '42 min · Carico 23%', '42′ · Carico 23%', '42′ · 23%'];
  assert(formats.includes(info.trim()), info);
  assert(!(await page.$('[data-id="nups9"] .dm-node-warn')), 'avvisi su un UPS che va bene');

  await clickNode('nups9');
  const section = async () => page.evaluate(() => {
    const sect = [...document.querySelectorAll('.dm-inspector .dm-sect')].find((el) => el.querySelector('.dm-ups-gauge'));
    return {
      hidden: sect.hidden,
      aside: sect.querySelector('.dm-sect-aside').textContent,
      red: sect.querySelector('.dm-sect-aside').classList.contains('red'),
      gauge: sect.querySelector('.dm-ups-gauge').className,
      big: sect.querySelector('.dm-ups-big').textContent,
      state: sect.querySelector('.dm-ups-state').textContent,
      width: sect.querySelector('.dm-ups-fill').style.width,
      stats: [...sect.querySelectorAll('.dm-ups-stat')].map((el) => `${el.querySelector('.dm-ups-stat-label').textContent}=${el.querySelector('.dm-ups-stat-value').textContent}${el.classList.contains('red') ? '!' : el.classList.contains('yellow') ? '?' : ''}`),
      alarms: [...sect.querySelectorAll('.dm-ups-alarm')].map((el) => el.textContent),
    };
  });
  got = await section();
  assert(!got.hidden && got.aside === '1500 VA' && !got.red && got.gauge === 'dm-ups-gauge high line' && got.big === '87%' && got.state === 'Dalla rete elettrica' && got.width === '87%', JSON.stringify(got));
  assert(JSON.stringify(got.stats) === JSON.stringify(['Autonomia=42 min', 'Carico=23% · 465 W', 'Tensione=231 V in · 230 V out', 'Temperatura=27 °C', 'Stato=Buona', 'Ultima prova=Passata']), JSON.stringify(got.stats));
  assert(got.alarms.length === 0, JSON.stringify(got.alarms));

  // va via la corrente: batteria al 15%, da sostituire, sovraccarico, prova fallita, allarmi
  const away = { ...online, onBattery: true, source: 'battery', charge: 15, minutes: 4, secondsOnBattery: 185, battery: 'low', replace: true, load: 96, test: 'failed', inputVolts: -1, alarms: ['Sovraccarico', 'Ventola guasta', 'Ventola guasta'] };
  await page.evaluate((r) => dm.snmp('10.9.0.5', r), { ...base, ups: away });
  await frame();
  got = await pile();
  assert(got.cls === 'dm-battery discharging' && got.text === '15%' && !got.mains, JSON.stringify(got));
  const figure = await page.$eval('[data-id="nups9"] .dm-node-info', (el) => [el.textContent, el.getAttribute('fill')]);
  assert(figure[0] === 'A batteria · 4 min · 15%' && figure[1] === 'var(--vt-crit-text)', JSON.stringify(figure));
  const mark = await page.textContent('[data-id="nups9"] .dm-node-warn.red title');
  for (const said of ['A batteria: 4 min di autonomia', 'Batteria scarica (15%)', 'Batteria da sostituire', 'Carico al 96%', 'L\'ultima prova della batteria è fallita', 'Ventola guasta']) {
    assert(mark.includes(said), `${said} manca in ${mark}`);
  }
  assert(!mark.includes('Sovraccarico'), 'l allarme del sovraccarico detto due volte');
  got = await section();
  assert(got.aside === 'a batteria' && got.red && got.gauge === 'dm-ups-gauge bad discharging' && got.state === 'A batteria da 3 min' && got.width === '15%', JSON.stringify(got));
  assert(JSON.stringify(got.stats) === JSON.stringify(['Autonomia=4 min!', 'Carico=96% · 465 W?', 'Tensione=230 V out', 'Temperatura=27 °C', 'Stato=Da sostituire!', 'Ultima prova=Fallita!']), JSON.stringify(got.stats));
  assert(JSON.stringify(got.alarms) === JSON.stringify(['Sovraccarico', 'Ventola guasta']), JSON.stringify(got.alarms));

  // un avviso si ignora dalla scheda (in modifica) e resta scritto nella mappa
  await page.click('.dm-inspector .dm-alert:has-text("Ventola guasta") button:has-text("Ignora")');
  assert(((await map()).nodes.find((n) => n.id === 'nups9').mute ?? []).includes('ups-alarm'), 'ignora non scritto');

  // nell'esportazione SVG la pila c'e', coi colori veri
  await messages();
  await page.click('button:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Disegno SVG")');
  const svg = (await messages()).find((x) => x.t === 'export' && x.format === 'svg')?.text ?? '';
  assert(svg.includes('class="dm-battery discharging"') && svg.includes('>15%</text>') && !svg.includes('var(--'), 'pila nell esportazione');
});

await check('loghi dei produttori: dal modello, dalla lettura SNMP e dal MAC, prima del modello sulla scheda', async () => {
  // la marca riconosciuta dal modello scritto: la piu' precisa vince (Meraki su Cisco, Aruba e HPE su HP...)
  const models = [
    ['Cisco Catalyst 9200L-24P', 'cisco', 'Catalyst 9200L-24P'], ['Cisco Meraki MS120-8', 'meraki', 'MS120-8'],
    ['Aruba, a Hewlett Packard Enterprise Company', 'aruba', ''], ['HPE OfficeConnect 1820', 'hpe', 'OfficeConnect 1820'],
    ['HP LaserJet Pro M404dn', 'hp', 'LaserJet Pro M404dn'], ['USW-24-PoE', 'ubiquiti', 'USW-24-PoE'],
    ['Routerboard.com', 'mikrotik', ''], ['CRS326-24G-2S+', 'mikrotik', 'CRS326-24G-2S+'], ['Zyxel XGS1930-28', 'zyxel', 'XGS1930-28'],
    ['Sophos XGS 2100', 'sophos', 'XGS 2100'], ['OPNsense DEC740 (Deciso)', 'opnsense', 'DEC740 (Deciso)'], ['Netgate 4100', 'pfsense', '4100'],
    ['TP-LINK TECHNOLOGIES CO.,LTD.', 'tplink', ''], ['Synology DS923+', 'synology', 'DS923+'], ['QNAP TS-453D', 'qnap', 'TS-453D'],
    ['APC Smart-UPS 1500', 'apc', 'Smart-UPS 1500'], ['FRITZ!Box 7590', 'fritz', 'FRITZ!Box 7590'], ['Dell PowerEdge R740', 'dell', 'PowerEdge R740'],
    ['GS308E', 'netgear', 'GS308E'], ['Juniper Networks EX2300-24P', 'juniper', 'EX2300-24P'], ['Switch del piano', '', 'Switch del piano'],
  ];
  const nodes = models.map(([model], i) => ({ id: `nvend${i}`, kind: 'switch', name: `S${i}`, model, x: 300 + (i % 4) * 300, y: Math.floor(i / 4) * 140 }));
  nodes.push({ id: 'nvendsnmp', kind: 'switch', name: 'Letto', host: '10.11.0.3', snmp: true, x: 0, y: 0 });
  nodes.push({ id: 'nvendmac', kind: 'router', name: 'Router', host: '10.11.0.4', ports: 4, x: 0, y: 200 });
  nodes.push({ id: 'nvendvm', kind: 'vm', name: 'VM', model: 'Cisco CSR 1000v', x: 0, y: 400 });
  await reset({ v: 1, current: 'mvend', maps: [{ id: 'mvend', name: 'Marche', nodes, links: [], zones: [], view: { x: 40, y: 40, k: 0.6 } }] });
  await page.evaluate(() => dm.hosts([
    { key: '10.11.0.3', ip: '10.11.0.3', name: 'usw', type: '', state: 'up' },
    { key: '10.11.0.4', ip: '10.11.0.4', name: 'gw', type: '', vendor: 'Routerboard.com', state: 'up' },
  ]));
  await frame();
  const card = (id) => page.$eval(`[data-id="${id}"]`, (el) => ({
    vendor: el.querySelector('.dm-node-vendor')?.dataset.vendor ?? '',
    said: el.querySelector('.dm-node-vendor title')?.textContent ?? '',
    title: el.querySelector('.dm-node-title').textContent,
    x: Number(el.querySelector('.dm-node-title').getAttribute('x')),
  }));
  for (const [i, [model, vendor, title]] of models.entries()) {
    const got = await card(`nvend${i}`);
    assert(got.vendor === vendor, `${model}: marca ${got.vendor || '(nessuna)'} invece di ${vendor || '(nessuna)'}`);
    // la marca la dice il logo: il modello resta senza (solo la ragione sociale: il tipo)
    assert(got.title === (title || 'Switch'), `${model}: titolo «${got.title}»`);
    assert(vendor ? got.x > 62 : got.x === 58, `${model}: il modello non si sposta dopo il logo (${got.x})`);
  }
  // i nomi scritti (Aruba, HPE, APC...) sono testo nel colore della marca, i loghi un disegno
  assert(await page.$eval('[data-id="nvend2"] .dm-node-vendor text', (el) => [el.textContent, el.getAttribute('fill')].join('|')) === 'aruba|var(--vendor-aruba)', 'aruba scritto');
  assert(await page.$eval('[data-id="nvend0"] .dm-node-vendor path', (el) => el.getAttribute('fill')) === 'var(--vendor-cisco)', 'cisco disegnato');
  assert(await page.$eval('[data-id="nvend7"] .dm-node-vendor path', (el) => el.getAttribute('fill')) === 'var(--vt-ink)', 'mikrotik nell inchiostro');
  // una macchina virtuale non ha marca, anche col modello
  assert((await card('nvendvm')).vendor === '', 'logo su una VM');

  // dal produttore della scheda di rete (MAC): Routerboard.com e' MikroTik, il modello resta il tipo
  let got = await card('nvendmac');
  assert(got.vendor === 'mikrotik' && got.title === 'Router · 4 porte', JSON.stringify(got));
  // dalla lettura SNMP: prima niente, poi la marca letta
  assert((await card('nvendsnmp')).vendor === '', 'logo prima della lettura');
  await page.evaluate(() => dm.snmp('10.11.0.3', { ok: true, address: '10.11.0.3', name: 'usw', version: 'v2c', window: 0, vendor: 'Ubiquiti', model: 'USW-24-PoE', kind: 'switch', interfaces: [], neighbors: [], macs: {}, arp: {} }));
  await frame();
  assert((await card('nvendsnmp')).vendor === 'ubiquiti', 'logo dalla lettura');

  // la scheda dell'apparato dice la marca e da dove; scritto un modello, vince quello
  await clickNode('nvendmac');
  const brand = () => page.$eval('.dm-inspector .dm-brand-found', (el) => (el.hidden ? '(nascosta)' : `${el.dataset.vendor}|${el.querySelector('.dm-brand-said').textContent}|${!!el.querySelector('svg.dm-vendor-logo')}`));
  assert(await brand() === "mikrotik|MikroTik · dall'indirizzo MAC|true", await brand());
  await page.fill('.dm-inspector [data-field="model"]', 'FortiGate 60F');
  await page.keyboard.press('Tab');
  await page.waitForFunction(() => document.querySelector('.dm-inspector .dm-brand-found')?.dataset.vendor === 'fortinet', null, { timeout: 3000 }).catch(() => {});
  assert(await brand() === 'fortinet|Fortinet · dal modello|true', await brand());
  // L'ispettore e il disegno SVG si aggiornano in momenti diversi. Aspetta anche il nodo.
  await page.waitForFunction(() => {
    const node = document.querySelector('[data-id="nvendmac"]');
    return node?.querySelector('.dm-node-vendor')?.dataset.vendor === 'fortinet'
      && node.querySelector('.dm-node-title')?.textContent === 'FortiGate 60F';
  }, null, { timeout: 3000 });
  got = await card('nvendmac');
  assert(got.vendor === 'fortinet' && got.title === 'FortiGate 60F', JSON.stringify(got));
  await clickNode('nvendsnmp');
  assert(await brand() === 'ubiquiti|Ubiquiti · dalla lettura SNMP|true', await brand());
  await clickNode('nvend20');
  assert(await brand() === '(nascosta)', await brand());

  // nell'esportazione SVG i loghi ci sono, coi colori veri
  await messages();
  await page.click('button:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Disegno SVG")');
  const svg = (await messages()).find((x) => x.t === 'export' && x.format === 'svg')?.text ?? '';
  assert(svg.includes('data-vendor="cisco"') && svg.includes('data-vendor="aruba"') && !svg.includes('var(--'), 'loghi nell esportazione');
});

await check('la scheda si allarga tirandone il bordo: campi, coppie, porte e note si adattano', async () => {
  await reset({ v: 1, current: 'mwide', maps: [{ id: 'mwide', name: 'Larga', nodes: [
    { id: 'nwide48', kind: 'switch', name: 'Piano', model: 'USW-48-PoE', ports: 48, sfp: 4, x: 0, y: 0 },
    { id: 'nwideups', kind: 'ups', name: 'UPS', va: 1500, runtime: 12, ports: 1, x: 0, y: 240 },
  ], links: [], zones: [], view: { x: 40, y: 40, k: 0.8 } }] });
  await frame();
  await clickNode('nwideups');
  const width = () => page.$eval('.dm-inspector', (el) => Math.round(el.getBoundingClientRect().width));
  // potenza e autonomia stanno nella linguetta Batteria
  const layout = async () => (await reveal('.dm-inspector [data-field="va"]'), page.evaluate(() => ({
    pair: getComputedStyle(document.querySelector('.dm-inspector [data-field="va"]').closest('.dm-fpair')).gridTemplateColumns.split(' ').length,
    unit: Math.round(document.querySelector('.dm-inspector [data-field="va"]').getBoundingClientRect().width),
  })));
  assert(await width() === 320, `larghezza iniziale ${await width()}`);
  // stretta: il campo con l'unita' prende la riga, le coppie stanno una sotto l'altra
  let got = await layout();
  assert(got.pair === 1 && got.unit > 150, JSON.stringify(got));
  // tirato il bordo verso la mappa la scheda si allarga e le coppie si affiancano
  const grip = await page.locator('.dm-insp-grip').boundingBox();
  await page.mouse.move(grip.x + 4, grip.y + 80);
  await page.mouse.down();
  await page.mouse.move(grip.x - 80, grip.y + 80, { steps: 4 });
  await page.mouse.move(grip.x - 156, grip.y + 80, { steps: 4 });
  await page.mouse.up();
  assert(await width() === 480, `dopo il trascinamento ${await width()}`);
  got = await layout();
  assert(got.pair === 2, JSON.stringify(got));
  // la larghezza resta cambiando apparato; le 48 porte vanno in tre file piene da 16
  await clickNode('nwide48');
  assert(await width() === 480, 'larghezza persa cambiando apparato');
  const columns = async () => (await reveal('.dm-inspector .dm-ports-grid'), page.$eval('.dm-inspector .dm-ports-grid', (el) => getComputedStyle(el).gridTemplateColumns.split(' ').length));
  assert(await columns() === 16, `colonne delle porte ${await columns()}`);
  // con la tastiera: le frecce la cambiano (senza spostare l'apparato), Home la stringe al minimo
  const where = () => page.$eval('[data-id="nwide48"]', (el) => el.getAttribute('transform'));
  const before = await where();
  await page.focus('.dm-insp-grip');
  await page.keyboard.press('ArrowRight');
  assert(await width() === 464, `freccia a destra ${await width()}`);
  await page.keyboard.press('Home');
  assert(await width() === 300 && await where() === before, `Home ${await width()}`);
  assert(await page.$eval('.dm-insp-grip', (el) => el.getAttribute('aria-valuenow')) === '300', 'aria-valuenow');
  assert(await columns() === 12, `colonne delle porte da stretta ${await columns()}`);
  // doppio clic: la larghezza normale
  await page.dblclick('.dm-insp-grip');
  assert(await width() === 320, `doppio clic ${await width()}`);
  // le note crescono col testo
  const notes = '.dm-inspector [data-field="notes"]';
  const low = await page.$eval(notes, (el) => el.getBoundingClientRect().height);
  await page.fill(notes, `${'riga\n'.repeat(8)}fine`);
  const high = await page.$eval(notes, (el) => el.getBoundingClientRect().height);
  assert(high > low + 40, `note ${low} -> ${high}`);
});

await check('scritto l indirizzo, la scheda si completa da sola dalla rete (subito o dopo il controllo)', async () => {
  await reset({ v: 1, current: 'mfill2', maps: [{ id: 'mfill2', name: 'Auto', nodes: [
    { id: 'nnew', kind: 'other', name: 'Altro', x: 0, y: 0 },
    { id: 'nlate', kind: 'pc', name: 'PC', x: 400, y: 0 },
  ], links: [], zones: [], view: { x: 200, y: 200, k: 1 } }] });
  await page.evaluate(() => dm.hosts([{ key: '10.0.0.20', ip: '10.0.0.20', name: 'stampante.lan', type: 'Stampante', vendor: 'Brother', mac: 'AA:BB:CC:DD:EE:01', state: 'up' }]));
  await clickNode('nnew');
  await page.fill('.dm-inspector [data-field="host"]', '10.0.0.20');
  await page.keyboard.press('Enter');
  let node = (await map()).nodes.find((n) => n.id === 'nnew');
  assert(node.mac === 'AA:BB:CC:DD:EE:01' && node.kind === 'printer' && node.model === 'Brother', JSON.stringify(node));
  // un host che la rete non conosce: l'app lo controlla, e la risposta completa la scheda
  await messages();
  await clickNode('nlate');
  await page.fill('.dm-inspector [data-field="host"]', '10.0.0.77');
  await page.keyboard.press('Enter');
  const asked = (await messages()).filter((m) => m.t === 'check');
  assert(asked.length === 1 && asked[0].host === '10.0.0.77', JSON.stringify(asked));
  await page.evaluate(() => dm.hosts([{ key: '10.0.0.77', ip: '10.0.0.77', name: 'pc-ufficio.lan', type: 'PC Windows', os: 'Windows 11', mac: '00:11:22:33:44:77', vendor: 'Dell', state: 'up', rtt: '1 ms' }]));
  await frame();
  node = (await map()).nodes.find((n) => n.id === 'nlate');
  assert(node.mac === '00:11:22:33:44:77' && node.os === 'windows' && node.model === 'Dell', JSON.stringify(node));
});

await check('un indirizzo scritto entra solo quando ci si ferma', async () => {
  await reset(two);
  await clickNode('nswitch');
  await page.click('.dm-inspector [data-field="host"]');
  await page.keyboard.type('10.0.0.');
  await page.waitForTimeout(300);
  assert((await map()).nodes.find((n) => n.id === 'nswitch').host === '', 'l indirizzo a meta\' e\' gia\' entrato');
  await page.keyboard.type('2');
  await page.keyboard.press('Tab');
  assert((await map()).nodes.find((n) => n.id === 'nswitch').host === '10.0.0.2', 'l indirizzo non e\' entrato');
});

await check('esportazioni PNG SVG e CSV', async () => {
  const far = two.maps[0].nodes.map((n) => (n.id === 'nswitch' ? { ...n, y: 320 } : n));
  await reset({ ...two, maps: [{ ...two.maps[0], nodes: far, links: [{ id: 'lone', a: 'nrouter', b: 'nswitch', speed: '1G', pa: 'eth1', pb: 'Gi0/1' }] }] });
  await page.click('button:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Immagine PNG")');
  await page.waitForTimeout(800);
  await page.click('button:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Disegno SVG")');
  await page.click('button:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Elenco cavi")');
  const sent = (await messages()).filter((x) => x.t === 'export');
  const png = sent.find((x) => x.format === 'png');
  const svg = sent.find((x) => x.format === 'svg');
  const csv = sent.find((x) => x.format === 'csv');
  assert(png && png.name === 'Prova.png' && Buffer.from(png.data, 'base64').subarray(1, 4).toString() === 'PNG', 'PNG');
  assert(svg && svg.text.startsWith('<svg') && svg.text.includes('Gi0/1') && !svg.text.includes('var(--'), 'SVG');
  assert(csv && csv.name === 'Prova - cavi.csv' && csv.rows[0].join('|') === 'Router|eth1|Switch|Gi0/1|Rame|1G||', JSON.stringify(csv?.rows));
});

await check('le velocita sui cavi non si coprono e le porte si accendono sul pannello', async () => {
  // uno switch con otto cavi a ventaglio verso apparati vicini, due cavi paralleli e uno cortissimo
  const nodes = [{ id: 'nsw', kind: 'switch', name: 'Switch', x: 0, y: 0, ports: 24 }];
  const links = [];
  for (let i = 0; i < 8; i++) {
    nodes.push({ id: `npc${i}`, kind: 'pc', name: `PC ${i}`, x: -1120 + i * 300, y: 260 });
    links.push({ id: `lpc${i}`, a: 'nsw', b: `npc${i}`, pa: `Gi1/0/${i + 1}`, pb: 'eth0', speed: '1G', vlan: String(10 + i) });
  }
  nodes.push({ id: 'nnas', kind: 'nas', name: 'NAS', x: 760, y: -40 });
  links.push({ id: 'lagg1', a: 'nsw', b: 'nnas', pa: 'Gi1/0/23', pb: 'LAN1', speed: '10G', vlan: '20' });
  links.push({ id: 'lagg2', a: 'nsw', b: 'nnas', pa: 'Gi1/0/24', pb: 'LAN2', speed: '10G', vlan: '20' });
  nodes.push({ id: 'nap', kind: 'ap', name: 'AP', x: 0, y: -200 });
  links.push({ id: 'lshort', a: 'nsw', b: 'nap', pa: 'Gi1/0/9', pb: 'PoE', vlan: '10,20,30' });
  await reset({ v: 1, current: 'mlab', maps: [{ id: 'mlab', name: 'Etichette', nodes, links, zones: [], view: { x: 600, y: 260, k: 0.5 } }] });
  await frame();
  const boxes = await page.$$eval('.dm-link-labels', (els) => els.map((el) => {
    const r = el.querySelector('.dm-link-speed').getBoundingClientRect();
    return { id: el.dataset.id, text: el.textContent, shown: getComputedStyle(el).display !== 'none' && r.width > 0, x: r.x, y: r.y, w: r.width, h: r.height };
  }));
  // la velocita' sta accanto al capo di arrivo di ogni cavo che ce l'ha (il cavo dell'AP non ce l'ha)
  const shown = boxes.filter((b) => b.shown);
  assert(shown.length === 10 && shown.filter((b) => b.text === '1G').length === 8 && shown.filter((b) => b.text === '10G').length === 2, JSON.stringify(shown.map((b) => `${b.id}:${b.text}`)));
  // ogni porta nominata si accende sul pannello, coi trattini della sua VLAN; quelle libere restano spente
  const lit = await page.$$eval('[data-id="nsw"] .dm-jack.used', (els) => els.map((el) => Number(el.dataset.port)).sort((x, y) => x - y));
  assert(lit.join(',') === '1,2,3,4,5,6,7,8,9,23,24', `porte accese: ${lit}`);
  const bars = await page.$$eval('[data-id="nsw"] .dm-jack.used[data-port="9"] rect[width="4"]', (els) => els.map((el) => el.getAttribute('height')));
  assert(bars.join(',') === '4,4,4', `trattini della porta trunk: ${bars}`);
  const cards = await page.$$eval('.dm-node-card, .dm-node-tab', (els) => els.map((el) => el.getBoundingClientRect()).map((r) => ({ x: r.x, y: r.y, w: r.width, h: r.height })));
  const hit = (a, b) => a.x < b.x + b.w - 0.5 && a.x + a.w > b.x + 0.5 && a.y < b.y + b.h - 0.5 && a.y + a.h > b.y + 0.5;
  const clashes = [];
  for (let i = 0; i < shown.length; i++) {
    for (let j = i + 1; j < shown.length; j++) if (hit(shown[i], shown[j])) clashes.push(`${shown[i].id}/${shown[j].id}`);
    for (const card of cards) if (hit(shown[i], card)) clashes.push(`${shown[i].id} su un apparato`);
  }
  assert(clashes.length === 0, clashes.join(', '));
  await page.screenshot({ path: `${out}etichette.png` });
});

await check('porte su ogni apparato: scelte rapide, eth0 e il riquadro della porta', async () => {
  const doc = {
    v: 1,
    current: 'mport',
    maps: [{
      id: 'mport',
      name: 'Porte',
      nodes: [
        { id: 'nsw', kind: 'switch', name: 'Switch', x: 0, y: 0, ports: 8, sfp: 2 },
        { id: 'npc', kind: 'pc', name: 'Workstation', x: 40, y: 260 },
        { id: 'nsrv', kind: 'server', name: 'Server', x: 760, y: 0, ports: 2 },
      ],
      links: [
        { id: 'lpc', a: 'nsw', b: 'npc', pa: 'Gi0/3', pb: 'eth0', speed: '1G', vlan: '10' },
        { id: 'lsrv', a: 'nsw', b: 'nsrv', pa: 'Te1/0/1', pb: 'eth1', speed: '10G', vlan: '10,20' },
      ],
      zones: [{ id: 'zoff', name: 'Uffici', vlan: '10', tone: 'Green', x: -40, y: 200, w: 400, h: 200 }],
      view: { x: 220, y: 120, k: 1 },
    }],
  };
  await reset(doc);
  await frame();
  // il PC non ha porte: la scheda le offre, con le scelte rapide del tipo
  await clickNode('npc');
  assert(await page.isVisible('.dm-inspector [data-field="ports"]'), 'il PC non ha il campo delle porte');
  const picks = await page.$$eval('.dm-inspector .dm-pick[data-pick^="ports-"]', (els) => els.map((el) => el.textContent));
  assert(picks.join(',') === '–,1,2', `scelte del PC: ${picks}`);
  await page.click('.dm-inspector [data-pick="ports-2"]');
  await frame();
  assert((await map()).nodes.find((n) => n.id === 'npc').ports === 2, 'la scelta rapida non scrive le porte');
  // eth0 e' la prima presa (il PC conta da zero), Gi0/3 la terza dello switch, Te1/0/1 la prima SFP
  const lit = async (id) => page.$$eval(`[data-id="${id}"] .dm-jack.used`, (els) => els.map((el) => `${el.dataset.kind}:${el.dataset.port}`).sort());
  assert((await lit('npc')).join(',') === 'rj45:1', `PC: ${await lit('npc')}`);
  assert((await lit('nsw')).join(',') === 'cage:1,rj45:3', `switch: ${await lit('nsw')}`);
  assert((await lit('nsrv')).join(',') === 'rj45:2', `server: ${await lit('nsrv')}`);
  // il pannello nella scheda dello switch conta anche le SFP
  await clickNode('nsw');
  const cells = await page.$$eval('.dm-port-cell.on', (els) => els.map((el) => el.textContent));
  assert(cells.join(',') === '3,S1', `celle accese: ${cells}`);
  await page.keyboard.press('Escape');
  // il riquadro della porta col mouse sopra: numero, nome, chi c'e' dall'altra parte, VLAN
  await page.hover('[data-id="nsw"] .dm-jack.used[data-port="3"]');
  await page.waitForSelector('.dm-port-tip:not([hidden])');
  const tip = await page.textContent('.dm-port-tip');
  assert(tip.includes('Porta 3') && tip.includes('Gi0/3') && tip.includes('Workstation') && tip.includes('VLAN 10 · Uffici'), tip);
  await page.hover('[data-id="nsw"] .dm-jack[data-kind="cage"][data-port="1"]');
  const sfp = await page.textContent('.dm-port-tip');
  assert(sfp.includes('SFP 1') && sfp.includes('Server') && sfp.includes('taggate 10, 20'), sfp);
  await page.mouse.move(5, 5);
  assert(!(await page.isVisible('.dm-port-tip')), 'il riquadro resta');
});

await check('collegamenti VPN col logo e il colore del servizio', async () => {
  const doc = {
    v: 1,
    current: 'mvpn',
    maps: [{
      id: 'mvpn',
      name: 'Sedi',
      nodes: [
        { id: 'nfw', kind: 'firewall', name: 'Sede', x: 0, y: 0, ports: 4 },
        { id: 'nnas', kind: 'nas', name: 'NAS casa', x: 0, y: 320, ports: 2 },
        { id: 'nvps', kind: 'server', name: 'VPS', x: 520, y: 320 },
      ],
      links: [
        { id: 'lts', a: 'nfw', b: 'nnas', kind: 'vpn', vpn: 'tailscale', pa: 'tailscale0', pb: 'tailscale0' },
        { id: 'lwg', a: 'nfw', b: 'nvps', kind: 'vpn', vpn: 'wireguard', pa: 'wg0', pb: 'wg0', speed: '1G' },
      ],
      zones: [],
      view: { x: 260, y: 120, k: 1 },
    }],
  };
  await reset(doc, { mode: 'view' });
  await frame();
  // il colore del logo, a pallini, e il logo a meta' strada
  const look = await page.$$eval('.dm-link', (els) => Object.fromEntries(els.map((el) => [el.dataset.id, `${el.dataset.vpn} ${el.querySelector('.dm-link-line').getAttribute('stroke')} ${el.querySelector('.dm-link-line').getAttribute('stroke-linecap')}`])));
  assert(look.lts === 'tailscale var(--vpn-tailscale) round' && look.lwg === 'wireguard var(--vpn-wireguard) round', JSON.stringify(look));
  const badges = await page.$$eval('.dm-link-labels', (els) => els.map((el) => [el.dataset.id, el.querySelectorAll('.dm-link-badge path').length, getComputedStyle(el).display !== 'none']));
  assert(badges.every(([, paths, on]) => paths > 0 && on), JSON.stringify(badges));
  // wg0 e tailscale0 sono interfacce, non prese: il pannello del firewall resta spento
  assert((await page.$$('[data-id="nfw"] .dm-jack.used')).length === 0, 'una VPN ha acceso una presa');
  // la legenda: una riga per servizio, col logo
  const legend = await page.$$eval('.dm-legend-row', (els) => els.map((el) => el.dataset.legend));
  assert(legend.includes('vpn-tailscale') && legend.includes('vpn-wireguard') && !legend.includes('style-dotted'), legend.join(' '));
  // la scheda del collegamento: si cambia il servizio e cambia il colore
  await page.click('.dm-edit-toggle');
  await page.click('[data-id="lts"] .dm-link-hit', { force: true });
  assert((await page.textContent('.dm-inspector .dm-insp-title')) === 'Collegamento VPN', 'titolo della scheda');
  assert(await page.isVisible('.dm-inspector .dm-vpn.on[data-vpn="tailscale"]'), 'Tailscale non e\' scelto');
  await page.click('.dm-inspector .dm-vpn[data-vpn="netbird"]');
  await frame();
  assert((await map()).links.find((l) => l.id === 'lts').vpn === 'netbird', 'il servizio non cambia');
  assert((await page.getAttribute('.dm-link[data-id="lts"] .dm-link-line', 'stroke')) === 'var(--vpn-netbird)', 'il colore non cambia');
  // un collegamento non VPN non mostra i servizi
  await page.click('.dm-inspector .dm-choice.k-eth');
  await frame();
  assert(!(await page.isVisible('.dm-inspector .dm-vpns')), 'i servizi restano su un cavo');
  assert((await page.getAttribute('.dm-link[data-id="lts"]', 'data-vpn')) === '', 'il cavo resta della VPN');
  await page.keyboard.press(`${mod}+z`);
  // l'esportazione porta il logo e il colore per esteso
  await messages();
  await page.click('button:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Disegno SVG")');
  await page.click('button:has-text("Esporta")');
  await page.click('.dm-menu-row:has-text("Elenco cavi")');
  const sent = (await messages()).filter((x) => x.t === 'export');
  const svg = sent.find((x) => x.format === 'svg')?.text ?? '';
  // Annulla ha rimesso NetBird: arancio NetBird e rosso WireGuard, senza variabili
  assert(svg.includes('#f68330') && svg.includes('#88171a') && !svg.includes('var(--'), 'colori dei servizi mancanti nell esportazione');
  const rows = sent.find((x) => x.format === 'csv')?.rows ?? [];
  assert(rows.some((row) => row.includes('VPN · NetBird')) && rows.some((row) => row.includes('VPN · WireGuard')), JSON.stringify(rows));
});

await check('da porta a porta: il cavo occupa quelle due porte, una porta tiene un cavo solo', async () => {
  const doc = {
    v: 1,
    current: 'mplug',
    maps: [{
      id: 'mplug',
      name: 'Porte',
      nodes: [
        { id: 'nsw', kind: 'switch', name: 'Switch', x: 0, y: 0, ports: 8, sfp: 2 },
        { id: 'npc1', kind: 'pc', name: 'PC uno', x: 0, y: 320, ports: 1 },
        { id: 'npc2', kind: 'pc', name: 'PC due', x: 420, y: 320, ports: 1 },
      ],
      links: [],
      zones: [],
      view: { x: 140, y: 120, k: 1 },
    }],
  };
  await reset(doc);
  await frame();
  const jack = async (node, port, kind = 'rj45') => center(`[data-id="${node}"] .dm-jack[data-kind="${kind}"][data-port="${port}"]`);
  // premere la presa e tirare: il cavo parte subito da li'
  const plug = async (from, to) => drag(from, to, { steps: 16 });

  // porta 3 dello switch -> porta 1 del primo PC: un cavo con le due porte gia' scritte. Durante
  // il gesto la porta di partenza e quella d'arrivo si illuminano, dopo lampeggiano insieme.
  const from3 = await jack('nsw', 3);
  const to1 = await jack('npc1', 1);
  await page.mouse.move(from3.x, from3.y);
  await page.mouse.down();
  await page.mouse.move(to1.x, to1.y, { steps: 16 });
  const lit3 = await page.evaluate(() => [document.querySelector('[data-id="nsw"] .dm-jack.plug-from')?.dataset.port, document.querySelector('[data-id="npc1"] .dm-jack.plug-ok')?.dataset.port]);
  assert(lit3.join(',') === '3,1', `porte evidenziate durante il gesto: ${lit3}`);
  await page.mouse.up();
  await frame();
  await frame();
  const done = await page.$$eval('.dm-jack.plug-done', (els) => els.map((el) => `${el.closest('[data-id]').dataset.id}:${el.dataset.port}`).sort().join(','));
  assert(done === 'npc1:1,nsw:3', `porte appena collegate: ${done}`);
  let m = await map();
  assert(m.links.length === 1, JSON.stringify(m.links));
  let link = m.links[0];
  assert(link.a === 'nsw' && link.pa === '3' && link.b === 'npc1' && link.pb === '1', JSON.stringify(link));
  const lit = async (id) => page.$$eval(`[data-id="${id}"] .dm-jack.used`, (els) => els.map((el) => `${el.dataset.kind}:${el.dataset.port}`).sort().join(','));
  assert((await lit('nsw')) === 'rj45:3' && (await lit('npc1')) === 'rj45:1', `${await lit('nsw')} / ${await lit('npc1')}`);

  // la porta 1 del primo PC e' occupata: un altro cavo li' non entra
  await plug(await jack('nsw', 5), await jack('npc1', 1));
  await frame();
  assert((await map()).links.length === 1, 'una porta occupata ha preso un secondo cavo');
  assert((await page.textContent('.dm-statusline')).includes('occupata'), 'nessun avviso della porta occupata');

  // tirando il cavo dalla porta 3 dello switch alla 6, il cavo si sposta (stesso apparato)
  await plug(await jack('nsw', 3), await jack('nsw', 6));
  await frame();
  link = (await map()).links[0];
  assert(link.a === 'nsw' && link.pa === '6' && link.pb === '1', JSON.stringify(link));
  assert((await lit('nsw')) === 'rj45:6', await lit('nsw'));

  // una SFP verso il secondo PC lasciata sul corpo: prende la prima porta libera (la scheda del
  // cavo spostato si chiude prima: a destra copre le SFP)
  await page.keyboard.press('Escape');
  await frame();
  await plug(await jack('nsw', 1, 'cage'), await body('npc2'));
  await frame();
  m = await map();
  const fibre = m.links.find((one) => one.b === 'npc2');
  assert(fibre && fibre.pa === 'sfp1' && fibre.pb === '1', JSON.stringify(m.links));

  // un clic su una porta occupata sceglie il suo cavo; tirata, una presa non sposta mai l'apparato
  const at = await jack('nsw', 6);
  await page.mouse.click(at.x, at.y);
  assert((await page.evaluate(() => [...dm.store.sel].join(','))) === link.id, 'il clic sulla porta non sceglie il cavo');
  const before = (await map()).nodes.find((n) => n.id === 'nsw');
  await plug(await jack('nsw', 2), { x: at.x + 60, y: at.y + 140 });
  const after = (await map()).nodes.find((n) => n.id === 'nsw');
  assert(after.x === before.x && after.y === before.y, 'tirare una presa ha spostato l apparato');
  // lasciato nel vuoto, il cavo offre un apparato nuovo gia' collegato a quella porta
  assert(await page.isVisible('.dm-picker'), 'nel vuoto non si offre un apparato nuovo');
  await page.keyboard.press('Escape');
});

await check('i tratti di un cavo si spostano con le maniglie, come su draw.io', async () => {
  const doc = {
    v: 1,
    current: 'mbend',
    maps: [{
      id: 'mbend',
      name: 'Percorsi',
      nodes: [
        { id: 'nfw', kind: 'firewall', name: 'Firewall', x: 0, y: 0 },
        { id: 'nsw', kind: 'switch', name: 'Switch', x: 360, y: 320, ports: 8 },
      ],
      links: [{ id: 'lbend', a: 'nfw', b: 'nsw' }],
      zones: [],
      view: { x: 160, y: 90, k: 1 },
    }],
  };
  await reset(doc);
  await frame();
  const route = () => page.evaluate(() => dm.scene.layout.entries.find((e) => e.link.id === 'lbend').points.map((p) => [Math.round(p.x), Math.round(p.y)]));
  const square = (pts) => pts.every((p, i) => i === 0 || p[0] === pts[i - 1][0] || p[1] === pts[i - 1][1]);
  const handle = async (dir) => {
    const el = page.locator(`.dm-bend.${dir}`).first();
    const box = await el.boundingBox();
    assert(box, `nessuna maniglia ${dir}`);
    return { at: { x: box.x + box.width / 2, y: box.y + box.height / 2 }, part: Number(await el.getAttribute('data-part')) };
  };
  assert((await page.$$('.dm-bend')).length === 0, 'maniglie senza un cavo scelto');

  // scelto il cavo, ogni tratto ha la sua maniglia; un tratto orizzontale si tira in giu'
  await page.evaluate(() => dm.store.select(['lbend']));
  await frame();
  const before = await route();
  assert(square(before) && before.length >= 3, `percorso automatico: ${JSON.stringify(before)}`);
  let grip = await handle('h');
  const y0 = before[grip.part][1];
  await drag(grip.at, { x: grip.at.x + 3, y: grip.at.y + 61 });
  await frame();
  let link = (await map()).links[0];
  assert(link.points.length > 0, 'il percorso non e\' diventato a mano');
  let after = await route();
  const want = Math.round((y0 + 61) / 8) * 8;
  assert(square(after), `non ad angolo retto: ${JSON.stringify(after)}`);
  assert(after.some((p, i) => i > 0 && p[1] === after[i - 1][1] && p[1] === want), `il tratto non e' a ${want}: ${JSON.stringify(after)}`);
  assert(after[0].join() === before[0].join() && after.at(-1).join() === before.at(-1).join(), 'i capi si sono spostati dalle porte');

  // Annulla torna al percorso automatico, Ripeti lo rimette a mano
  await page.keyboard.press(`${mod}+z`);
  assert((await map()).links[0].points.length === 0, 'Annulla non ha tolto il percorso a mano');
  await page.keyboard.press(`${mod}+Shift+z`);
  assert((await map()).links[0].points.length > 0, 'Ripeti non ha rimesso il percorso a mano');
  await frame();

  // anche un tratto verticale si sposta, di lato; l'uscita dalla porta resta dritta
  grip = await handle('v');
  await drag(grip.at, { x: grip.at.x - 83, y: grip.at.y });
  await frame();
  after = await route();
  assert(square(after), `non ad angolo retto: ${JSON.stringify(after)}`);
  assert(after[0][0] === after[1][0] || after[0][1] === after[1][1], 'la prima uscita non e\' dritta');

  // la scheda del cavo lo dice e torna al percorso automatico
  assert((await page.textContent('.dm-route')).includes('a mano'), 'la scheda non dice che il percorso e\' a mano');
  await page.click('.dm-route button:has-text("Percorso automatico")');
  await frame();
  assert((await map()).links[0].points.length === 0, 'Percorso automatico non ha tolto i punti');
  assert(!(await page.isVisible('.dm-route button:has-text("Percorso automatico")')), 'il pulsante resta con il percorso automatico');

  // tirato fin dentro il firewall, il tratto si ferma poco fuori dalla porta: il cavo non
  // attraversa la scheda, esce sempre dalla porta verso fuori
  const auto = await route();
  grip = await handle('h');
  await drag(grip.at, { x: grip.at.x, y: Math.max(60, grip.at.y - 200) });
  await frame();
  after = await route();
  const dir = (pts) => [Math.sign(pts[1][0] - pts[0][0]), Math.sign(pts[1][1] - pts[0][1])].join();
  const reach = Math.abs(after[1][0] - after[0][0]) + Math.abs(after[1][1] - after[0][1]);
  assert(square(after) && dir(after) === dir(auto) && reach >= 16, `il cavo entra nella scheda: ${JSON.stringify(auto)} -> ${JSON.stringify(after)}`);
  await page.click('.dm-route button:has-text("Percorso automatico")');
  await frame();

  // rifatto a mano: spostando i due apparati insieme il percorso li segue tutto
  grip = await handle('h');
  await drag(grip.at, { x: grip.at.x, y: grip.at.y + 40 });
  await frame();
  const drawn = (await map()).links[0].points;
  await page.evaluate(() => dm.store.select(['nfw', 'nsw']));
  await frame();
  const from = await body('nfw');
  await drag(from, { x: from.x + 96, y: from.y + 48 });
  await frame();
  link = (await map()).links[0];
  assert(link.points.length === drawn.length && link.points.every((pt, i) => pt.x === drawn[i].x + 96 && pt.y === drawn[i].y + 48), `i punti non hanno seguito: ${JSON.stringify(drawn)} -> ${JSON.stringify(link.points)}`);

  // spostando un apparato solo, i punti restano e il cavo si riattacca ad angolo retto
  await page.keyboard.press('Escape');
  const one = await body('nsw');
  await drag(one, { x: one.x + 72, y: one.y + 24 });
  await frame();
  after = await route();
  assert((await map()).links[0].points.length > 0 && square(after), `dopo lo spostamento: ${JSON.stringify(after)}`);
  // anche se il punto disegnato resta dietro la porta (il firewall sceso sotto il tratto), il
  // cavo esce prima dalla porta e poi gira
  const bus = Math.max(...(await map()).links[0].points.map((pt) => pt.y));
  const fw = await body('nfw');
  const fwNode = (await map()).nodes.find((n) => n.id === 'nfw');
  await drag(fw, { x: fw.x, y: fw.y + (bus - fwNode.y) - 40 });
  await frame();
  const exit = await page.evaluate(() => {
    const entry = dm.scene.layout.entries.find((e) => e.link.id === 'lbend');
    return { side: entry.route.ends.a.side, pts: entry.points.map((p) => [Math.round(p.x), Math.round(p.y)]) };
  });
  const out = { top: [0, -1], bottom: [0, 1], left: [-1, 0], right: [1, 0] }[exit.side];
  const firstLeg = (exit.pts[1][0] - exit.pts[0][0]) * out[0] + (exit.pts[1][1] - exit.pts[0][1]) * out[1];
  assert(firstLeg > 0 && square(exit.pts), `il cavo non esce dalla porta: ${JSON.stringify(exit)}`);
  await page.keyboard.press(`${mod}+z`);

  // incollato, il cavo copiato porta il suo percorso spostato insieme agli apparati
  await page.keyboard.press('Escape');
  await page.focus('.dm-sink');
  await page.keyboard.press(`${mod}+a`);
  await page.keyboard.press(`${mod}+c`);
  await page.keyboard.press(`${mod}+v`);
  let m = await map();
  assert(m.links.length === 2, `${m.links.length} cavi`);
  const [orig, copy] = m.links;
  const shift = { x: m.nodes[2].x - m.nodes[0].x, y: m.nodes[2].y - m.nodes[0].y };
  assert(copy.points.length === orig.points.length && copy.points.every((pt, i) => pt.x === orig.points[i].x + shift.x && pt.y === orig.points[i].y + shift.y), `incollato: ${JSON.stringify(orig.points)} / ${JSON.stringify(copy.points)}`);

  // Disponi rimette in fila gli apparati (scelti: quelli incollati) e i loro cavi tornano
  // automatici; senza scelta li dispone tutti
  await page.click('button:has-text("Disponi")');
  m = await map();
  assert(m.links[1].points.length === 0 && m.links[0].points.length > 0, `Disponi dei soli incollati: ${JSON.stringify(m.links.map((one) => one.points))}`);
  await page.keyboard.press('Escape');
  await page.click('button:has-text("Disponi")');
  m = await map();
  assert(m.links.every((one) => one.points.length === 0), `dopo Disponi: ${JSON.stringify(m.links.map((one) => one.points))}`);

  // in sola vista le maniglie non ci sono
  await reset(doc, { mode: 'view' });
  await page.evaluate(() => dm.store.select(['lbend']));
  await frame();
  assert(!(await page.isVisible('.dm-bend')), 'maniglie in sola vista');
});

await check('la linguetta VLAN crea le VLAN della mappa e cavi e zone le scelgono dal menu', async () => {
  await reset({
    ...two,
    maps: [{
      ...two.maps[0],
      links: [{ id: 'lone', a: 'nrouter', b: 'nswitch', vlan: '30' }],
      zones: [{ id: 'zlan', name: 'LAN', x: -60, y: -60, w: 300, h: 460 }],
    }],
  });
  await page.click('.dm-library-tabs .dm-segment-item:has-text("VLAN")');
  // la VLAN 30 che il cavo usa gia' c'e', senza nome
  let rows = await page.$$eval('.dm-vlan', (els) => els.map((el) => el.dataset.vlan));
  assert(rows.join() === '30', `righe: ${rows.join()}`);
  assert((await page.textContent('.dm-vlan[data-vlan="30"] .dm-vlan-name')) === 'senza nome', 'la VLAN dei cavi non dice di non avere un nome');

  // Nuova VLAN: la prima decina libera, aperta col cursore nel nome; colore e rete
  await page.click('.dm-vlan-create');
  await page.keyboard.type('Ospiti');
  await page.click('.dm-vlan.open .dm-tone[title="Viola"]');
  await page.fill('.dm-vlan.open [data-field="vlan-cidr"]', '10.0.99.0/24');
  let m = await map();
  assert(m.vlans.length === 1 && m.vlans[0].id === 10 && m.vlans[0].name === 'Ospiti' && m.vlans[0].tone === 'Purple' && m.vlans[0].cidr === '10.0.99.0/24', JSON.stringify(m.vlans));
  rows = await page.$$eval('.dm-vlan', (els) => els.map((el) => el.dataset.vlan));
  assert(rows.join() === '10,30', `righe in ordine: ${rows.join()}`);

  // il nome alla VLAN 30 dei cavi la mette nell'elenco
  await page.click('.dm-vlan[data-vlan="30"] .dm-vlan-head');
  await page.fill('.dm-vlan.open [data-field="vlan-name"]', 'Server');
  m = await map();
  assert(m.vlans.map((v) => `${v.id}:${v.name}`).join() === '10:Ospiti,30:Server', JSON.stringify(m.vlans));

  // il cavo: il menu a tendina elenca le VLAN della mappa coi nomi, e ne prende piu' d'una
  await page.click('[data-id="lone"] .dm-link-hit', { force: true });
  await page.click('.dm-inspector .dm-vlan-add');
  const items = await page.$$eval('.dm-menu-row', (els) => els.map((el) => el.textContent));
  assert(items.some((t) => t.includes('VLAN 10') && t.includes('Ospiti')) && items.some((t) => t.includes('VLAN 30') && t.includes('Server')), items.join(' | '));
  await page.click('.dm-menu-row:has-text("VLAN 10")');
  assert(await page.isVisible('.dm-menu'), 'il menu si e\' chiuso alla prima VLAN');
  await page.keyboard.press('Escape');
  m = await map();
  assert(m.links[0].vlan === '10,30', `cavo: ${m.links[0].vlan}`);
  const chips = await page.$$eval('.dm-inspector .dm-vlan-chip', (els) => els.map((el) => el.textContent));
  assert(chips.join('|') === '10Ospiti|30Server', chips.join('|'));

  // la zona ne prende una sola: sceglierne un'altra la sostituisce
  await page.evaluate(() => dm.store.select(['zlan']));
  await page.click('.dm-inspector .dm-vlan-add');
  await page.click('.dm-menu-row:has-text("VLAN 10")');
  await page.click('.dm-inspector .dm-vlan-add');
  await page.click('.dm-menu-row:has-text("VLAN 30")');
  assert((await map()).zones[0].vlan === '30', `zona: ${(await map()).zones[0].vlan}`);

  // rinumerata nella linguetta, la VLAN 30 diventa 40 anche su cavo e zona
  await page.fill('.dm-vlan.open [data-field="vlan-id"]', '40');
  await page.keyboard.press('Enter');
  m = await map();
  assert(m.links[0].vlan === '10,40' && m.zones[0].vlan === '40' && m.vlans.some((v) => v.id === 40 && v.name === 'Server'), JSON.stringify([m.links[0].vlan, m.zones[0].vlan, m.vlans]));
  // un numero gia' usato non va
  await page.fill('.dm-vlan.open [data-field="vlan-id"]', '10');
  await page.keyboard.press('Enter');
  assert(await page.isVisible('.dm-vlan.open .dm-pop-error'), 'nessun avviso per il numero doppio');
  assert((await map()).vlans.map((v) => v.id).join() === '10,40', 'un numero doppio e\' entrato');

  // eliminata anche da cavi e zone; Annulla la riporta
  await page.click('.dm-vlan.open .dm-link-button.danger');
  await page.click('.dm-pop .dm-button:has-text("Anche da cavi e zone")');
  m = await map();
  assert(m.links[0].vlan === '10' && m.zones[0].vlan === '' && !m.vlans.some((v) => v.id === 40), JSON.stringify([m.links[0].vlan, m.zones[0].vlan, m.vlans]));
  await page.click('.dm-toolbar button[aria-label^="Annulla"]');
  m = await map();
  assert(m.links[0].vlan === '10,40' && m.zones[0].vlan === '40' && m.vlans.some((v) => v.id === 40), `Annulla: ${JSON.stringify([m.links[0].vlan, m.zones[0].vlan, m.vlans])}`);

  // le VLAN create si vedono nelle Reti della vista, col nome e la rete
  await page.click('.dm-library-tabs .dm-segment-item:has-text("Libreria")');
  await page.keyboard.press('Escape');
  await page.evaluate(() => dm.store.deselect());
  await page.click('.dm-edit-toggle');
  const nets = await page.$$eval('.dm-net', (els) => els.map((el) => el.textContent));
  assert(nets.some((t) => t.includes('VLAN 10') && t.includes('Ospiti') && t.includes('10.0.99.0/24')), nets.join(' | '));
  // e nel filtro VLAN della barra, col nome
  await page.click('.dm-toolbar .dm-tool:has-text("VLAN")');
  const filter = await page.$$eval('.dm-menu-row', (els) => els.map((el) => el.textContent));
  assert(filter.some((t) => t.includes('VLAN 10') && t.includes('Ospiti')), filter.join(' | '));
  await page.keyboard.press('Escape');
});

await check('togliere un dato dalla scheda lo toglie anche dalla mappa', async () => {
  const visible = (selector) => page.$eval(selector, (el) => getComputedStyle(el).display !== 'none' && el.getBoundingClientRect().width > 0);
  const far = two.maps[0].nodes.map((n) => (n.id === 'nswitch' ? { ...n, y: 320, ports: 8 } : { ...n }));
  await reset({ ...two, maps: [{ ...two.maps[0], nodes: far, links: [{ id: 'lone', a: 'nrouter', b: 'nswitch', speed: '1G', vlan: '10', pa: 'eth1', pb: 'Gi0/1' }],
    zones: [{ id: 'zlan', name: 'LAN', cidr: '10.0.0.0/24', vlan: '10', x: -40, y: -60, w: 300, h: 460 }] }] });
  await frame();
  const stroke = () => page.getAttribute('.dm-link[data-id="lone"] .dm-link-line', 'stroke');
  // Gi0/1 e' la porta 1 dello switch: il cavo ci si attacca e la accende; la VLAN sola colora il cavo
  assert(await visible('.dm-link-labels[data-id="lone"]') && (await page.textContent('.dm-link-labels[data-id="lone"]')) === '1G', 'velocita\' mancante all inizio');
  assert(await page.isVisible('[data-id="nswitch"] .dm-jack.used[data-port="1"]'), 'la porta 1 non si e\' accesa');
  // il colore e' quello del tipo di cavo (rame); la VLAN sta sui trattini della porta
  assert((await stroke()) === 'var(--k-eth)', `il cavo in rame non ha il suo colore: ${await stroke()}`);

  await page.click('[data-id="lone"] .dm-link-hit', { force: true });
  await page.selectOption('.dm-inspector select', '');
  await frame();
  assert(!(await visible('.dm-link-labels[data-id="lone"]')), 'la velocita\' e\' rimasta');
  await page.click('.dm-inspector .dm-vlan-chip .dm-vlan-x');
  await page.fill('.dm-inspector [data-field="pa"]', '');
  await page.fill('.dm-inspector [data-field="pb"]', '');
  await frame();
  assert((await stroke()) === 'var(--k-eth)', 'il cavo ha perso il colore del suo tipo');
  assert((await page.$$('[data-id="nswitch"] .dm-jack.used')).length === 0, 'la porta 1 e\' rimasta accesa');

  // la zona: senza rete e senza VLAN resta solo il nome
  await page.evaluate(() => dm.store.select(['zlan']));
  await page.fill('.dm-inspector [data-field="cidr"]', '');
  await page.click('.dm-inspector .dm-vlan-chip .dm-vlan-x');
  await frame();
  assert((await page.textContent('[data-id="zlan"] .dm-zone-sub')) === '', 'la rete della zona e\' rimasta');

  // l'apparato: senza indirizzo niente pallino, la seconda riga torna il tipo; senza porte il pannello sparisce
  await page.evaluate(() => dm.store.select(['nrouter']));
  await page.fill('.dm-inspector [data-field="host"]', '');
  await page.keyboard.press('Tab');
  await frame();
  assert((await page.getAttribute('[data-id="nrouter"]', 'class')).includes('st-none'), 'il pallino di stato e\' rimasto');
  await page.evaluate(() => dm.store.select(['nswitch']));
  assert(await page.isVisible('.dm-ports-grid'), 'pannello delle porte mancante');
  await page.fill('.dm-inspector [data-field="ports"]', '0');
  await page.keyboard.press('Tab');
  await frame();
  assert(!(await page.isVisible('.dm-ports-grid')), 'il pannello delle porte e\' rimasto');
  const doc = await map();
  const link = doc.links[0];
  assert(!link.speed && !link.vlan && !link.pa && !link.pb && doc.zones[0].cidr === '' && doc.nodes.find((n) => n.id === 'nrouter').host === '', JSON.stringify(doc));
});

await check('incollare un elenco di indirizzi crea gli apparati', async () => {
  await reset(two);
  await page.click('.dm-canvas', { position: { x: 900, y: 650 } });
  await page.evaluate(() => dm.paste('server 10.1.1.5\nnas.lab.lan, 10.1.1.6\nniente qui'));
  const hostsOnMap = (await map()).nodes.map((n) => n.host).filter(Boolean).sort();
  assert(hostsOnMap.join(',') === '10.0.0.1,10.1.1.5,10.1.1.6,nas.lab.lan', hostsOnMap.join(','));
});

await check('navigazione accessibile: un solo Tab per gruppo, frecce senza muovere gli apparati', async () => {
  await reset(two);
  await page.evaluate(() => dm.store.select(['nrouter']));
  const before = (await map()).nodes[0];
  const tabs = page.locator('.dm-library-tabs');
  await tabs.getByRole('radio', { name: 'Libreria' }).press('ArrowRight');
  const active = () => tabs.evaluate((el) => el.querySelector('[aria-checked="true"]:focus')?.textContent);
  assert(await active() === 'VLAN', 'Destra non apre VLAN');
  await page.keyboard.press('End');
  assert(await active() === 'Persone', 'Fine');
  await page.keyboard.press('ArrowDown');
  assert(await active() === 'Libreria', 'ritorno alla prima linguetta');
  await page.keyboard.press('Tab');
  assert(!(await page.isVisible('.dm-library-tabs button:focus')), 'Tab deve uscire dal gruppo');
  assert(JSON.stringify((await map()).nodes[0]) === JSON.stringify(before), 'apparato spostato dalla tastiera');
});

await check('navigazione accessibile: menu, voci attive ed Esc al pulsante', async () => {
  await reset();
  const button = page.locator('.dm-map-button');
  await button.press('Enter');
  const focused = () => page.evaluate(() => document.activeElement.querySelector('.dm-menu-label')?.textContent);
  assert(await focused() === 'Rete', 'nessun fuoco sulla prima voce');
  await page.keyboard.press('End');
  assert(await focused() === 'Duplica', 'Fine salta Elimina disabilitato');
  await page.keyboard.press('ArrowDown');
  assert(await focused() === 'Rete', 'si ricomincia dalla prima');
  await page.keyboard.press('ArrowUp');
  assert(await focused() === 'Duplica', 'si torna all ultima attiva');
  await page.keyboard.press('Home');
  assert(await focused() === 'Rete', 'Inizio');
  assert(await page.$eval('.dm-menu-row:focus', (row) => getComputedStyle(row).outlineStyle !== 'none'), 'fuoco invisibile');
  await page.keyboard.press('Escape');
  assert(!(await page.isVisible('.dm-menu')) && await page.isVisible('.dm-map-button:focus'), 'Esc non torna al pulsante');
  await button.click();
  await page.keyboard.press('ArrowUp');
  assert(await focused() === 'Duplica', 'dopo il clic, Su parte dal fondo');
  await page.keyboard.press('Escape');
});

await check('piu mappe nella nota: nuova rinomina e torna', async () => {
  await reset(two);
  await page.click('.dm-map-button');
  await page.click('.dm-menu-row:has-text("Nuova mappa")');
  await page.keyboard.press(`${mod}+a`);
  await page.keyboard.type('Sede due');
  await page.keyboard.press('Enter');
  let doc = JSON.parse(await page.evaluate(() => dm.doc()));
  assert(doc.maps.length === 2 && doc.maps[1].name === 'Sede due' && doc.current === doc.maps[1].id, JSON.stringify(doc.maps.map((m) => m.name)));
  await page.click('.dm-map-button');
  await page.click('.dm-menu-row:has-text("Prova")');
  doc = JSON.parse(await page.evaluate(() => dm.doc()));
  assert(doc.current === 'mtest', doc.current);
  assert(await page.isVisible('[data-id="nrouter"]'), 'la prima mappa non si vede');
});

await check('Promemoria nella scheda dell apparato chiede una voce del calendario', async () => {
  await reset(two);
  await page.click('[data-id="nrouter"]');
  await page.click('.dm-inspector .dm-button:has-text("Promemoria")');
  const ask = (await messages()).find((m) => m.t === 'remind');
  assert(ask && ask.node === 'nrouter' && ask.map === 'mtest' && ask.host === '10.0.0.1' && ask.name === 'Router', JSON.stringify(ask));
});

await check('dm.reveal trova un apparato anche in un altra mappa', async () => {
  const other = { id: 'maltra', name: 'Laboratorio', nodes: [{ id: 'nlab', kind: 'server', name: 'Proxmox', host: '192.168.50.5', x: 0, y: 0 }], links: [], zones: [] };
  await reset({ ...two, maps: [two.maps[0], other] });
  assert(await page.evaluate(() => dm.reveal('192.168.50.5')), 'non trovato');
  const doc = JSON.parse(await page.evaluate(() => dm.doc()));
  assert(doc.current === 'maltra', doc.current);
  assert(await page.evaluate(() => [...dm.store.sel].join()) === 'nlab', 'non scelto');
  assert(!(await page.evaluate(() => dm.reveal('10.9.9.9'))), 'trovato uno che non c e');
});

await check('sola lettura: niente si modifica', async () => {
  await reset(two, { readonly: true });
  assert(!(await page.isVisible('.dm-library')), 'la libreria si vede');
  assert(await page.isDisabled('.dm-edit-toggle'), 'Modifica mappa si puo\' premere');
  await clickNode('nswitch');
  await page.keyboard.press('Delete');
  await page.keyboard.press('e');
  const m = await map();
  assert(m.nodes.length === 2, 'modificata in sola lettura');
  assert(await page.isDisabled('.dm-inspector [data-field="name"]'), 'il campo del nome non e\' bloccato');
  assert(await page.isVisible('.dm-chip:has-text("Sola lettura")'), 'manca l avviso');
  assert(!(await page.isVisible('.dm-toolbar .dm-segment')) && !(await page.isVisible('.dm-tool:has-text("Zona")')), 'gli strumenti si vedono');
});

await check('la mappa si apre da guardare e Modifica mappa apre gli strumenti', async () => {
  await reset(two, { mode: undefined });
  assert(await page.evaluate(() => document.querySelector('.dm-app').classList.contains('viewing')), 'non e\' in vista');
  assert(!(await page.isVisible('.dm-library')) && !(await page.isVisible('.dm-tool:has-text("Zona")')), 'libreria o strumenti in vista');
  assert((await page.textContent('.dm-edit-toggle')).includes('Modifica mappa'), 'manca Modifica mappa');
  // in vista trascinare un apparato sposta la visuale, non l'apparato
  const before = (await map()).nodes.find((n) => n.id === 'nswitch');
  const view = await page.evaluate(() => ({ ...dm.scene.view }));
  await drag(await center('[data-id="nswitch"] .dm-node-card'), { x: 480, y: 520 });
  const after = (await map()).nodes.find((n) => n.id === 'nswitch');
  const moved = await page.evaluate(() => ({ ...dm.scene.view }));
  assert(after.x === before.x && after.y === before.y, 'l apparato si e\' spostato in vista');
  assert(Math.abs(moved.x - view.x) > 20, 'la vista non si e\' spostata');
  // la scheda in vista: si legge, non si scrive; il Promemoria resta
  assert(await page.isVisible('.dm-inspector') && await page.isDisabled('.dm-inspector [data-field="name"]'), 'la scheda non e\' in sola lettura');
  assert(await page.isEnabled('.dm-inspector .dm-button:has-text("Promemoria")'), 'il Promemoria e\' spento');
  assert(!(await page.isVisible('.dm-inspector .dm-button:has-text("Elimina")')), 'Elimina in vista');

  await page.click('.dm-edit-toggle');
  assert(await page.isVisible('.dm-library') && await page.isVisible('.dm-tool:has-text("Zona")'), 'Modifica non apre libreria e strumenti');
  assert((await page.textContent('.dm-edit-toggle')).includes('Fine'), 'manca Fine');
  assert(await page.isEnabled('.dm-inspector [data-field="name"]'), 'la scheda resta bloccata');
  const box = await body('nswitch');
  await drag(box, { x: box.x + 96, y: box.y });
  assert((await map()).nodes.find((n) => n.id === 'nswitch').x !== before.x, 'in modifica l apparato non si sposta');

  // E torna a guardare
  await page.click('.dm-canvas', { position: { x: 300, y: 640 } });
  await page.keyboard.press('e');
  assert(await page.evaluate(() => document.querySelector('.dm-app').classList.contains('viewing')), 'E non torna alla vista');
});

await check('una mappa vuota si apre gia\' in modifica', async () => {
  await reset(null, { mode: undefined });
  assert(!(await page.evaluate(() => document.querySelector('.dm-app').classList.contains('viewing'))), 'vuota ma in vista');
  assert(await page.isVisible('.dm-library') && await page.isVisible('.dm-empty'), 'manca l invito');
});

await check('Reti e Legenda raccontano la mappa e accendono una VLAN', async () => {
  const doc = {
    v: 1,
    current: 'mnet',
    maps: [{
      id: 'mnet',
      name: 'Reti',
      nodes: [
        { id: 'ncore', kind: 'switch', name: 'core', host: '10.0.0.2', x: 0, y: 0, ports: 8 },
        { id: 'npc1', kind: 'pc', name: 'pc1', host: '10.0.10.21', x: -240, y: 240 },
        { id: 'nprn', kind: 'printer', name: 'stampante', host: '10.0.10.20', x: 0, y: 240 },
        { id: 'nnas', kind: 'nas', name: 'nas', x: 240, y: 240 },
      ],
      links: [
        { id: 'lpc1', a: 'ncore', b: 'npc1', pa: 'Gi0/1', vlan: '10' },
        { id: 'lprn', a: 'ncore', b: 'nprn', pa: 'Gi0/2', vlan: '10' },
        { id: 'lnas', a: 'ncore', b: 'nnas', pa: 'Gi0/3', vlan: '30,40' },
      ],
      zones: [
        { id: 'zoff', name: 'Uffici', cidr: '10.0.10.0/24', vlan: '10', tone: 'Green', x: -280, y: 200, w: 480, h: 160 },
        { id: 'zrack', name: 'Rack', x: 200, y: 200, w: 300, h: 160 },
      ],
      view: { x: 600, y: 200, k: 1 },
    }],
  };
  const hosts = [
    { key: '10.0.0.2', ip: '10.0.0.2', state: 'up' },
    { key: '10.0.10.21', ip: '10.0.10.21', state: 'up' },
    { key: '10.0.10.20', ip: '10.0.10.20', state: 'down' },
  ];
  await reset(doc, { mode: 'view', hosts });
  await frame();
  const nets = await page.$$eval('.dm-net', (els) => els.map((el) => el.textContent));
  // la zona Uffici con la sua VLAN e la rete, poi le VLAN 30 e 40 del trunk, che non hanno zona; il Rack non e' una rete
  assert(nets.length === 3 && nets[0].includes('VLAN 10') && nets[0].includes('Uffici') && nets[0].includes('10.0.10.0/24')
    && nets[1].includes('VLAN 30') && nets[2].includes('VLAN 40'), JSON.stringify(nets));
  const legend = await page.$$eval('.dm-legend-row', (els) => els.map((el) => el.dataset.legend));
  // una VLAN sola (porta access), due VLAN (trunk), i trattini delle VLAN sulle porte del core;
  // nessuna velocita' scritta e un tratto solo: quelle righe non servono
  // un tipo di cavo (rame), due VLAN (trunk), i trattini delle VLAN sulle porte del core
  assert(legend.join(' ') === 'kind-eth trunk port-vlans', legend.join(' '));
  // la stampante e' giu': il suo cavo e' rosso tratteggiato, quello di pc1 nel colore del rame
  const lines = await page.$$eval('.dm-link', (els) => Object.fromEntries(els.map((el) => [el.dataset.id, `${el.querySelector('.dm-link-line').getAttribute('stroke')} ${el.querySelector('.dm-link-line').getAttribute('stroke-dasharray') ?? ''}`])));
  assert(lines.lprn.startsWith('var(--vt-crit) 6 5') && lines.lpc1.startsWith('var(--k-eth)'), JSON.stringify(lines));
  await page.click('.dm-net:has-text("Uffici")');
  assert((await page.evaluate(() => dm.scene.filter.vlan)) === 10 && (await page.textContent('.dm-toolbar .dm-tool:has-text("VLAN")')).includes('VLAN 10'), 'la VLAN non si accende');
  await frame();
  assert(await page.evaluate(() => document.querySelector('[data-id="lnas"]').classList.contains('dim')), 'il trunk senza VLAN 10 resta acceso');
  await page.click('.dm-net:has-text("Uffici")');
  assert((await page.evaluate(() => dm.scene.filter.vlan)) === null, 'la VLAN non si spegne');
  // in modifica i riquadri lasciano il posto alla libreria e agli strumenti
  await page.click('.dm-edit-toggle');
  assert(!(await page.isVisible('.dm-overview')), 'i riquadri restano in modifica');
});

await check('i tasti della finestra arrivano alla finestra', async () => {
  await reset(two);
  await page.click('.dm-canvas', { position: { x: 900, y: 650 } });
  await page.keyboard.press('F9');
  await page.keyboard.press(`${mod}+l`);
  const keys = (await messages()).filter((x) => x.t === 'key').map((x) => x.key);
  assert(keys.join(',') === 'sidebar,lock', keys.join(','));
});

await check('lo zoom con Ctrl e la rotella resta nei limiti', async () => {
  await reset(two);
  await page.mouse.move(700, 400);
  await page.keyboard.down('Control');
  for (let i = 0; i < 30; i++) await page.mouse.wheel(0, -200);
  await page.keyboard.up('Control');
  const k = await page.evaluate(() => dm.scene.view.k);
  assert(k <= 3 && k > 1.5, String(k));
  const doc = JSON.parse(await page.evaluate(() => dm.doc()));
  assert(Math.abs(doc.maps[0].view.k - k) < 0.01, 'la vista non e\' nel documento');
});

await check('la ricerca spegne quello che non corrisponde', async () => {
  await reset(two);
  await page.fill('.dm-search', 'switch');
  await page.waitForTimeout(100);
  const router = await page.getAttribute('[data-id="nrouter"]', 'class');
  await frame();
  const sw = await page.getAttribute('[data-id="nswitch"]', 'class');
  assert(router.includes('dim') && !sw.includes('dim'), `${router} / ${sw}`);
  await page.keyboard.press('Escape');
  await page.keyboard.press('Escape');
});

await check('la ricerca da tastiera: elenco con nome e stato, Invio ci va, Esc due volte torna alla mappa intera', async () => {
  await reset(two);
  await page.focus('.dm-search');
  await page.keyboard.type('switch');
  await page.waitForTimeout(100);
  assert(await page.getAttribute('.dm-search', 'aria-expanded') === 'true', 'elenco aperto');
  const options = await page.$$eval('.dm-search-results [role="option"]', (els) => els.map((e) => e.textContent));
  assert(options.length === 1 && options[0].startsWith('Switch'), JSON.stringify(options));
  await page.keyboard.press('ArrowDown');
  assert((await page.getAttribute('.dm-search', 'aria-activedescendant')) === 'dm-hit-0', 'voce attiva');
  await page.keyboard.press('Enter');
  await page.waitForTimeout(150);
  assert((await page.getAttribute('[data-id="nswitch"]', 'class')).includes('sel'), 'apparato scelto');
  assert((await page.textContent('.dm-sr')).includes('1 di 1'), await page.textContent('.dm-sr'));
  await page.keyboard.press('Escape');
  assert(await page.getAttribute('.dm-search', 'aria-expanded') === 'false', 'la prima Esc chiude l elenco');
  await page.keyboard.press('Escape');
  await page.waitForTimeout(150);
  assert((await page.inputValue('.dm-search')) === '' && !(await page.getAttribute('[data-id="nrouter"]', 'class')).includes('dim'), 'la seconda toglie la ricerca');
});

await check('documenti rovinati non rompono la mappa', async () => {
  await reset({ v: 1, maps: [{ id: 'X', nodes: [{ id: 'n1', kind: 'tostapane', x: 'a', name: 5 }, { id: 'n1' }, null], links: [{ a: 'n1', b: 'manca' }, { a: 'n1', b: 'n1' }], zones: [{ w: -5 }] }, 'boh'] });
  const doc = JSON.parse(await page.evaluate(() => dm.doc()));
  const m = doc.maps[0];
  assert(m.nodes.length === 3 && m.nodes[0].kind === 'other' && m.nodes[0].x === 0, JSON.stringify(m.nodes));
  assert(new Set(m.nodes.map((n) => n.id)).size === 3, 'identificativi doppi');
  assert(m.links.length === 0 && m.zones.length === 1 && m.zones[0].w >= 160, JSON.stringify(m));
  assert(doc.maps.length === 2, 'mappe');
});

await check('dm.clear dimentica tutto', async () => {
  await reset(two);
  await page.evaluate((list) => dm.hosts(list), hosts);
  await page.evaluate(() => dm.clear());
  const doc = JSON.parse(await page.evaluate(() => dm.doc()));
  assert(doc.maps.length === 1 && doc.maps[0].nodes.length === 0, JSON.stringify(doc));
  assert((await page.$$('.dm-node')).length === 0 && (await page.$$('.dm-host')).length === 0, 'resta qualcosa sullo schermo');
});

await check('la mappa arriva a onda e la pagina rientra in fretta', async () => {
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  try {
    await page.evaluate(() => dm.shown(false));
    await reset({ ...two, maps: [{ ...two.maps[0], links: [{ id: 'lone', a: 'nrouter', b: 'nswitch', pa: 'eth1', pb: 'Gi0/1' }] }] }, { mode: 'view' });
    // subito dopo l'apertura gli apparati stanno ancora arrivando, il cavo dietro di loro
    const early = await page.evaluate(() => ({
      router: Number(document.querySelector('[data-id="nrouter"] .dm-node-body').style.opacity || 1),
      cable: Number(document.querySelector('.dm-links [data-id="lone"]').style.opacity || 1),
    }));
    assert(early.router < 1 && early.cable < 1, `niente onda: ${JSON.stringify(early)}`);
    await page.waitForTimeout(1100);
    const late = await page.evaluate(() => ({
      body: document.querySelector('[data-id="nswitch"] .dm-node-body').getAttribute('transform'),
      opacity: document.querySelector('[data-id="nswitch"] .dm-node-body').style.opacity,
      cable: document.querySelector('.dm-links [data-id="lone"]').style.opacity,
    }));
    assert(late.body === null && late.opacity === '' && late.cable === '', `l onda non finisce: ${JSON.stringify(late)}`);

    // nascosta dalla finestra: il contenuto si spegne; aperta un'altra nota intanto, l'onda aspetta
    await page.evaluate(() => dm.hidden());
    assert(await page.evaluate(() => document.querySelector('.dm-app').classList.contains('dm-away')), 'nascosta ma accesa');
    await page.evaluate((d) => dm.load(d, { mode: 'view' }), two);
    await page.waitForTimeout(150);
    assert(!(await page.evaluate(() => document.querySelector('[data-id="nrouter"] .dm-node-body').style.opacity)), 'l onda e\' partita a pagina nascosta');
    await page.evaluate(() => dm.shown(true));
    const back = await page.evaluate(() => ({
      arrive: document.querySelector('.dm-app').classList.contains('dm-arrive'),
      away: document.querySelector('.dm-app').classList.contains('dm-away'),
      wave: Number(document.querySelector('[data-id="nrouter"] .dm-node-body').style.opacity || 1) < 1,
    }));
    assert(back.arrive && !back.away && back.wave, JSON.stringify(back));
    await page.waitForTimeout(1100);
    assert(!(await page.evaluate(() => document.querySelector('.dm-app').classList.contains('dm-arrive'))), 'la dissolvenza resta');
  } finally {
    await page.emulateMedia({ reducedMotion: 'reduce' });
    await page.evaluate(() => dm.shown(false));
  }
});

// ------------------------------------------------------------------ 0.0.38: linguette, Internet, accessi

// una Dream Machine con la linea scarsa e quella di scorta giu', un UNAS e un PC; una seconda mappa
// con un apparato che usa lo stesso accesso (per la rinomina)
const udmPort = (n, extra = {}) => ({ index: n, name: `Port ${n}`, descr: `Port ${n}`, type: 6, speed: 1000, up: true, status: 1, admin: 1, since: 12 * 86400, duplex: 'full', inErrors: 0, outErrors: 0, newInErrors: 0, newOutErrors: 0, ...extra });
const udmReport = (wans) => ({
  ok: true, address: '10.20.0.1', name: 'Dream Machine', version: 'API UniFi', source: 'unifi', window: 600, errorWindow: 600,
  vendor: 'Ubiquiti', model: 'UDM-SE', kind: 'router', portsFrom: 'api', uptime: 12 * 86400,
  ports: [...[1, 2, 3, 4, 5, 6, 7, 8, 9].map((n) => ({ index: n, kind: 'rj45', number: n, label: `Port ${n}`, role: n === 9 ? 'wan' : '' })),
    { index: 10, kind: 'sfp', number: 1, label: 'SFP+ 1' }, { index: 11, kind: 'sfp', number: 2, label: 'SFP+ 2', role: 'wan' }],
  interfaces: [...[1, 2, 3, 4, 5, 6, 7, 8, 9, 10].map((n) => udmPort(n)), udmPort(11, { up: false, status: 2, speed: 0 })],
  neighbors: [], macs: {}, arp: {}, wans,
});
const poorWan = { name: 'WAN', port: 9, up: true, active: true, availability: 97.4, period: 86400, latency: 148, drops: 3, status: 'warning', isp: 'Provider Esempio',
  alerting: [{ target: '1.1.1.1', type: 'icmp', availability: 91.2, latency: 210 }],
  checks: [{ target: '1.1.1.1', type: 'icmp', availability: 91.2, latency: 210 }, { target: 'ping.example.local', type: 'icmp', availability: 99.9, latency: 31 }],
  packetLoss: 6, highLatency: 4, outages: 1 };
const backupWan = { name: 'WAN2', port: 11, up: false, active: false };
const unasReport = {
  ok: true, address: '10.20.0.20', name: 'Archivio', version: 'API UniFi', source: 'unifi', vendor: 'Ubiquiti', model: 'UNAS Pro', kind: 'nas', bays: 7,
  interfaces: [], neighbors: [], macs: {}, arp: {}, uptime: 30 * 86400,
  disks: [
    { slot: 1, name: 'Disco 1', model: 'WD Red Plus', state: 'ok', kind: 'hdd', bytes: 8e12, celsius: 36, health: 'ok', badSectors: 0, role: 'data' },
    { slot: 2, name: 'Disco 2', model: 'WD Red Plus', state: 'warning', kind: 'hdd', bytes: 8e12, celsius: 39, health: 'warning', badSectors: 8, role: 'data' },
    { slot: 3, name: 'Disco 3', state: 'empty' },
  ],
  volumes: [{ name: 'Storage pool 1', level: 'RAID 1', state: 'busy', bytes: 8e12, free: 5e12, detail: 'Ricostruzione in corso' }],
};
const casa = () => ({ v: 1, current: 'mcasa38', maps: [
  { id: 'mcasa38', name: 'Casa', nodes: [
    { id: 'ninet38', kind: 'internet', name: 'Internet', x: 0, y: -320 },
    { id: 'nudm', kind: 'router', name: 'Dream Machine', host: '10.20.0.1', snmp: true, access: 'Console UniFi', ports: 9, sfp: 2, x: 0, y: -140 },
    { id: 'nunas', kind: 'nas', name: 'Archivio', host: '10.20.0.20', snmp: true, access: 'Console UniFi', bays: 7, ports: 2, x: -260, y: 120 },
    { id: 'npc38', kind: 'pc', name: 'PC Studio', host: '10.20.0.50', x: 20, y: 150 },
  ], links: [{ id: 'lwan38', a: 'ninet38', b: 'nudm', kind: 'wan', pb: 'Port 9' }], zones: [], view: { x: 560, y: 420, k: 0.8 } },
  { id: 'muff38', name: 'Ufficio', nodes: [
    { id: 'nsw38', kind: 'switch', name: 'Switch ufficio', host: '10.21.0.2', snmp: true, access: 'console unifi ', ports: 8, x: 0, y: 0 },
    { id: 'nap38', kind: 'ap', name: 'AP', host: '10.21.0.3', access: '@v2c', x: 160, y: 0 },
  ], links: [], zones: [], view: { x: 300, y: 300, k: 1 } },
] });
const accesses38 = [
  { name: 'Console UniFi', kind: 'unifi', label: 'API UniFi · 10.20.0.1' },
  { name: 'Ufficio v2c', kind: 'snmp', version: '2c', label: 'SNMP v2c · community personalizzata' },
];
const loadCasa = async () => {
  await page.evaluate(() => dm.clear());
  await reset(casa());
  await page.evaluate((a) => dm.access(a), accesses38);
  await page.evaluate((r) => dm.snmp('10.20.0.1', r), udmReport([poorWan, backupWan]));
  await page.evaluate((r) => dm.snmp('10.20.0.20', r), unasReport);
  await frame();
};
// le linguette che si vedono: nome, * su quella scelta, [il segno] se c'e'
const tabsNow = () => page.$$eval('.dm-inspector .dm-tab', (els) => els.filter((el) => !el.hidden).map((el) => {
  const mark = el.querySelector('.dm-tab-mark');
  const said = mark.className.replace('dm-tab-mark', '').trim();
  const shown = /yellow|red/.test(said) || (said === 'count' && mark.textContent);
  return `${el.querySelector('.dm-tab-label').textContent}${el.classList.contains('on') ? '*' : ''}${shown ? `[${said}${mark.textContent ? ` ${mark.textContent}` : ''}]` : ''}`;
}).join(' '));
const tabOn = () => page.$eval('.dm-inspector .dm-tab.on', (el) => el.dataset.tab);
const openTab = (key) => page.click(`.dm-inspector .dm-tab[data-tab="${key}"]`);

await check('scheda a linguette: quali si vedono, avvisi contati, pallini, tastiera, la scelta resta, comandi fermi in fondo', async () => {
  await loadCasa();
  await clickNode('nudm');
  await openTab('general');
  // il router: niente Dischi; Porte e Lettura col pallino giallo (la linea scarsa), Avvisi col numero
  assert(await tabsNow() === 'Generale* Porte[dot yellow] Lettura[dot yellow] Avvisi[count yellow 2]', await tabsNow());
  const aria = await page.$eval('.dm-inspector .dm-tabs', (bar) => ({
    role: bar.getAttribute('role'),
    selected: [...bar.querySelectorAll('[role="tab"][aria-selected="true"]')].map((el) => el.id).join(),
    shown: [...document.querySelectorAll('.dm-inspector .dm-tab-panel')].filter((el) => !el.hidden).map((el) => `${el.id}:${el.getAttribute('aria-labelledby')}`).join(),
    title: bar.querySelector('[data-tab="alerts"]').title,
  }));
  assert(JSON.stringify(aria) === JSON.stringify({ role: 'tablist', selected: 'dm-tab-general', shown: 'dm-panel-general:dm-tab-general', title: '2 avvisi sull\'apparato' }), JSON.stringify(aria));
  const ink = async () => page.$eval('.dm-inspector .dm-tabs', (bar) => {
    const on = bar.querySelector('.dm-tab.on');
    const ink = bar.querySelector('.dm-tabs-ink');
    return Math.abs(ink.offsetWidth - on.offsetWidth) <= 1 && Math.abs(new DOMMatrix(getComputedStyle(ink).transform).m41 - on.offsetLeft) <= 1;
  });
  assert(await ink(), 'la linea sotto non e sotto la linguetta scelta');

  // la tastiera: frecce, Home e Fine; la mappa non le vede (l'apparato scelto non si sposta)
  const before = (await map()).nodes.find((n) => n.id === 'nudm');
  await page.focus('.dm-inspector .dm-tab.on');
  const keys = [];
  for (const key of ['ArrowRight', 'ArrowRight', 'End', 'ArrowRight', 'ArrowLeft', 'Home']) {
    await page.keyboard.press(key);
    keys.push(`${await tabOn()}${await page.evaluate(() => document.activeElement?.classList.contains('on') ? '' : '!')}`);
  }
  assert(keys.join(' ') === 'ports read alerts general alerts general', keys.join(' '));
  const after = (await map()).nodes.find((n) => n.id === 'nudm');
  assert(before.x === after.x && before.y === after.y, 'le frecce hanno spostato l apparato');
  assert(await ink(), 'la linea non ha seguito la tastiera');

  // gli avvisi a parte: la linea scarsa e quella di scorta, coi consigli
  await openTab('alerts');
  const alerts = await page.$$eval('.dm-inspector .dm-tab-panel:not([hidden]) .dm-alert', (els) => els.map((el) => `${el.className}|${el.dataset.rule}`));
  assert(JSON.stringify(alerts) === JSON.stringify(['dm-alert yellow|wan-poor', 'dm-alert yellow|wan-backup']), JSON.stringify(alerts));
  assert((await page.textContent('.dm-inspector .dm-alert[data-rule="wan-poor"] .dm-alert-line')).includes('Connessione a Internet scarsa sulla WAN (porta 9): disponibile al 97,4% nelle ultime 24 ore · latenza media 148 ms'), 'il titolo della linea scarsa');

  // la scelta resta passando da un apparato all'altro; dove non c'e', la prima, e poi torna
  await openTab('read');
  await clickNode('nunas');
  // il NAS: Dischi col pallino; gli avvisi del disco sono due (SMART e settori), «da controllare» non si ripete
  assert(await tabsNow() === 'Generale Porte Dischi[dot yellow] Lettura* Avvisi[count yellow 2]', await tabsNow());
  await clickNode('npc38');
  assert(await tabsNow() === 'Generale* Porte Avvisi', await tabsNow());
  // nessun avviso: la linguetta lo dice, e spiega cosa ci andrebbe
  await openTab('alerts');
  assert(await page.isVisible('.dm-inspector .dm-alerts-empty') && (await page.textContent('.dm-inspector .dm-alerts-empty')).includes('Nessun avviso'), 'Avvisi vuoto');
  await clickNode('nudm');
  assert(await tabOn() === 'alerts', await tabOn());
  await openTab('read');
  await clickNode('npc38');
  await clickNode('nudm');
  assert(await tabOn() === 'read', `la scelta non resta: ${await tabOn()}`);

  // i comandi in fondo, fuori dallo scorrimento e staccati dal bordo; un'ombra dove c'e' dell'altro
  const shell = await page.evaluate(() => {
    const card = document.querySelector('.dm-inspector');
    const scroll = card.querySelector('.dm-insp-scroll');
    const foot = card.querySelector('.dm-insp-foot');
    const last = [...foot.querySelectorAll('button')].pop().getBoundingClientRect();
    return {
      words: [...foot.querySelectorAll('button')].map((b) => b.textContent.trim()).join(','),
      inside: !!scroll.querySelector('.dm-insp-actions'),
      gap: Math.round(card.getBoundingClientRect().bottom - last.bottom),
      scrolls: scroll.scrollHeight > scroll.clientHeight + 4,
    };
  });
  assert(shell.words === 'Promemoria,Duplica,Nascondi,Elimina' && !shell.inside && shell.gap >= 10, JSON.stringify(shell));
  assert(shell.scrolls, 'la Lettura della Dream Machine non scorre: la prova delle ombre non serve');
  const lifted = () => page.evaluate(() => `${document.querySelector('.dm-inspector .dm-insp-top').classList.contains('lifted') ? 'top' : '-'} ${document.querySelector('.dm-inspector .dm-insp-foot').classList.contains('lifted') ? 'foot' : '-'}`);
  assert(await lifted() === '- foot', await lifted());
  const footAt = () => page.$eval('.dm-inspector .dm-insp-foot', (el) => Math.round(el.getBoundingClientRect().top));
  const footBefore = await footAt();
  await page.$eval('.dm-inspector .dm-insp-scroll', (el) => { el.scrollTop = el.scrollHeight; el.dispatchEvent(new Event('scroll')); });
  await frame();
  assert(await lifted() === 'top -', await lifted());
  assert(await footAt() === footBefore, 'i comandi si sono mossi scorrendo');
  // un'altra linguetta riparte dall'alto
  await openTab('general');
  assert(await page.$eval('.dm-inspector .dm-insp-scroll', (el) => el.scrollTop) === 0, 'la linguetta nuova non parte dall alto');

  // in sola vista: le linguette dei gruppi vuoti spariscono, Avvisi resta
  await page.click('.dm-edit-toggle');
  await clickNode('npc38');
  const viewing = await tabsNow();
  await page.click('.dm-edit-toggle');
  assert(viewing === 'Generale* Avvisi', viewing);
});

await check('Internet della Dream Machine: le linee nella Lettura, la porta WAN, gli avvisi e la diagnostica', async () => {
  await loadCasa();
  await page.evaluate(() => {
    window.copied = [];
    Object.defineProperty(navigator, 'clipboard', { configurable: true, value: { writeText: async (text) => { window.copied.push(text); } } });
  });
  await clickNode('nudm');
  await openTab('read');
  const aside = await page.$eval('.dm-inspector .dm-wan-sect .dm-sect-aside', (el) => `${el.className}: ${el.textContent}`);
  assert(aside === 'dm-sect-aside yellow: 2 su 2 da guardare', aside);
  const wans = await page.$$eval('.dm-inspector .dm-wan', (els) => els.map((el) => [
    el.className, el.dataset.port, el.querySelector('.dm-wan-name').textContent, el.querySelector('.dm-wan-state').textContent, el.querySelector('.dm-wan-told')?.textContent ?? '',
    ...[...el.querySelectorAll('.dm-fact')].map((f) => `${f.className.replace('dm-fact', '').trim() || 'ok'}:${f.querySelector('.dm-fact-label').textContent}=${f.querySelector('.dm-fact-value').textContent}`),
  ].join('|')));
  assert(JSON.stringify(wans) === JSON.stringify([
    'dm-wan poor active|rj45:9|WANPorta 9 · Provider Esempio|Scarsa|La console dà la connessione scarsa.|warn:Disponibile=97,4% nelle ultime 24 ore · 3 cadute|warn:Latenza=148 ms di media|warn:Controllo=1.1.1.1 · 91,2% · 210 ms · risponde male|ok:Controllo=ping.example.local · 99,9% · 31 ms|warn:Ultime 24 ore=6 perdite di pacchetti, 4 latenze alte, 1 interruzione',
    'dm-wan down|cage:2|WAN 2SFP 2|Di scorta, giù|',
  ]), JSON.stringify(wans));

  // la porta della linea: gialla sul pannello e fra i problemi delle porte, col motivo
  const jack = await page.$eval('[data-id="nudm"] .dm-jack[data-kind="rj45"][data-port="9"]', (el) => el.getAttribute('class'));
  assert(jack.includes('issue-warn'), jack);
  await openTab('ports');
  const rows = await page.$$eval('.dm-inspector .dm-port-issue[data-port]', (els) => els.map((el) => `${el.className.replace('dm-port-issue ', '')}|${el.dataset.port}|${[...el.querySelectorAll('.dm-issue-line')].map((line) => line.textContent).join(' / ')}`));
  assert(JSON.stringify(rows) === JSON.stringify([
    'warn|rj45:9|connessione a Internet scarsa: disponibile al 97,4% nelle ultime 24 ore, latenza media 148 ms',
    'warn|cage:2|linea Internet di scorta senza collegamento',
  ]), JSON.stringify(rows));

  // la linea torna buona: tutto verde, niente avvisi, niente pallini
  await page.evaluate((r) => dm.snmp('10.20.0.1', r), udmReport([{ ...poorWan, availability: 100, latency: 12, drops: 0, status: 'ok', alerting: [], checks: [], packetLoss: 0, highLatency: 0, outages: 0 }]));
  await frame();
  assert(await tabsNow() === 'Generale Porte* Lettura Avvisi', await tabsNow());
  await openTab('read');
  const calm = await page.$eval('.dm-inspector .dm-wan-sect', (el) => `${el.querySelector('.dm-sect-aside').className}: ${el.querySelector('.dm-sect-aside').textContent} | ${el.querySelector('.dm-wan').className} ${el.querySelector('.dm-wan-state').textContent}`);
  assert(calm === 'dm-sect-aside green: tutto bene | dm-wan good active Buona', calm);

  // e cade: rossa, con «Internet giù» negli avvisi e nella diagnostica copiata
  await page.evaluate((r) => dm.snmp('10.20.0.1', r), udmReport([{ ...poorWan, up: false, down: 1500, availability: null, latency: null, status: 'error', alerting: [], checks: [] }, backupWan]));
  await frame();
  assert((await tabsNow()).includes('Avvisi[count red 2]'), await tabsNow());
  const down = await page.$eval('.dm-inspector .dm-wan[data-what="wan:0"]', (el) => `${el.className}|${el.querySelector('.dm-wan-state').textContent}|${el.querySelector('.dm-wan-told').textContent}|${el.querySelector('.dm-fact').textContent}`);
  assert(down === 'dm-wan down active|Giù|La console dice che Internet non va.|Giù da25 minuti', down);
  await page.click('.dm-inspector [data-tool="diagnostics"]');
  await page.waitForFunction(() => window.copied.length === 1);
  const copied = await page.evaluate(() => window.copied[0]);
  for (const said of ['[!!] Internet giù: la WAN (porta 9) non ha collegamento', '[!] Linea di scorta giù: la WAN 2 (SFP 2) non ha collegamento', 'Internet', 'WAN (porta 9), in uso: Giù · Provider Esempio', 'WAN 2 (SFP 2): Di scorta, giù']) {
    assert(copied.includes(said), `manca «${said}»: ${copied}`);
  }
});

await check('UNAS: i dischi dall\'API di UniFi Drive, il consiglio della lettura e una riga per disco', async () => {
  await loadCasa();
  await page.evaluate((r) => dm.snmp('10.20.0.20', r), { ...unasReport, disks: [], volumes: [], hint: 'I dischi di un UNAS li dice solo l\'UNAS: crea una chiave sull\'UNAS.' });
  await frame();
  await clickNode('nunas');
  await openTab('read');
  assert(await page.isVisible('.dm-inspector .dm-read-hint') && (await page.textContent('.dm-inspector .dm-read-hint')).includes('crea una chiave sull\'UNAS'), 'il consiglio della lettura');
  // con la chiave dell'UNAS: i dischi, il consiglio sparisce
  await page.evaluate((r) => dm.snmp('10.20.0.20', r), unasReport);
  await frame();
  assert(!(await page.isVisible('.dm-inspector .dm-read-hint')), 'il consiglio resta');
  assert((await page.textContent('.dm-inspector .dm-snmp-detail')).includes('2 dischi'), await page.textContent('.dm-inspector .dm-snmp-detail'));
  await openTab('hardware');
  const rows = await page.$$eval('.dm-inspector .dm-disk-states .dm-port-issue', (els) => els.map((el) => `${el.className.replace('dm-port-issue ', '')}|${el.dataset.slot}|${[...el.querySelectorAll('.dm-issue-line')].map((line) => line.textContent).join(' / ')}`));
  // «da controllare» (lo stato del NAS) non si ripete quando c'e' il motivo
  assert(JSON.stringify(rows) === JSON.stringify(['warn|2|salute SMART da controllare / 8 settori danneggiati']), JSON.stringify(rows));
  const volume = await page.$eval('.dm-inspector .dm-volume', (el) => `${el.classList.contains('busy')}|${el.textContent}`);
  assert(volume.startsWith('true|') && volume.includes('Ricostruzione in corso'), volume);
});

await check('accessi dalla scheda: modifica, nuovo, gestisci; la rinomina segue su tutte le mappe e si rilegge', async () => {
  await loadCasa();
  await clickNode('nudm');
  await openTab('read');
  const menu = async () => {
    await page.click('.dm-inspector .dm-access-tools');
    await page.waitForSelector('.dm-menu');
    return page.$$eval('.dm-menu .dm-menu-row, .dm-menu .dm-menu-sep', (els) => els.map((el) => (el.classList.contains('dm-menu-sep') ? '—' : el.querySelector('.dm-menu-label')?.textContent ?? el.textContent.trim())).join(' | '));
  };
  assert(await menu() === 'Modifica «Console UniFi»… | Nuovo accesso API UniFi… | — | Gestisci accessi…', await menu());
  await messages();
  await page.click('.dm-menu .dm-menu-row:has-text("Modifica «Console UniFi»…")');
  assert(JSON.stringify(await nextMessages()) === '[{"t":"access-edit","node":"nudm","name":"Console UniFi"}]', 'Modifica non chiede all app');
  await menu();
  await page.click('.dm-menu .dm-menu-row:has-text("Nuovo accesso API UniFi…")');
  const fresh = (await nextMessages()).filter((x) => x.t === 'access-new');
  assert(JSON.stringify(fresh) === '[{"t":"access-new","node":"nudm","kind":"unifi","version":"","host":"10.20.0.1","name":""}]', JSON.stringify(fresh));
  await menu();
  await page.click('.dm-menu .dm-menu-row:has-text("Gestisci accessi…")');
  assert(JSON.stringify(await nextMessages()) === '[{"t":"access-manage"}]', 'Gestisci non chiede all app');
  // in sola vista l'ingranaggio non c'e'
  await page.click('.dm-edit-toggle');
  await clickNode('nudm');
  await openTab('read');
  assert(!(await page.isVisible('.dm-inspector .dm-access-tools')), 'l ingranaggio in sola vista');

  // la rinomina dalle Impostazioni, anche in sola vista: tutte le mappe, e si rilegge col nome nuovo
  await messages();
  await page.evaluate((a) => dm.access(a), [{ ...accesses38[0], name: 'Console di casa' }, accesses38[1]]);
  const count = await page.evaluate(() => dm.accessRenamed('Console UniFi', 'Console di casa'));
  assert(count === 3, `rinominati ${count}`);
  const doc = JSON.parse(await page.evaluate(() => dm.doc()));
  const names = doc.maps.flatMap((m) => m.nodes.map((n) => `${n.id}=${n.access ?? ''}`)).join(' ');
  assert(names === 'ninet38= nudm=Console di casa nunas=Console di casa npc38= nsw38=Console di casa nap38=@v2c', names);
  const asked = (await messages()).filter((x) => x.t === 'snmp').map((x) => `${x.host}:${x.access}`).sort().join(' ');
  assert(asked === '10.20.0.1:Console di casa 10.20.0.20:Console di casa', asked);
  assert((await page.textContent('.dm-statusline')).includes('i 3 apparati che usavano l\'accesso lo seguono'), await page.textContent('.dm-statusline'));
  // gli accessi gia' pronti e i nomi uguali non si toccano
  assert(await page.evaluate(() => [dm.accessRenamed('@v2c', 'altro'), dm.accessRenamed('Console di casa', 'Console di casa'), dm.accessRenamed('', 'x'), dm.accessRenamed('Nessuno', 'Altro')].every((n) => n === 0)), 'rinomine che non dovevano cambiare niente');
  // in modifica, un Annulla rimette il nome vecchio su questa mappa
  await page.click('.dm-edit-toggle');
  await page.evaluate(() => document.activeElement?.blur());
  await page.keyboard.press(`${mod}+z`);
  const undone = (await map()).nodes.map((n) => n.access ?? '').join(',');
  assert(undone === ',Console UniFi,Console UniFi,', undone);
});

await check('scoperta: il router appena inserito racconta da solo quello che sa; «Scoperta» nella Lettura', async () => {
  const mac38 = (n) => `00:11:22:bb:00:${n.toString(16).padStart(2, '0')}`;
  // la console: la linea scarsa e quella di scorta, uno switch e un access point, i client (due
  // col nome dalla console, uno gia' sulla mappa), due reti
  const knows = {
    ...udmReport([poorWan, backupWan]),
    neighbors: [
      { ifIndex: 2, port: 'Port 2', protocol: 'api', name: 'USW-Lite-8', mac: mac38(0x20), address: '10.20.0.2', remotePort: 'Port 1', capabilities: ['bridge'], vendor: 'Ubiquiti', model: 'USW-Lite-8-PoE' },
      { ifIndex: 3, port: 'Port 3', protocol: 'api', name: 'U7-Pro', mac: mac38(0x30), address: '10.20.0.3', remotePort: 'eth0', capabilities: ['ap', 'bridge'], vendor: 'Ubiquiti', model: 'U7-Pro' },
    ],
    macs: { 2: [mac38(0x20), mac38(0x40), mac38(0x41), mac38(0x42)], 3: [mac38(0x30), mac38(0x50)] },
    arp: { '10.20.0.2': mac38(0x20), '10.20.0.3': mac38(0x30), '10.20.0.40': mac38(0x40), '10.20.0.41': mac38(0x41), '10.20.0.50': mac38(0x50) },
    names: { [mac38(0x40)]: 'iPhone di casa', [mac38(0x41)]: 'TV Sala' },
    vlans: [{ id: 1, name: 'default' }, { id: 30, name: 'IoT' }],
  };
  await page.evaluate(() => dm.clear());
  await reset({ v: 1, current: 'mdisc38', maps: [{ id: 'mdisc38', name: 'Casa', nodes: [
    { id: 'nold38', kind: 'router', name: 'Router vecchio', host: '10.22.0.1', snmp: true, x: -340, y: -80 },
    { id: 'npc39', kind: 'pc', name: 'PC Studio', host: '10.20.0.50', x: -340, y: 140 },
  ], links: [], zones: [], view: { x: 560, y: 380, k: 0.8 } }] });
  // un router che c'era gia' quando la nota si e' aperta: la sua lettura non fa partire niente
  await messages();
  await page.evaluate((r) => dm.snmp('10.22.0.1', r), { ...knows, address: '10.22.0.1', name: 'Router vecchio' });
  await frame();
  assert(!(await messages()).some((x) => x.t === 'snmp-explore'), 'la lettura di un router che c era gia fa partire l esplorazione');

  // un router nuovo dalla libreria: l'indirizzo, la lettura accesa, e alla prima risposta buona parte da solo
  await page.click('.dm-kinds .dm-kind-tile:has-text("Router")');
  await page.waitForTimeout(400);
  const fresh = (await map()).nodes.find((n) => !['nold38', 'npc39'].includes(n.id));
  assert(fresh?.kind === 'router', JSON.stringify((await map()).nodes));
  await clickNode(fresh.id);
  await page.fill('.dm-inspector [data-field="host"]', '10.20.0.1');
  await page.keyboard.press('Enter');
  if (!(await map()).nodes.find((n) => n.id === fresh.id).snmp) await page.click('.dm-inspector button[aria-label="Lettura ogni 10 minuti"]');
  assert((await map()).nodes.find((n) => n.id === fresh.id).snmp === true, 'la lettura non si e accesa');
  assert((await messages()).some((x) => x.t === 'snmp' && x.host === '10.20.0.1'), 'la lettura non e chiesta');
  await page.evaluate((r) => dm.snmp('10.20.0.1', r), knows);
  await frame();
  const started = (await messages()).filter((x) => x.t === 'snmp-explore').map((x) => x.host);
  assert(JSON.stringify(started) === '["10.20.0.1"]', JSON.stringify(started));
  const said = await page.textContent('.dm-statusline');
  assert(said.includes('Router risponde: DuckNote raccoglie tutto quello che sa (apparati, client, reti)'), said);
  // una seconda lettura mentre esplora non ne fa partire un'altra
  await page.evaluate((r) => dm.snmp('10.20.0.1', r), knows);
  assert(!(await messages()).some((x) => x.t === 'snmp-explore'), 'una seconda esplorazione');

  // nella Lettura, «Scoperta»: quello che sa gia' dalla sua lettura, mentre l'esplorazione gira
  await openTab('read');
  const knowNow = () => page.$$eval('.dm-inspector .dm-know-row', (els) => els.map((el) => `${el.dataset.know}|${el.querySelector('.dm-know-title').firstChild.textContent}|${el.querySelector('.dm-know-count').textContent}|${el.querySelector('.dm-know-detail').textContent}`));
  const fromRead = [
    'devices|Apparati di rete|2|USW-Lite-8, U7-Pro · nessuno sulla mappa',
    'clients|Client|4|2 con il nome · 1 sulla mappa',
    'vlans|Reti (VLAN)|2|1 default, 30 IoT',
  ];
  assert(JSON.stringify(await knowNow()) === JSON.stringify(fromRead), JSON.stringify(await knowNow()));
  const aside = () => page.textContent('.dm-inspector .dm-know-sect .dm-sect-aside').then((t) => t.trim());
  assert(await aside() === 'dalla lettura', await aside());
  // la Scoperta non ha pulsanti: si esplora da «Esplora la rete», che intanto lavora
  assert(!(await page.$('.dm-inspector .dm-know-sect button')), 'un pulsante nella Scoperta');
  assert((await page.textContent(exploreButton)).trim() === 'Esplorazione…' && await page.isDisabled(exploreButton), `${await page.textContent(exploreButton)}`);

  // finita: il riepilogo si apre da solo, con tutto quello che sa (anche le linee Internet) prima di cosa manca
  await page.evaluate(() => dm.snmpExplore({ state: 'done', seed: '10.20.0.1', address: '10.20.0.1', read: ['10.20.0.1'], silent: 0, cut: false }));
  await page.waitForSelector('.dm-explore-pop');
  assert((await page.textContent('.dm-explore-pop .dm-notice-title')).trim() === 'Quello che sa Router', await page.textContent('.dm-explore-pop .dm-notice-title'));
  const popRows = await page.$$eval('.dm-explore-pop .dm-know-row', (els) => els.map((el) => `${el.dataset.know}|${el.querySelector('.dm-know-count').textContent}|${el.querySelector('.dm-know-detail').textContent}`));
  assert(JSON.stringify(popRows) === JSON.stringify([
    'devices|2|USW-Lite-8, U7-Pro · nessuno sulla mappa',
    'clients|4|2 con il nome · 1 sulla mappa',
    'vlans|2|1 default, 30 IoT',
    'wans|2|WAN scarsa, WAN 2 di scorta, giù',
  ]), JSON.stringify(popRows));
  assert((await page.textContent('.dm-explore-pop .dm-explore-head')).trim() === 'Da aggiungere alla mappa', 'manca il titolo di cosa aggiungere');
  assert((await page.$$('.dm-explore-pop .dm-explore-row')).length > 0, 'niente da aggiungere');
  await page.click('.dm-explore-pop .dm-pop-buttons .dm-button:has-text("Annulla")');
  assert(!(await page.isVisible('.dm-explore-pop')), 'Annulla non chiude');

  // dopo: la sezione dice che viene dall'esplorazione; «Rivedi» la riapre senza rifarla, e
  // «Esplora la rete» si puo' ripremere (si rifa' da capo)
  await openTab('read');
  assert(await aside() === 'dall\'esplorazione', await aside());
  assert(JSON.stringify(await knowNow()) === JSON.stringify(fromRead), JSON.stringify(await knowNow()));
  assert((await page.textContent(exploreButton)).trim() === 'Esplora la rete' && !(await page.isDisabled(exploreButton)), `${await page.textContent(exploreButton)}`);
  await page.click('.dm-inspector .dm-snmp-explore button:has-text("Rivedi")');
  await page.waitForSelector('.dm-explore-pop');
  await page.click('.dm-explore-pop .dm-pop-buttons .dm-button:has-text("Annulla")');
  // una volta sola: le letture che seguono non la rifanno partire
  await messages();
  await page.evaluate((r) => dm.snmp('10.20.0.1', r), knows);
  assert(!(await messages()).some((x) => x.t === 'snmp-explore'), 'riparte a ogni lettura');
  assert(!(await page.isVisible('.dm-explore-pop')), 'il riepilogo si riapre a ogni lettura');

  // in sola vista la sezione resta, il pulsante no
  await page.click('.dm-edit-toggle');
  await clickNode(fresh.id);
  await openTab('read');
  assert(await page.isVisible('.dm-inspector .dm-know-sect'), 'la scoperta sparisce in sola vista');
  assert(!(await page.isVisible(exploreButton)), 'esplorare in sola vista');
  await page.click('.dm-edit-toggle');
});

await check('«Leggi l\'apparato»: la scheda prende quello che dice l\'apparato secondo il tipo (porte, alloggiamenti, modello), in un passo di Annulla', async () => {
  await page.evaluate(() => dm.clear());
  await reset({ v: 1, current: 'mfill39', maps: [{ id: 'mfill39', name: 'Ufficio', nodes: [
    { id: 'nnas39', kind: 'nas', name: 'NAS', host: '10.39.0.20', snmp: true, x: 0, y: 0 },
  ], links: [], zones: [], view: { x: 420, y: 300, k: 0.8 } }] });
  const nas = {
    ok: true, address: '10.39.0.20', name: 'archivio', version: 'v2c', window: 0, vendor: 'Synology', model: 'DS923+', kind: 'nas',
    serial: '2280ABC000001', firmware: 'DSM 7.2.2',
    interfaces: [
      { index: 1, name: 'lo', descr: 'lo', type: 24, speed: 10, up: true },
      { index: 2, name: 'eth0', descr: 'eth0', type: 6, speed: 1000, up: true, mac: '00:11:22:cc:39:01' },
      { index: 3, name: 'eth1', descr: 'eth1', type: 6, speed: 1000, up: false, mac: '00:11:22:cc:39:02' },
      { index: 4, name: 'docker0', descr: 'docker0', type: 6, speed: 0, up: true },
    ],
    neighbors: [], macs: {}, arp: {},
    disks: [{ slot: 1, name: 'Disk 1', model: 'WD Red Plus', state: 'ok', kind: 'hdd', bytes: 4e12, celsius: 35, detail: 'Normal' }],
    volumes: [], bays: 4,
  };
  const node = async () => (await map()).nodes.find((n) => n.id === 'nnas39');
  const card = async () => {
    const n = await node();
    return JSON.stringify([n.name, n.model ?? '', n.serial ?? '', n.firmware ?? '', n.ports ?? 0, n.sfp ?? 0, n.bays ?? 0]);
  };
  const empty = JSON.stringify(['NAS', '', '', '', 0, 0, 0]);
  const full = JSON.stringify(['archivio', 'Synology DS923+', '2280ABC000001', 'DSM 7.2.2', 2, 0, 4]);
  const said = () => page.textContent('.dm-statusline');
  const answer = (r = nas) => page.evaluate((x) => dm.snmp('10.39.0.20', x), r);
  const press = async () => {
    await page.click(readButton);
    assert((await messages()).some((x) => x.t === 'snmp' && x.host === '10.39.0.20'), 'la lettura non e chiesta');
  };

  // la lettura chiesta all'apertura: le proposte si vedono, la scheda resta com'e'
  for (let i = 0; i < 30 && !(await messages()).some((x) => x.t === 'snmp'); i++) await page.waitForTimeout(100);
  await answer();
  await frame();
  assert(await card() === empty, await card());
  await clickNode('nnas39');
  const title = await page.getAttribute(readButton, 'title');
  assert(title === 'Legge adesso l\'apparato via SNMP e completa la scheda con quello che dice: alloggiamenti dei dischi, porte, modello, firmware e seriale', title);

  // premuto: la lettura parte e il pulsante aspetta; tornata, la scheda e' completa
  await press();
  assert((await page.textContent(readButton)).trim() === 'Lettura in corso…' && await page.isDisabled(readButton), await page.textContent(readButton));
  await answer();
  await frame();
  assert(await card() === full, await card());
  assert((await said()).includes('«NAS» letto, scheda completata: 2 porte, 4 alloggiamenti per i dischi, modello, nome, seriale e firmware. Si annulla con Annulla'), await said());
  assert(await page.$$eval('[data-id="nnas39"] .dm-bay', (els) => els.length) === 4, 'gli alloggiamenti non si vedono');
  assert((await page.textContent(readButton)).trim() === 'Leggi l\'apparato' && !(await page.isDisabled(readButton)), await page.textContent(readButton));

  // un passo di Annulla toglie tutto
  await page.evaluate(() => document.activeElement?.blur());
  await page.keyboard.press(`${mod}+z`);
  assert(await card() === empty, await card());

  // ripremuto: di nuovo tutto; ancora: niente da aggiungere
  await clickNode('nnas39');
  await press();
  await answer();
  assert(await card() === full, await card());
  await press();
  await answer();
  assert((await said()).includes('«archivio» letto: la scheda ha già tutto quello che dice'), await said());
  assert(await card() === full, await card());

  // un campo svuotato a mano torna alla lettura dopo, da solo
  await page.fill('.dm-inspector [data-field="model"]', '');
  await page.keyboard.press('Tab');
  assert(!(await node()).model, JSON.stringify(await node()));
  await press();
  await answer();
  assert(await card() === full, await card());
  assert((await said()).includes('«archivio» letto, scheda completata: modello. Si annulla con Annulla'), await said());

  // una lettura andata male non tocca la scheda, e lo dice
  await press();
  await answer({ ok: false, error: 'Nessuna risposta SNMP: controlla la community.' });
  assert((await said()).includes('«archivio» non si è fatto leggere: la scheda resta com\'era'), await said());
  assert(await card() === full, await card());

  // in sola vista «Leggi ora» legge e basta
  await answer();
  await page.fill('.dm-inspector [data-field="model"]', '');
  await page.keyboard.press('Tab');
  await page.evaluate(() => dm.mode('view'));
  await clickNode('nnas39');
  assert((await page.textContent(readButton)).trim() === 'Leggi ora', await page.textContent(readButton));
  await press();
  await answer();
  assert(!(await node()).model, `in sola vista la scheda cambia: ${JSON.stringify(await node())}`);
  await page.evaluate(() => dm.mode('edit'));
});

await check('«Esplora la rete» ripremuto: propone solo quello che manca (anche quello cancellato), mai un doppione', async () => {
  await page.evaluate(() => dm.clear());
  await reset({ v: 1, current: 'mdup39', maps: [{ id: 'mdup39', name: 'Piano', nodes: [
    { id: 'ngw39', kind: 'router', name: 'gw', host: '10.41.0.1', snmp: true, x: 0, y: 0 },
  ], links: [], zones: [], view: { x: 420, y: 200, k: 0.6 } }] });
  const mac = (n) => `00:11:22:dd:00:${n.toString(16).padStart(2, '0')}`;
  const gw = {
    ok: true, address: '10.41.0.1', name: 'gw', version: 'v2c', window: 0, vendor: 'MikroTik', model: 'hEX', kind: 'router', capabilities: ['router'],
    interfaces: Array.from({ length: 5 }, (_, i) => ({ index: i + 1, name: `ether${i + 1}`, descr: `ether${i + 1}`, type: 6, speed: 1000, up: i < 3, mac: mac(0x11 + i) })),
    neighbors: [{ ifIndex: 2, port: 'ether2', protocol: 'lldp', name: 'sw-piano', mac: mac(0x20), address: '10.41.0.2', remotePort: 'Port 1', capabilities: ['bridge'] }],
    macs: { 2: [mac(0x20), mac(0x30), mac(0x31)], 3: [mac(0x40)] },
    arp: { '10.41.0.2': mac(0x20), '10.41.0.30': mac(0x30), '10.41.0.31': mac(0x31), '10.41.0.40': mac(0x40) },
  };
  const sw = {
    ok: true, address: '10.41.0.2', name: 'sw-piano', version: 'v2c', window: 0, vendor: 'Netgear', model: 'GS308T', kind: 'switch', capabilities: ['bridge'],
    interfaces: Array.from({ length: 8 }, (_, i) => ({ index: i + 1, name: `Port ${i + 1}`, descr: `Port ${i + 1}`, type: 6, speed: 1000, up: [1, 3, 4].includes(i + 1), mac: mac(0x20) })),
    neighbors: [{ ifIndex: 1, port: 'Port 1', protocol: 'lldp', name: 'gw', mac: mac(0x12), address: '10.41.0.1', remotePort: 'ether2', capabilities: ['router'] }],
    macs: { 1: [mac(0x12)], 3: [mac(0x30)], 4: [mac(0x31)] },
  };
  const vendors = { [mac(0x30)]: 'Brother Industries, Ltd.', [mac(0x31)]: 'Dell Inc.', [mac(0x40)]: 'Super Micro Computer, Inc.' };
  const step = (report, done, waiting) => page.evaluate(([r, s]) => {
    dm.snmp(r.address, r);
    dm.snmpExplore(s);
  }, [report, { state: 'running', seed: '10.41.0.1', address: report.address, first: report.address === '10.41.0.1', done, waiting, silent: 0, name: report.name, vendors }]);
  const explore = async () => {
    await clickNode('ngw39');
    await exploreHere();
    await step(gw, 1, 1);
    await step(sw, 2, 0);
    await page.evaluate(() => dm.snmpExplore({ state: 'done', seed: '10.41.0.1', address: '10.41.0.1', read: ['10.41.0.1', '10.41.0.2'], silent: 0, cut: false }));
    await page.waitForSelector('.dm-explore-pop');
    return page.$$eval('.dm-explore-pop .dm-explore-row', (els) => els.map((el) => `${el.querySelector('.dm-explore-title').textContent} | ${el.querySelector('.dm-explore-detail').textContent}`));
  };
  const go = '.dm-explore-pop .dm-pop-buttons .dm-button.primary';
  const close = '.dm-explore-pop .dm-pop-buttons .dm-button:has-text("Chiudi")';
  const nothing = 'La mappa ha già tutto: niente da aggiungere.';
  const popSaid = () => page.textContent('.dm-explore-pop .dm-notice-said').then((t) => t.trim());
  const census = async () => {
    const m = await map();
    const hosts = m.nodes.map((n) => n.host).filter(Boolean).sort();
    return `${m.nodes.length} apparati, ${m.links.length} cavi: ${hosts.join(' ')}`;
  };
  const everything = '5 apparati, 4 cavi: 10.41.0.1 10.41.0.2 10.41.0.30 10.41.0.31 10.41.0.40';

  // la prima volta: lo switch, il cavo, gli host sulle porte
  const first = await explore();
  assert(JSON.stringify(first) === JSON.stringify([
    'Apparati di rete1 | sw-piano (10.41.0.2)',
    'Cavi fra gli apparati1 | gw ether2 ↔ sw-piano Port 1',
    'Host sulle porte3 | Super Micro Computer (10.41.0.40) · Brother Industries (10.41.0.30) · Dell (10.41.0.31)',
    'Schede e cavi già sulla mappa1 | gw',
  ]), JSON.stringify(first));
  await page.click(go);
  assert(await census() === everything, await census());

  // ripremuto: niente da aggiungere
  assert(JSON.stringify(await explore()) === '[]', 'si ripropone quello che c e gia');
  assert(await popSaid() === nothing, await popSaid());
  await page.click(close);

  // cancellati lo switch (coi suoi cavi) e il server: tornano solo loro e i cavi che mancano
  const m = await map();
  for (const host of ['10.41.0.2', '10.41.0.40']) {
    await clickNode(m.nodes.find((n) => n.host === host).id);
    await page.keyboard.press('Delete');
  }
  assert(await census() === '3 apparati, 0 cavi: 10.41.0.1 10.41.0.30 10.41.0.31', await census());
  const third = await explore();
  assert(JSON.stringify(third) === JSON.stringify([
    'Apparati di rete1 | sw-piano (10.41.0.2)',
    'Cavi fra gli apparati3 | gw ether2 ↔ sw-piano Port 1 · sw-piano Port 3 ↔ Brother Industries · sw-piano Port 4 ↔ Dell',
    'Host sulle porte1 | Super Micro Computer (10.41.0.40)',
  ]), JSON.stringify(third));
  await page.click(go);
  assert(await census() === everything, await census());

  // uno switch doppio (lo stesso indirizzo due volte sulla mappa): c'e', non se ne propone un terzo
  const now = await map();
  const twin = now.nodes.find((n) => n.host === '10.41.0.2');
  await reset({ v: 1, current: 'mdup39', maps: [{ ...now, nodes: [...now.nodes, { ...twin, id: 'ntwin39', x: twin.x + 480, y: twin.y + 240 }] }] });
  assert(JSON.stringify(await explore()) === '[]', 'un doppione fa proporre un altro apparato');
  assert(await popSaid() === nothing, await popSaid());
  await page.click(close);
  assert(await census() === '6 apparati, 4 cavi: 10.41.0.1 10.41.0.2 10.41.0.2 10.41.0.30 10.41.0.31 10.41.0.40', await census());
});

await check('Porte Gigabit ferme a 100 Mbit/s: segnalate, con la seconda spia arancione che lampeggia (cavo, altro capo, velocità fissata)', async () => {
  // lo switch dice quanto regge ogni porta (maxSpeed), quanto offre l'altro capo (peerMax) e la
  // velocita' fissata da chi lo gestisce (limit)
  await page.evaluate(() => dm.clear());
  await reset({ v: 1, current: 'mslow', maps: [{ id: 'mslow', name: 'Lente', nodes: [
    { id: 'nsw39', kind: 'switch', name: 'Switch', host: '10.39.1.2', snmp: true, ports: 11, sfp: 1, x: 0, y: 0 },
    { id: 'npc39', kind: 'pc', name: 'PC', x: -540, y: 260 },
    { id: 'nsrv39', kind: 'server', name: 'Server', x: -420, y: 260 },
    { id: 'ntel39', kind: 'phone', name: 'Telefono', x: -300, y: 260 },
    { id: 'nprn39', kind: 'printer', name: 'Stampante', x: -180, y: 260 },
    { id: 'nnas39b', kind: 'nas', name: 'NAS', x: -60, y: 260 },
    { id: 'nap39', kind: 'ap', name: 'AP', x: 60, y: 260 },
    { id: 'npc39b', kind: 'pc', name: 'PC 2', x: 180, y: 260 },
    { id: 'nsw39b', kind: 'switch', name: 'Switch 2', x: 300, y: 260 },
    { id: 'nsrv39b', kind: 'server', name: 'Server 2', x: 420, y: 260 },
  ], links: [
    { id: 'l391', a: 'nsw39', b: 'npc39', kind: 'eth', pa: 'Gi1/0/1' },
    { id: 'l392', a: 'nsw39', b: 'nsrv39', kind: 'eth', pa: 'Gi1/0/2' },
    { id: 'l393', a: 'nsw39', b: 'ntel39', kind: 'eth', pa: 'Gi1/0/3' },
    { id: 'l394', a: 'nsw39', b: 'nprn39', kind: 'eth', pa: 'Gi1/0/4' },
    { id: 'l395', a: 'nsw39', b: 'nnas39b', kind: 'eth', pa: 'Gi1/0/5' },
    { id: 'l397', a: 'nsw39', b: 'nap39', kind: 'eth', pa: 'Gi1/0/7' },
    { id: 'l398', a: 'nsw39', b: 'npc39b', kind: 'eth', pa: 'Gi1/0/8' },
    { id: 'l399', a: 'nsw39', b: 'nsw39b', kind: 'eth', pa: 'Gi1/0/9', speed: '1G' },
    { id: 'l3910', a: 'nsw39', b: 'nsrv39b', kind: 'eth', pa: 'Gi1/0/10' },
  ], zones: [], view: { x: 620, y: 220, k: 0.7 } }] });
  for (let i = 0; i < 30 && !(await messages()).some((x) => x.t === 'snmp'); i++) await page.waitForTimeout(100);
  const gi = (n, extra = {}) => ({ index: n, name: `Gi1/0/${n}`, descr: `GigabitEthernet1/0/${n}`, type: 6, speed: 100, maxSpeed: 1000, up: true, status: 1, admin: 1, since: 86400, duplex: 'full', inErrors: 0, outErrors: 0, newInErrors: 0, newOutErrors: 0, ...extra });
  await page.evaluate((r) => dm.snmp('10.39.1.2', r), {
    ok: true, address: '10.39.1.2', name: 'SW-LENTE', version: 'v2c', window: 120, errorWindow: 120,
    vendor: 'Cisco', model: 'C9200L-24T-4G', kind: 'switch', capabilities: ['bridge'], portsFrom: 'interfaces',
    ports: [
      ...[1, 2, 3, 4, 5, 6, 7, 8, 9, 10].map((n) => ({ index: n, kind: 'rj45', number: n, label: `Gi1/0/${n}` })),
      { index: 11, kind: 'rj45', number: 11, label: 'Tw1/0/11' },
      { index: 12, kind: 'sfp', number: 1, label: 'Gi1/1/1' },
    ],
    interfaces: [
      gi(1, { peerMax: 1000 }), // anche il PC regge 1 Gbit/s: il cavo
      gi(2, { peerMax: 100 }), // il server si presenta a 100: la sua scheda di rete
      gi(3, { peerMax: 100 }), // il telefono non va oltre: da sapere
      gi(4), // la stampante: normale
      gi(5), // il NAS, senza sapere cosa offre: il cavo
      gi(6), // nessun cavo sulla mappa: il cavo
      gi(7, { limit: 100 }), // fissata da chi gestisce lo switch: da sapere
      gi(8, { speed: 1000, peerMax: 1000 }), // a posto
      gi(9), // il cavo della mappa dice 1G
      gi(10, { speed: 10 }), // 10 Mbit/s
      { ...gi(11, { maxSpeed: 2500 }), name: 'Tw1/0/11', descr: 'TwoGigabitEthernet1/0/11' }, // multi-gigabit in rame: non e' una gabbia
      { ...gi(12), name: 'Gi1/1/1', descr: 'GigabitEthernet1/1/1' }, // un modulo da 100 nella gabbia: normale
    ],
  });
  await frame();

  // le prese: la seconda spia arancione (e lampeggiante) sulle porte da guardare, spenta sulle altre
  const jacks = await page.$$eval('[data-id="nsw39"] .dm-jack', (els) => els.map((el) => {
    const led = el.querySelector('.dm-jack-alert');
    return `${el.dataset.kind}:${el.dataset.port} ${[...el.classList].filter((c) => c.startsWith('issue-')).join(' ') || '-'} ${led.getAttribute('class').replace('dm-jack-alert', '').trim() || '-'} ${led.getAttribute('fill')}`;
  }));
  const warn = (port) => `rj45:${port} issue-warn warn var(--vt-port-warn)`;
  const calm = (port, kind = 'rj45') => `${kind}:${port} - - var(--vt-port-off)`;
  assert(JSON.stringify(jacks) === JSON.stringify([warn(1), warn(2), calm(3), calm(4), warn(5), warn(6), calm(7), calm(8), warn(9), warn(10), warn(11), calm(1, 'cage')]), JSON.stringify(jacks, null, 1));

  // arancione davvero, nei due temi, e lampeggia (non con «riduci il movimento»)
  const led = '[data-id="nsw39"] .dm-jack[data-kind="rj45"][data-port="1"] .dm-jack-alert';
  const look = () => page.$eval(led, (el) => `${getComputedStyle(el).fill} ${getComputedStyle(el).animationName}`);
  assert(await look() === 'rgb(249, 115, 22) none', `con riduci il movimento: ${await look()}`);
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  assert(await look() === 'rgb(249, 115, 22) dm-jack-blink', await look());
  const quiet = await page.$eval('[data-id="nsw39"] .dm-jack[data-kind="rj45"][data-port="3"] .dm-jack-alert', (el) => getComputedStyle(el).animationName);
  assert(quiet === 'none', `la porta da sapere lampeggia: ${quiet}`);
  await page.evaluate(() => { document.documentElement.dataset.theme = 'dark'; });
  assert(await look() === 'rgb(251, 146, 60) dm-jack-blink', `tema scuro: ${await look()}`);
  await page.evaluate(() => { delete document.documentElement.dataset.theme; });
  await page.emulateMedia({ reducedMotion: 'reduce' });

  // il riquadro della porta: la velocita' in giallo e il perche'
  const tip = async (port) => {
    await page.mouse.move(5, 5);
    await page.hover(`[data-id="nsw39"] .dm-jack[data-kind="rj45"][data-port="${port}"]`);
    await page.waitForSelector('.dm-port-tip:not([hidden])');
    return (await page.$$eval('.dm-port-tip > span', (els) => els.map((el) => el.textContent))).join(' | ');
  };
  const one = await tip(1);
  assert(one.includes('| 100 Mbit/s · full duplex | Porta da 1 Gbit/s ferma a 100 Mbit/s, ma anche «PC» regge 1 Gbit/s: quasi sempre il cavo (una coppia interrotta) o la presa') && !one.includes('Nessun problema'), one);
  const speedClass = () => page.$$eval('.dm-port-tip .dm-tip-line > span', (els) => els.filter((el) => el.textContent.endsWith('Mbit/s')).map((el) => el.className || '-').join(' '));
  assert(await speedClass() === 'warn', `la velocita non e in giallo: ${await speedClass()}`);
  const four = await tip(4);
  assert(four.includes('| A 100 Mbit/s verso «Stampante»: normale, se non va oltre |') && four.endsWith('Nessun problema'), four);
  assert(await speedClass() === '-', `la stampante a 100 in giallo: ${await speedClass()}`);
  const ten = await tip(10);
  assert(ten.includes('| Porta da 1 Gbit/s ferma a 10 Mbit/s verso «Server 2»: un cavo rovinato, o la velocità fissata su uno dei due lati'), ten);
  await page.mouse.move(5, 5);

  // la sezione Porte: l'esito, una riga per porta (da guardare, poi da sapere)
  await clickNode('nsw39');
  const verdict = await page.$eval('.dm-inspector [data-verdict="ports"]', (el) => `${el.className}: ${el.querySelector('.dm-verdict-text').textContent}`);
  assert(verdict === 'dm-verdict warn: 7 porte con problemi', verdict);
  const issues = await page.$$eval('.dm-inspector .dm-port-issue[data-port]', (els) => els.map((el) => `${el.className.replace('dm-port-issue ', '')}|${el.dataset.port}|${[...el.querySelectorAll('.dm-issue-line')].map((line) => line.textContent).join(' / ')}`));
  assert(JSON.stringify(issues) === JSON.stringify([
    'warn|rj45:1|porta da 1 Gbit/s ferma a 100 Mbit/s, ma anche «PC» regge 1 Gbit/s: quasi sempre il cavo (una coppia interrotta) o la presa',
    'warn|rj45:2|porta da 1 Gbit/s ferma a 100 Mbit/s: «Server» si presenta solo a 100 Mbit/s, guarda la sua scheda di rete (poi il cavo)',
    'warn|rj45:5|porta da 1 Gbit/s ferma a 100 Mbit/s verso «NAS»: quasi sempre il cavo (una coppia interrotta) o la presa',
    'warn|rj45:6|porta da 1 Gbit/s ferma a 100 Mbit/s: quasi sempre il cavo (una coppia interrotta) o la presa',
    'warn|rj45:9|porta da 1 Gbit/s ferma a 100 Mbit/s, ma il cavo è da 1G',
    'warn|rj45:10|porta da 1 Gbit/s ferma a 10 Mbit/s verso «Server 2»: un cavo rovinato, o la velocità fissata su uno dei due lati',
    'warn|rj45:11|porta da 2,5 Gbit/s ferma a 100 Mbit/s: quasi sempre il cavo (una coppia interrotta) o la presa',
    'info|rj45:3|a 100 Mbit/s: «Telefono» non va oltre',
    'info|rj45:4|a 100 Mbit/s verso «Stampante»: normale, se non va oltre',
    'info|rj45:7|fissata a 100 Mbit/s da chi gestisce l\'apparato',
  ]), JSON.stringify(issues, null, 1));

  // la griglia delle porte: il puntino arancione lampeggia come la spia; la velocita' nel titolo
  const cells = await page.$$eval('.dm-inspector .dm-port-cell', (els) => els.map((el) => `${el.textContent}${[...el.classList].filter((c) => c.startsWith('issue-') || c.startsWith('blink-')).map((c) => `.${c}`).join('')}`));
  assert(JSON.stringify(cells) === JSON.stringify(['1.issue-warn.blink-warn', '2.issue-warn.blink-warn', '3', '4', '5.issue-warn.blink-warn', '6.issue-warn.blink-warn', '7', '8', '9.issue-warn.blink-warn', '10.issue-warn.blink-warn', '11.issue-warn.blink-warn', 'S1']), JSON.stringify(cells));
  const title = await page.$eval('.dm-inspector .dm-port-cell', (el) => el.title);
  assert(title.includes('100 Mbit/s (porta da 1 Gbit/s) full duplex'), title);
  await page.emulateMedia({ reducedMotion: 'no-preference' });
  const dot = await page.$eval('.dm-inspector .dm-port-cell', (el) => `${getComputedStyle(el, '::after').backgroundColor} ${getComputedStyle(el, '::after').animationName}`);
  await page.emulateMedia({ reducedMotion: 'reduce' });
  assert(dot.endsWith(' dm-jack-blink'), dot);

  // l'avviso sulla scheda: giallo, «7 porte più lente del previsto», col consiglio sul cavo
  const mark = await page.textContent('[data-id="nsw39"] .dm-node-warn title');
  assert(mark.includes('7 porte più lente del previsto') && !(await page.isVisible('[data-id="nsw39"] .dm-node-warn.red')), mark);
});

await check('collegamento automatico: l\'apparato aggiunto va da solo sulla sua porta (tabella MAC o LLDP), la velocità segue la porta finché non la si sceglie', async () => {
  const wiring = { v: 1, current: 'mwire', maps: [{ id: 'mwire', name: 'Cavi da soli', nodes: [
    { id: 'nwr', kind: 'router', name: 'Router', host: '10.5.0.1', mac: '00:11:22:aa:05:01', x: 0, y: -240 },
    { id: 'nws', kind: 'switch', name: 'Switch', host: '10.5.0.2', snmp: true, ports: 8, x: 0, y: 0 },
    { id: 'nwpc', kind: 'pc', name: 'PC', host: '10.5.0.10', mac: '00:11:22:aa:05:10', x: -300, y: 240 },
  ], links: [
    { id: 'lwr', a: 'nwr', b: 'nws', kind: 'eth', pb: 'Gi1/0/1' },
    { id: 'lwpc', a: 'nws', b: 'nwpc', kind: 'eth', pa: 'Gi1/0/3' },
  ], zones: [], view: { x: 420, y: 300, k: 0.7 } }] };
  await page.evaluate(() => dm.clear());
  await reset(wiring);
  for (let i = 0; i < 30 && !(await messages()).some((x) => x.t === 'snmp'); i++) await page.waitForTimeout(100);
  // lo switch: il router sulla 1 (con quello che sta oltre), il PC sulla 3, il NAS sulla 5,
  // l'AP (vicino LLDP) e un telefono in Wi-Fi dietro di lui sulla 7
  const reading = ({ five = 1000, macs = {} } = {}) => ({
    ok: true, address: '10.5.0.2', name: 'sw-ufficio', version: 'v2c', window: 0,
    interfaces: [1, 2, 3, 4, 5, 6, 7, 8].map((n) => ({ index: n, name: `Gi1/0/${n}`, descr: `GigabitEthernet1/0/${n}`, type: 6, speed: n === 5 ? five : 1000, up: true })),
    neighbors: [{ ifIndex: 7, port: 'Gi1/0/7', protocol: 'lldp', name: 'ap-sala', mac: '00:11:22:aa:05:20', address: '10.5.0.20', remotePort: 'eth0' }],
    macs: { 1: ['00:11:22:aa:05:01', '00:11:22:aa:05:99'], 3: ['00:11:22:aa:05:10'], 5: ['00:11:22:aa:05:30'], 7: ['00:11:22:aa:05:20', '00:11:22:aa:05:77'], ...macs },
    arp: {},
  });
  const read = (r) => page.evaluate((x) => dm.snmp('10.5.0.2', x), r);
  const nasHost = { key: '10.5.0.30', ip: '10.5.0.30', name: 'nas-ufficio', type: 'NAS', mac: '00:11:22:AA:05:30', state: 'up' };
  const apHost = { key: '10.5.0.20', ip: '10.5.0.20', name: 'ap-sala', type: 'Access point', mac: '00:11:22:aa:05:20', state: 'up' };
  await read(reading());
  await page.evaluate((list) => dm.hosts(list), [nasHost, apHost, { key: '10.5.0.40', ip: '10.5.0.40', name: 'stampante-2', type: 'Stampante', mac: '00:11:22:aa:05:40', state: 'up' }]);
  const until = async (test, what) => {
    for (let i = 0; i < 40; i++) {
      const m = await map();
      if (test(m)) return m;
      await page.waitForTimeout(50);
    }
    throw new Error(`${what}: ${JSON.stringify((await map()).links)}`);
  };
  const cableTo = (m, host) => {
    const node = m.nodes.find((n) => n.host === host);
    return node ? m.links.find((l) => l.a === node.id || l.b === node.id) ?? null : null;
  };
  const status = () => page.textContent('.dm-statusline');
  const steps = () => page.evaluate(() => dm.store.history().undo.length);

  // il NAS trascinato dalla libreria: lo switch lo vede sulla 5 (tabella MAC) e il cavo arriva da solo
  await drag(await center('.dm-host:has-text("nas-ufficio")'), { x: 820, y: 600 });
  let m = await until((x) => cableTo(x, '10.5.0.30'), 'il NAS non si è collegato');
  let nas = cableTo(m, '10.5.0.30');
  assert(nas.a === 'nws' && nas.pa === 'Gi1/0/5' && !nas.pb && nas.kind === 'eth' && nas.speed === '1G' && nas.auto === true, JSON.stringify(nas));
  assert((await status()).includes('Collegato da solo: «nas-ufficio» alla porta Gi1/0/5 di «Switch» · 1G · tabella MAC. Si annulla con Annulla'), await status());

  // l'AP: il vicino LLDP della 7, con la sua porta; il telefono dietro di lui non conta
  await drag(await center('.dm-host:has-text("ap-sala")'), { x: 980, y: 600 });
  m = await until((x) => cableTo(x, '10.5.0.20'), 'l\'AP non si è collegato');
  const ap = cableTo(m, '10.5.0.20');
  assert(ap.a === 'nws' && ap.pa === 'Gi1/0/7' && ap.pb === 'eth0' && ap.kind === 'eth' && ap.speed === '1G' && ap.auto === true, JSON.stringify(ap));
  assert((await status()).includes('Collegato da solo: «ap-sala» alla porta Gi1/0/7 di «Switch» · 1G · LLDP. Si annulla con Annulla'), await status());

  // la stampante non la vede ancora nessuno: aspetta, e il cavo arriva con la lettura che la vede (sulla 6)
  await drag(await center('.dm-host:has-text("stampante-2")'), { x: 820, y: 700 });
  await page.waitForTimeout(300);
  assert(!cableTo(await map(), '10.5.0.40'), 'la stampante collegata senza che nessuno la veda');
  const before = await steps();
  await read(reading({ macs: { 6: ['00:11:22:aa:05:40'] } }));
  m = await until((x) => cableTo(x, '10.5.0.40'), 'la stampante non si è collegata con la lettura');
  assert(cableTo(m, '10.5.0.40').pa === 'Gi1/0/6', JSON.stringify(cableTo(m, '10.5.0.40')));
  assert(await steps() === before + 1, `il cavo non è un passo di Annulla: ${before} → ${await steps()}`);
  // Annulla toglie solo il cavo: la stampante resta, e il cavo non torna con le letture dopo
  await page.keyboard.press(`${mod}+z`);
  m = await map();
  assert(!cableTo(m, '10.5.0.40') && m.nodes.some((n) => n.host === '10.5.0.40'), JSON.stringify(m.links));
  await read(reading({ macs: { 6: ['00:11:22:aa:05:40'] } }));
  await page.waitForTimeout(900);
  assert(!cableTo(await map(), '10.5.0.40'), 'il cavo annullato è tornato');

  // la velocita' segue la porta: il NAS scende a 100, senza un passo di Annulla
  const quiet = await steps();
  await read(reading({ five: 100 }));
  nas = cableTo(await map(), '10.5.0.30');
  assert(nas.speed === '100M' && nas.auto === true && await steps() === quiet, `${JSON.stringify(nas)} ${quiet} → ${await steps()}`);
  // anche mentre la mappa si guarda soltanto, e la nota si riscrive
  await page.click('.dm-edit-toggle');
  await messages();
  await read(reading({ five: 1000 }));
  // (dm.doc() prende il documento e toglie il salvataggio in sospeso: prima si guarda cosa parte)
  await page.waitForTimeout(500);
  const sent = (await messages()).filter((x) => x.t === 'changed');
  const saved = sent.length ? (typeof sent[0].doc === 'string' ? JSON.parse(sent[0].doc) : sent[0].doc).maps.find((one) => one.id === 'mwire') : null;
  assert(sent.length === 1 && cableTo(saved, '10.5.0.30').speed === '1G', `in vista la velocità non segue la porta, o non si salva: ${JSON.stringify(sent).slice(0, 300)}`);
  assert(cableTo(await map(), '10.5.0.30').speed === '1G', 'in vista la velocità non segue la porta');
  await page.click('.dm-edit-toggle');

  // scelta a mano nella scheda del cavo resta quella; la nota sotto la velocita' lo dice
  await page.evaluate((id) => dm.store.select([id]), nas.id);
  const note = '.dm-inspector .dm-frow:has(select[data-field="speed"]) .dm-fbelow';
  assert(await page.isVisible(note) && (await page.textContent(note)).includes('La dice la porta letta e si aggiorna da sola'), 'manca la nota sulla velocità che segue la porta');
  await page.selectOption('.dm-inspector select[data-field="speed"]', '2.5G');
  nas = cableTo(await map(), '10.5.0.30');
  assert(nas.speed === '2.5G' && !('auto' in nas), JSON.stringify(nas));
  assert(await page.isHidden(note), 'la nota resta su una velocità scelta a mano');
  await read(reading({ five: 100 }));
  assert(cableTo(await map(), '10.5.0.30').speed === '2.5G', 'la lettura ha cambiato una velocità scelta a mano');

  // «Aggiungi tutti»: i cavi di tutti in un passo; chi lo switch vede solo dall'uplink resta senza
  await reset(wiring);
  await read(reading());
  await page.evaluate((list) => dm.hosts(list), [nasHost, apHost, { key: '10.5.0.50', ip: '10.5.0.50', name: 'tv-sala', type: 'TV', mac: '00:11:22:aa:05:99', state: 'up' }]);
  const all = await steps();
  await page.click('.dm-library .dm-link-button:has-text("Aggiungi tutti")');
  m = await until((x) => cableTo(x, '10.5.0.30') && cableTo(x, '10.5.0.20'), 'Aggiungi tutti senza cavi');
  assert(!cableTo(m, '10.5.0.50') && m.links.length === 4, JSON.stringify(m.links));
  assert((await status()).includes('Collegati da soli: «nas-ufficio» e «ap-sala». Si annulla con Annulla'), await status());
  assert(await steps() === all + 2, `Aggiungi tutti e i cavi: ${all} → ${await steps()}`);
  await page.keyboard.press(`${mod}+z`);
  m = await map();
  assert(m.links.length === 2 && m.nodes.length === 6, `${m.links.length} cavi, ${m.nodes.length} apparati`);

  // uno switch nuovo che lo switch non vede ancora: quando si fa leggere, il suo LLDP dice dove sta
  await page.evaluate((list) => dm.hosts(list), [
    { key: '10.5.0.3', ip: '10.5.0.3', name: 'sw-piano2', type: 'Switch', mac: '00:11:22:aa:05:03', state: 'up' },
    { key: '10.5.0.60', ip: '10.5.0.60', name: 'vm-web', type: 'Macchina virtuale', mac: '00:11:22:aa:05:60', state: 'up' },
  ]);
  await drag(await center('.dm-host:has-text("sw-piano2")'), { x: 720, y: 560 });
  await page.waitForTimeout(300);
  const sw2 = (await map()).nodes.find((n) => n.host === '10.5.0.3');
  assert(sw2 && !cableTo(await map(), '10.5.0.3'), 'lo switch nuovo collegato senza che nessuno lo veda');
  await page.evaluate((id) => dm.store.update(id, { snmp: true }), sw2.id);
  await page.evaluate((r) => dm.snmp('10.5.0.3', r), {
    ok: true, address: '10.5.0.3', name: 'sw-piano2', version: 'v2c', window: 0,
    interfaces: [1, 2, 3, 4].map((n) => ({ index: n, name: `Port ${n}`, descr: `Port ${n}`, type: 6, speed: n === 4 ? 10000 : 1000, up: true })),
    neighbors: [{ ifIndex: 4, port: 'Port 4', protocol: 'lldp', name: 'sw-ufficio', mac: '', address: '10.5.0.2', remotePort: 'Gi1/0/8' }],
    macs: {}, arp: {},
  });
  m = await until((x) => cableTo(x, '10.5.0.3'), 'lo switch nuovo non si è collegato col suo LLDP');
  const up = cableTo(m, '10.5.0.3');
  assert(up.a === 'nws' && up.pa === 'Gi1/0/8' && up.pb === 'Port 4' && up.kind === 'eth' && up.speed === '10G' && up.auto === true, JSON.stringify(up));
  assert((await status()).includes('Collegato da solo: «sw-piano2» alla porta Gi1/0/8 di «Switch» · 10G · LLDP. Si annulla con Annulla'), await status());

  // una VM sta sul suo virtualizzatore: anche se lo switch vede il suo MAC su una porta libera, niente cavo
  await read(reading({ macs: { 2: ['00:11:22:aa:05:60'] } }));
  await drag(await center('.dm-host:has-text("vm-web")'), { x: 820, y: 700 });
  await page.waitForTimeout(400);
  m = await map();
  assert(m.nodes.find((n) => n.host === '10.5.0.60')?.kind === 'vm' && !cableTo(m, '10.5.0.60'), JSON.stringify(m.links));
});

await check('collegamento automatico: niente cavo quando non è chiaro (porta con altri MAC, telefono dietro uno switch), dietro uno switch non letto, in Wi-Fi, uno switch in testa alla sua porta', async () => {
  await page.evaluate(() => dm.clear());
  await reset({ v: 1, current: 'mwire2', maps: [{ id: 'mwire2', name: 'Cavi incerti', nodes: [
    { id: 'nr2', kind: 'router', name: 'Router', host: '10.6.0.1', mac: '00:11:22:aa:06:01', x: 0, y: -240 },
    { id: 'ns2', kind: 'switch', name: 'Switch', host: '10.6.0.2', snmp: true, ports: 8, x: 0, y: 0 },
    { id: 'nsub', kind: 'switch', name: 'Switch piano', host: '10.6.0.3', mac: '00:11:22:aa:06:03', x: -300, y: 240 },
    { id: 'nap2', kind: 'ap', name: 'AP', host: '10.6.0.20', mac: '00:11:22:aa:06:20', snmp: true, x: 300, y: 240 },
  ], links: [
    { id: 'l2r', a: 'nr2', b: 'ns2', kind: 'eth', pb: 'Gi1/0/1' },
    { id: 'l2sub', a: 'ns2', b: 'nsub', kind: 'eth', pa: 'Gi1/0/2' },
    { id: 'l2ap', a: 'ns2', b: 'nap2', kind: 'eth', pa: 'Gi1/0/7', pb: 'eth0' },
  ], zones: [], view: { x: 420, y: 300, k: 0.7 } }] });
  for (let i = 0; i < 30 && (await messages()).filter((x) => x.t === 'snmp').length < 1; i++) await page.waitForTimeout(100);
  // lo switch: il router sulla 1, lo switch del piano (non letto) sulla 2 con dietro il PC B e un
  // telefono, il PC A sulla 4 con un MAC che non si sa (un telefono IP? uno switchino?), l'AP sulla 7
  const reading = (four = ['00:11:22:aa:06:41', '00:11:22:aa:06:99'], extra = {}) => ({
    ok: true, address: '10.6.0.2', name: 'sw-centro', version: 'v2c', window: 0,
    interfaces: [1, 2, 3, 4, 5, 6, 7, 8].map((n) => ({ index: n, name: `Gi1/0/${n}`, descr: `GigabitEthernet1/0/${n}`, type: 6, speed: 1000, up: true })),
    neighbors: [],
    macs: { 1: ['00:11:22:aa:06:01'], 2: ['00:11:22:aa:06:03', '00:11:22:aa:06:42', '00:11:22:aa:06:43'], 4: four, 7: ['00:11:22:aa:06:20', '00:11:22:aa:06:44', '00:11:22:aa:06:77'], ...extra },
    arp: {},
  });
  await page.evaluate(([sw, ap]) => { dm.snmp('10.6.0.2', sw); dm.snmp('10.6.0.20', ap); }, [reading(), {
    ok: true, address: '10.6.0.20', name: 'ap-sala', version: 'v2c', window: 0,
    interfaces: [{ index: 1, name: 'eth0', descr: 'eth0', type: 6, speed: 1000, up: true }, { index: 1002, name: 'Wi-Fi 5 GHz', descr: 'Wi-Fi 5 GHz', type: 71, speed: 0, up: true }],
    neighbors: [], macs: { 1002: ['00:11:22:aa:06:44', '00:11:22:aa:06:77'] }, arp: {},
  }]);
  await page.evaluate((list) => dm.hosts(list), [
    { key: '10.6.0.41', ip: '10.6.0.41', name: 'pc-a', type: 'Windows', mac: '00:11:22:aa:06:41', state: 'up' },
    { key: '10.6.0.42', ip: '10.6.0.42', name: 'pc-b', type: 'Windows', mac: '00:11:22:aa:06:42', state: 'up' },
    { key: '10.6.0.43', ip: '10.6.0.43', name: 'telefono-anna', type: 'Telefono', mac: '00:11:22:aa:06:43', state: 'up' },
    { key: '10.6.0.44', ip: '10.6.0.44', name: 'macbook-anna', type: 'Mac', mac: '00:11:22:aa:06:44', state: 'up' },
  ]);
  const cableTo = (m, host) => {
    const node = m.nodes.find((n) => n.host === host);
    return node ? m.links.find((l) => l.a === node.id || l.b === node.id) ?? null : null;
  };
  const until = async (test, what) => {
    for (let i = 0; i < 40; i++) {
      const m = await map();
      if (test(m)) return m;
      await page.waitForTimeout(50);
    }
    throw new Error(`${what}: ${JSON.stringify((await map()).links)}`);
  };
  const status = () => page.textContent('.dm-statusline');
  await page.click('.dm-library .dm-link-button:has-text("Aggiungi tutti")');
  let m = await until((x) => cableTo(x, '10.6.0.42') && cableTo(x, '10.6.0.44'), 'PC B e il portatile senza cavo');
  await page.waitForTimeout(300);
  m = await map();
  // il PC B dietro lo switch del piano, che non si legge: il cavo e' suo, senza porte
  const pcb = cableTo(m, '10.6.0.42');
  assert(pcb.a === 'nsub' && !pcb.pa && !pcb.pb && pcb.kind === 'eth' && !pcb.auto && !pcb.speed, JSON.stringify(pcb));
  // il portatile e' un client Wi-Fi dell'AP (la sua radio); lo switch lo vede dall'AP, non conta
  const air = cableTo(m, '10.6.0.44');
  assert(air.a === 'nap2' && air.kind === 'wifi' && air.pa === 'Wi-Fi 5 GHz' && !air.auto, JSON.stringify(air));
  // il PC A con un altro MAC sulla porta, e il telefono dietro uno switch: niente, non si indovina
  assert(!cableTo(m, '10.6.0.41') && !cableTo(m, '10.6.0.43'), JSON.stringify(m.links));
  assert((await status()).includes('Collegati da soli: «pc-b» e «macbook-anna». Si annulla con Annulla'), await status());

  // il MAC che non si sa scade dalla tabella: il PC A adesso e' solo sulla 4, e il cavo arriva
  await page.evaluate((r) => dm.snmp('10.6.0.2', r), reading(['00:11:22:aa:06:41']));
  m = await until((x) => cableTo(x, '10.6.0.41'), 'il PC A solo sulla porta non si è collegato');
  const pca = cableTo(m, '10.6.0.41');
  assert(pca.a === 'ns2' && pca.pa === 'Gi1/0/4' && pca.speed === '1G' && pca.auto === true, JSON.stringify(pca));
  assert((await status()).includes('Collegato da solo: «pc-a» alla porta Gi1/0/4 di «Switch» · 1G · tabella MAC.'), await status());
  assert(!cableTo(await map(), '10.6.0.43'), 'il telefono dietro uno switch collegato');

  // uno switch nuovo sta in testa alla sua porta anche se dietro ci sono altri MAC
  await page.evaluate((r) => dm.snmp('10.6.0.2', r), reading(['00:11:22:aa:06:41'], { 6: ['00:11:22:aa:06:05', '00:11:22:aa:06:61', '00:11:22:aa:06:62'] }));
  await page.evaluate((list) => dm.hosts(list), [{ key: '10.6.0.5', ip: '10.6.0.5', name: 'sw-lab', type: 'Switch', mac: '00:11:22:aa:06:05', state: 'up' }]);
  await drag(await center('.dm-host:has-text("sw-lab")'), { x: 980, y: 650 });
  m = await until((x) => cableTo(x, '10.6.0.5'), 'lo switch nuovo non si è collegato');
  const lab = cableTo(m, '10.6.0.5');
  assert(lab.a === 'ns2' && lab.pa === 'Gi1/0/6' && lab.auto === true, JSON.stringify(lab));
});

await check('barra compatta: nome lungo, VLAN, Adatta e Fine restano visibili', async () => {
  const viewport = page.viewportSize();
  try {
    await reset({ v: 1, current: 'mapbar', maps: [{ id: 'mapbar', name: 'Uffici e laboratorio dello stabilimento principale',
      vlans: [{ id: 4094, name: 'Rete' }], nodes: [{ id: 'pcbar', name: 'Laboratorio', kind: 'pc', x: 0, y: 0 }], links: [], zones: [] }] });
    await page.click('.dm-toolbar button:has-text("VLAN")');
    await page.click('.dm-menu-row:has-text("VLAN 4094")');
    for (const width of [980, 861, 760, 680, 661, 560, 440, 360]) {
      await page.setViewportSize({ width, height: 620 });
      const problems = await page.evaluate(() => {
        const bar = document.querySelector('.dm-toolbar');
        const bad = [...document.querySelectorAll('.dm-toolbar button, .dm-zoom button')].filter((b) => {
          const r = b.getBoundingClientRect();
          return r.width && (!b.innerText.trim() && !b.querySelector('svg') || r.left < 0 || r.right > innerWidth ||
            !b.contains(document.elementFromPoint(r.right - 4, r.top + r.height / 2)));
        }).map((b) => b.title);
        if (bar.scrollWidth > bar.clientWidth) bad.push('barra');
        return bad;
      });
      assert(!problems.length, `${width}: ${problems.join(', ')}`);
      assert(await page.isVisible('.dm-tool:has-text("VLAN") span') && await page.isVisible('.dm-fit span'), 'manca il testo');
    }
    await page.click('.dm-toolbar button:has-text("VLAN 4094")');
    await page.click('.dm-menu-row:has-text("Tutte")');
    await page.click('.dm-edit-toggle');
    await page.fill('.dm-search', 'Lab');
    await page.waitForSelector('.dm-search-hit', { timeout: 2500 });
    const r = await page.locator('.dm-search-results').boundingBox();
    assert(r.x >= 0 && r.x + r.width <= 360, JSON.stringify(r));
  } finally {
    await page.setViewportSize(viewport);
  }
});

await check('schede: la mappa attiva resta visibile e Spazio apre quella a fuoco', async () => {
  const viewport = page.viewportSize();
  try {
    await page.setViewportSize({ width: 680, height: 550 });
    const maps = Array.from({ length: 7 }, (_, i) => ({ id: `mappa0${i}`, name: `Sede ${i} e laboratorio`,
      nodes: [{ id: `nodo0${i}`, name: 'Ufficio', kind: 'pc', x: 0, y: 0 }], links: [], zones: [] }));
    await reset({ v: 1, current: maps.at(-1).id, maps }, { mode: 'view' });
    await frame();
    const inView = () => page.$eval('.dm-map-tab.on', (tab) => {
      const r = tab.getBoundingClientRect();
      const strip = tab.parentElement.getBoundingClientRect();
      return r.left >= strip.left - 1 && r.right <= strip.right + 1;
    });
    assert(await inView(), 'ultima mappa fuori dalla barra');
    await page.focus('.dm-map-tab.on');
    await page.keyboard.press('Home');
    assert(await page.evaluate(() => document.activeElement.matches('.dm-map-tab:first-child')), 'Inizio non raggiunge la prima mappa');
    await page.keyboard.press('ArrowLeft');
    assert(await page.isVisible('.dm-map-tab.on:focus'), 'Sinistra deve saltare Nuova mappa');
    await page.keyboard.press('ArrowRight');
    await page.keyboard.press('Space');
    await frame();
    assert((await map()).id === maps[0].id, 'Spazio non apre la scheda');
    assert(await inView() && await page.evaluate(() => document.activeElement.matches('.dm-map-tab.on[aria-current="page"]')), 'fuoco perso');
    await page.setViewportSize({ width: 440, height: 550 });
    await frame();
    assert(await inView(), 'mappa fuori vista dopo il ridimensionamento');
    await page.locator('.dm-map-tab').nth(1).click({ button: 'right' });
    await page.keyboard.press('ArrowDown');
    assert(await page.isVisible('.dm-menu-row:focus'), 'menu della seconda mappa');
    await page.keyboard.press('Escape');
    assert(await page.isVisible('.dm-map-tab.on:focus'), 'Esc non torna alla nuova scheda dopo il clic destro');
  } finally {
    await page.setViewportSize(viewport);
  }
});

await check('con movimento ridotto i pulsanti e le barre dei valori non si muovono', async () => {
  await reset();
  await page.hover('.dm-zoom-value');
  const button = page.locator('.dm-fit');
  await button.hover();
  try {
    await page.mouse.down();
    assert(await button.evaluate((el) => !el.style.transform), 'il pulsante si restringe');
    const still = await page.evaluate(() => {
      const group = document.createElement('div');
      const bar = document.createElement('span');
      group.append(bar);
      document.body.append(group);
      const times = ['dm-volume-bar', 'dm-meter-bar'].map((name) => {
        group.className = name;
        return getComputedStyle(bar).transitionDuration;
      });
      bar.className = 'dm-ups-fill';
      group.className = 'dm-ups-gauge';
      times.push(getComputedStyle(bar).transitionDuration);
      group.remove();
      return times.every((v) => v === '0s');
    });
    assert(still, 'le barre continuano ad animarsi');
  } finally {
    await page.mouse.up();
  }
});

await check('sola lettura: avviso e scheda si dividono la prima riga della barra stretta', async () => {
  const viewport = page.viewportSize();
  try {
    await page.setViewportSize({ width: 360, height: 560 });
    await reset({ v: 1, current: 'mapro', maps: [{ id: 'mapro', name: 'Sede e laboratorio con nome lungo',
      nodes: [{ id: 'pcro', kind: 'pc', name: 'Studio', x: 0, y: 0 }], links: [], zones: [] }] }, { readonly: true });
    const chip = await page.locator('.dm-toolbar .dm-chip').boundingBox();
    const tab = await page.locator('.dm-map-tab.on').boundingBox();
    assert(chip && tab && chip.y < tab.y + tab.height && tab.x + tab.width <= chip.x + 1, 'avviso su una terza riga');
  } finally {
    await page.setViewportSize(viewport);
  }
});

await check('libreria compatta: apparati e host indipendenti, comandi raggiungibili anche in basso', async () => {
  const viewport = page.viewportSize();
  try {
    await reset();
    await page.evaluate(() => dm.hosts([]));
    const kinds = page.locator('[aria-controls="dm-kinds"]');
    const hosts = page.locator('[aria-controls="dm-network"]');
    assert(await kinds.count() && await hosts.count(), 'sezioni non richiudibili');
    await page.setViewportSize({ width: 560, height: 360 });
    await frame();
    const toggle = page.locator('[aria-controls="dm-library"]');
    await toggle.click();
    await page.click('.dm-library-tabs button:has-text("Libreria")');
    assert(await toggle.getAttribute('aria-expanded') === 'true', 'libreria non annunciata');
    await kinds.press('Space');
    assert(await page.isHidden('.dm-kinds') && await page.isVisible('.dm-hosts-empty'), 'host nascosti con gli apparati');
    await hosts.click();
    assert(await page.isHidden('.dm-hosts-empty'), 'sezione rete aperta');
    await kinds.click();
    const last = page.locator('.dm-kinds button').last();
    await last.scrollIntoViewIfNeeded();
    assert(await last.evaluate((el) => {
      const r = el.getBoundingClientRect();
      return el.contains(document.elementFromPoint(r.left + 5, r.bottom - 5));
    }), 'ultimo apparato tagliato');
    await hosts.click();
    await page.keyboard.press('Escape');
    assert(await page.isHidden('.dm-library') && await toggle.evaluate((el) => el === document.activeElement), 'Esc non restituisce il fuoco');
    assert(!(await map()).nodes.length, 'il pannello ha modificato la mappa');
  } finally {
    await page.setViewportSize(viewport);
  }
});

await check('libreria: i nomi degli apparati sono leggibili e Invio aggiunge una sola volta', async () => {
  await reset();
  await page.click('.dm-library-tabs button:has-text("Libreria")');
  const cut = await page.$$eval('.dm-kinds .dm-kind-tile-label', (labels) =>
    labels.filter((el) => el.scrollWidth > el.clientWidth + 1 || el.scrollHeight > el.clientHeight + 1).map((el) => el.textContent));
  assert(!cut.length, `nomi tagliati: ${cut.join(', ')}`);
  await page.press('.dm-kinds button:has-text("Router")', 'Enter');
  const nodes = (await map()).nodes;
  assert(nodes.length === 1 && nodes[0].kind === 'router', 'Invio non aggiunge il router una volta sola');
});

await check('libreria: filtro recuperabile in un gruppo piccolo e azioni nascoste con la sezione', async () => {
  await reset();
  await page.click('.dm-library-tabs button:has-text("Libreria")');
  await page.evaluate(() => dm.hosts(Array.from({ length: 9 }, (_, i) => ({ ip: `10.0.0.${i + 1}` }))));
  const filter = page.locator('.dm-books input[type=search]');
  await filter.fill('inesistente');
  await page.evaluate(() => dm.hosts([{ ip: '10.0.0.1' }]));
  assert(await filter.isVisible() && await page.isVisible('.dm-no-match'), 'filtro nascosto o nessuna spiegazione');
  await filter.fill('');
  assert(await page.isVisible('.dm-host') && await page.isHidden('.dm-no-match'), 'host non recuperato');
  const network = page.locator('[aria-controls="dm-network"]');
  const all = page.locator('.dm-network-head .dm-link-button');
  assert(await all.isVisible(), 'manca Aggiungi tutti');
  await network.click();
  assert(await all.isHidden(), 'aggiunta in blocco a sezione chiusa');
  await network.click();
});

await check('in inglese: strumenti, libreria, scheda, menu e mappa letta non hanno parole italiane, e i nomi di serie si riconoscono', async () => {
  const other = await browser.newPage({ viewport: { width: 1280, height: 820 } });
  try {
    await other.emulateMedia({ reducedMotion: 'reduce' });
    other.on('pageerror', (e) => errors.push(e.message));
    await other.setContent(pageHtml('light', 'en'));
    await other.evaluate(() => dm.load({ version: 1, current: 'm1', maps: [{ id: 'm1', name: 'HQ', nodes: [
      { id: 'nsw1', kind: 'switch', name: 'Apparato 2', host: '10.9.0.2', ports: 8, x: 0, y: 0 },
      { id: 'nups', kind: 'ups', name: 'UPS rack', host: '10.9.0.5', snmp: true, ports: 1, x: 0, y: 240 },
    ], links: [{ id: 'lk1', a: 'nsw1', b: 'nups', pa: '1' }], zones: [], vlans: [{ id: 10, name: 'Office' }], view: { x: 420, y: 200, k: 1 } }] },
    { mode: 'edit', hosts: [{ key: '10.9.0.2', ip: '10.9.0.2', name: 'core', type: 'Switch gestito', typeText: 'Managed switch', state: 'up' }, { key: '10.9.0.9', ip: '10.9.0.9', type: 'Stampante', typeText: 'Printer', state: 'down' }] }));
    await other.evaluate(() => dm.snmp('10.9.0.5', { ok: true, address: '10.9.0.5', name: 'ups', version: 'v2c', window: 0, vendor: 'Eaton', model: '5PX 1500', kind: 'ups', interfaces: [], neighbors: [], macs: {}, arp: {},
      ups: { vendor: 'EATON', model: '5PX 1500', firmware: '1.14', va: 1500, charge: 87.5, minutes: 4, onBattery: true, load: 23, battery: 'low', replace: true, source: 'battery', celsius: 27, inputVolts: 0, outputVolts: 230, watts: 465, secondsOnBattery: 90, test: 'fail', alarms: [] } }));
    const clean = async (where) => { await other.waitForTimeout(120); const left = await leftItalian(other, ['Apparato 2']); assert(left.length === 0, `${where}: ${left.join(' | ')}`); };
    await clean('libreria');
    assert((await other.textContent('.dm-library-tabs')) === 'LibraryVLANPeople', await other.textContent('.dm-library-tabs'));
    assert((await other.textContent('.dm-books')).includes('Printer'), 'il tipo di un host trovato non è in inglese');
    for (const id of ['nups', 'nsw1']) {
      await other.click(`.dm-node[data-id="${id}"] .dm-node-card`, { position: { x: 60, y: 8 }, force: true });
      for (const tab of await other.$$('.dm-inspector [role="tab"]')) { if (await tab.isVisible()) { await tab.click(); await clean(`scheda ${id}`); } }
    }
    for (const tab of ['VLAN', 'People']) { await other.click(`.dm-library-tabs button:has-text("${tab}")`); await clean(tab); }
    for (const button of ['button:has-text("Export")', '.dm-map-button', 'button:has-text("VLAN")']) { await other.click(`.dm-toolbar ${button}`); await clean(`menu ${button}`); await other.keyboard.press('Escape'); }
    await other.evaluate(() => dm.mode('view'));
    await clean('sola vista');
    // «Apparato 2» l'ha chiamato DuckNote quando la lingua era l'italiano: la scansione lo può ancora cambiare
    assert((await other.textContent('.dm-edit-toggle')) === 'Edit map', await other.textContent('.dm-edit-toggle'));
    await other.evaluate(() => dm.mode('edit'));
    await other.evaluate(() => dm.hosts([{ key: '10.9.0.2', ip: '10.9.0.2', name: 'core.example.local', type: 'Switch gestito', state: 'up' }]));
    await other.click('.dm-node[data-id="nsw1"] .dm-node-card', { position: { x: 60, y: 8 }, force: true });
    assert((await other.textContent('.dm-inspector')).includes('core'), 'un nome dato in italiano non si riconosce più');
  } finally {
    await other.close();
  }
});

await check('in inglese: salute, avvisi, zone, proposte dai vicini ed elenco dei cavi non hanno parole italiane', async () => {
  const other = await browser.newPage({ viewport: { width: 1280, height: 820 } });
  try {
    await other.emulateMedia({ reducedMotion: 'reduce' });
    other.on('pageerror', (e) => errors.push(e.message));
    await other.setContent(pageHtml('light', 'en'));
    await other.evaluate(() => dm.load({ version: 1, current: 'm1', maps: [{ id: 'm1', name: 'HQ', nodes: [
      { id: 'ncore', kind: 'switch', name: 'core', host: '10.9.0.2', snmp: true, ports: 8, x: 0, y: 0 },
      { id: 'nedge', kind: 'switch', name: 'edge', host: '10.9.0.3', ports: 8, x: 0, y: 240 },
    ], links: [{ id: 'lk1', a: 'ncore', b: 'nedge', pa: '1', pb: '2' }],
    zones: [{ id: 'zone1', name: 'Office', x: -40, y: -60, w: 500, h: 200 }, { id: 'zone2', name: 'Lab', x: -40, y: 200, w: 500, h: 200 }], view: { x: 420, y: 200, k: 1 } }] }, { mode: 'edit' }));
    const reading = (health) => ({ ok: true, address: '10.9.0.2', name: 'core', version: 'v2c', window: 120, errorWindow: 120, vendor: 'Cisco', model: 'C9200L', kind: 'switch', capabilities: ['bridge'],
      interfaces: [{ index: 1, name: 'Gi1/0/1', descr: 'Gi1/0/1', type: 6, speed: 1000, up: true }], uptime: 40 * 86400, macs: {}, arp: {},
      neighbors: [{ ifIndex: 1, port: 'Gi1/0/1', protocol: 'lldp', name: 'edge', mac: '', address: '10.9.0.3', remotePort: '2', capabilities: ['bridge'], vendor: 'Cisco', model: 'C9200L-8', serial: 'ABC123', firmware: '17.9' }],
      health: { cpu: 20, memory: 40, memoryBytes: 8589934592, sensors: [{ kind: 'fan', name: 'Fan 1', value: 4200, unit: 'rpm', state: 'ok' }, { kind: 'power', name: 'PS1', state: 'ok' }], poe: { budget: 370, used: 46, state: 'on' }, topologyChanges: 12, newTopologyChanges: 0, sinceTopologyChange: 86400, ...health } });
    const clean = async (where) => { await other.waitForTimeout(120); const left = await leftItalian(other); assert(left.length === 0, `${where}: ${left.join(' | ')}`); };
    const open = async (id) => {
      await other.click(`.dm-node[data-id="${id}"] .dm-node-card`, { position: { x: 60, y: 8 }, force: true });
      for (const tab of await other.$$('.dm-inspector [role="tab"]')) { if (await tab.isVisible()) { await tab.click(); await clean(`scheda ${id}, ${await tab.textContent()}`); } }
      // ogni gruppo ha il suo segno, e i pulsanti si leggono per intero
      const bare = await other.$$eval('.dm-inspector .dm-sect-title', (els) => els.filter((el) => !el.querySelector('.dm-sect-mark')).map((el) => el.textContent));
      assert(bare.length === 0, `gruppi senza segno: ${bare.join(', ')}`);
      await other.click('.dm-inspector [role="tab"]:has-text("Reading")');
      const cut = await other.$$eval('.dm-inspector .dm-button > span', (els) => els.filter((el) => el.scrollWidth > el.clientWidth + 1 && el.clientWidth > 0).map((el) => el.textContent));
      assert(cut.length === 0, `pulsanti tagliati: ${cut.join(', ')}`);
    };

    // tutto a posto: cosa si e' guardato, e quanta memoria ha l'apparato
    await other.evaluate((r) => dm.snmp('10.9.0.2', r), reading({}));
    await open('ncore');
    const checked = await other.textContent('.dm-inspector [data-verdict="health"] .dm-verdict-sub');
    assert(checked === 'processor, memory, 2 sensors, PoE and Spanning Tree in range', checked);
    assert(await other.textContent('.dm-inspector .dm-meter[data-what="memory"] .dm-meter-sub') === '8 GB', 'la memoria installata non si legge');
    // la scheda del vicino, con quello che sa di lui chi e' stato letto
    await open('nedge');
    assert((await other.textContent('.dm-inspector')).includes('Card: model'), await other.textContent('.dm-inspector'));

    // un avviso giallo solo, nella barra in basso e nel suo elenco
    await other.evaluate((r) => dm.snmp('10.9.0.2', r), reading({ cpu: 91 }));
    await clean('un avviso');
    const status = await other.textContent('.dm-statusline');
    assert(status.includes('2 zones'), status);
    await other.click('.dm-statusline .dm-status-warn');
    await clean('elenco degli avvisi');
    assert(/1 yellow\. A click/.test(await other.textContent('.dm-warn-pop')), await other.textContent('.dm-warn-pop'));
    await other.keyboard.press('Escape');

    // l'elenco dei cavi: da, porta, a, porta
    await other.evaluate(() => dm.outbox());
    await other.click('.dm-toolbar button:has-text("Export")');
    await other.click('button:has-text("Cable list")');
    const csv = (await other.evaluate(() => dm.outbox())).find((one) => one.t === 'export');
    assert(csv?.header.slice(0, 4).join('|') === 'From|Port|To|Port', JSON.stringify(csv?.header));
  } finally {
    await other.close();
  }
});

assert(errors.length === 0, `errori nella pagina: ${errors.join(' | ')}`);
await browser.close();
if (failed) {
  console.log(`${failed} prove fallite`);
  process.exit(1);
}
console.log('tutte le prove passate');
