// La scelta di un tipo di apparato: la griglia della libreria, in piccolo, in un popup.

import { h, icon } from '../common/dom.js';
import { kinds as kindIcons } from '../common/icons.js';
import { KINDS } from './model.js';
import { L } from '../common/words.js';

/** x puo' essere l'elemento sotto cui aprire la griglia (il pulsante Tipo della scheda); current: il tipo acceso. */
export function kindPicker(popups, x, y, choose, title = L.T('Aggiungi un apparato'), current = null) {
  const grid = h('div', { class: 'dm-kind-grid' });
  for (const kind of KINDS) {
    grid.append(h('button', {
      class: `dm-kind-tile dm-press${kind.id === current ? ' on' : ''}`,
      'aria-pressed': current ? String(kind.id === current) : null,
      type: 'button',
      title: kind.label,
      style: { '--tone': `var(--c-${kind.tone})`, '--tone-soft': `var(--t-${kind.tone}-soft)` },
      onclick: () => {
        popups.close();
        choose(kind.id);
      },
    }, h('span', { class: 'dm-kind-tile-icon' }, icon(kindIcons[kind.id], 20, 24)), h('span', { class: 'dm-kind-tile-label' }, kind.label)));
  }
  const el = h('div', { class: 'dm-pop dm-picker' }, h('div', { class: 'dm-pop-title' }, title), grid);
  popups.open(el, x instanceof Element ? x : { x, y });
  (el.querySelector('button.on') ?? el.querySelector('button'))?.focus({ preventScroll: true });
}
