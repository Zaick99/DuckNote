// I riquadri nel testo: immagini, grafici e disegni, con il testo che gli gira attorno.
// Nel documento c'e' solo il segnaposto (id, tipo, misura); i byte li tiene la nota e
// arrivano dal C# con dn.insetData(). I bordi si trascinano per cambiare la misura; il grafico
// si modifica dalla finestra di DuckNote, il disegno qui, a mano libera.
import { NodeSelection } from 'prosemirror-state';
import { chartSvg } from './chart.js';

const data = new Map();
const views = new Set();

// Il disegno su cui si sta lavorando: in modo Disegna e toccato per ultimo. Finche' c'e',
// Annulla e Ripeti (Cmd/Ctrl+Z, Cmd/Ctrl+Y, il menu Modifica) vanno ai suoi tratti.
let live = null;

export function liveDrawing() {
  return live && live.drawing && views.has(live) ? live : null;
}

/** Si torna al testo: Annulla e Ripeti tornano alla nota. */
export function leaveDrawing() { live = null; }

// le icone dei tasti del disegno, disegnate come le altre della barra (tratto, colore del testo)
const icon = (body) => `<svg viewBox="0 0 16 16" width="14" height="14" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true">${body}</svg>`;
const icons = {
  marker: icon('<path d="M3 13h5"/><path d="M5.5 10.5 11 5l2 2-5.5 5.5H5.5z"/><path d="m10 6 2 2"/>'),
  eraser: icon('<path d="M6 13h7"/><path d="m2.8 9.7 6-6a1.4 1.4 0 0 1 2 0l2.5 2.5a1.4 1.4 0 0 1 0 2L9.5 12.4 6 13H5L2.8 10.8a.8.8 0 0 1 0-1.1z"/><path d="m6.5 6 4 4"/>'),
  undo: icon('<path d="M5.5 4 2.5 7l3 3"/><path d="M2.5 7h7a3.5 3.5 0 0 1 0 7H7"/>'),
  redo: icon('<path d="m10.5 4 3 3-3 3"/><path d="M13.5 7h-7a3.5 3.5 0 0 0 0 7H9"/>'),
  wipe: icon('<path d="M3 4.5h10"/><path d="M6.5 4.5V3h3v1.5"/><path d="M4.5 4.5 5 13.5h6l.5-9"/>'),
  drop: icon('<path d="m4.5 4.5 7 7"/><path d="m11.5 4.5-7 7"/>'),
};
const apple = typeof navigator !== 'undefined' && /Mac|iPhone|iPad/.test(navigator.platform ?? '');
const undoKeys = apple ? '⌘Z' : 'Ctrl+Z';
const redoKeys = apple ? '⇧⌘Z' : 'Ctrl+Y';

export function setInsetData(id, value) {
  data.set(id, value);
  for (const view of views) if (view.node.attrs.id === id) view.render();
}

export function forgetInsets() {
  data.clear();
}

const titles = { picture: 'Immagine', chart: 'Grafico', drawing: 'Disegno' };
const least = { width: 120, height: 90 };
const most = { width: 1600, height: 1200 };
// il margine a destra di un riquadro col testo accanto (editor.css) e la striscia sotto cui il
// testo accanto non si legge piu' (qualche lettera per riga): allargato fin li', il riquadro va
// a tutta larghezza, come su Windows (InsetAddress.LeastText)
const gap = 14;
const leastText = 100;
// la barra del titolo con il suo filo, e i due fili della cornice: il resto e' il contenuto
const chrome = 29;

// ------------------------------------------------------------------ disegni

// il disegno di DuckNote multipiattaforma: tratti in JSON. Quello della versione WPF (ISF) qui
// non si sa leggere: resta nella nota, intatto, e si vede nella versione Windows.
export function readDrawing(text) {
  try {
    const parsed = JSON.parse(text);
    if (parsed && Array.isArray(parsed.strokes)) return parsed;
  } catch { /* non e' un disegno di questa versione */ }
  return null;
}

// i tratti si smussano: curve per i punti di mezzo, come una penna vera (uguale su Windows)
export function strokePath(points) {
  if (points.length < 2) return '';
  if (points.length <= 4) {
    let d = `M${points[0]},${points[1]}`;
    for (let i = 2; i < points.length; i += 2) d += ` L${points[i]},${points[i + 1]}`;
    return d;
  }
  let d = `M${points[0]},${points[1]}`;
  for (let i = 2; i < points.length - 2; i += 2) {
    const mx = Math.round(((points[i] + points[i + 2]) / 2) * 10) / 10;
    const my = Math.round(((points[i + 1] + points[i + 3]) / 2) * 10) / 10;
    d += ` Q${points[i]},${points[i + 1]} ${mx},${my}`;
  }
  const n = points.length;
  d += ` L${points[n - 2]},${points[n - 1]}`;
  return d;
}

// gli spessori delle penne (fine, media, grossa) e l'evidenziatore, come su Windows
const nibs = [1.6, 3.2, 7];
const nibNames = ['fine', 'media', 'grossa'];
const markerWidth = 12;

function strokeSvg(s, index) {
  const marker = !!s.h;
  const colour = marker ? 'Yellow' : (s.c || 'Label');
  return `<path data-stroke="${index}" d="${strokePath(s.p)}" fill="none" stroke="var(--c-${colour})" stroke-width="${s.w || (marker ? markerWidth : 2.2)}"${marker ? ' stroke-opacity="0.45" stroke-linecap="square"' : ' stroke-linecap="round"'} stroke-linejoin="round"/>`;
}

// ------------------------------------------------------------------ la cornice

export class InsetView {
  constructor(node, view, getPos, send) {
    this.node = node;
    this.view = view;
    this.getPos = getPos;
    this.send = send;
    this.pen = 'Label';
    this.nib = 0;
    this.tool = 'pen';
    this.history = [];
    this.future = [];
    this.dom = document.createElement('span');
    this.dom.className = 'dn-inset';
    this.dom.contentEditable = 'false';
    this.dom.innerHTML = `
      <span class="dn-inset-bar">
        <span class="dn-inset-title"></span>
        <span class="dn-inset-tools"></span>
      </span>
      <span class="dn-inset-body"></span>
      <span class="dn-inset-grip dn-grip-e" data-grip="e" title="Trascina per allargare"></span>
      <span class="dn-inset-grip dn-grip-s" data-grip="s" title="Trascina per allungare"></span>
      <span class="dn-inset-grip dn-grip-se" data-grip="se" title="Trascina per cambiare la misura"></span>`;
    this.body = this.dom.querySelector('.dn-inset-body');
    this.tools = this.dom.querySelector('.dn-inset-tools');
    this.dom.addEventListener('pointerdown', (e) => this.pointerDown(e));
    // i tasti non prendono il fuoco: resta all'editor, e con lui Cmd/Ctrl+Z e Cmd/Ctrl+Y
    this.dom.addEventListener('mousedown', (e) => { if (e.target.closest('button')) e.preventDefault(); });
    this.dom.addEventListener('click', (e) => this.click(e));
    this.dom.addEventListener('dblclick', (e) => { if (this.node.attrs.kind === 'chart') { e.preventDefault(); this.send({ t: 'insetEdit', id: this.node.attrs.id }); } });
    views.add(this);
    this.layout();
    this.render();
  }

  layout() {
    const full = !!this.node.attrs.full;
    this.dom.classList.toggle('dn-inset-full', full);
    this.dom.style.width = full ? '' : `${this.node.attrs.width}px`;
    this.dom.style.height = `${this.node.attrs.height}px`;
    this.dom.dataset.kind = this.node.attrs.kind;
    this.dom.querySelector('.dn-inset-title').textContent = titles[this.node.attrs.kind] ?? 'Riquadro';
    this.watch(full);
  }

  /** Quanto e' largo il contenuto: la misura scritta, o quella della colonna se a tutta larghezza. */
  span() {
    if (!this.node.attrs.full) return this.node.attrs.width;
    const real = Math.round(this.dom.getBoundingClientRect().width);
    return real >= least.width ? real : this.node.attrs.width;
  }

  /**
   * A tutta larghezza la misura la decide la colonna: quando cambia (la finestra, la barra dei
   * fogli) grafico e disegno si ridisegnano larghi quanto lei. L'immagine si adatta da sola.
   */
  watch(full) {
    if (!full || typeof ResizeObserver === 'undefined') {
      this.observer?.disconnect();
      this.observer = null;
      return;
    }
    if (this.observer) return;
    this.seen = 0;
    this.observer = new ResizeObserver(() => {
      const now = this.span();
      if (Math.abs(now - this.seen) < 1 || this.inking || this.node.attrs.kind === 'picture') return;
      this.seen = now;
      this.render();
    });
    this.observer.observe(this.dom);
  }

  render() {
    const kind = this.node.attrs.kind;
    const value = data.get(this.node.attrs.id);
    const buttons = [];
    if (kind === 'chart') buttons.push('<button data-act="edit" title="Modifica il grafico">Modifica</button>');
    if (kind === 'drawing' && (!value || readDrawing(value.text ?? '') || !value.text)) {
      buttons.push(`<button data-act="draw" class="${this.drawing ? 'dn-on' : ''}" title="Disegna a mano libera">${this.drawing ? 'Fatto' : 'Disegna'}</button>`);
      if (this.drawing) {
        const pen = this.tool === 'pen';
        for (const ink of ['Label', 'Red', 'Blue', 'Green', 'Orange']) {
          buttons.push(`<button data-act="ink" data-ink="${ink}" class="dn-ink ${pen && this.pen === ink ? 'dn-on' : ''}" style="--ink: var(--c-${ink})" title="Penna" aria-label="Penna ${ink}"></button>`);
        }
        buttons.push(`<button data-act="nib" class="dn-nib" title="Spessore: ${nibNames[this.nib]}" aria-label="Spessore della penna: ${nibNames[this.nib]}"><span style="--nib:${Math.max(2, nibs[this.nib])}px"></span></button>`);
        buttons.push(`<button data-act="marker" class="dn-tool ${this.tool === 'marker' ? 'dn-on' : ''}" title="Evidenziatore (di nuovo: torna la penna)" aria-label="Evidenziatore" aria-pressed="${this.tool === 'marker'}">${icons.marker}</button>`);
        buttons.push(`<button data-act="eraser" class="dn-tool ${this.tool === 'eraser' ? 'dn-on' : ''}" title="Gomma: tocca un tratto per toglierlo (di nuovo: torna la penna)" aria-label="Gomma" aria-pressed="${this.tool === 'eraser'}">${icons.eraser}</button>`);
        buttons.push('<span class="dn-tool-gap" aria-hidden="true"></span>');
        buttons.push(`<button data-act="undo" class="dn-tool" title="Annulla (${undoKeys})" aria-label="Annulla l'ultimo tratto" ${this.history.length ? '' : 'disabled'}>${icons.undo}</button>`);
        buttons.push(`<button data-act="redo" class="dn-tool" title="Ripeti (${redoKeys})" aria-label="Ripeti il tratto annullato" ${this.future.length ? '' : 'disabled'}>${icons.redo}</button>`);
        buttons.push(`<button data-act="wipe" class="dn-tool" title="Svuota il disegno (si può annullare)" aria-label="Svuota il disegno" ${(this.strokes ?? []).length ? '' : 'disabled'}>${icons.wipe}</button>`);
      }
    }
    buttons.push(`<button data-act="drop" class="dn-tool dn-inset-drop" title="Togli dalla nota (${undoKeys} lo rimette)" aria-label="Togli dalla nota">${icons.drop}</button>`);
    this.tools.innerHTML = buttons.join('');

    if (!value) {
      this.body.innerHTML = `<span class="dn-inset-note">${kind === 'drawing' ? 'Disegno vuoto: premi Disegna' : 'Caricamento…'}</span>`;
      return;
    }
    if (kind === 'picture') {
      this.body.innerHTML = `<img alt="Immagine" draggable="false" src="${value.src}">`;
    } else if (kind === 'chart') {
      this.body.innerHTML = chartSvg(value.text, this.span(), this.node.attrs.height - 26);
    } else {
      const drawing = value.text ? readDrawing(value.text) : { strokes: [] };
      if (!drawing) {
        this.body.innerHTML = '<span class="dn-inset-note">Disegno fatto con la versione per Windows: si vede e si modifica lì. Qui resta com\'è, intatto.</span>';
        return;
      }
      this.strokes = drawing.strokes;
      this.drawSvg();
    }
  }

  drawSvg() {
    // a tutta larghezza il foglio da disegno e' largo quanto la colonna, sempre in punti: i tratti
    // restano dove sono e lo spazio in piu' si puo' usare
    const w = this.span();
    const h = this.node.attrs.height - 26;
    this.box = w;
    // gli evidenziatori sotto, le penne sopra
    const all = (this.strokes ?? []).map((s, i) => [s, i]);
    const paths = [...all.filter(([s]) => s.h), ...all.filter(([s]) => !s.h)].map(([s, i]) => strokeSvg(s, i));
    this.body.innerHTML = `<svg class="dn-drawing ${this.drawing ? 'dn-drawing-live' : ''} ${this.tool === 'eraser' ? 'dn-erasing' : ''}" viewBox="0 0 ${w} ${h}" width="${w}" height="${h}" role="img" aria-label="Disegno, ${(this.strokes ?? []).length} tratti">${paths.join('')}</svg>`;
  }

  /** Prima di cambiare i tratti: la fotografia per «Annulla»; quel che era annullato non torna piu'. */
  remember() {
    this.history.push(this.snapshot());
    if (this.history.length > 100) this.history.shift();
    this.future = [];
  }

  snapshot() { return (this.strokes ?? []).map((s) => ({ ...s, p: [...s.p] })); }

  /** Toglie l'ultima modifica ai tratti (un tratto, la gomma, lo svuotamento). */
  undo() { return this.step(this.history, this.future); }

  /** Rimette l'ultima modifica annullata. */
  redo() { return this.step(this.future, this.history); }

  step(from, to) {
    if (!from.length) return false;
    to.push(this.snapshot());
    if (to.length > 100) to.shift();
    this.strokes = from.pop();
    this.drawSvg();
    this.saveDrawing();
    this.render();
    return true;
  }

  saveDrawing() {
    const text = JSON.stringify({ v: 1, strokes: this.strokes ?? [] });
    data.set(this.node.attrs.id, { text });
    this.send({ t: 'insetBytes', id: this.node.attrs.id, text });
  }

  click(e) {
    const button = e.target.closest('button');
    if (!button) {
      // un clic sul riquadro lo seleziona: Canc lo toglie, le frecce lo scavalcano
      if (!this.drawing) this.view.dispatch(this.view.state.tr.setSelection(NodeSelection.create(this.view.state.doc, this.getPos())));
      return;
    }
    e.preventDefault();
    const act = button.dataset.act;
    if (this.drawing) live = this;
    if (act === 'edit') this.send({ t: 'insetEdit', id: this.node.attrs.id });
    else if (act === 'drop') {
      const pos = this.getPos();
      this.view.dispatch(this.view.state.tr.delete(pos, pos + this.node.nodeSize));
      this.view.focus();
    } else if (act === 'draw') {
      this.drawing = !this.drawing;
      this.dom.classList.toggle('dn-inset-live', this.drawing);
      if (this.drawing) live = this;
      else if (live === this) live = null;
      this.render();
    } else if (act === 'ink') {
      this.pen = button.dataset.ink;
      this.tool = 'pen';
      this.render();
    } else if (act === 'nib') {
      this.nib = (this.nib + 1) % nibs.length;
      this.tool = 'pen';
      this.render();
    } else if (act === 'marker' || act === 'eraser') {
      this.tool = this.tool === act ? 'pen' : act;
      this.render();
    } else if (act === 'undo') {
      this.undo();
    } else if (act === 'redo') {
      this.redo();
    } else if (act === 'wipe') {
      if (!(this.strokes ?? []).length) return;
      this.remember();
      this.strokes = [];
      this.drawSvg();
      this.saveDrawing();
      this.render();
    }
  }

  pointerDown(e) {
    const grip = e.target.closest('[data-grip]')?.dataset.grip;
    if (grip) { this.resize(e, grip); return; }
    if (this.drawing) live = this;
    if (!this.drawing || !e.target.closest('.dn-drawing')) return;
    if (this.tool === 'eraser') { this.erase(e); return; }
    this.stroke(e);
  }

  /** La gomma: toglie il tratto toccato (e quelli su cui si passa tenendo premuto). */
  erase(e) {
    e.preventDefault();
    const hit = (ev) => {
      const target = document.elementFromPoint(ev.clientX, ev.clientY)?.closest?.('[data-stroke]');
      if (!target || !this.body.contains(target)) return;
      const index = Number(target.dataset.stroke);
      if (!Number.isInteger(index) || !this.strokes?.[index]) return;
      this.remember();
      this.strokes = this.strokes.filter((_, i) => i !== index);
      this.drawSvg();
      this.saveDrawing();
      this.render();
    };
    hit(e);
    const up = () => {
      window.removeEventListener('pointermove', hit);
      window.removeEventListener('pointerup', up);
    };
    window.addEventListener('pointermove', hit);
    window.addEventListener('pointerup', up);
  }

  /**
   * I bordi: a destra la larghezza, sotto l'altezza, l'angolo tutte e due. Portato fino in fondo
   * (accanto resterebbe una striscia in cui il testo non si legge) il riquadro va a tutta
   * larghezza: la colonna intera, con il testo sopra e sotto e mai accanto. Tornando indietro
   * si stacca e torna di fianco al testo.
   */
  resize(e, grip) {
    e.preventDefault();
    const startX = e.clientX;
    const startY = e.clientY;
    const { height } = this.node.attrs;
    const wasFull = !!this.node.attrs.full;
    const width = this.span();
    // la colonna del testo: il foglio non ha margini interni, li tiene la pagina
    const column = this.view.dom.clientWidth;
    const picture = this.node.attrs.kind === 'picture' ? this.body.querySelector('img') : null;
    let w = width;
    let h = height;
    let full = wasFull;
    const move = (ev) => {
      if (grip.includes('e')) {
        const wanted = width + ev.clientX - startX;
        full = wanted + gap + leastText > column;
        w = full ? column : Math.round(Math.min(Math.max(least.width, wanted), most.width));
      }
      if (grip.includes('s')) {
        h = Math.round(Math.min(Math.max(least.height, height + ev.clientY - startY), most.height));
      } else if (grip === 'e' && picture?.naturalWidth) {
        // un'immagine portata a tutta larghezza si allunga quanto serve per riempirla davvero
        h = full && !wasFull
          ? Math.round(Math.min(Math.max(least.height, chrome + ((column - 2) * picture.naturalHeight) / picture.naturalWidth), most.height))
          : height;
      }
      this.dom.classList.toggle('dn-inset-full', full);
      this.dom.style.width = full ? '' : `${w}px`;
      this.dom.style.height = `${h}px`;
    };
    const up = () => {
      window.removeEventListener('pointermove', move);
      window.removeEventListener('pointerup', up);
      if (w !== this.node.attrs.width || h !== height || full !== wasFull) {
        this.view.dispatch(this.view.state.tr.setNodeMarkup(this.getPos(), null, { ...this.node.attrs, width: w, height: h, full }));
      }
    };
    window.addEventListener('pointermove', move);
    window.addEventListener('pointerup', up);
  }

  stroke(e) {
    e.preventDefault();
    const svg = this.body.querySelector('svg');
    const box = svg.getBoundingClientRect();
    const scale = (this.box || this.node.attrs.width) / box.width;
    const point = (ev) => [Math.round((ev.clientX - box.left) * scale * 10) / 10, Math.round((ev.clientY - box.top) * scale * 10) / 10];
    const marker = this.tool === 'marker';
    const current = marker ? { c: 'Yellow', w: markerWidth, h: 1, p: point(e) } : { c: this.pen, w: nibs[this.nib], p: point(e) };
    this.remember();
    this.inking = true;
    this.strokes = [...(this.strokes ?? []), current];
    const path = document.createElementNS('http://www.w3.org/2000/svg', 'path');
    path.setAttribute('fill', 'none');
    path.setAttribute('stroke', `var(--c-${current.c})`);
    path.setAttribute('stroke-width', current.w);
    path.setAttribute('stroke-linecap', marker ? 'square' : 'round');
    path.setAttribute('stroke-linejoin', 'round');
    if (marker) path.setAttribute('stroke-opacity', '0.45');
    svg.appendChild(path);
    const move = (ev) => {
      current.p.push(...point(ev));
      path.setAttribute('d', strokePath(current.p));
    };
    const up = () => {
      window.removeEventListener('pointermove', move);
      window.removeEventListener('pointerup', up);
      this.inking = false;
      if (current.p.length < 4) current.p.push(current.p[0] + 0.1, current.p[1] + 0.1);
      this.drawSvg();
      this.saveDrawing();
      this.render();
    };
    window.addEventListener('pointermove', move);
    window.addEventListener('pointerup', up);
  }

  update(node) {
    if (node.type !== this.node.type || node.attrs.id !== this.node.attrs.id) return false;
    const resized = node.attrs.width !== this.node.attrs.width || node.attrs.height !== this.node.attrs.height
      || !!node.attrs.full !== !!this.node.attrs.full;
    this.node = node;
    this.layout();
    if (resized) this.render();
    return true;
  }

  selectNode() { this.dom.classList.add('dn-inset-selected'); }

  deselectNode() { this.dom.classList.remove('dn-inset-selected'); }

  stopEvent(e) {
    // dentro la cornice comandano i suoi pulsanti, le maniglie e il disegno, non l'editor
    return !!e.target.closest?.('button, [data-grip]') || (this.drawing && e.type.startsWith('pointer')) || (this.drawing && e.type.startsWith('mouse'));
  }

  ignoreMutation() { return true; }

  destroy() {
    this.observer?.disconnect();
    views.delete(this);
    if (live === this) live = null;
  }
}
