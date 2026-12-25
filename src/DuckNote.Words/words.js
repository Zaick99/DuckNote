// La lingua delle pagine web (mappa, calendario, foglio), come L.cs nelle app: il testo italiano
// nel codice e' la chiave, l'inglese viene da en.json. Le pagine si portano dietro solo le voci
// che usano: bundle.mjs le cerca nei sorgenti e le mette al posto di DUCK_WORDS. La lingua e il
// modo di scrivere date e numeri li dice l'app, nella testa della pagina (WebBoot.cs).

/* global DUCK_WORDS */
const WORDS = typeof DUCK_WORDS === 'undefined' ? {} : DUCK_WORDS;
const boot = globalThis.duckBoot ?? {};
const english = boot.lang === 'en';
const said = (key) => (english ? WORDS[key] ?? key : key);

export const L = {
  code: english ? 'en' : 'it',
  locale: boot.locale || (english ? 'en-GB' : 'it-IT'),

  /** L.T('Salva'), o L.T`${n} apparati` (la chiave e' "{0} apparati"). */
  T(text, ...values) {
    if (typeof text === 'string') return said(text);
    if (!Array.isArray(text)) return text;
    const key = text.reduce((all, part, i) => `${all}{${i - 1}}${part}`);
    return said(key).replace(/\{(\d+)\}/g, (_, i) => values[i]);
  },

  /** Un testo che in italiano e' uguale e in inglese no: L.In('undo', 'Annulla') e' Undo e non Cancel. */
  In(where, text) {
    return english ? WORDS[`${where}|${text}`] ?? said(text) : text;
  },

  /** Il testo in tutte le lingue: per riconoscere un nome dato da DuckNote quando la lingua era un'altra. */
  every(text) {
    const key = text in WORDS ? text : Object.keys(WORDS).find((one) => WORDS[one] === text) ?? text;
    return [...new Set([key, WORDS[key] ?? key])];
  },

  /** Un nome fra virgolette: «Rete» in italiano, “Network” in inglese. */
  quote: (name) => (english ? `“${name}”` : `«${name}»`),

  /** Il segno dei decimali e quello delle migliaia: 1.234,5 in italiano, 1,234.5 in inglese. */
  comma: english ? '.' : ',',
  thousands: english ? ',' : '.',
  decimal: (value) => String(value).replace('.', english ? '.' : ','),
};
