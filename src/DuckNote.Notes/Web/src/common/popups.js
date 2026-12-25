// Menu, scelte e domande che compaiono sopra alla pagina (mappa, calendario): uno per volta, si chiudono con Esc o
// con un clic fuori. Compaiono come i popup delle app (scala 0,96 -> 1, 200 ms) e se ne vanno
// in 150 ms.

import { h, icon, focusByKey } from './dom.js';
import { ui as uiIcons } from './icons.js';
import { show, hide, shake } from './motion.js';
import { L } from './words.js';

/** Un solo messaggio breve per volta; resta leggibile mentre si raggiungono i comandi. */
export function showToast(layer, text, { className, tone = 'info', undo, duration = 6000 }) {
  let timer;
  const close = () => {
    clearTimeout(timer);
    el.inert = true;
    hide(el, { dy: 8, ms: 160, done: () => el.remove() });
  };
  const el = h('div', { class: `dm-toast ${className} ${tone}` },
    icon(tone === 'crit' ? uiIcons.warn : tone === 'ok' ? uiIcons.check : uiIcons.info),
    h('span', { class: `${className}-text` }, text),
    undo ? h('button', { class: 'dm-link-button', type: 'button', onclick: () => { close(); undo(); } }, L.In('undo', 'Annulla')) : null,
    h('button', { class: 'dm-notice-close', type: 'button', title: L.T('Chiudi avviso'), 'aria-label': L.T('Chiudi avviso'), onclick: close }, icon(uiIcons.close, 14)));
  const resume = () => {
    clearTimeout(timer);
    if (!el.inert && !el.matches(':hover, :focus-within')) timer = setTimeout(close, duration);
  };
  el.addEventListener('pointerenter', () => clearTimeout(timer));
  el.addEventListener('focusin', () => clearTimeout(timer));
  el.addEventListener('pointerleave', resume);
  el.addEventListener('focusout', resume);
  layer.replaceChildren(el);
  show(el, { dy: 10, ms: 240 });
  resume();
}

export class Popups {
  constructor(root) {
    this.root = root;
    this.current = null;
    document.addEventListener('pointerdown', (event) => {
      if (this.current && !this.current.el.contains(event.target) && !this.current.anchor?.contains?.(event.target)) this.close();
    }, true);
    document.addEventListener('keydown', (event) => {
      if (!this.current) return;
      if (event.key === 'Escape') {
        event.preventDefault();
        event.stopPropagation();
        this.close(true);
      } else this.current.keys?.(event);
    }, true);
    window.addEventListener('blur', () => this.close());
    window.addEventListener('resize', () => this.close());
  }

  get isOpen() {
    return this.current != null;
  }

  close(restoreFocus = false) {
    const open = this.current;
    if (!open) return;
    this.current = null;
    open.anchor?.classList?.remove('open');
    hide(open.el, { scale: 0.97, dy: 4, done: () => open.el.remove() });
    open.onClose?.();
    open.el.inert = true;
    if (restoreFocus) open.trigger?.focus({ preventScroll: true });
  }

  /**
   * Mette il popup vicino all'ancora (sotto, allineato a sinistra) o al punto dato. band: la fascia
   * { top, bottom } in cui deve stare (sotto la barra degli strumenti): alto al massimo quanto lei,
   * e dal punto dato non si ribalta in su, scende quanto basta.
   */
  place(el, where, band = null) {
    this.root.append(el);
    el.hidden = false;
    const margin = 8;
    const top = Math.max(margin, band?.top ?? margin);
    const bottom = Math.min(innerHeight - margin, band?.bottom ?? innerHeight - margin);
    if (band) el.style.maxHeight = `${Math.max(160, bottom - top)}px`;
    const box = el.getBoundingClientRect();
    let x;
    let y;
    if (where instanceof Element) {
      const r = where.getBoundingClientRect();
      x = where.dataset.menuAlign === 'right' ? r.right - box.width : r.left;
      y = r.bottom + 6;
      if (y + box.height > bottom) y = r.top - box.height - 6;
    } else {
      x = where.x;
      y = where.y;
      if (!band && y + box.height > bottom) y = where.y - box.height;
      if (x + box.width > innerWidth - margin) x = where.x - box.width;
    }
    el.style.left = `${Math.max(margin, Math.min(x, innerWidth - box.width - margin))}px`;
    el.style.top = `${Math.max(top, Math.min(y, bottom - box.height))}px`;
    el.style.transformOrigin = where instanceof Element ? 'top left' : `${where.x - x}px ${where.y - y}px`;
    show(el, { scale: 0.96, dy: 6, ms: 200 });
  }

  open(el, where, extra = {}) {
    this.close();
    const anchor = where instanceof Element ? where : null;
    anchor?.classList.add('open');
    const trigger = anchor instanceof HTMLButtonElement ? anchor : document.activeElement;
    this.current = { el, anchor, trigger, ...extra };
    this.place(el, where, extra.band ?? null);
  }

  /**
   * Un menu: voci { label, icon, hint, danger, checked, disabled, action } o 'sep' o
   * { header }. Frecce, Invio ed Esc da tastiera. keep: la voce si accende e si spegne senza
   * chiudere il menu (per sceglierne piu' d'una); swatch: un pallino di quel colore.
   */
  menu(where, items, { width } = {}) {
    const el = h('div', { class: 'dm-pop dm-menu', role: 'menu', style: width ? { width: `${width}px` } : null });
    const rows = [];
    for (const item of items) {
      if (!item) continue;
      if (item === 'sep') {
        el.append(h('div', { class: 'dm-menu-sep', role: 'separator' }));
        continue;
      }
      if (item.header) {
        el.append(h('div', { class: 'dm-menu-head' }, item.header));
        continue;
      }
      const mark = h('span', { class: 'dm-menu-icon' }, item.checked ? icon(uiIcons.check, 14) : item.icon ? icon(item.icon, 14) : null);
      const row = h('button', {
        class: `dm-menu-row${item.danger ? ' danger' : ''}${item.checked ? ' checked' : ''}`,
        role: item.keep ? 'menuitemcheckbox' : 'menuitem',
        'aria-checked': item.keep ? String(!!item.checked) : null,
        type: 'button',
        title: item.title,
        disabled: item.disabled,
        onclick: () => {
          if (item.keep) {
            item.action?.();
            item.checked = !item.checked;
            row.classList.toggle('checked', item.checked);
            row.setAttribute('aria-checked', String(item.checked));
            mark.replaceChildren(...(item.checked ? [icon(uiIcons.check, 14)] : item.icon ? [icon(item.icon, 14)] : []));
            return;
          }
          this.close();
          item.action?.();
        },
      },
      mark,
      item.swatch ? h('span', { class: 'dm-menu-swatch', style: { background: item.swatch } }) : null,
      h('span', { class: 'dm-menu-label' }, item.label),
      item.hint ? h('span', { class: 'dm-menu-hint' }, item.hint) : null);
      row.addEventListener('pointermove', () => row.focus({ preventScroll: true }));
      rows.push(row);
      el.append(row);
    }
    const trigger = where instanceof HTMLButtonElement ? where : null;
    this.open(el, where, {
      keys: (event) => {
        if (event.key === 'Tab') this.close(true); // poi Tab prosegue dal pulsante
        else focusByKey(event, rows);
      },
      onClose: () => trigger?.setAttribute('aria-expanded', 'false'),
    });
    trigger?.setAttribute('aria-haspopup', 'menu');
    trigger?.setAttribute('aria-expanded', 'true');
    if (trigger?.matches(':focus-visible')) rows.find((row) => !row.disabled)?.focus();
    return el;
  }

  /** Una domanda con un campo: Invio conferma, Esc lascia stare. */
  prompt(where, { title, value = '', placeholder = '', ok = L.T('Va bene'), check }) {
    const input = h('input', { class: 'dm-field', value, placeholder, spellcheck: 'false', maxlength: 60 });
    const error = h('div', { class: 'dm-pop-error', hidden: true });
    const confirm = () => {
      const problem = check?.(input.value.trim());
      if (problem) {
        error.textContent = problem;
        error.hidden = false;
        shake(input);
        return;
      }
      this.close();
      this.current = null;
      done(input.value.trim());
    };
    let done = () => {};
    const el = h('div', { class: 'dm-pop dm-ask' },
      h('div', { class: 'dm-pop-title' }, title),
      input,
      error,
      h('div', { class: 'dm-pop-buttons' },
        h('button', { class: 'dm-button dm-press', type: 'button', onclick: () => this.close() }, L.T('Annulla')),
        h('button', { class: 'dm-button primary dm-press', type: 'button', onclick: confirm }, ok)));
    input.addEventListener('keydown', (event) => {
      if (event.key === 'Enter') {
        event.preventDefault();
        confirm();
      }
    });
    this.open(el, where);
    input.focus();
    input.select();
    return new Promise((resolve) => {
      done = resolve;
    });
  }

  /** Una conferma, per quello che non si annulla. */
  /**
   * Una conferma: Annulla e un pulsante (ok), oppure piu' risposte (choices: { label, value,
   * tone: 'danger' | 'primary' | '' }). Si risolve col valore scelto (true per ok); Annulla, Esc
   * o un clic fuori non la risolvono.
   */
  confirm(where, { title, text, ok = L.T('Elimina'), danger = true, choices = null }) {
    let done = () => {};
    const answers = choices ?? [{ label: ok, value: true, tone: danger ? 'danger' : 'primary' }];
    const el = h('div', { class: 'dm-pop dm-ask' },
      h('div', { class: 'dm-pop-title' }, title),
      text ? h('div', { class: 'dm-pop-text' }, text) : null,
      h('div', { class: 'dm-pop-buttons' },
        h('button', { class: 'dm-button dm-press', type: 'button', onclick: () => this.close() }, L.T('Annulla')),
        answers.map((answer) => h('button', {
          class: `dm-button dm-press${answer.tone ? ` ${answer.tone}` : ''}`,
          type: 'button',
          onclick: () => {
            this.close();
            done(answer.value);
          },
        }, answer.label))));
    this.open(el, where);
    el.querySelector('.dm-button:last-child')?.focus();
    return new Promise((resolve) => {
      done = resolve;
    });
  }
}
