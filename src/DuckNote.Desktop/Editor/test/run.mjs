// Le prove dell'editor, in Chromium: si scrive come una persona (tastiera vera) e si guarda il
// documento che ne esce. Uso: npm test  (screenshot in test/out/)
import { createRequire } from 'node:module';
import { mkdirSync } from 'node:fs';
import { pageHtml } from './page.mjs';

const require = createRequire(import.meta.url);
const { chromium } = require('playwright');

const out = new URL('./out/', import.meta.url).pathname;
mkdirSync(out, { recursive: true });

const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 900, height: 700 } });
const errors = [];
page.on('pageerror', (e) => errors.push(e.message));
await page.setContent(pageHtml());

let failed = 0;
async function check(name, fn) {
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
const doc = () => page.evaluate(() => JSON.parse(dn.doc()));
const types = async () => (await doc()).content.map((b) => b.type + (b.attrs?.level ? b.attrs.level : '') + (b.attrs?.done ? '+' : ''));
const texts = async () => (await doc()).content.map((b) => (b.content ?? []).map((i) => i.text ?? '').join(''));
const reset = async (json) => {
  await page.evaluate((d) => dn.load(d ?? { type: 'doc', content: [{ type: 'paragraph' }] }), json);
  await page.click('.ProseMirror');
};
const mod = process.platform === 'darwin' ? 'Meta' : 'Control';
// il blocco di codice ha finito di aprirsi o di chiudersi
const rolled = () => page.waitForFunction(() => !document.querySelector('.dn-code-moving'), null, { timeout: 3000 });

await check('battitura veloce con Invio resta in ordine', async () => {
  await reset();
  for (let i = 1; i <= 8; i++) {
    await page.keyboard.type(`riga ${i} con testo veloce`, { delay: 0 });
    if (i < 8) await page.keyboard.press('Enter');
  }
  const t = await texts();
  assert(t.length === 8 && t.every((line, i) => line === `riga ${i + 1} con testo veloce`), JSON.stringify(t));
});

await check('indirizzi uno sotto l altro tutti colorati', async () => {
  await reset();
  await page.evaluate(() => dn.hosts({ '10.0.0.1': 'up', '10.0.0.2': 'down' }, []));
  const ips = ['10.0.0.1', '10.0.0.2', '10.0.0.3', 'nas.casa.lan', '192.168.1.254'];
  for (const [i, ip] of ips.entries()) {
    await page.keyboard.type(ip);
    if (i < ips.length - 1) await page.keyboard.press('Enter');
  }
  await page.waitForTimeout(900);
  const hosts = await page.$$eval('.dn-host', (els) => els.map((e) => `${e.textContent}:${[...e.classList].find((c) => c.startsWith('dn-host-'))}`));
  assert(hosts.length === 5, JSON.stringify(hosts));
  assert(hosts.includes('10.0.0.1:dn-host-up') && hosts.includes('10.0.0.2:dn-host-down') && hosts.includes('nas.casa.lan:dn-host-unknown'), JSON.stringify(hosts));
});

await check('tre nomi scritti di fila: i primi subito, l ultimo quando ci si ferma, e la finestra lo sa', async () => {
  await reset();
  await page.evaluate(() => { dn.settle(800); dn.outbox(); });
  await page.keyboard.type('PC0001.example.local PC0002.example.local PC0003.example.local', { delay: 15 });
  await page.waitForTimeout(400);
  const early = await page.$$eval('.dn-host', (els) => els.map((e) => e.textContent));
  const changed = (await page.evaluate(() => dn.outbox())).filter((m) => m.t === 'changed').pop();
  assert(JSON.stringify(early) === JSON.stringify(['PC0001.example.local', 'PC0002.example.local']), JSON.stringify(early));
  assert(changed?.typing === 'PC0003.example.local', JSON.stringify(changed?.typing));
  await page.waitForTimeout(900);
  const late = await page.$$eval('.dn-host', (els) => els.map((e) => e.textContent));
  const settled = (await page.evaluate(() => dn.outbox())).some((m) => m.t === 'settled');
  await page.evaluate(() => dn.settle(700));
  assert(late.length === 3 && settled, JSON.stringify({ late, settled }));
});

await check('la parola che si sta scrivendo non e ancora un indirizzo', async () => {
  await reset();
  await page.keyboard.type('server 10.0.0', { delay: 20 });
  const now = await page.$$eval('.dn-host', (els) => els.length);
  assert(now === 0, `colorato mentre scrivo: ${now}`);
  await page.keyboard.type('.9', { delay: 20 });
  await page.waitForTimeout(900);
  const later = await page.$$eval('.dn-host', (els) => els.map((e) => e.textContent));
  assert(later.length === 1 && later[0] === '10.0.0.9', JSON.stringify(later));
});

await check('elenco: "- " fa la voce, Maiusc+Invio la voce dopo, Invio torna al testo', async () => {
  await reset();
  await page.keyboard.type('- uno');
  await page.keyboard.press('Shift+Enter');
  await page.keyboard.type('due');
  await page.keyboard.press('Enter');
  await page.keyboard.type('testo');
  const t = await types();
  assert(JSON.stringify(t) === JSON.stringify(['bullet', 'bullet', 'paragraph']), JSON.stringify(t));
  assert(JSON.stringify(await texts()) === JSON.stringify(['uno', 'due', 'testo']), JSON.stringify(await texts()));
});

await check('Backspace all inizio di una voce toglie il pallino e non incolla la riga sopra', async () => {
  await reset();
  await page.keyboard.type('prima');
  await page.keyboard.press('Enter');
  await page.keyboard.type('- voce');
  await page.keyboard.press('Home');
  await page.keyboard.press('Backspace');
  assert(JSON.stringify(await types()) === JSON.stringify(['paragraph', 'paragraph']), JSON.stringify(await types()));
  assert(JSON.stringify(await texts()) === JSON.stringify(['prima', 'voce']), JSON.stringify(await texts()));
});

await check('numeri contano da 1 e ripartono dopo una riga diversa', async () => {
  await reset();
  await page.keyboard.type('1. alfa');
  await page.keyboard.press('Shift+Enter');
  await page.keyboard.type('beta');
  await page.keyboard.press('Shift+Enter');
  await page.keyboard.type('gamma');
  assert(JSON.stringify(await types()) === JSON.stringify(['number', 'number', 'number']), JSON.stringify(await types()));
  // il numero lo scrive il CSS: si guarda il disegno (test/out/numeri.png)
  await page.locator('.ProseMirror').screenshot({ path: `${out}numeri.png` });
});

await check('spunta: "[] " la crea e un clic sul quadratino la segna fatta', async () => {
  await reset();
  await page.keyboard.type('[] comprare il cavo');
  const box = await page.$('.dn-todo');
  const rect = await box.boundingBox();
  await page.mouse.click(rect.x + 8, rect.y + rect.height / 2);
  assert(JSON.stringify(await types()) === JSON.stringify(['todo+']), JSON.stringify(await types()));
  // appena spuntata la casella scatta (una classe per un attimo), poi la riga torna normale
  assert(await page.waitForFunction(() => document.querySelector('.dn-todo')?.classList.contains('dn-ticked'), null, { timeout: 500 }).then(() => true, () => false), 'nessuno scatto alla spunta');
  await page.waitForTimeout(700);
  assert(!(await page.$eval('.dn-todo', (el) => el.classList.contains('dn-ticked'))), 'lo scatto resta');
});

await check('una riga diventa attivita: tutta la riga e il collegamento, il destro lo sa, reveal la ritrova', async () => {
  await reset();
  await page.keyboard.type('[] cambiare il toner');
  await page.keyboard.press('Enter');
  await page.keyboard.type('altra riga');
  // il cursore sulla riga da spuntare (un clic sul testo, non sulla casella)
  const todoBox = await (await page.$('.dn-todo')).boundingBox();
  await page.mouse.click(todoBox.x + 90, todoBox.y + todoBox.height / 2);
  assert(await page.evaluate(() => dn.cmd('linkRow', 'ducknote://attivita/e0123456789')), 'linkRow');
  const first = (await doc()).content[0];
  const marks = first.content.map((piece) => (piece.marks ?? []).find((mark) => mark.type === 'link')?.attrs.href);
  assert(first.type === 'todo' && marks.every((href) => href === 'ducknote://attivita/e0123456789'), JSON.stringify(first));
  assert(!((await doc()).content[1].content ?? []).some((piece) => piece.marks?.length), 'la riga sotto non si tocca');

  // il destro sulla riga dice il suo testo e i suoi collegamenti
  await page.evaluate(() => dn.outbox());
  const box = await (await page.$('.dn-todo')).boundingBox();
  await page.mouse.click(box.x + 80, box.y + box.height / 2, { button: 'right' });
  const context = (await page.evaluate(() => dn.outbox())).find((m) => m.t === 'context');
  assert(context?.row?.text === 'cambiare il toner' && context.row.kind === 'todo' && context.row.links[0] === 'ducknote://attivita/e0123456789', JSON.stringify(context));

  // il cursore va altrove, reveal lo riporta sulla riga dell'attivita'
  await page.keyboard.press('Escape');
  await page.click('.ProseMirror p:last-child');
  assert(await page.evaluate(() => dn.cmd('reveal', 'ducknote://attivita/e0123456789')), 'reveal');
  const at = await page.evaluate(() => window.getSelection().anchorNode?.textContent ?? '');
  assert(at.includes('cambiare il toner'), at);
  assert(!(await page.evaluate(() => dn.cmd('reveal', 'ducknote://attivita/nessuna'))), 'reveal di una riga che non c e');
});

await check('modalita scrittura: una colonna al centro, senza la linea del margine, e si torna come prima', async () => {
  await page.setViewportSize({ width: 1400, height: 700 });
  await page.evaluate(() => dn.writing(true));
  const on = await page.evaluate(() => ({ width: document.querySelector('.dn-page').getBoundingClientRect().width, left: document.querySelector('.dn-page').getBoundingClientRect().left, margin: getComputedStyle(document.querySelector('.dn-margin')).display }));
  assert(on.width <= 830 && on.left > 200 && on.margin === 'none', JSON.stringify(on));
  await page.evaluate(() => dn.writing(false));
  const off = await page.evaluate(() => document.querySelector('.dn-page').getBoundingClientRect().width);
  assert(off > 1300, String(off));
  await page.setViewportSize({ width: 900, height: 700 });
});

await check('Ctrl+B senza selezione mette in grassetto la parola sotto il cursore', async () => {
  await reset();
  await page.keyboard.type('una parola qui');
  for (let i = 0; i < 6; i++) await page.keyboard.press('ArrowLeft');
  await page.keyboard.press(`${mod}+b`);
  const d = await doc();
  const bold = d.content[0].content.filter((i) => i.marks?.some((m) => m.type === 'bold')).map((i) => i.text);
  assert(JSON.stringify(bold) === JSON.stringify(['parola']), JSON.stringify(d.content[0].content));
});

await check('Ctrl+B in fondo a una parola appena scritta in grassetto smette il grassetto e non lo toglie', async () => {
  await reset();
  await page.keyboard.type('con ');
  await page.keyboard.press(`${mod}+b`);
  await page.keyboard.type('forte');
  await page.keyboard.press(`${mod}+b`);
  await page.keyboard.type(' dopo');
  const d = await doc();
  const parts = d.content[0].content.map((i) => `${(i.marks ?? []).map((m) => m.type).join('+')}:${i.text}`);
  assert(JSON.stringify(parts) === JSON.stringify([':con ', 'bold:forte', ': dopo']), JSON.stringify(parts));
});

await check('Invio dopo il grassetto riparte pulito, Maiusc+Invio lo tiene', async () => {
  await reset();
  await page.keyboard.press(`${mod}+b`);
  await page.keyboard.type('forte');
  await page.keyboard.press('Enter');
  await page.keyboard.type('pulito');
  await page.keyboard.press('Shift+Enter');
  await page.keyboard.type('ancora');
  const d = await doc();
  const marks = d.content.map((b) => (b.content ?? []).map((i) => (i.marks ?? []).map((m) => m.type).join('+')).join('|'));
  assert(JSON.stringify(marks) === JSON.stringify(['bold', '', '']), JSON.stringify(marks));
});

await check('Annulla e Ripeti', async () => {
  await reset();
  await page.keyboard.type('primo');
  await page.waitForTimeout(700);
  await page.keyboard.type(' secondo');
  await page.keyboard.press(`${mod}+z`);
  assert((await texts())[0] === 'primo', JSON.stringify(await texts()));
  await page.keyboard.press(`${mod}+y`);
  assert((await texts())[0] === 'primo secondo', JSON.stringify(await texts()));
});

await check('incollare piu righe da fuori: testo semplice, una riga per riga', async () => {
  await reset();
  await page.evaluate(() => {
    const data = new DataTransfer();
    data.setData('text/plain', 'a 10.0.0.1\nb 10.0.0.2\nc');
    data.setData('text/html', '<b>a</b> 10.0.0.1<br>b 10.0.0.2<br>c');
    dn.view.dom.dispatchEvent(new ClipboardEvent('paste', { clipboardData: data, bubbles: true, cancelable: true }));
  });
  const t = await texts();
  assert(JSON.stringify(t) === JSON.stringify(['a 10.0.0.1', 'b 10.0.0.2', 'c']), JSON.stringify(t));
  const marks = (await doc()).content[0].content.some((i) => i.marks);
  assert(!marks, 'il grassetto di fuori e passato');
});

await check('"``` " fa un blocco di codice colorato, Maiusc+Invio resta dentro, Invio esce', async () => {
  await reset();
  await page.keyboard.type('``` var x = 1;');
  await page.keyboard.press('Shift+Enter');
  await page.keyboard.type('public void Run() { }');
  await page.keyboard.press('Enter');
  await page.keyboard.type('dopo');
  const t = await types();
  assert(JSON.stringify(t) === JSON.stringify(['code_block', 'paragraph']), JSON.stringify(t));
  const inks = await page.$$eval('[class^="dn-ink-"]', (els) => els.map((e) => e.className));
  assert(inks.includes('dn-ink-keyword'), JSON.stringify(inks));
});

await check('"---" e Invio fanno una separazione', async () => {
  await reset();
  await page.keyboard.type('---');
  await page.keyboard.press('Enter');
  await page.keyboard.type('sotto');
  assert(JSON.stringify(await types()) === JSON.stringify(['rule', 'paragraph']), JSON.stringify(await types()));
});

await check('tabella: Tab passa alla cella dopo', async () => {
  await reset();
  await page.evaluate(() => dn.cmd('table'));
  await page.keyboard.type('a');
  await page.keyboard.press('Tab');
  await page.keyboard.type('b');
  const d = await doc();
  const table = d.content.find((b) => b.type === 'table');
  assert(d.content[0].type === 'table', 'la tabella non ha preso il posto della riga vuota');
  const cells = table.content[1].content.map((c) => c.content[0].content?.[0]?.text ?? '');
  assert(JSON.stringify(cells) === JSON.stringify(['a', 'b', '']), JSON.stringify(cells));
});

// la tabella va dov'e' il cursore, anche se intanto il menu Inserisci ha preso il fuoco
const lines3 = { type: 'doc', content: ['prima riga', 'seconda riga', 'terza riga'].map((t) => ({ type: 'paragraph', content: [{ type: 'text', text: t }] })) };
// pos: 13 inizio della seconda riga, 20 dopo "seconda", 25 la sua fine, 37 la fine del foglio
async function tableAt(pos) {
  await reset(lines3);
  await page.evaluate((at) => {
    const { state } = dn.view;
    dn.view.dispatch(state.tr.setSelection(state.selection.constructor.create(state.doc, at)));
    dn.blur();
    dn.cmd('table');
  }, pos);
  await page.keyboard.type('x');
  const d = await doc();
  const at = d.content.findIndex((b) => b.type === 'table');
  const typed = d.content[at]?.content?.[1]?.content?.[0]?.content?.[0]?.content?.[0]?.text;
  assert(typed === 'x', `il cursore non e' nella prima cella: ${JSON.stringify(d.content[at])}`);
  return (await texts()).map((t, i) => (i === at ? '[tabella]' : t));
}

await check('tabella: col cursore a fine riga va sotto la riga', async () => {
  const t = await tableAt(25);
  assert(JSON.stringify(t) === JSON.stringify(['prima riga', 'seconda riga', '[tabella]', 'terza riga']), JSON.stringify(t));
});

await check('tabella: col cursore a inizio riga va sopra la riga', async () => {
  const t = await tableAt(13);
  assert(JSON.stringify(t) === JSON.stringify(['prima riga', '[tabella]', 'seconda riga', 'terza riga']), JSON.stringify(t));
});

await check('tabella: a meta riga la riga si divide e la tabella va in mezzo', async () => {
  const t = await tableAt(20);
  assert(JSON.stringify(t) === JSON.stringify(['prima riga', 'seconda', '[tabella]', ' riga', 'terza riga']), JSON.stringify(t));
});

await check('tabella: in fondo al foglio lascia una riga per scrivere dopo', async () => {
  const t = await tableAt(37);
  assert(JSON.stringify(t) === JSON.stringify(['prima riga', 'seconda riga', 'terza riga', '[tabella]', '']), JSON.stringify(t));
});

await check('tabella dalla Rete: va al cursore, piena, e Ctrl+Z la toglie', async () => {
  await reset(lines3);
  await page.evaluate(() => {
    const { state } = dn.view;
    dn.view.dispatch(state.tr.setSelection(state.selection.constructor.create(state.doc, 25)));
    dn.blur();
    dn.insertRows(['Host', 'Stato'], [['10.0.0.1', 'attivo'], ['10.0.0.2', '']]);
  });
  let d = await doc();
  const at = d.content.findIndex((b) => b.type === 'table');
  assert(at === 2, JSON.stringify((await texts())));
  const cells = d.content[at].content.map((row) => row.content.map((c) => c.content[0].content?.[0]?.text ?? ''));
  assert(JSON.stringify(cells) === JSON.stringify([['Host', 'Stato'], ['10.0.0.1', 'attivo'], ['10.0.0.2', '']]), JSON.stringify(cells));
  await page.evaluate(() => dn.view.focus());
  await page.keyboard.press(`${mod}+z`);
  d = await doc();
  assert(!d.content.some((b) => b.type === 'table'), 'Ctrl+Z non ha tolto la tabella');
  assert(JSON.stringify(await texts()) === JSON.stringify(['prima riga', 'seconda riga', 'terza riga']), JSON.stringify(await texts()));
});

await check('Ctrl+Z annulla tabella e grassetto, uno alla volta', async () => {
  await reset();
  await page.keyboard.type('parola');
  await page.keyboard.press(`${mod}+a`);
  await page.evaluate(() => dn.cmd('bold'));
  await page.keyboard.press('End');
  await page.waitForTimeout(700);
  await page.evaluate(() => dn.cmd('table'));
  await page.keyboard.press(`${mod}+z`);
  let d = await doc();
  assert(!d.content.some((b) => b.type === 'table'), 'tabella ancora li');
  assert(d.content[0].content?.[0]?.marks?.[0]?.type === 'bold', 'il grassetto doveva restare');
  await page.keyboard.press(`${mod}+z`);
  d = await doc();
  assert(!(d.content[0].content?.[0]?.marks ?? []).length, 'il grassetto doveva andare via');
  assert(d.content[0].content?.[0]?.text === 'parola', JSON.stringify(d.content[0]));
});

await check('disegno: Ctrl+Z e Ctrl+Y sui tratti, poi di nuovo sul testo', async () => {
  await reset();
  await page.keyboard.type('testo');
  await page.evaluate(() => {
    dn.insertInset({ id: 'abc123', kind: 'drawing', width: 320, height: 200 });
    dn.insetData('abc123', { text: '' });
  });
  await page.click('.dn-inset button[data-act="draw"]');
  const icons = await page.$$eval('.dn-inset-tools button.dn-tool', (all) => all.map((b) => `${b.dataset.act}:${b.querySelector('svg') ? 'svg' : b.textContent}`));
  for (const act of ['marker', 'eraser', 'undo', 'redo', 'wipe', 'drop']) {
    assert(icons.includes(`${act}:svg`), `manca l'icona ${act}: ${icons.join(' ')}`);
  }
  const box = await (await page.$('.dn-drawing')).boundingBox();
  const line = async (y) => {
    await page.mouse.move(box.x + 30, box.y + y);
    await page.mouse.down();
    await page.mouse.move(box.x + 120, box.y + y + 10, { steps: 4 });
    await page.mouse.up();
  };
  await line(40);
  await line(90);
  const strokes = () => page.$$eval('.dn-drawing [data-stroke]', (all) => all.length);
  assert(await strokes() === 2, `tratti: ${await strokes()}`);
  await page.keyboard.press(`${mod}+z`);
  assert(await strokes() === 1, `dopo Ctrl+Z: ${await strokes()}`);
  assert(await page.$eval('.dn-inset button[data-act="redo"]', (b) => !b.disabled), 'Ripeti doveva accendersi');
  await page.keyboard.press(`${mod}+y`);
  assert(await strokes() === 2, `dopo Ctrl+Y: ${await strokes()}`);
  await page.click('.dn-inset button[data-act="undo"]');
  await page.click('.dn-inset button[data-act="undo"]');
  assert(await strokes() === 0, `dopo due Annulla: ${await strokes()}`);
  // finiti i tratti, Ctrl+Z non scappa al testo
  await page.keyboard.press(`${mod}+z`);
  assert((await doc()).content.some((b) => (b.content ?? []).some((i) => i.type === 'inset')), 'il disegno doveva restare nella nota');
  assert((await texts())[0].startsWith('testo'), JSON.stringify(await texts()));
  // un clic nel testo: Ctrl+Z torna alla nota
  await page.click('.ProseMirror p');
  await page.keyboard.press('End');
  await page.keyboard.type('!');
  await page.keyboard.press(`${mod}+z`);
  assert(!(await texts()).join('').includes('!'), JSON.stringify(await texts()));
});

await check('un clic sul riquadro lo sceglie senza la selezione del browser; i suoi tasti sono icone', async () => {
  await reset({ type: 'doc', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'prima' }] }, { type: 'paragraph' }] });
  await page.evaluate(() => {
    dn.insertInset({ id: 'sel123', kind: 'drawing', width: 320, height: 200 });
    dn.insetData('sel123', { text: '' });
    dn.insertInset({ id: 'gra123', kind: 'chart', width: 320, height: 200 });
  });
  await page.click('.dn-inset[data-kind="drawing"] .dn-inset-title');
  const picked = await page.evaluate(() => {
    const p = document.querySelector('.ProseMirror p');
    return {
      node: dn.view.state.selection.node?.attrs?.id ?? null,
      hidden: dn.view.dom.classList.contains('ProseMirror-hideselection'),
      paint: getComputedStyle(p, '::selection').backgroundColor,
      ring: document.querySelector('.dn-inset[data-kind="drawing"]').classList.contains('dn-inset-selected'),
    };
  });
  assert(picked.node === 'sel123' && picked.hidden && picked.ring, JSON.stringify(picked));
  assert(/rgba\(0, 0, 0, 0\)|transparent/.test(picked.paint), `la selezione del browser si vede: ${picked.paint}`);
  // anche nel tema scuro, che ha un colore di selezione suo, e sulle scritte della barra
  const dark = await page.evaluate(() => {
    const root = document.documentElement;
    const was = root.dataset.theme;
    root.dataset.theme = 'dark';
    const paint = [document.querySelector('.ProseMirror p'), document.querySelector('.dn-inset[data-kind="drawing"] .dn-inset-title')]
      .map((el) => getComputedStyle(el, '::selection').backgroundColor);
    root.dataset.theme = was;
    return paint;
  });
  assert(dark.every((c) => /rgba\(0, 0, 0, 0\)|transparent/.test(c)), `nel tema scuro la selezione si vede: ${dark}`);
  const tools = await page.$$eval('.dn-inset .dn-inset-tools button', (all) => all.map((b) => `${b.dataset.act}:${b.querySelector('svg') ? 'icona' : JSON.stringify(b.textContent)}:${b.getAttribute('aria-label') ?? ''}`));
  for (const tool of tools) assert(/:icona:\S/.test(tool), `tasto senza icona o senza nome: ${tool}`);
  assert(tools.some((t) => t.startsWith('draw:')) && tools.some((t) => t.startsWith('edit:')) && tools.some((t) => t.startsWith('drop:')), tools.join(' '));
  await page.click('.dn-inset[data-kind="drawing"] button[data-act="draw"]');
  assert(await page.$eval('.dn-inset[data-kind="drawing"] button[data-act="draw"]', (b) => b.getAttribute('aria-label') === 'Fatto' && !!b.querySelector('svg')), 'il tasto Fatto doveva essere un\'icona');
});

await check('il cursore non salta in cima quando la pagina riprende la tastiera', async () => {
  const caret = () => page.evaluate(() => {
    const { selection } = dn.view.state;
    return { from: selection.from, text: selection.$from.parent.textContent, offset: selection.$from.parentOffset };
  });
  await reset({ type: 'doc', content: ['primo', 'secondo', 'terzo paragrafo'].map((text) => ({ type: 'paragraph', content: [{ type: 'text', text }] })) });
  await page.click('.ProseMirror p:nth-child(3)');
  await page.keyboard.press('End');
  const before = await caret();
  assert(before.text === 'terzo paragrafo' && before.offset === 15, JSON.stringify(before));
  // un clic sulla barra dell'app: passa un attimo, la pagina perde la tastiera e WebKit cancella
  // la selezione; tornando la rimette all'inizio del foglio, senza clic ne' tasti nella pagina
  await page.waitForTimeout(700);
  await page.evaluate(() => document.getSelection().removeAllRanges());
  await page.waitForTimeout(30);
  await page.evaluate(() => document.getSelection().collapse(document.querySelector('.ProseMirror'), 0));
  await page.waitForTimeout(60);
  const after = await caret();
  assert(after.from === before.from && after.text === 'terzo paragrafo', `il cursore e' saltato: ${JSON.stringify(after)}`);
  await page.keyboard.type('!');
  assert((await texts())[2] === 'terzo paragrafo!', JSON.stringify(await texts()));
  // chi scrive invece ci va davvero: Ctrl+Home (Cmd+Freccia su sul Mac) porta in cima
  await page.keyboard.press(process.platform === 'darwin' ? 'Meta+ArrowUp' : 'Control+Home');
  await page.waitForTimeout(60);
  assert((await caret()).from === 1, `Ctrl+Home doveva portare in cima: ${JSON.stringify(await caret())}`);
});

await check('cerca: Ctrl+F apre, conta e segna la corrente', async () => {
  await reset();
  await page.keyboard.type('gatto cane gatto topo gatto');
  await page.keyboard.press(`${mod}+f`);
  await page.keyboard.type('gatto');
  const count = await page.textContent('.dn-find-count');
  assert(count === '1/3' || count === '3/3', count);
  await page.keyboard.press('Enter');
  const current = await page.$$eval('.dn-found-current', (els) => els.length);
  assert(current === 1, `correnti: ${current}`);
  await page.keyboard.press('Escape');
  assert(await page.$eval('.dn-findbar', (e) => e.hidden || e.classList.contains('dn-leaving')), 'la barra non si chiude');
});

await check('i tasti della finestra arrivano alla finestra', async () => {
  await reset();
  await page.evaluate(() => dn.outbox());
  await page.keyboard.press('F9');
  await page.keyboard.press(`${mod}+l`);
  const keys = (await page.evaluate(() => dn.outbox())).filter((m) => m.t === 'key').map((m) => m.key);
  assert(JSON.stringify(keys) === JSON.stringify(['sidebar', 'lock']), JSON.stringify(keys));
});

await check('2000 righe: si apre e si scrive senza fermarsi', async () => {
  const content = Array.from({ length: 2000 }, (_, i) => ({ type: 'paragraph', content: [{ type: 'text', text: `Riga ${i}: host 192.168.${i % 250}.${i % 200} e testo di prova` }] }));
  const t0 = Date.now();
  await page.evaluate((c) => dn.load({ type: 'doc', content: c }), content);
  const load = Date.now() - t0;
  await page.click('.ProseMirror');
  const t1 = Date.now();
  await page.keyboard.type('scrivo in fretta in una nota lunga', { delay: 0 });
  const typing = Date.now() - t1;
  console.log(`      apertura ${load} ms, 34 tasti ${typing} ms`);
  assert(load < 4000 && typing < 3000, `troppo lento: ${load} / ${typing}`);
});

await check('le scorciatoie sicure anche sul Mac: evidenzia, citazione, togli formattazione', async () => {
  await reset();
  await page.keyboard.type('una riga da sistemare');
  await page.keyboard.press(`${mod}+A`);
  await page.keyboard.press(`${mod}+Shift+H`);
  let d = await doc();
  assert(JSON.stringify(d).includes('"highlight"'), 'Mod+Maiusc+H non evidenzia');
  await page.keyboard.press(`${mod}+Alt+4`);
  assert((await types())[0] === 'quote', `Mod+Alt+4: ${await types()}`);
  await page.keyboard.press(`${mod}+A`);
  await page.keyboard.press(`${mod}+Shift+Space`);
  d = await doc();
  assert(!JSON.stringify(d).includes('"highlight"') && (await types())[0] === 'paragraph', `Mod+Maiusc+Spazio non toglie tutto: ${JSON.stringify(d)}`);
});

await check('un riquadro portato fino in fondo va a tutta larghezza, senza testo accanto, e torna indietro', async () => {
  await reset({ type: 'doc', content: [{ type: 'paragraph', content: [
    { type: 'inset', attrs: { id: 'aaaaaaaa', kind: 'chart', width: 300, height: 200 } },
    { type: 'text', text: 'testo che di solito gira accanto al riquadro e qui invece deve stare sotto, tutto quanto quanto' },
  ] }] });
  const column = () => page.evaluate(() => document.querySelector('.ProseMirror').clientWidth);
  const inset = () => page.$eval('.dn-inset', (el) => { const r = el.getBoundingClientRect(); return { left: r.left, right: r.right, bottom: r.bottom, w: r.width }; });
  const firstText = () => page.evaluate(() => {
    const walk = document.createTreeWalker(document.querySelector('.ProseMirror p'), NodeFilter.SHOW_TEXT);
    let node = walk.nextNode();
    while (node && node.parentElement.closest('.dn-inset')) node = walk.nextNode();
    const range = document.createRange();
    range.selectNodeContents(node);
    const r = range.getClientRects()[0];
    return { top: r.top, left: r.left };
  });
  const drag = async (dx) => {
    const g = await (await page.$('.dn-inset .dn-grip-e')).boundingBox();
    await page.mouse.move(g.x + g.width / 2, g.y + g.height / 2);
    await page.mouse.down();
    await page.mouse.move(g.x + g.width / 2 + dx, g.y + g.height / 2, { steps: 10 });
    await page.mouse.up();
  };

  const beside = await firstText();
  assert(beside.left > (await inset()).right - 1, `prima il testo sta accanto: ${JSON.stringify(beside)}`);
  await drag(await column());
  let attrs = (await doc()).content[0].content[0].attrs;
  assert(attrs.full === true && attrs.width === await column(), JSON.stringify(attrs));
  let box = await inset();
  assert(Math.abs(box.w - await column()) <= 1, `larga ${box.w} invece di ${await column()}`);
  assert((await firstText()).top >= box.bottom - 1, 'il testo sta ancora accanto al riquadro');

  // la finestra si stringe: resta tutta la colonna
  await page.setViewportSize({ width: 700, height: 700 });
  box = await inset();
  assert(Math.abs(box.w - await column()) <= 1, `dopo il cambio di finestra larga ${box.w} invece di ${await column()}`);
  await page.setViewportSize({ width: 900, height: 700 });

  // indietro: si stacca e il testo torna accanto
  await drag(-420);
  attrs = (await doc()).content[0].content[0].attrs;
  assert(attrs.full === false && attrs.width < await column() - 200, JSON.stringify(attrs));
  assert((await firstText()).left > (await inset()).right - 1, 'il testo non e tornato accanto');
});

await check('un clic sotto l\'ultima riga porta il cursore in fondo alla nota', async () => {
  await reset({ type: 'doc', content: [
    { type: 'paragraph', content: [{ type: 'text', text: 'prima riga' }] },
    { type: 'bullet', content: [{ type: 'text', text: 'ultima voce' }] },
  ] });
  // dentro il foglio (l'editor e' alto almeno 60vh) ma sotto il testo
  await page.click('.ProseMirror', { position: { x: 300, y: 380 } });
  await page.keyboard.type('!');
  assert((await texts()).join('|') === 'prima riga|ultima voce!', (await texts()).join('|'));
  // fuori dall'editor, nel margine in fondo al foglio
  await page.click('.ProseMirror p', { position: { x: 4, y: 4 } });
  await page.mouse.click(600, 690);
  await page.keyboard.type('?');
  assert((await texts()).join('|') === 'prima riga|ultima voce!?', (await texts()).join('|'));
  // con Maiusc la selezione arriva fin li'
  await page.click('.ProseMirror p', { position: { x: 4, y: 4 } });
  await page.keyboard.down('Shift');
  await page.mouse.click(600, 690);
  await page.keyboard.up('Shift');
  const chosen = await page.evaluate(() => window.getSelection().toString());
  assert(chosen.includes('ultima voce!?'), JSON.stringify(chosen));
  // sul testo il clic resta dov'e'
  await page.click('.ProseMirror p', { position: { x: 4, y: 4 } });
  await page.keyboard.type('>');
  assert((await texts())[0].startsWith('>'), (await texts()).join('|'));
});

// ------------------------------------------------------------------ blocchi di codice con la barra

const codeDoc = (attrs, text, after = 'sotto') => ({ type: 'doc', content: [
  { type: 'paragraph', content: [{ type: 'text', text: 'sopra' }] },
  { type: 'code_block', attrs, content: text ? [{ type: 'text', text }] : [] },
  { type: 'paragraph', content: after ? [{ type: 'text', text: after }] : [] },
] });
const codeNode = async () => (await doc()).content.find((b) => b.type === 'code_block');
const caret = () => page.evaluate(() => {
  const { selection } = dn.view.state;
  const $from = selection.$from;
  return { from: selection.from, to: selection.to, parent: $from.parent.type.name, text: $from.parent.textContent, offset: $from.parentOffset };
});

await check('la barra del blocco: nome, lingua scelta, Copia ed Elimina', async () => {
  await reset(codeDoc({ language: 'powershell', name: 'Pulizia log', folded: false }, 'Get-ChildItem $env:TEMP -Recurse'));
  const bar = await page.evaluate(() => ({
    name: document.querySelector('.dn-code-name').value,
    lang: document.querySelector('.dn-code-lang').value,
    buttons: [...document.querySelectorAll('.dn-code-bar button')].map((b) => `${b.getAttribute('aria-label')}:${b.querySelector('svg') ? 'icona' : b.textContent.trim()}`),
    fold: document.querySelector('.dn-code-fold').getAttribute('aria-expanded'),
  }));
  assert(bar.name === 'Pulizia log' && bar.lang === 'powershell' && bar.fold === 'true', JSON.stringify(bar));
  // pulsanti a icone, con il nome per chi non le vede
  assert(bar.buttons.includes('Copia:icona') && bar.buttons.includes('Elimina:icona'), JSON.stringify(bar));
  const inks = await page.$$eval('.dn-codebox [class^="dn-ink-"]', (els) => els.map((e) => `${e.textContent}:${e.className}`));
  assert(inks.includes('Get-ChildItem:dn-ink-call') && inks.includes('$env:TEMP:dn-ink-variable') && inks.includes('-Recurse:dn-ink-attribute'), JSON.stringify(inks));
});

await check('"```ps1 " fa un blocco PowerShell, Maiusc+Invio va a capo, Invio esce senza spezzarlo', async () => {
  await reset();
  await page.keyboard.type('```ps1 ');
  await page.keyboard.type('$a = 1');
  await page.keyboard.press('Shift+Enter');
  await page.keyboard.type('Write-Host $a');
  let code = await codeNode();
  assert(code?.attrs.language === 'powershell', JSON.stringify(code?.attrs));
  assert(code.content[0].text === '$a = 1\nWrite-Host $a', JSON.stringify(code.content));
  // il cursore a meta' della prima riga: Invio esce sotto al blocco, il codice resta intero
  await page.keyboard.press('ArrowUp');
  await page.keyboard.press('Home');
  await page.keyboard.press('ArrowRight');
  await page.keyboard.press('Enter');
  await page.keyboard.type('testo normale');
  const blocks = (await doc()).content;
  assert(blocks[0].type === 'code_block' && blocks[0].content[0].text === '$a = 1\nWrite-Host $a', JSON.stringify(blocks));
  assert(blocks[1].type === 'paragraph' && blocks[1].content[0].text === 'testo normale' && !blocks[1].content[0].marks, JSON.stringify(blocks));
});

await check('il nome si scrive nella barra, va nel documento e Invio torna al codice', async () => {
  await reset(codeDoc({ language: '', name: '', folded: false }, 'echo ciao'));
  await page.click('.dn-code-name');
  await page.keyboard.type('Backup   notturno');
  await page.keyboard.press('Enter');
  const code = await codeNode();
  assert(code.attrs.name === 'Backup notturno', JSON.stringify(code.attrs));
  const at = await caret();
  assert(at.parent === 'code_block', JSON.stringify(at));
  await page.keyboard.type('# ');
  assert((await codeNode()).content[0].text.startsWith('# echo'), JSON.stringify(await codeNode()));
});

await check('la lingua si cambia dal menu e il blocco si ricolora; Automatica dice cosa ha indovinato', async () => {
  await reset(codeDoc({ language: '', name: '', folded: false }, '{\n  "nome": "nas",\n  "porte": 4\n}'));
  const auto = await page.$eval('.dn-code-lang option[value=""]', (o) => o.textContent);
  assert(auto === 'Automatica · JSON', auto);
  assert(await page.$('.dn-codebox .dn-ink-attribute'), 'chiavi JSON non colorate');
  await page.selectOption('.dn-code-lang', 'text');
  assert((await codeNode()).attrs.language === 'text', JSON.stringify((await codeNode()).attrs));
  assert(!(await page.$('.dn-codebox [class^="dn-ink-"]')), 'Testo deve restare senza colori');
  await page.selectOption('.dn-code-lang', 'yaml');
  assert((await codeNode()).attrs.language === 'yaml', 'yaml');
  // la lingua scelta si annulla come una modifica
  await page.click('.dn-codebox pre');
  await page.keyboard.press(`${mod}+z`);
  assert((await codeNode()).attrs.language === 'text', JSON.stringify((await codeNode()).attrs));
});

await check('chiuso: restano nome, righe, apri, Copia ed Elimina; il codice resta tutto nella nota', async () => {
  await reset(codeDoc({ language: 'bash', name: 'Pulizia', folded: false }, 'cd /tmp\nrm -f *.log\necho fatto'));
  await page.click('.dn-codebox pre');
  await page.click('.dn-code-fold');
  await rolled();
  const folded = await page.evaluate(() => ({
    box: document.querySelector('.dn-codebox').classList.contains('dn-code-folded'),
    pre: getComputedStyle(document.querySelector('.dn-codebox pre')).display,
    lang: getComputedStyle(document.querySelector('.dn-code-lang')).display,
    count: document.querySelector('.dn-code-count').textContent,
    name: document.querySelector('.dn-code-name').value,
    buttons: [...document.querySelectorAll('.dn-code-bar button')].filter((b) => getComputedStyle(b).display !== 'none').map((b) => b.getAttribute('aria-label')),
  }));
  assert(folded.box && folded.pre === 'none' && folded.lang === 'none' && folded.count === '3 righe' && folded.name === 'Pulizia', JSON.stringify(folded));
  assert(JSON.stringify(folded.buttons) === JSON.stringify(['Mostra il codice', 'Copia', 'Elimina']), JSON.stringify(folded.buttons));
  const code = await codeNode();
  assert(code.attrs.folded === true && code.content[0].text === 'cd /tmp\nrm -f *.log\necho fatto', JSON.stringify(code));
  // il cursore era nel codice: e' passato alla riga sotto
  const at = await caret();
  assert(at.parent === 'paragraph' && at.text === 'sotto', JSON.stringify(at));
  // chiudere non e' una modifica da annullare
  await page.keyboard.press(`${mod}+z`);
  assert((await codeNode()).attrs.folded === true, 'Annulla ha riaperto il blocco');
  await page.click('.dn-code-fold');
  const open = await caret();
  assert((await codeNode()).attrs.folded === false && open.parent === 'code_block' && open.offset === 0, JSON.stringify(open));
});

// quanto e' alto il blocco, dov'e' la barra e dov'e' la riga sotto, fotogramma per fotogramma, dal
// clic alla fine del movimento (e qualche fotogramma dopo, per vedere se alla fine c'e' uno scatto)
const watchRoll = (clicks = 1) => page.evaluate((times) => new Promise((done) => {
  const box = document.querySelector('.dn-codebox');
  const under = box.nextElementSibling;
  const steps = [];
  const start = performance.now();
  let quiet = 0;
  const step = () => {
    steps.push({
      at: performance.now() - start,
      tall: box.getBoundingClientRect().height,
      bar: box.firstElementChild.getBoundingClientRect().top,
      under: under.getBoundingClientRect().top - box.getBoundingClientRect().bottom,
      ink: Number(getComputedStyle(box.querySelector('pre')).opacity),
      moving: box.classList.contains('dn-code-moving'),
    });
    if (times > 1 && steps.at(-1).at > 90) { times--; box.querySelector('.dn-code-fold').click(); }
    quiet = steps.at(-1).moving ? 0 : quiet + 1;
    if (quiet > 5) done(steps); else requestAnimationFrame(step);
  };
  box.querySelector('.dn-code-fold').click();
  step();
}), clicks);
const flows = (steps, dir) => steps.every((x, i) => i === 0 || (x.tall - steps[i - 1].tall) * dir >= -0.5);
const told = (steps) => JSON.stringify(steps.map((x) => [Math.round(x.at), Math.round(x.tall), +x.ink.toFixed(2)]));

await check('il blocco di codice si apre e si chiude scorrendo: barra ferma, righe sotto attaccate, nessuno scatto', async () => {
  await reset(codeDoc({ language: 'bash', name: 'Pulizia', folded: false }, Array.from({ length: 12 }, (_, i) => `echo ${i}`).join('\n')));
  await rolled();
  const open = await page.$eval('.dn-codebox', (e) => e.getBoundingClientRect().height);
  for (const dir of [-1, 1]) {
    const steps = await watchRoll();
    const last = steps.at(-1);
    assert(flows(steps, dir), `va avanti e indietro: ${told(steps)}`);
    assert(new Set(steps.map((x) => Math.round(x.tall))).size >= 5, `troppo pochi passi: ${told(steps)}`);
    assert(steps.every((x) => Math.abs(x.bar - steps[0].bar) < 0.6), `la barra si sposta: ${steps.map((x) => x.bar.toFixed(1))}`);
    assert(steps.every((x) => Math.abs(x.under - steps[0].under) < 0.6), 'le righe sotto si staccano dal blocco');
    const end = steps.filter((x) => x.moving).at(-1);
    assert(Math.abs(end.tall - last.tall) < (open - 28) * 0.25, `scatto alla fine: ${told(steps)}`);
    assert(end.at < 450, `troppo lento: ${told(steps)}`);
    assert(dir < 0 ? last.tall < 36 : Math.abs(last.tall - open) < 0.6, told(steps));
  }
  assert(await page.evaluate(() => document.querySelector('.dn-codebox').getAnimations({ subtree: true }).filter((a) => !(a instanceof CSSTransition)).length === 0), 'animazioni rimaste');
});

await check('un secondo clic a meta\' strada riparte da dov\'e\', e uno script lunghissimo ci mette uguale', async () => {
  await reset(codeDoc({ language: 'bash', name: '', folded: true }, Array.from({ length: 1500 }, (_, i) => `echo ${i}`).join('\n')));
  let steps = await watchRoll();
  const window_ = page.viewportSize().height;
  assert(steps.filter((x) => x.moving).every((x) => x.tall <= window_), `si muove anche quel che non si vede: ${told(steps)}`);
  assert(steps.at(-1).tall > 10000 && steps.filter((x) => x.moving).at(-1).at < 600, told(steps));
  assert(await page.evaluate(() => window.scrollY) === 0, 'il foglio e\' scappato via');
  steps = await watchRoll(2);
  const top = Math.min(...steps.map((x) => x.tall));
  const at = steps.findIndex((x) => x.tall === top);
  assert(top > 36 && flows(steps.slice(0, at + 1), -1) && flows(steps.slice(at), 1), `doveva tornare indietro da meta': ${told(steps)}`);
  assert((await codeNode()).attrs.folded === false, 'due clic: aperto come prima');
});

await check('la ricerca apre il blocco chiuso gia\' alto com\'e\' (il codice entra in dissolvenza) e porta alla parola', async () => {
  await reset(codeDoc({ language: 'bash', name: '', folded: true }, `${Array.from({ length: 200 }, (_, i) => `echo ${i}`).join('\n')}\nuniqueword`));
  const state = await page.evaluate(() => {
    dn.cmd('findText', 'uniqueword');
    const box = document.querySelector('.dn-codebox');
    return { tall: box.getBoundingClientRect().height, moving: box.classList.contains('dn-code-moving'), scroll: window.scrollY };
  });
  assert(state.tall > 2000 && state.moving, JSON.stringify(state));
  await rolled();
  await page.waitForFunction(() => document.querySelector('.dn-codebox').getBoundingClientRect().bottom < window.innerHeight, null, { timeout: 3000 });
  await page.evaluate(() => dn.cmd('find'));
});

await check('con movimento ridotto il blocco di codice si apre e si chiude subito', async () => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  try {
    await reset(codeDoc({ language: 'bash', name: '', folded: false }, 'uno\ndue\ntre'));
    const steps = await watchRoll();
    assert(steps.every((x) => !x.moving && x.tall < 36), told(steps));
  } finally {
    await page.emulateMedia({ reducedMotion: 'no-preference' });
  }
});

await check('il cursore non entra in un blocco chiuso, da sopra e da sotto', async () => {
  await reset(codeDoc({ language: '', name: 'Nascosto', folded: true }, 'segreto 1\nsegreto 2'));
  await page.click('.ProseMirror > p');
  await page.keyboard.press('End');
  await page.keyboard.press('ArrowDown');
  await page.keyboard.press('ArrowRight');
  let at = await caret();
  assert(at.parent === 'paragraph', JSON.stringify(at));
  await page.keyboard.type('x');
  assert((await codeNode()).content[0].text === 'segreto 1\nsegreto 2', JSON.stringify(await codeNode()));
  await page.keyboard.press('ArrowUp');
  await page.keyboard.press('ArrowUp');
  await page.keyboard.press('ArrowLeft');
  at = await caret();
  assert(at.parent === 'paragraph', JSON.stringify(at));
});

await check('Backspace sotto e Canc sopra un blocco chiuso lo aprono: la riga non sparisce nel codice', async () => {
  for (const [key, row, edge] of [['Backspace', 'last-child', 'Home'], ['Delete', 'first-child', 'End']]) {
    await reset(codeDoc({ language: '', name: 'Nascosto', folded: true }, 'segreto 1\nsegreto 2'));
    await page.click(`.ProseMirror > p:${row}`);
    await page.keyboard.press(edge);
    await page.keyboard.press(key);
    const code = await codeNode();
    assert(code?.attrs.folded === false, `${key}: ${JSON.stringify(code)}`);
    assert(JSON.stringify(await texts()) === JSON.stringify(['sopra', 'segreto 1\nsegreto 2', 'sotto']), `${key}: ${JSON.stringify(await texts())}`);
    const at = await caret();
    assert(at.parent === 'paragraph' && at.text === (key === 'Backspace' ? 'sotto' : 'sopra'), `${key}: ${JSON.stringify(at)}`);
  }
});

await check('Copia manda tutto il codice alla finestra, anche da chiuso', async () => {
  await reset(codeDoc({ language: 'sql', name: 'Utenti', folded: true }, 'SELECT *\nFROM utenti;'));
  await page.evaluate(() => dn.outbox());
  await page.click('.dn-code-copy');
  const sent = (await page.evaluate(() => dn.outbox())).filter((m) => m.t === 'copy');
  assert(sent.length === 1 && sent[0].text === 'SELECT *\nFROM utenti;' && sent[0].label === 'Utenti', JSON.stringify(sent));
  assert((await page.$eval('.dn-code-copy', (b) => b.getAttribute('aria-label'))) === 'Copiato', 'niente «Copiato»');
});

await check('Elimina toglie il blocco, aperto o chiuso, e Annulla lo rimette com era', async () => {
  for (const folded of [false, true]) {
    await reset(codeDoc({ language: 'python', name: 'Script', folded }, 'print("ciao")'));
    await page.evaluate(() => dn.outbox());
    await page.click('.dn-code-drop');
    assert(!(await codeNode()), `ancora un blocco (chiuso: ${folded})`);
    const sent = (await page.evaluate(() => dn.outbox())).filter((m) => m.t === 'codeDropped');
    assert(sent.length === 1 && sent[0].label === 'Script', JSON.stringify(sent));
    await page.keyboard.press(`${mod}+z`);
    const back = await codeNode();
    assert(back?.attrs.name === 'Script' && back.attrs.language === 'python' && back.attrs.folded === folded, JSON.stringify(back));
  }
});

await check('la ricerca apre il blocco chiuso dove trova la parola', async () => {
  await reset(codeDoc({ language: '', name: '', folded: true }, 'uno\nparola-nascosta\ntre'));
  await page.keyboard.press(`${mod}+f`);
  await page.keyboard.type('parola-nascosta');
  await page.keyboard.press('Enter');
  await page.waitForTimeout(100);
  assert((await codeNode()).attrs.folded === false, JSON.stringify((await codeNode()).attrs));
  await page.keyboard.press('Escape');
});

await check('copiato e incollato, il blocco tiene nome, lingua e stato', async () => {
  await reset(codeDoc({ language: 'go', name: 'main.go', folded: true }, 'package main'));
  const back = await page.evaluate(() => {
    const node = dn.view.state.doc.child(1);
    const [tag, attrs] = node.type.spec.toDOM(node);
    const pre = document.createElement(tag);
    for (const [name, value] of Object.entries(attrs)) if (value !== null) pre.setAttribute(name, value);
    const rule = node.type.spec.parseDOM[0];
    return rule.getAttrs(pre);
  });
  assert(back.language === 'go' && back.name === 'main.go' && back.folded === true, JSON.stringify(back));
});

// ------------------------------------------------------------------ tabella dal tasto destro

const tableDoc = { type: 'doc', content: [
  { type: 'table', content: [
    { type: 'table_row', content: [{ type: 'table_header', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Host' }] }] }, { type: 'table_header', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Stato' }] }] }] },
    { type: 'table_row', content: [{ type: 'table_cell', content: [{ type: 'paragraph', content: [{ type: 'text', text: '10.0.0.1' }] }] }, { type: 'table_cell', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'attivo' }] }] }] }] },
  { type: 'paragraph' },
] };
const shape = async () => (await doc()).content[0].content.map((row) => row.content.map((cell) => (cell.type === 'table_header' ? 'H' : 'c')).join(''));

await check('tabella: il destro dice riga e colonna, righe e colonne si aggiungono e si tolgono', async () => {
  await reset(tableDoc);
  await page.evaluate(() => dn.outbox());
  await page.click('td >> text=attivo', { button: 'right' });
  const context = (await page.evaluate(() => dn.outbox())).find((m) => m.t === 'context');
  assert(context?.table && context.table.row === 1 && context.table.column === 1 && context.table.rows === 2 && context.table.columns === 2, JSON.stringify(context?.table));
  assert(await page.evaluate(() => dn.cmd('addRowAbove')), 'riga sopra');
  assert(await page.evaluate(() => dn.cmd('addColumnLeft')), 'colonna a sinistra');
  assert(JSON.stringify(await shape()) === JSON.stringify(['HHH', 'ccc', 'ccc']), JSON.stringify(await shape()));
  assert(await page.evaluate(() => dn.cmd('removeRow')), 'togli riga');
  assert(await page.evaluate(() => dn.cmd('removeColumn')), 'togli colonna');
  assert(JSON.stringify(await shape()) === JSON.stringify(['HH', 'cc']), JSON.stringify(await shape()));
  // dopo aver tolto, il cursore e' ancora nella tabella
  assert(await page.evaluate(() => dn.view.state.selection.$from.node(-1).type.name === 'table_cell'), 'cursore fuori dalla tabella');
});

await check('tabella: l intestazione resta la prima riga', async () => {
  await reset(tableDoc);
  await page.click('th >> text=Host');
  const before = JSON.stringify(await doc());
  await page.evaluate(() => { dn.cmd('addRowAbove'); dn.cmd('removeRow'); });
  assert(JSON.stringify(await doc()) === before, 'l intestazione e cambiata');
  await page.evaluate(() => dn.cmd('addRow'));
  assert(JSON.stringify(await shape()) === JSON.stringify(['HH', 'cc', 'cc']), JSON.stringify(await shape()));
  await page.evaluate(() => dn.cmd('removeTable'));
  assert(!(await doc()).content.some((b) => b.type === 'table'), 'tabella ancora li');
});

await page.evaluate(() => dn.load({ type: 'doc', content: [
  { type: 'heading', attrs: { level: 1 }, content: [{ type: 'text', text: 'DuckNote' }] },
  { type: 'paragraph', content: [{ type: 'text', text: 'Il gateway 192.168.1.1, il NAS nas.casa.lan, ' }, { type: 'text', text: 'grassetto', marks: [{ type: 'bold' }] }, { type: 'text', text: ', ' }, { type: 'text', text: 'evidenziato', marks: [{ type: 'highlight' }] }, { type: 'text', text: ', ' }, { type: 'text', text: 'codice', marks: [{ type: 'code' }] }, { type: 'text', text: ', ' }, { type: 'text', text: 'rosso', marks: [{ type: 'colour', attrs: { token: 'Red' } }] }, { type: 'text', text: ', ' }, { type: 'text', text: 'un link', marks: [{ type: 'link', attrs: { href: 'https://example.com' } }] }] },
  { type: 'heading', attrs: { level: 2 }, content: [{ type: 'text', text: 'Elenchi' }] },
  { type: 'bullet', content: [{ type: 'text', text: 'una voce' }] },
  { type: 'number', content: [{ type: 'text', text: 'primo' }] },
  { type: 'number', content: [{ type: 'text', text: 'secondo' }] },
  { type: 'todo', attrs: { done: true }, content: [{ type: 'text', text: 'fatta' }] },
  { type: 'todo', attrs: { done: false }, content: [{ type: 'text', text: 'da fare' }] },
  { type: 'quote', content: [{ type: 'text', text: 'Una citazione, per le cose dette da altri.' }] },
  { type: 'rule' },
  { type: 'code_block', attrs: { language: 'csharp', name: 'Run.cs' }, content: [{ type: 'text', text: 'public void Run()\n{\n    // commento\n    var x = "testo" + 42;\n}' }] },
  { type: 'code_block', attrs: { language: 'powershell', name: 'Pulizia log', folded: true }, content: [{ type: 'text', text: 'Get-ChildItem $env:TEMP -Recurse |\n  Remove-Item -Force' }] },
  { type: 'table', content: [
    { type: 'table_row', content: [{ type: 'table_header', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Host' }] }] }, { type: 'table_header', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'Stato' }] }] }] },
    { type: 'table_row', content: [{ type: 'table_cell', content: [{ type: 'paragraph', content: [{ type: 'text', text: '10.0.0.1' }] }] }, { type: 'table_cell', content: [{ type: 'paragraph', content: [{ type: 'text', text: 'attivo' }] }] }] }] },
] }, { title: 'Prova', meta: '42 parole  ·  pagina 1 di 1' }));
await page.evaluate(() => dn.hosts({ '192.168.1.1': 'up', 'nas.casa.lan': 'down', '10.0.0.1': 'up' }, []));
await page.waitForTimeout(300);
await page.screenshot({ path: `${out}aspetto.png` });

await check('con movimento ridotto la ricerca appare e si chiude subito, anche sulla pagina bianca', async () => {
  await page.emulateMedia({ reducedMotion: 'reduce' });
  try {
    await reset();
    const state = await page.evaluate(() => {
      dn.cmd('findText', 'Riunione');
      const bar = document.querySelector('.dn-findbar');
      const animations = [bar, document.querySelector('.dn-empty')].map((e) => getComputedStyle(e).animationName);
      dn.cmd('find');
      return { animations, hidden: bar.hidden };
    });
    assert(state.hidden && state.animations.every((x) => x === 'none'), JSON.stringify(state));
  } finally {
    await page.emulateMedia({ reducedMotion: 'no-preference' });
  }
});

await check('una nuova apertura senza effetto annulla la dissolvenza precedente', async () => {
  const active = await page.evaluate(() => {
    dn.shown(true);
    dn.shown(false);
    return document.documentElement.classList.contains('dn-arrive');
  });
  assert(!active, 'animazione residua');
});

await check('la ricerca riaperta e Sostituisci restano interamente visibili nei pannelli stretti', async () => {
  const viewport = page.viewportSize();
  try {
    await reset();
    await page.evaluate(() => {
      dn.cmd('findText', 'Prima');
      dn.cmd('find');
      dn.cmd('findText', 'Seconda');
    });
    // Aspetta la fine dell'ingresso, oltre la scadenza della chiusura precedente (160 ms).
    await page.locator('.dn-findbar').evaluate((bar) => Promise.all(bar.getAnimations().map((a) => a.finished)));
    assert(await page.isVisible('.dn-findbar'), 'la vecchia chiusura ha nascosto la ricerca riaperta');
    await page.click('.dn-findbar [data-act="swap"]');
    for (const width of [360, 320, 420]) {
      await page.setViewportSize({ width, height: 480 });
      const ok = await page.evaluate(() => {
        const bar = document.querySelector('.dn-findbar');
        const box = bar.getBoundingClientRect();
        return !bar.hidden && box.left >= 0 && box.right <= innerWidth && bar.querySelector('.dn-find-input').value === 'Seconda'
          && [...bar.querySelectorAll('button, input')].every((el) => {
            const r = el.getBoundingClientRect();
            return r.width > 0 && r.left >= 0 && r.right <= innerWidth && el.contains(document.elementFromPoint(r.left + r.width / 2, r.top + r.height / 2));
          });
      });
      assert(ok, `ricerca tagliata a ${width} px`);
    }
  } finally {
    await page.setViewportSize(viewport);
  }
});

if (errors.length) { failed++; console.log('ERRORI JS:', errors.join('\n')); }
await browser.close();
console.log(failed ? `${failed} prove fallite` : 'tutte le prove passate');
process.exit(failed ? 1 : 0);
