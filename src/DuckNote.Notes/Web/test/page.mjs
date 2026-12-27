// Una pagina di prova con la mappa impacchettata e i colori del tema, per Playwright.
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';

const here = dirname(fileURLToPath(import.meta.url));
const assets = join(here, '..', 'dist');
const tokens = JSON.parse(readFileSync(join(here, '..', '..', '..', 'DuckNote.App', 'Theme', 'tokens.extended.json'), 'utf8'));
const art = readFileSync(join(here, '..', '..', '..', 'DuckNote.App', 'Assets', 'art', 'network.png')).toString('base64');

// i token sono #AARRGGBB (WPF); il web li vuole #RRGGBBAA, come li manda la finestra
const css = (theme) => Object.fromEntries(Object.entries(tokens[theme]).map(([key, value]) => {
  const hex = value.replace('#', '');
  return [key, hex.length === 8 ? `#${hex.slice(2)}${hex.slice(0, 2)}` : value];
}));

// le stesse regole dell'app (WebBoot.cs): solo gli script col lasciapassare, niente rete
const policy = `<meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src 'nonce-prova'; style-src 'unsafe-inline'; img-src data: blob:; font-src data:; base-uri 'none'; form-action 'none'">`;

// la lingua la dice l'app nella testa della pagina (WebBoot.cs)
export const boot = (lang) => `${policy}<script nonce="prova">window.duckBoot = ${JSON.stringify({ lang, locale: lang === 'en' ? 'en-GB' : 'it-IT' })};</script>`;

/** La pagina del calendario, coi colori del tema. */
export function calendarHtml(theme = 'light', lang = 'it') {
  return `<!doctype html><html lang="${lang}"><head><meta charset="utf-8">${boot(lang)}<style>${readFileSync(join(assets, 'calendar.css'), 'utf8')}</style></head>
<body><script nonce="prova">${readFileSync(join(assets, 'calendar.js'), 'utf8')}</script>
<script nonce="prova">dc.theme(${JSON.stringify(css(theme))}, ${theme === 'dark'});</script></body></html>`;
}

export function pageHtml(theme = 'light', lang = 'it') {
  return `<!doctype html><html lang="${lang}"><head><meta charset="utf-8">${boot(lang)}<style>${readFileSync(join(assets, 'map.css'), 'utf8')}</style>
<style>:root{--empty-art:url(data:image/png;base64,${art})}</style></head>
<body><script nonce="prova">${readFileSync(join(assets, 'map.js'), 'utf8')}</script>
<script nonce="prova">dm.theme(${JSON.stringify(css(theme))}, ${theme === 'dark'});</script></body></html>`;
}

/**
 * I testi e i suggerimenti che in inglese sono rimasti in italiano: le voci del catalogo che si leggono ancora
 * tali e quali, e le parole che il catalogo ha solo in italiano dentro una frase («processore, memory and 6 sensors»).
 * own: i nomi messi dalla prova, che possono essere in italiano.
 */
export async function leftItalian(page, own = []) {
  const words = JSON.parse(readFileSync(join(here, '..', '..', '..', 'DuckNote.Words', 'en.json'), 'utf8'));
  const english = new Set(Object.values(words));
  // «ago» e' agosto, ma anche l'inglese di «2 giorni fa»
  const inEnglish = new Set([...english].flatMap((text) => text.split(/[^\p{L}]+/u)));
  const italian = Object.keys(words).filter((key) => words[key] !== key && !english.has(key) && !inEnglish.has(key));
  const wordsOf = (text) => text.toLowerCase().match(/[a-zàèéìòù]{4,}/g) ?? [];
  const spoken = new Set([...Object.values(words), ...own].flatMap(wordsOf));
  const only = [...new Set(Object.keys(words).flatMap(wordsOf))].filter((word) => !spoken.has(word));
  return page.evaluate(([keys, only]) => {
    const known = new Set(keys);
    const foreign = new Set(only);
    const mixed = (text) => (text.toLowerCase().match(/[a-zàèéìòù]{4,}/g) ?? []).some((word) => foreign.has(word));
    const said = [];
    const walk = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    while (walk.nextNode()) if (!/^(SCRIPT|STYLE)$/.test(walk.currentNode.parentNode.tagName)) said.push(walk.currentNode.data);
    for (const el of document.querySelectorAll('*')) for (const name of ['title', 'aria-label', 'placeholder']) if (el.hasAttribute(name)) said.push(el.getAttribute(name));
    return [...new Set(said.map((text) => text.trim()).filter((text) => known.has(text) || mixed(text)))];
  }, [italian, only]);
}
