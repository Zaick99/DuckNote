// Comprimere e nascondere: quello che la mappa mostra davvero. Un apparato compresso tiene sotto
// di se' (nell'albero di Disponi: da Internet in giu' lungo i cavi) una bolla col numero dei suoi
// apparati, quanti attivi e quanti spenti; un clic la riapre. Uno nascosto sparisce con tutto
// quello che ha sotto, finche' non si chiede di vedere i nascosti (allora tornano, sbiaditi).
//
// Comprimere e' una comodita' di chi guarda: si ricorda in questo computer, mappa per mappa, e
// si puo' fare anche in sola vista. Nascondere e' scritto nella mappa (si fa in modifica).

import { forest, under } from './layout.js';
import { sizeOf } from './model.js';

const KEY = 'dm-folds';

/** Oltre questo numero di apparati finali, con «Comprimi i gruppi grandi», un apparato si comprime da solo. */
export const AUTO_FOLD = 8;

/** Gli apparati che restano sempre in vista anche nei gruppi grandi: la rete e i server. */
const INFRASTRUCTURE = new Set(['internet', 'firewall', 'router', 'switch', 'ap', 'server', 'nas', 'hypervisor', 'ups']);

export const BUBBLE = { w: 168, h: 40, gap: 30 };

function read() {
  try {
    const raw = JSON.parse(localStorage.getItem(KEY) ?? 'null');
    if (raw && typeof raw === 'object' && raw.maps && typeof raw.maps === 'object') return { auto: raw.auto === true, maps: raw.maps };
  } catch { /* niente di ricordato, o un archivio rovinato */ }
  return { auto: false, maps: {} };
}

/**
 * Cosa e' compresso, per chi guarda: gli apparati compressi e quelli riaperti a mano, mappa per
 * mappa, e la soglia automatica (spenta di solito: su una mappa disegnata a mano niente sparisce
 * da se').
 */
export class Folds {
  constructor() {
    this.state = read();
    this.version = 0;
  }

  get auto() {
    return this.state.auto;
  }

  entry(mapId) {
    const raw = this.state.maps[mapId];
    return {
      folded: new Set(Array.isArray(raw?.folded) ? raw.folded.filter((id) => typeof id === 'string') : []),
      opened: new Set(Array.isArray(raw?.opened) ? raw.opened.filter((id) => typeof id === 'string') : []),
    };
  }

  /** Compresso a mano, o grande abbastanza con la soglia accesa (e non riaperto a mano). */
  isFolded(mapId, id, leaves = 0) {
    const entry = this.entry(mapId);
    if (entry.folded.has(id)) return true;
    if (entry.opened.has(id)) return false;
    return this.state.auto && leaves > AUTO_FOLD;
  }

  set(mapId, id, folded) {
    const entry = this.entry(mapId);
    entry.folded.delete(id);
    entry.opened.delete(id);
    if (folded) entry.folded.add(id);
    else entry.opened.add(id);
    this.write(mapId, entry);
  }

  /** Riapre tutto (anche quello compresso dalla soglia). */
  openAll(mapId, ids = []) {
    this.write(mapId, { folded: new Set(), opened: new Set(ids) });
  }

  setAuto(on) {
    this.state.auto = !!on;
    // accesa o spenta la soglia, contano di nuovo le scelte fatte a mano dopo
    for (const mapId of Object.keys(this.state.maps)) this.state.maps[mapId].opened = [];
    this.save();
  }

  write(mapId, entry) {
    if (entry.folded.size === 0 && entry.opened.size === 0) delete this.state.maps[mapId];
    else this.state.maps[mapId] = { folded: [...entry.folded], opened: [...entry.opened] };
    this.save();
  }

  save() {
    this.version++;
    try {
      localStorage.setItem(KEY, JSON.stringify(this.state));
    } catch { /* senza archivio la scelta vale finche' la pagina e' aperta */ }
  }
}

/**
 * Cosa mostra la mappa: shown (la mappa con solo gli apparati e i cavi in vista), ghost (gli
 * apparati nascosti mostrati sbiaditi), hidden (tutti i nascosti, anche quelli fuori vista),
 * bubbles (una per apparato compresso), folded (chi e' dentro una bolla) e tree (l'albero).
 */
export function visibility(map, folds, { showHidden = false, stateOf = () => 'none' } = {}) {
  const tree = forest(map);
  const hidden = new Set();
  for (const node of map.nodes) {
    if (!node.hide || hidden.has(node.id)) continue;
    hidden.add(node.id);
    for (const id of under(tree, node.id)) hidden.add(id);
  }

  const folded = new Set();
  const bubbles = [];
  for (const id of tree.order) {
    if (folded.has(id) || (hidden.has(id) && !showHidden)) continue;
    const kids = tree.children.get(id) ?? [];
    if (kids.length === 0) continue;
    // la soglia guarda gli apparati finali che non sono rete o server
    const leaves = kids.every((kid) => (tree.children.get(kid) ?? []).length === 0 && !INFRASTRUCTURE.has(tree.byId.get(kid)?.kind))
      ? kids.length
      : 0;
    if (!folds.isFolded(map.id, id, leaves)) continue;
    const below = under(tree, id).filter((other) => showHidden || !hidden.has(other));
    for (const other of under(tree, id)) folded.add(other);
    if (below.length === 0) continue;
    const node = tree.byId.get(id);
    let up = 0;
    let down = 0;
    for (const other of below) {
      const state = stateOf(tree.byId.get(other));
      if (state === 'up') up++;
      else if (state === 'down') down++;
    }
    bubbles.push({ id, node, count: below.length, up, down, ...bubbleRect(node, map.orient) });
  }

  const nodes = map.nodes.filter((node) => !folded.has(node.id) && (showHidden || !hidden.has(node.id)));
  const ids = new Set(nodes.map((node) => node.id));
  const links = map.links.filter((link) => ids.has(link.a) && ids.has(link.b));
  const ghost = new Set(showHidden ? nodes.filter((node) => hidden.has(node.id)).map((node) => node.id) : []);
  return { shown: { ...map, nodes, links }, ids, ghost, hidden, folded, bubbles, tree };
}

/** Dove sta la bolla di un apparato: sotto di lui, o alla sua destra se la mappa e' distesa. */
export function bubbleRect(node, orient = 'down') {
  const size = sizeOf(node);
  if (orient === 'right') {
    return { x: Math.round(node.x + size.w + BUBBLE.gap), y: Math.round(node.y + size.h / 2 - BUBBLE.h / 2), w: BUBBLE.w, h: BUBBLE.h };
  }
  return { x: Math.round(node.x + size.w / 2 - BUBBLE.w / 2), y: Math.round(node.y + size.h + BUBBLE.gap), w: BUBBLE.w, h: BUBBLE.h };
}
