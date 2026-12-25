// Le voci di en.json che una pagina usa davvero, per l'opzione "define" di esbuild: si cercano nei
// sorgenti L.T('…'), L.T`…${x}…`, L.In('dove', '…') e L.every('…'). Una chiave senza traduzione
// ferma la build, cosi' un testo nuovo non resta a meta'.
import { readFileSync, readdirSync, statSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));

/** Tutti i .js di una cartella. */
function sources(folder) {
  return readdirSync(folder).flatMap((name) => {
    const path = join(folder, name);
    return statSync(path).isDirectory() ? sources(path) : name.endsWith('.js') ? [path] : [];
  });
}

/** La stringa che comincia (con le sue virgolette) a at: [valore, dove finisce]. */
function quoted(source, at) {
  const mark = source[at];
  let end = at + 1;
  while (end < source.length && source[end] !== mark) end += source[end] === '\\' ? 2 : 1;
  return [unescaped(source.slice(at + 1, end)), end + 1];
}

function unescaped(raw) {
  return raw.replace(/\\(u\{([0-9a-f]+)\}|u([0-9a-f]{4})|x([0-9a-f]{2})|\r?\n|[\s\S])/gi, (_, all, long, four, two) => {
    const code = long ?? four ?? two;
    if (code) return String.fromCodePoint(parseInt(code, 16));
    return { n: '\n', t: '\t', r: '\r', 0: '\0', '\n': '', '\r\n': '' }[all] ?? all;
  });
}

/** Il template (senza l'apice iniziale) come chiave: ogni ${…} diventa {0}, {1}… */
function template(source, at) {
  let key = '';
  let hole = 0;
  let from = at;
  let i = at;
  while (i < source.length && source[i] !== '`') {
    if (source[i] === '\\') { i += 2; continue; }
    if (source[i] === '$' && source[i + 1] === '{') {
      key += `${unescaped(source.slice(from, i))}{${hole++}}`;
      i = closing(source, i + 2);
      from = i;
      continue;
    }
    i++;
  }
  return [key + unescaped(source.slice(from, i)), i + 1];
}

/** Dove finisce un ${…}: conta le graffe e salta stringhe e template. */
function closing(source, at) {
  let depth = 1;
  let i = at;
  while (depth > 0 && i < source.length) {
    const c = source[i];
    if (c === "'" || c === '"') { i = quoted(source, i)[1]; continue; }
    if (c === '`') { i = template(source, i + 1)[1]; continue; }
    if (c === '{') depth++;
    if (c === '}') depth--;
    i++;
  }
  return i;
}

/** Le chiavi usate in un sorgente. */
export function keysOf(source) {
  const keys = [];
  for (const m of source.matchAll(/(?<![\w$.])L\.(T|every)(?:\(\s*(?=['"])|`)|(?<![\w$.])L\.In\(\s*(['"])([^'"]+)\2\s*,\s*(?=['"])/g)) {
    const at = m.index + m[0].length;
    if (m[3]) keys.push(`${m[3]}|${quoted(source, at)[0]}`);
    else keys.push(m[0].endsWith('`') ? template(source, at)[0] : quoted(source, at)[0]);
  }
  return keys;
}

/** define per esbuild: DUCK_WORDS con le voci usate nelle cartelle date (relative a chi chiama). */
export function words(...folders) {
  const all = JSON.parse(readFileSync(join(here, 'en.json'), 'utf8'));
  const used = [...new Set(folders.flatMap(sources).flatMap((path) => keysOf(readFileSync(path, 'utf8'))))].sort();
  const missing = used.filter((key) => !(key in all));
  if (missing.length) throw new Error(`senza inglese in en.json:\n${missing.join('\n')}`);
  return { DUCK_WORDS: JSON.stringify(Object.fromEntries(used.filter((key) => all[key] !== key).map((key) => [key, all[key]]))) };
}
