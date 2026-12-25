// Mouse, trackpad e penna sulla mappa. Un gesto per volta: spostare (apparati e zone), tirare
// un cavo, allargare una zona, selezionare col rettangolo, scorrere la vista. Sul vuoto si
// trascina la vista; con Maiuscole si seleziona col rettangolo.

import { GRID, centerOf, rectOf, bodyOf, sizeOf, membersOf, inside, portCell, linkAtPort, freePort, portLabel, portOf, zeroBased } from './model.js';

/** La presa a un capo di un cavo (null se quel capo non nomina una presa). */
function linkAtPortOf(map, linkId, end) {
  const link = map.links.find((one) => one.id === linkId);
  const node = link ? map.nodes.find((one) => one.id === link[end]) : null;
  return node ? portOf(node, end === 'a' ? link.pa : link.pb, zeroBased(map).get(node.id)) : null;
}
import { intersects, normalizeRect, moveSegment } from './geometry.js';
import { under } from './layout.js';
import { isMac, modKey } from '../common/dom.js';
import { stop } from '../common/motion.js';
import { L } from '../common/words.js';

const SNAP_GUIDE = 6;
const CLICK = 3;

const snap = (value) => Math.round(value / GRID) * GRID;

/** I lati di una scheda detti a parole, per i messaggi. */
const SIDE_WORDS = { top: L.T('da sopra'), bottom: L.T('da sotto'), left: L.T('da sinistra'), right: L.T('da destra') };

export class Pointer {
  /**
   * ui: { mode(): 'move'|'connect', focusSink(), closePopups(), kindPicker(x, y, choose),
   *       contextMenu(x, y, hit), inspect(field), changedView(), hint(text, tone),
   *       fold(id, folded?) (comprime o riapre i figli; senza folded li alterna) }
   */
  constructor(scene, store, ui) {
    this.scene = scene;
    this.store = store;
    this.ui = ui;
    this.drag = null;
    this.space = false;
    this.pinch = null;

    const el = scene.host;
    el.addEventListener('pointerdown', (e) => this.down(e));
    el.addEventListener('pointermove', (e) => this.move(e));
    el.addEventListener('pointerup', (e) => this.up(e));
    el.addEventListener('pointercancel', () => this.cancel());
    el.addEventListener('lostpointercapture', () => this.cancel(false));
    el.addEventListener('dblclick', (e) => this.double(e));
    el.addEventListener('wheel', (e) => this.wheel(e), { passive: false });
    el.addEventListener('contextmenu', (e) => this.context(e));
    // il pizzico del trackpad nel WebKit del Mac arriva come gesto, non come rotella
    el.addEventListener('gesturestart', (e) => {
      e.preventDefault();
      this.pinch = this.scene.view.k;
    });
    el.addEventListener('gesturechange', (e) => {
      e.preventDefault();
      if (this.pinch == null) return;
      stop(this.scene, 'view');
      this.scene.zoomAt(e.clientX, e.clientY, (this.pinch * e.scale) / this.scene.view.k);
      this.ui.changedView();
    });
    el.addEventListener('gestureend', (e) => {
      e.preventDefault();
      this.pinch = null;
    });
  }

  get busy() {
    return this.drag != null;
  }

  hit(event) {
    return this.hitOn(event.target instanceof Element ? event.target : null);
  }

  /**
   * Cosa c'e' sotto un punto dello schermo. Il doppio clic e il destro arrivano all'elemento che
   * ha catturato il puntatore (la tela), non a quello sotto: si guarda dove si e' cliccato.
   */
  hitAt(clientX, clientY) {
    return this.hitOn(document.elementFromPoint(clientX, clientY));
  }

  hitOn(target) {
    const item = target?.closest('[data-type]');
    if (!item || !this.scene.host.contains(item)) return { type: 'empty' };
    return {
      type: item.dataset.type,
      id: item.dataset.id,
      part: target.closest('[data-part]')?.dataset.part ?? null,
      corner: target.closest('[data-corner]')?.dataset.corner ?? null,
    };
  }

  /** Gli apparati e le zone che si muovono insieme: i selezionati, e chi sta nelle zone scelte. */
  moving() {
    const ids = new Set();
    for (const id of this.store.sel) if (['node', 'zone'].includes(this.store.typeOf(id))) ids.add(id);
    for (const zone of this.store.selected('zone')) for (const node of membersOf(this.store.map, zone)) ids.add(node.id);
    // un apparato compresso si porta dietro quelli della sua bolla: riaperta, sono ancora sotto di lui
    const seen = this.scene.visible();
    for (const bubble of seen.bubbles) if (ids.has(bubble.id)) for (const other of under(seen.tree, bubble.id)) ids.add(other);
    const items = new Map();
    for (const id of ids) {
      const item = this.store.find(id);
      items.set(id, { x: item.x, y: item.y });
    }
    return items;
  }

  down(event) {
    this.ui.closePopups();
    if (event.button === 2) return;
    this.ui.focusSink();
    stop(this.scene, 'view');
    const world = this.scene.toWorld(event.clientX, event.clientY);
    const hit = this.hit(event);
    const additive = event.shiftKey || modKey(event);

    // lo strumento Zona: il prossimo trascinamento disegna una zona, ovunque parta
    if (this.ui.mode() === 'zone' && event.button === 0 && !this.space && !this.store.readonly) {
      this.start(event, { type: 'zone', from: world, moved: false });
      return;
    }

    // la bolla di un apparato compresso: un clic la riapre
    if (hit.type === 'bubble' && event.button === 0 && !this.space) {
      this.start(event, { type: 'bubble', id: hit.id, x: event.clientX, y: event.clientY, moved: false });
      return;
    }

    // col tasto centrale si trascina la vista; un clic centrale su un apparato comprime o riapre i suoi figli
    if (event.button === 1 || this.space || (hit.type === 'empty' && !event.shiftKey)) {
      this.start(event, {
        type: 'pan',
        x: event.clientX,
        y: event.clientY,
        view: { ...this.scene.view },
        moved: false,
        clear: hit.type === 'empty' && event.button === 0 && !this.space,
        fold: event.button === 1 && (hit.type === 'node' || hit.type === 'bubble') ? hit.id : null,
      });
      return;
    }
    if (event.button !== 0) return;

    if (hit.type === 'empty') {
      this.start(event, { type: 'marquee', from: world, base: new Set(this.store.sel), moved: false });
      return;
    }

    // una presa del pannello: da li' parte sempre un cavo (l'apparato si sposta prendendolo
    // altrove); se la porta ha gia' il suo cavo, e' quel cavo che si stacca e si ricollega
    const jackEl = hit.type === 'node' && !this.store.readonly ? event.target.closest?.('.dm-jack') : null;
    if (jackEl) {
      const port = { kind: jackEl.dataset.kind, n: Number(jackEl.dataset.port) };
      const existing = linkAtPort(this.store.map, hit.id, port.kind, port.n);
      this.start(event, { type: 'plug', from: hit.id, port, existing, at: world, moved: false });
      jackEl.classList.add('plug-from');
      return;
    }

    if (hit.type === 'node' && (hit.part === 'handle' || this.ui.mode() === 'connect')) {
      if (this.store.readonly) return;
      this.start(event, { type: 'connect', from: hit.id, at: world, moved: false });
      return;
    }

    // un capo del cavo scelto, come su draw.io: si porta su un'altra presa, un altro lato o un
    // altro apparato
    if (hit.type === 'end' && !this.store.readonly && (hit.part === 'a' || hit.part === 'b')) {
      const link = this.store.find(hit.id);
      if (link) {
        this.start(event, { type: 'reend', id: link.id, end: hit.part, from: link[hit.part], existing: { link, end: hit.part }, at: world, moved: false });
        this.scene.host.classList.add('plugging');
      }
      return;
    }

    // la maniglia di un tratto del cavo scelto: il tratto si sposta, il percorso diventa a mano
    if (hit.type === 'bend' && !this.store.readonly) {
      const entry = this.scene.layout?.entries.find((one) => one.link.id === hit.id);
      const seg = Number(hit.part);
      if (entry?.points && Number.isInteger(seg) && seg < entry.points.length - 1) {
        const p = entry.points[seg];
        const q = entry.points[seg + 1];
        const sides = entry.route?.ends ? { a: entry.route.ends.a.side, b: entry.route.ends.b.side } : null;
        this.start(event, { type: 'bend', id: hit.id, seg, sides, base: entry.points.map((pt) => ({ ...pt })), horizontal: Math.abs(p.y - q.y) < 0.5, at: world, moved: false });
      }
      return;
    }

    if (hit.type === 'zone' && hit.part === 'grip' && !this.store.readonly) {
      if (!this.store.sel.has(hit.id)) this.store.select([hit.id]);
      const zone = this.store.find(hit.id);
      this.start(event, { type: 'resize', id: hit.id, corner: hit.corner, from: world, rect: { x: zone.x, y: zone.y, w: zone.w, h: zone.h }, moved: false });
      return;
    }

    // un clic su un oggetto: selezione (Maiuscole o Cmd aggiungono e tolgono)
    const wasSelected = this.store.sel.has(hit.id);
    if (additive) this.store.toggle(hit.id);
    else if (!wasSelected) this.store.select([hit.id]);

    // in sola lettura un apparato non si sposta: trascinarlo sposta la vista
    if (this.store.readonly && !additive) {
      this.start(event, { type: 'pan', x: event.clientX, y: event.clientY, view: { ...this.scene.view }, moved: false, clear: false });
      return;
    }
    if (hit.type === 'link' || this.store.readonly || !this.store.sel.has(hit.id)) {
      this.start(event, { type: 'none' });
      return;
    }
    const items = this.moving();
    const carried = new Map(this.store.map.links
      .filter((link) => link.points?.length && items.has(link.a) && items.has(link.b))
      .map((link) => [link.id, link.points.map((pt) => ({ ...pt }))]));
    this.start(event, { type: 'move', from: world, items, carried, primary: hit.id, moved: false, collapse: wasSelected && !additive });
  }

  start(event, drag) {
    this.drag = { ...drag, pointer: event.pointerId };
    try {
      this.scene.host.setPointerCapture(event.pointerId);
    } catch { /* un puntatore gia' andato */ }
  }

  move(event) {
    const drag = this.drag;
    if (!drag || drag.pointer !== event.pointerId) return;
    const world = this.scene.toWorld(event.clientX, event.clientY);
    const k = this.scene.view.k;

    switch (drag.type) {
      case 'pan': {
        const dx = event.clientX - drag.x;
        const dy = event.clientY - drag.y;
        if (!drag.moved && Math.hypot(dx, dy) < CLICK) return;
        drag.moved = true;
        this.scene.host.classList.add('panning');
        this.scene.setView(drag.view.x + dx, drag.view.y + dy, drag.view.k);
        break;
      }
      case 'move': {
        let dx = world.x - drag.from.x;
        let dy = world.y - drag.from.y;
        if (!drag.moved && Math.hypot(dx, dy) * k < CLICK) return;
        if (!drag.moved) {
          drag.moved = true;
          this.store.begin();
          this.scene.host.classList.add('dragging');
          this.scene.quick = true;
          drag.held = this.store.held(drag.items);
        }
        const primary = drag.items.get(drag.primary) ?? drag.items.values().next().value;
        const guides = [];
        if (!event.altKey && primary) {
          dx = snap(primary.x + dx) - primary.x;
          dy = snap(primary.y + dy) - primary.y;
          const aligned = this.align(drag, primary, dx, dy, k);
          dx = aligned.dx;
          dy = aligned.dy;
          guides.push(...aligned.guides);
        }
        const positions = new Map();
        for (const [id, from] of drag.items) positions.set(id, { x: from.x + dx, y: from.y + dy });
        for (const [id, points] of drag.carried ?? []) {
          const link = this.store.find(id);
          if (link) link.points = points.map((pt) => ({ x: pt.x + dx, y: pt.y + dy }));
        }
        this.store.moveTo(positions, drag.held);
        this.scene.guides(guides);
        break;
      }
      case 'connect': {
        if (!drag.moved && Math.hypot(world.x - drag.at.x, world.y - drag.at.y) * k < CLICK) return;
        drag.moved = true;
        const source = this.store.node(drag.from);
        const aim = this.show(drag, event);
        const end = this.aimPoint(aim, world);
        this.scene.wire(edgeToward(source, end), end);
        break;
      }
      case 'reend': {
        if (!drag.moved && Math.hypot(world.x - drag.at.x, world.y - drag.at.y) * k < CLICK) return;
        drag.moved = true;
        const aim = this.show(drag, event);
        const entry = this.scene.layout?.entries.find((one) => one.link.id === drag.id);
        const far = entry?.route?.ends?.[drag.end === 'a' ? 'b' : 'a']?.point;
        if (far) this.scene.wire(far, this.aimPoint(aim, world));
        break;
      }
      case 'zone': {
        if (!drag.moved && Math.hypot(world.x - drag.from.x, world.y - drag.from.y) * k < CLICK) return;
        drag.moved = true;
        this.scene.marquee(normalizeRect(snap(drag.from.x), snap(drag.from.y), snap(world.x), snap(world.y)), 'zone');
        break;
      }
      case 'plug': {
        if (!drag.moved && Math.hypot(world.x - drag.at.x, world.y - drag.at.y) * k < CLICK) return;
        if (!drag.moved) {
          drag.moved = true;
          this.scene.host.classList.add('plugging');
        }
        const aim = this.show(drag, event);
        const start = this.jackPoint(drag.from, drag.port) ?? centerOf(this.store.node(drag.from));
        this.scene.wire(start, this.aimPoint(aim, world));
        break;
      }
      case 'bend': {
        if (!drag.moved && Math.hypot(world.x - drag.at.x, world.y - drag.at.y) * k < CLICK) return;
        if (!drag.moved) {
          drag.moved = true;
          this.store.begin();
          this.scene.host.classList.add('bending');
        }
        const at = event.altKey ? (drag.horizontal ? world.y : world.x) : snap(drag.horizontal ? world.y : world.x);
        const route = moveSegment(drag.base, drag.seg, at, drag.sides);
        const link = this.store.find(drag.id);
        if (link) {
          // i capi li rimette la mappa dove sono gli apparati: si tengono i punti di mezzo
          link.points = route.slice(1, -1).map((pt) => ({ x: Math.round(pt.x), y: Math.round(pt.y) }));
          this.store.emit('map');
        }
        break;
      }
      case 'bubble':
        if (!drag.moved && Math.hypot(event.clientX - drag.x, event.clientY - drag.y) >= CLICK) drag.moved = true;
        break;
      case 'marquee': {
        if (!drag.moved && Math.hypot(world.x - drag.from.x, world.y - drag.from.y) * k < CLICK) return;
        drag.moved = true;
        const rect = normalizeRect(drag.from.x, drag.from.y, world.x, world.y);
        this.scene.marquee(rect);
        const ids = new Set(drag.base);
        // solo quello che si vede: chi sta in una bolla o e' nascosto non si prende col rettangolo
        for (const node of this.store.map.nodes) if (this.scene.isShown(node.id) && intersects(rect, rectOf(node))) ids.add(node.id);
        for (const zone of this.store.map.zones) {
          if (rect.x <= zone.x && rect.y <= zone.y && rect.x + rect.w >= zone.x + zone.w && rect.y + rect.h >= zone.y + zone.h) ids.add(zone.id);
        }
        this.store.select([...ids]);
        break;
      }
      case 'resize': {
        const dx = world.x - drag.from.x;
        const dy = world.y - drag.from.y;
        if (!drag.moved && Math.hypot(dx, dy) * k < CLICK) return;
        if (!drag.moved) {
          drag.moved = true;
          this.store.begin();
          this.scene.quick = true;
        }
        const r = drag.rect;
        let x0 = r.x;
        let y0 = r.y;
        let x1 = r.x + r.w;
        let y1 = r.y + r.h;
        if (drag.corner.includes('w')) x0 = Math.min(x1 - 160, snap(r.x + dx));
        if (drag.corner.includes('e')) x1 = Math.max(x0 + 160, snap(r.x + r.w + dx));
        if (drag.corner.includes('n')) y0 = Math.min(y1 - 96, snap(r.y + dy));
        if (drag.corner.includes('s')) y1 = Math.max(y0 + 96, snap(r.y + r.h + dy));
        const zone = this.store.find(drag.id);
        Object.assign(zone, { x: x0, y: y0, w: x1 - x0, h: y1 - y0 });
        this.store.emit('map');
        break;
      }
      default:
        break;
    }
  }

  /**
   * Le guide: il centro (o un bordo) dell'apparato trascinato che si allinea a quello di un
   * altro apparato fermo, entro 6 pixel dello schermo, ci si aggancia e la linea si vede.
   */
  align(drag, primary, dx, dy, k) {
    const threshold = SNAP_GUIDE / k;
    const size = sizeOf(primary);
    const cx = primary.x + dx + size.w / 2;
    const cy = primary.y + dy + size.h / 2;
    let bestX = null;
    let bestY = null;
    for (const node of this.store.map.nodes) {
      if (drag.items.has(node.id) || !this.scene.isShown(node.id)) continue;
      const other = sizeOf(node);
      const ox = node.x + other.w / 2;
      const oy = node.y + other.h / 2;
      if (Math.abs(ox - cx) < threshold && (!bestX || Math.abs(ox - cx) < Math.abs(bestX.ox - cx))) bestX = { ox, node };
      if (Math.abs(oy - cy) < threshold && (!bestY || Math.abs(oy - cy) < Math.abs(bestY.oy - cy))) bestY = { oy, node };
    }
    const guides = [];
    if (bestX) {
      dx += bestX.ox - cx;
      const ys = [bestX.node.y, bestX.node.y + sizeOf(bestX.node).h, primary.y + dy, primary.y + dy + size.h];
      guides.push({ x1: bestX.ox, x2: bestX.ox, y1: Math.min(...ys) - 12, y2: Math.max(...ys) + 12 });
    }
    if (bestY) {
      dy += bestY.oy - cy;
      const xs = [bestY.node.x, bestY.node.x + sizeOf(bestY.node).w, primary.x + dx, primary.x + dx + size.w];
      guides.push({ y1: bestY.oy, y2: bestY.oy, x1: Math.min(...xs) - 12, x2: Math.max(...xs) + 12 });
    }
    return { dx, dy, guides };
  }

  /** La presa di un apparato sulla tela (l'elemento), per illuminarla durante il gesto. */
  jackEl(nodeId, port) {
    return this.scene.host.querySelector(`[data-type="node"][data-id="${nodeId}"] .dm-jack[data-kind="${port.kind}"][data-port="${port.n}"]`);
  }

  /** Il centro di una presa in coordinate della mappa. */
  jackPoint(nodeId, port) {
    const node = this.store.node(nodeId);
    const cell = node ? portCell(node, port.n, port.kind) : null;
    return cell ? { x: node.x + cell.cx, y: node.y + cell.cy } : null;
  }

  /** Una sola presa illuminata per volta per ogni ruolo (partenza, arrivo libero, arrivo occupato). */
  mark(el, role) {
    for (const old of this.scene.host.querySelectorAll('.plug-ok, .plug-busy')) {
      if (old !== el || !old.classList.contains(role)) old.classList.remove('plug-ok', 'plug-busy');
    }
    if (el) el.classList.add(role);
  }

  /**
   * Dove andrebbe il capo se si lasciasse qui: l'apparato sotto il puntatore (non quello di
   * partenza), la sua presa se si e' sopra una presa (e se e' gia' occupata da un altro cavo),
   * altrimenti il lato vicino al puntatore, come i punti di aggancio di draw.io: sul bordo il
   * capo si fissa a quel lato, nel mezzo della scheda resta libero e va sul lato rivolto
   * all'altro apparato.
   */
  aim(drag, clientX, clientY) {
    const none = { node: null, jack: null, port: null, busy: false, side: null };
    const under = document.elementFromPoint(clientX, clientY);
    const nodeEl = under?.closest?.('[data-type="node"]');
    const node = nodeEl && this.scene.host.contains(nodeEl) ? nodeEl.dataset.id : null;
    const other = drag.existing ? drag.existing.link[drag.existing.end === 'a' ? 'b' : 'a'] : null;
    // un cavo nuovo va verso un altro apparato; uno gia' collegato puo' cambiare porta anche sullo stesso
    if (!node || (node === drag.from && !drag.existing) || node === other) return none;
    const jack = under.closest('.dm-jack');
    if (!jack || !nodeEl.contains(jack)) return { ...none, node, side: this.sideAt(node, clientX, clientY) };
    const port = { kind: jack.dataset.kind, n: Number(jack.dataset.port) };
    const taken = linkAtPort(this.store.map, node, port.kind, port.n);
    return { ...none, node, jack, port, busy: !!taken && taken.link.id !== drag.existing?.link.id };
  }

  /** Il lato della scheda vicino al puntatore, entro una fascia lungo il bordo; nel mezzo, nessuno. */
  sideAt(id, clientX, clientY) {
    const node = this.store.node(id);
    if (!node) return null;
    const body = bodyOf(node);
    const at = this.scene.toWorld(clientX, clientY);
    const band = Math.min(26 / this.scene.view.k, body.w / 3, body.h / 3);
    const near = [['top', at.y - body.y], ['bottom', body.y + body.h - at.y], ['left', at.x - body.x], ['right', body.x + body.w - at.x]]
      .sort((p, q) => p[1] - q[1])[0];
    return near[1] <= band ? near[0] : null;
  }

  /** Mentre si tira un capo: l'apparato d'arrivo, la sua presa (libera o no) o il suo lato. */
  show(drag, event) {
    const aim = this.aim(drag, event.clientX, event.clientY);
    this.scene.setTarget(aim.node);
    this.mark(aim.jack, aim.busy ? 'plug-busy' : 'plug-ok');
    this.scene.side(aim.node, aim.side);
    return aim;
  }

  /** Il punto dove arriverebbe il capo: la presa, il mezzo del lato, il centro dell'apparato o il puntatore. */
  aimPoint(aim, world) {
    if (aim.port) return this.jackPoint(aim.node, aim.port) ?? world;
    const node = aim.node ? this.store.node(aim.node) : null;
    if (!node) return world;
    if (!aim.side) return centerOf(node);
    const body = bodyOf(node);
    return {
      top: { x: body.x + body.w / 2, y: body.y },
      bottom: { x: body.x + body.w / 2, y: body.y + body.h },
      left: { x: body.x, y: body.y + body.h / 2 },
      right: { x: body.x + body.w, y: body.y + body.h / 2 },
    }[aim.side];
  }

  /**
   * Lasciato il cavo tirato da un apparato (dalla maniglia, o nel modo Collega): su una presa il
   * capo occupa quella porta, sul bordo si fissa a quel lato, nel mezzo resta libero e va sul
   * lato rivolto all'altro apparato. Vale per tutti, anche per la nuvola di Internet.
   */
  connect(drag, aim) {
    const map = this.store.map;
    const source = this.store.node(drag.from);
    const target = this.store.node(aim.node);
    if (!source || !target) return;
    if (aim.busy) {
      this.ui.hint(L.T`${aim.port.kind === 'cage' ? L.T('La SFP') : L.T('La porta')} ${aim.port.n} di ${target.name || L.T('quell\'apparato')} è già occupata: ogni porta tiene un cavo.`, 'crit');
      return;
    }
    const extra = aim.port ? { pb: portLabel(map, target, aim.port.kind, aim.port.n) } : { sb: aim.side ?? '' };
    const link = this.store.addLink(drag.from, aim.node, extra);
    if (!link) return;
    this.store.select([link.id]);
    if (aim.port) {
      this.flash([[aim.node, aim.port]]);
      this.ui.hint(L.T`Collegati: ${source.name || L.T('un apparato')} e ${aim.port.kind === 'cage' ? L.T('la SFP') : L.T('la porta')} ${aim.port.n} di ${target.name || L.T('un apparato')}.`, 'ok');
    } else if (aim.side) {
      this.ui.hint(L.T`Collegati: il cavo entra in ${target.name || L.T('quell\'apparato')} ${SIDE_WORDS[aim.side]}, e ci resta.`, 'ok');
    }
  }

  /**
   * Lasciato il capo di un cavo scelto, come su draw.io: su una presa occupa quella porta, sul
   * bordo di un apparato si fissa a quel lato, nel mezzo torna libero (lato rivolto all'altro
   * apparato). Nel vuoto resta dov'era.
   */
  reend(drag, aim) {
    const link = this.store.find(drag.id);
    if (!link || !aim.node) return;
    const target = this.store.node(aim.node);
    if (aim.busy) {
      this.ui.hint(L.T`${aim.port.kind === 'cage' ? L.T('La SFP') : L.T('La porta')} ${aim.port.n} di ${target.name || L.T('quell\'apparato')} è già occupata: ogni porta tiene un cavo.`, 'crit');
      return;
    }
    const end = drag.end;
    const same = aim.node === link[end];
    const patch = { [end]: aim.node, [end === 'a' ? 'sa' : 'sb']: aim.side ?? '' };
    if (aim.port) patch[end === 'a' ? 'pa' : 'pb'] = portLabel(this.store.map, target, aim.port.kind, aim.port.n);
    else if (!same) patch[end === 'a' ? 'pa' : 'pb'] = '';
    // su un altro apparato il percorso disegnato a mano non vale piu'
    if (!same && link.points?.length) patch.points = [];
    this.store.update(link.id, patch);
    this.store.select([link.id]);
    if (aim.port) {
      this.flash([[aim.node, aim.port]]);
      this.ui.hint(L.T`Cavo su ${aim.port.kind === 'cage' ? L.T('la SFP') : L.T('la porta')} ${aim.port.n} di ${target.name || L.T('un apparato')}.`, 'ok');
    } else if (aim.side) {
      this.ui.hint(L.T`Il capo resta ${SIDE_WORDS[aim.side]} di ${target.name || L.T('quell\'apparato')}, anche se gli apparati si spostano.`, 'ok');
    } else {
      this.ui.hint(L.T`Capo libero: esce dal lato di ${target.name || L.T('quell\'apparato')} rivolto all'altro apparato.`, 'ok');
    }
  }

  /** Lasciato il cavo tirato da una presa: collega, ricollega o dice perche' no. */
  plug(drag, event) {
    const map = this.store.map;
    const source = this.store.node(drag.from);
    const portName = (port) => `${port.kind === 'cage' ? L.T('la SFP') : L.T('la porta')} ${port.n}`;
    const aim = this.aim(drag, event.clientX, event.clientY);

    if (!aim.node) {
      if (drag.existing) return; // un cavo gia' collegato lasciato nel vuoto resta dov'era
      // una porta libera tirata nel vuoto: un apparato nuovo, collegato a quella porta
      const at = this.scene.toWorld(event.clientX, event.clientY);
      const label = portLabel(map, source, drag.port.kind, drag.port.n);
      this.ui.kindPicker(event.clientX, event.clientY, (kind) => {
        const node = this.store.addNode(kind, at.x - sizeOf({ kind }).w / 2, at.y - sizeOf({ kind }).h / 2);
        if (!node) return null;
        this.scene.pulse.add(node.id);
        this.store.cut();
        const link = this.store.addLink(drag.from, node.id, { pa: label });
        this.store.select([node.id]);
        return link;
      }, L.T('Collega un apparato nuovo'));
      return;
    }

    const target = this.store.node(aim.node);
    if (aim.busy) {
      this.ui.hint(L.T`${portName(aim.port)[0].toUpperCase()}${portName(aim.port).slice(1)} di ${target.name || L.T('quell\'apparato')} è già occupata: ogni porta tiene un cavo.`, 'crit');
      return;
    }

    // la porta d'arrivo: quella su cui si e' lasciato, o la prima libera dell'apparato
    const port = aim.port ?? freePort(map, target, drag.port.kind);
    const there = port ? portLabel(map, target, port.kind, port.n) : '';

    if (drag.existing) {
      // il cavo si stacca da questa porta e va nell'altra (anche dello stesso apparato)
      const { link, end } = drag.existing;
      if (aim.node === drag.from && !aim.side && (!port || (port.kind === drag.port.kind && port.n === drag.port.n))) return;
      this.store.update(link.id, end === 'a' ? { a: aim.node, pa: there, sa: aim.side ?? '' } : { b: aim.node, pb: there, sb: aim.side ?? '' });
      this.store.select([link.id]);
      const far = end === 'a' ? 'b' : 'a';
      const farNode = this.store.find(link.id)?.[far];
      const farPort = farNode ? linkAtPortOf(this.store.map, link.id, far) : null;
      this.flash([[aim.node, port], [farNode, farPort]]);
      this.ui.hint(L.T`Cavo spostato su ${port ? L.T`${portName(port)} di ` : ''}${target.name || L.T('un altro apparato')}.`, 'ok');
      return;
    }

    const here = portLabel(map, source, drag.port.kind, drag.port.n);
    const link = this.store.addLink(drag.from, aim.node, { pa: here, pb: there, sb: aim.side ?? '' });
    if (link) {
      this.store.select([link.id]);
      this.flash([[drag.from, drag.port], [aim.node, port]]);
      this.ui.hint(L.T`Collegati: ${portName(drag.port)} di ${source.name || L.T('un apparato')} e ${port ? L.T`${portName(port)} di ` : ''}${target.name || L.T('un apparato')}.`, 'ok');
    }
  }

  /**
   * Le due porte appena collegate: un lampo, a disegno rifatto (le prese si ridisegnano quando
   * la mappa cambia), poi restano accese come ogni porta occupata.
   */
  flash(ports) {
    const go = () => {
      for (const [nodeId, port] of ports) {
        const el = nodeId && port ? this.jackEl(nodeId, port) : null;
        if (!el) continue;
        el.classList.add('plug-done');
        setTimeout(() => el.classList.remove('plug-done'), 1600);
      }
    };
    requestAnimationFrame(() => requestAnimationFrame(go));
  }

  nodeAt(clientX, clientY) {
    const el = document.elementFromPoint(clientX, clientY)?.closest?.('[data-type="node"]');
    return el && this.scene.host.contains(el) ? el.dataset.id : null;
  }

  up(event) {
    const drag = this.drag;
    if (!drag || drag.pointer !== event.pointerId) return;
    this.drag = null;
    this.scene.host.classList.remove('panning', 'dragging');
    this.settle();

    switch (drag.type) {
      case 'pan':
        if (drag.moved) this.ui.changedView();
        else if (drag.fold) this.ui.fold?.(drag.fold);
        else if (drag.clear) this.store.deselect();
        break;
      case 'bubble':
        if (!drag.moved) this.ui.fold?.(drag.id, false);
        break;
      case 'move':
        this.scene.guides(null);
        if (drag.moved) this.store.cut();
        else if (drag.collapse) this.store.select([drag.primary]);
        break;
      case 'connect': {
        this.scene.wire(null);
        this.scene.setTarget(null);
        this.scene.side(null);
        this.mark(null);
        const aim = this.aim(drag, event.clientX, event.clientY);
        const target = aim.node;
        if (target) {
          this.connect(drag, aim);
        } else if (drag.moved && !this.nodeAt(event.clientX, event.clientY)) {
          // un cavo lasciato nel vuoto: un apparato nuovo, gia' collegato, proprio li'
          const at = this.scene.toWorld(event.clientX, event.clientY);
          this.ui.kindPicker(event.clientX, event.clientY, (kind) => {
            const node = this.store.addNode(kind, at.x - sizeOf({ kind }).w / 2, at.y - sizeOf({ kind }).h / 2);
            if (!node) return;
            this.scene.pulse.add(node.id);
            this.store.cut();
            const link = this.store.addLink(drag.from, node.id);
            this.store.select([node.id]);
            return link;
          }, L.T('Collega un apparato nuovo'));
        } else if (!drag.moved && this.ui.mode() === 'connect') {
          this.store.select([drag.from]);
        }
        break;
      }
      case 'plug':
        this.scene.host.classList.remove('plugging');
        this.mark(null);
        for (const el of this.scene.host.querySelectorAll('.plug-from')) el.classList.remove('plug-from');
        this.scene.wire(null);
        this.scene.setTarget(null);
        if (drag.moved) this.plug(drag, event);
        // un clic su una porta: se ha il suo cavo sceglie il cavo, altrimenti l'apparato
        else this.store.select([drag.existing ? drag.existing.link.id : drag.from]);
        break;
      case 'reend':
        this.scene.host.classList.remove('plugging');
        this.mark(null);
        this.scene.wire(null);
        this.scene.setTarget(null);
        this.scene.side(null);
        if (drag.moved) this.reend(drag, this.aim(drag, event.clientX, event.clientY));
        break;
      case 'zone': {
        this.scene.marquee(null);
        const at = this.scene.toWorld(event.clientX, event.clientY);
        const rect = drag.moved ? normalizeRect(snap(drag.from.x), snap(drag.from.y), snap(at.x), snap(at.y)) : null;
        this.ui.zoneDrawn(rect, at);
        break;
      }
      case 'bend':
        this.scene.host.classList.remove('bending');
        if (drag.moved) this.store.cut();
        break;
      case 'marquee':
        this.scene.marquee(null);
        break;
      case 'resize':
        if (drag.moved) this.store.cut();
        break;
      default:
        break;
    }
  }

  /** Finito il gesto: le etichette tornano a cercarsi il posto migliore. */
  settle() {
    if (!this.scene.quick) return;
    this.scene.quick = false;
    this.scene.invalidate();
  }

  cancel(clear = true) {
    if (!this.drag) return;
    const drag = this.drag;
    this.drag = null;
    this.scene.host.classList.remove('panning', 'dragging', 'plugging');
    this.settle();
    this.mark(null);
    for (const el of this.scene.host.querySelectorAll('.plug-from')) el.classList.remove('plug-from');
    this.scene.wire(null);
    this.scene.setTarget(null);
    this.scene.side(null);
    this.scene.marquee(null);
    this.scene.guides(null);
    if (clear && (drag.type === 'move' || drag.type === 'resize') && drag.moved) this.store.cut();
  }

  /** Il doppio clic: sul vuoto un apparato nuovo, su un oggetto il suo nome nella scheda. */
  double(event) {
    const hit = this.hitAt(event.clientX, event.clientY);
    if (hit.type === 'empty') {
      if (this.store.readonly) return;
      const at = this.scene.toWorld(event.clientX, event.clientY);
      this.ui.kindPicker(event.clientX, event.clientY, (kind) => {
        const node = this.store.addNode(kind, at.x - sizeOf({ kind }).w / 2, at.y - sizeOf({ kind }).h / 2);
        if (node) {
          this.scene.pulse.add(node.id);
          this.store.select([node.id]);
        }
      });
      return;
    }
    this.store.select([hit.id]);
    this.ui.inspect(hit.type === 'link' ? 'pa' : 'name');
  }

  context(event) {
    event.preventDefault();
    const hit = this.hitAt(event.clientX, event.clientY);
    if (hit.type !== 'empty' && !this.store.sel.has(hit.id)) this.store.select([hit.id]);
    this.ui.contextMenu(event.clientX, event.clientY, hit, this.scene.toWorld(event.clientX, event.clientY));
  }

  /**
   * La rotella: col trackpad (e sul Mac) scorre la vista, con Ctrl/Cmd o col pizzico fa lo
   * zoom; su Windows la rotella di un mouse fa lo zoom, come nei programmi di disegno.
   */
  wheel(event) {
    event.preventDefault();
    stop(this.scene, 'view');
    const mouseWheel = !isMac() && (event.deltaMode !== 0 || (event.deltaX === 0 && Math.abs(event.deltaY) >= 50));
    if (event.ctrlKey || event.metaKey || (mouseWheel && !event.shiftKey)) {
      const step = event.deltaMode === 1 ? event.deltaY * 16 : event.deltaY;
      const factor = Math.exp(-step * (event.ctrlKey && !mouseWheel ? 0.01 : 0.0018));
      this.scene.zoomAt(event.clientX, event.clientY, factor);
    } else {
      const scale = event.deltaMode === 1 ? 16 : 1;
      let dx = event.deltaX * scale;
      let dy = event.deltaY * scale;
      if (event.shiftKey && dx === 0) [dx, dy] = [dy, 0];
      const { x, y, k } = this.scene.view;
      this.scene.setView(x - dx, y - dy, k);
    }
    this.ui.changedView();
  }
}

/** Il punto del bordo di un apparato verso un punto dato (dove parte il cavo che si tira). */
export function edgeToward(node, point) {
  const c = centerOf(node);
  const rect = rectOf(node);
  const dx = point.x - c.x;
  const dy = point.y - c.y;
  if (Math.abs(dx) < 0.001 && Math.abs(dy) < 0.001) return c;
  const tx = dx !== 0 ? (rect.w / 2) / Math.abs(dx) : Infinity;
  const ty = dy !== 0 ? (rect.h / 2) / Math.abs(dy) : Infinity;
  const t = Math.min(tx, ty, 1);
  return inside(point, rect) ? c : { x: c.x + dx * t, y: c.y + dy * t };
}
