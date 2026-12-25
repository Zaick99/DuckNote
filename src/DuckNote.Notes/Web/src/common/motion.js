// Le curve di DuckNote (Ui/Motion.cs sul Mac, Fx.cs su Windows), scritte a mano con le stesse
// formule: niente transizioni o animazioni CSS gia' pronte. Ogni curva va da 0 a 1; le elastiche
// e "back" passano un poco oltre l'1 prima di posarsi.

const out = (easeIn) => (t) => 1 - easeIn(1 - t);
const inOut = (easeIn) => (t) => (t < 0.5 ? easeIn(t * 2) * 0.5 : (1 - easeIn((1 - t) * 2)) * 0.5 + 0.5);
const cube = (t) => t * t * t;

export const Curves = {
  linear: (t) => t,
  cubicIn: cube,
  cubicOut: out(cube),
  cubicInOut: inOut(cube),
  quintOut: out((t) => t * t * t * t * t),
  expoOut: (exponent = 4) => out((t) => (Math.exp(exponent * t) - 1) / (Math.exp(exponent) - 1)),
  elasticOut: (oscillations = 1, springiness = 6) => out((t) => {
    const expo = springiness <= 0 ? t : (Math.exp(springiness * t) - 1) / (Math.exp(springiness) - 1);
    return expo * Math.sin((2 * Math.PI * oscillations + Math.PI * 0.5) * t);
  }),
  backOut: (amplitude = 0.35) => out((t) => t * t * t - t * amplitude * Math.sin(Math.PI * t)),
};

// chi ha chiesto meno movimento nel sistema lo vede arrivare subito
const reducedMotion = typeof matchMedia === 'function' ? matchMedia('(prefers-reduced-motion: reduce)') : null;
export const still = () => reducedMotion?.matches ?? false;

const pages = new WeakMap();
const WAKE = ['pointerdown', 'keydown', 'focusin'];

// Una sola transizione per pagina: al cambio si cancellano anche timer e ascoltatori precedenti.
function resetPage(root) {
  pages.get(root)?.();
  pages.delete(root);
  root.classList.remove('dm-away', 'dm-arrive');
}

/**
 * Una pagina web che la finestra nasconde: il contenuto si spegne, cosi' quando torna puo'
 * entrare (pageArrive) invece di comparire com'era.
 */
export function pageAway(root) {
  resetPage(root);
  root.classList.add('dm-away');
  const wake = () => resetPage(root);
  for (const name of WAKE) window.addEventListener(name, wake, true);
  pages.set(root, () => {
    for (const name of WAKE) window.removeEventListener(name, wake, true);
  });
}

/**
 * La pagina torna in primo piano: con fade entra in fretta (dissolvenza e 6 pixel di salita, 220
 * ms), senza si riaccende e basta. Sul Mac la vista nativa non sfuma da sola: lo fa la pagina;
 * su Windows sfuma gia' la finestra.
 */
export function pageArrive(root, fade = true) {
  resetPage(root);
  if (!fade || still()) return;
  void root.offsetWidth;
  root.classList.add('dm-arrive');
  const done = (event) => {
    if (event.target === root && event.animationName === 'dm-arrive') resetPage(root);
  };
  const timer = setTimeout(() => resetPage(root), 500);
  root.addEventListener('animationend', done);
  pages.set(root, () => {
    clearTimeout(timer);
    root.removeEventListener('animationend', done);
  });
}

/** La pagina, nascosta, si disegna una volta per intero: quando la si apre e' gia' pronta. */
export function pageWarm(root, done) {
  const away = root.classList.contains('dm-away');
  root.classList.remove('dm-away');
  requestAnimationFrame(() => requestAnimationFrame(() => {
    // aperta nel frattempo: la classe la governa gia' lei
    if (away && pages.has(root) && !root.classList.contains('dm-arrive')) root.classList.add('dm-away');
    done();
  }));
}

const rises = new WeakMap();

/**
 * Una cascata: ogni elemento sale al suo posto in dissolvenza, col ritardo che delay(elemento,
 * indice) gli da' (in millisecondi). Alla fine le classi se ne vanno: niente resta animato.
 */
export function cascade(elements, delay, { ms = 340 } = {}) {
  const batch = {};
  const reduce = still();
  let longest = 0;
  let restart = false;
  elements.forEach((el, index) => {
    if (rises.has(el)) {
      clearRise(el);
      restart = true;
    }
    if (reduce) return;
    const wait = Math.max(0, Math.round(delay(el, index)));
    longest = Math.max(longest, wait);
    el.style.setProperty('--delay', `${wait}ms`);
    el.style.setProperty('--rise-ms', `${ms}ms`);
    rises.set(el, batch);
  });
  if (reduce || !elements.length) return;
  // Un solo ricalcolo se la cascata riparte sugli stessi elementi, nessuno sulle celle nuove.
  if (restart) void elements[0].offsetWidth;
  for (const el of elements) el.classList.add('dm-rise');
  setTimeout(() => {
    for (const el of elements) if (rises.get(el) === batch) clearRise(el);
  }, longest + ms + 80);
}

function clearRise(el) {
  rises.delete(el);
  el.classList.remove('dm-rise');
  el.style.removeProperty('--delay');
  el.style.removeProperty('--rise-ms');
}

const running = new WeakMap();

function channels(owner) {
  let map = running.get(owner);
  if (!map) running.set(owner, (map = new Map()));
  return map;
}

/**
 * Porta un valore da `from` a `to` in `ms` millisecondi lungo `curve`, chiamando `step` a ogni
 * fotogramma. Un movimento nuovo sullo stesso canale ferma quello vecchio dove si vede.
 */
export function tween(owner, channel, from, to, ms, step, done, curve = Curves.cubicOut) {
  stop(owner, channel);
  if (ms <= 0 || still()) {
    step(to);
    done?.();
    return;
  }
  const run = { stopped: false };
  channels(owner).set(channel, run);
  const start = performance.now();
  const frame = (now) => {
    if (run.stopped) return;
    const t = Math.min(1, Math.max(0, (now - start) / ms));
    step(from + (to - from) * curve(t));
    if (t < 1) requestAnimationFrame(frame);
    else {
      channels(owner).delete(channel);
      done?.();
    }
  };
  // gia' al punto di partenza: chi compare non si vede per un fotogramma dove arrivera'
  step(from);
  requestAnimationFrame(frame);
}

export function stop(owner, channel) {
  const map = running.get(owner);
  const run = map?.get(channel);
  if (run) {
    run.stopped = true;
    map.delete(channel);
  }
}

export const isRunning = (owner, channel) => running.get(owner)?.has(channel) ?? false;

// ------------------------------------------------------------------ i gesti ricorrenti

/** Compare: dal basso (o da dove si chiede) e in dissolvenza, 260 ms in uscita cubica. */
export function show(element, { dx = 0, dy = 8, scale = 1, ms = 260 } = {}) {
  element.hidden = false;
  tween(element, 'show', 0, 1, ms, (t) => {
    element.style.opacity = String(t);
    const s = scale + (1 - scale) * t;
    element.style.transform = `translate(${dx * (1 - t)}px, ${dy * (1 - t)}px) scale(${s})`;
  }, () => { element.style.transform = ''; });
}

/** Se ne va: 150 ms in entrata cubica, poi si nasconde davvero. */
export function hide(element, { dx = 0, dy = 6, scale = 1, ms = 150, done } = {}) {
  if (element.hidden) {
    done?.();
    return;
  }
  const from = Number(element.style.opacity || 1);
  tween(element, 'show', from, 0, ms, (t) => {
    element.style.opacity = String(t);
    const s = scale + (1 - scale) * t;
    element.style.transform = `translate(${dx * (1 - t)}px, ${dy * (1 - t)}px) scale(${s})`;
  }, () => {
    element.hidden = true;
    element.style.transform = '';
    done?.();
  }, Curves.cubicIn);
}

/**
 * Il tocco dei pulsanti, come nelle app: premuto si stringe al 95% in 110 ms, deciso; lasciato
 * torna alla misura con un rimbalzo a molla in 520 ms. Non per i pulsanti piu' stretti di 18 px.
 */
export function pressable(root) {
  const scaleOf = (el) => Number(el.dataset.pressScale || 1);
  const set = (el, value) => {
    el.dataset.pressScale = String(value);
    el.style.transform = Math.abs(value - 1) < 0.0005 ? '' : `scale(${value})`;
  };
  // Al cambio di preferenza si fermano anche i pulsanti che stanno ancora rimbalzando.
  const active = new Set();
  let pressed = null;
  reducedMotion?.addEventListener('change', ({ matches }) => {
    if (!matches) return;
    pressed = null;
    for (const el of active) {
      stop(el, 'press');
      set(el, 1);
    }
    active.clear();
  });
  const release = () => {
    if (!pressed) return;
    const el = pressed;
    pressed = null;
    tween(el, 'press', scaleOf(el), 1, 520, (v) => set(el, v), () => active.delete(el), Curves.elasticOut(1, 4));
  };
  root.addEventListener('pointerdown', (event) => {
    if (event.button !== 0 || still()) return;
    const el = event.target.closest?.('.dm-press');
    if (!el || el.disabled || el.getBoundingClientRect().width < 18) return;
    if (pressed && pressed !== el) release();
    active.add(el);
    pressed = el;
    tween(el, 'press', scaleOf(el), 0.95, 110, (v) => set(el, v), null, Curves.expoOut(4));
  }, true);
  window.addEventListener('blur', release);
  for (const type of ['pointerup', 'pointercancel', 'dragstart']) root.addEventListener(type, release, true);
  root.addEventListener('pointerout', (event) => {
    if (pressed && pressed.contains(event.target) && !pressed.contains(event.relatedTarget)) release();
  }, true);
}

/** Lo scossone di un valore che non va: 320 ms, 0, -9, 8, -5, 3, 0. */
export function shake(element) {
  const keys = [0, -9, 8, -5, 3, 0];
  tween(element, 'shake', 0, 1, 320, (t) => {
    const at = t * (keys.length - 1);
    const i = Math.min(keys.length - 2, Math.floor(at));
    const x = keys[i] + (keys[i + 1] - keys[i]) * (at - i);
    element.style.transform = x ? `translateX(${x}px)` : '';
  }, null, Curves.linear);
}
