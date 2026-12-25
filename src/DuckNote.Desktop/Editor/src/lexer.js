// Le lingue dei blocchi di codice e il loro colore: la copia esatta di CodeLanguage.cs e
// CodeLexer.cs della libreria comune, che colora i blocchi nella versione Windows. Stessi passi
// nello stesso ordine, cosi' un blocco ha gli stessi colori sulle due piattaforme: le prove
// (test/lexer.mjs e CodeInkParityTests.cs) confrontano i due su tests/fixtures/code-ink.json.
// Niente ProseMirror qui dentro: si prova anche con Node da solo.

import { L } from './words.js';

const words = (text) => new Set(text.split(' ').filter(Boolean));
const NONE = [];
const C_BLOCK = [['/*', '*/']];

const syntax = (flavour, keywords, caseless, line, word, start, block, quotes, escape, long) =>
  ({ flavour, keywords: words(keywords), caseless, line, word, start, block, quotes, escape, long });

const JS =
  'async await break case catch class const continue debugger default delete do else export extends ' +
  'false finally for from function if import in instanceof let new null of return static super switch ' +
  'this throw true try typeof undefined var void while with yield';

// Nell'ordine del menu della barra (e dell'enum CodeLanguage).
export const languages = [
  { id: 'text', label: L.T('Testo'), aliases: ['plain', 'txt', 'testo'],
    syntax: syntax('bare', '', false, NONE, NONE, NONE, [], '', '\0', []) },
  { id: 'bash', label: 'Bash', aliases: ['sh', 'shell', 'zsh', 'shellscript'],
    syntax: syntax('shell',
      'alias break case continue declare do done elif else esac eval exec exit export false fi for function ' +
      'if in local readonly read return select set shift source then trap true unset until while',
      false, NONE, ['#'], NONE, [], '"\'`', '\\', []) },
  { id: 'powershell', label: 'PowerShell', aliases: ['ps1', 'ps', 'pwsh', 'psm1'],
    syntax: syntax('powershell',
      'begin break catch class continue data default do dynamicparam else elseif end enum exit filter finally ' +
      'for foreach from function hidden if in param process return static switch throw trap try until using ' +
      'while workflow',
      true, NONE, ['#'], NONE, [['<#', '#>']], '"\'', '`', [['@"', '"@', false], ['@\'', '\'@', false]]) },
  { id: 'batch', label: L.T('Batch (CMD)'), aliases: ['bat', 'cmd', 'dos'],
    syntax: syntax('batch',
      'call cd chdir cls defined do echo else endlocal enabledelayedexpansion enableextensions equ errorlevel ' +
      'exist exit for geq goto gtr if in leq lss neq not nul off on pause popd pushd set setlocal shift start title',
      true, NONE, NONE, ['::'], [], '"', '\0', []) },
  { id: 'python', label: 'Python', aliases: ['py', 'python3'],
    syntax: syntax('python',
      'and as assert async await break class continue def del elif else except False finally for from ' +
      'global if import in is lambda None nonlocal not or pass raise return self True try while with yield',
      false, ['#'], NONE, NONE, [], '"\'', '\\', [['"""', '"""', true], ['\'\'\'', '\'\'\'', true]]) },
  { id: 'csharp', label: 'C#', aliases: ['cs', 'c#', 'dotnet'],
    syntax: syntax('csharp',
      'abstract async await base bool break byte case catch char class const continue decimal default ' +
      'delegate do double dynamic else enum event explicit extern false finally fixed float for foreach get ' +
      'global goto if implicit in init int interface internal is lock long nameof namespace new null object ' +
      'operator out override params partial private protected public readonly record ref required return ' +
      'sealed set short sizeof static string struct switch this throw true try typeof uint ulong unchecked ' +
      'unsafe ushort using var virtual void volatile when where while yield',
      false, ['//'], NONE, NONE, C_BLOCK, '"\'', '\\', [['"""', '"""', false]]) },
  { id: 'javascript', label: 'JavaScript', aliases: ['js', 'node', 'mjs', 'jsx'],
    syntax: syntax('generic', JS, false, ['//'], NONE, NONE, C_BLOCK, '"\'', '\\', [['`', '`', true]]) },
  { id: 'typescript', label: 'TypeScript', aliases: ['ts', 'tsx'],
    syntax: syntax('generic', JS + ' ' +
      'abstract any asserts bigint boolean declare enum implements infer interface is keyof module namespace ' +
      'never number object override private protected public readonly satisfies string symbol type unique unknown',
      false, ['//'], NONE, NONE, C_BLOCK, '"\'', '\\', [['`', '`', true]]) },
  { id: 'json', label: 'JSON', aliases: ['jsonc'],
    syntax: syntax('json', 'true false null', false, ['//'], NONE, NONE, C_BLOCK, '"', '\\', []) },
  { id: 'yaml', label: 'YAML', aliases: ['yml'],
    syntax: syntax('yaml', 'true false yes no on off null', true, NONE, ['#'], NONE, [], '"\'', '\\', []) },
  { id: 'xml', label: 'XML / HTML', aliases: ['html', 'htm', 'xaml', 'svg', 'xhtml', 'plist', 'csproj'],
    syntax: syntax('xml', '', false, NONE, NONE, NONE, [['<!--', '-->']], '', '\0', [['<![CDATA[', ']]>', false]]) },
  { id: 'sql', label: 'SQL', aliases: ['tsql', 'mysql', 'postgres', 'postgresql', 'sqlite', 'plsql'],
    syntax: syntax('sql',
      'add all alter and as asc auto_increment begin between bigint boolean bool by cascade case cast char check ' +
      'commit constraint create cross database date datetime decimal declare default delete desc distinct drop ' +
      'else end except exec execute exists false fetch float foreign from full function grant group having ' +
      'identity if in index inner insert int integer intersect into is join key left like limit natural next ' +
      'not null numeric nvarchar offset on only or order outer over partition primary procedure real references ' +
      'replace return returning returns revoke right rollback rows schema select serial set smallint table text ' +
      'then timestamp top transaction trigger true truncate union unique update use using values varchar view ' +
      'when where with',
      true, ['--'], NONE, NONE, C_BLOCK, '\'"`', '\0', []) },
  { id: 'css', label: 'CSS', aliases: ['scss', 'less'],
    syntax: syntax('css', '', true, NONE, NONE, NONE, C_BLOCK, '"\'', '\\', []) },
  { id: 'ini', label: 'INI / config', aliases: ['conf', 'cfg', 'toml', 'config', 'properties', 'env'],
    syntax: syntax('ini', 'true false yes no on off null none', true, NONE, [';', '#'], NONE, [], '"\'', '\0', []) },
  { id: 'dockerfile', label: 'Dockerfile', aliases: ['docker', 'containerfile'],
    syntax: syntax('docker',
      'add arg as cmd copy entrypoint env expose from healthcheck label maintainer onbuild run shell ' +
      'stopsignal user volume workdir',
      true, NONE, NONE, ['#'], [], '"\'', '\\', []) },
  { id: 'rust', label: 'Rust', aliases: ['rs'],
    syntax: syntax('rust',
      'as async await break const continue crate dyn else enum extern false fn for if impl in let loop ' +
      'match mod move mut pub ref return self Self static struct super trait true type unsafe use where while',
      false, ['//'], NONE, NONE, C_BLOCK, '"\'', '\\', []) },
  { id: 'go', label: 'Go', aliases: ['golang'],
    syntax: syntax('generic',
      'break case chan const continue default defer else fallthrough false for func go goto if import ' +
      'interface iota map nil package range return select struct switch true type var',
      false, ['//'], NONE, NONE, C_BLOCK, '"\'', '\\', [['`', '`', false]]) },
];

export const AUTO_LABEL = L.T('Automatica');

// le regole per un blocco in "Automatica" di cui non si indovina la lingua
const FALLBACK = syntax('generic', '', false, ['//'], NONE, NONE, [], '"\'', '\\', []);

const byName = new Map();
for (const language of languages) {
  for (const name of [language.id, ...language.aliases]) byName.set(name, language);
}

// Minuscole solo per le lettere inglesi, come AsciiLower in C#.
export const asciiLower = (text) => text.replace(/[A-Z]/g, (c) => String.fromCharCode(c.charCodeAt(0) + 32));

// La lingua da un nome (quello del file o uno dei soliti: ps1, sh, yml...); null se nessuna.
export function languageOf(name) {
  if (!name) return null;
  return byName.get(asciiLower(name.trim())) ?? null;
}

// Il nome ufficiale di una lingua ('' per "Automatica" o per una che non si conosce).
export const tidyLanguage = (name) => languageOf(name)?.id ?? '';

const SIGNS = [
  ['csharp', false, ['using System', 'namespace ', 'public class', 'private ', 'void ', 'string ', '=> ', 'var ']],
  ['python', false, ['def ', 'import ', 'elif ', 'self.', 'print(', '__init__', 'None', 'True']],
  ['javascript', false, ['function ', 'const ', 'let ', '=>', 'console.', 'require(', 'export ', 'null']],
  ['typescript', false, ['function ', 'const ', 'let ', '=>', 'console.', 'export ', 'interface ', ': string', ': number', ': boolean', 'readonly ', 'implements ']],
  ['rust', false, ['fn ', 'let mut', 'impl ', 'pub ', '->', '::', '&str', 'match ']],
  ['go', false, ['package ', 'func ', ':= ', 'import (', 'fmt.', 'go func', 'chan ', 'defer ']],
  ['powershell', false, ['$', 'Get-', 'Set-', 'param(', '-eq ', 'Write-', 'foreach (', '.ps1']],
  ['sql', false, ['select ', 'from ', 'where ', 'join ', 'insert into', 'update ', 'group by', 'order by']],
  ['bash', false, ['#!/bin/', 'echo ', 'fi\n', 'done\n', 'grep ', 'chmod ', 'sudo ', 'mkdir ']],
  ['batch', false, ['@echo off', '\nrem ', 'goto ', '%~dp0', 'set /a', 'setlocal', 'errorlevel', '%%']],
  ['dockerfile', true, ['FROM ', 'RUN ', 'WORKDIR ', 'COPY ', 'ENTRYPOINT', 'EXPOSE ', 'CMD [', 'ENV ']],
  ['yaml', false, ['apiVersion:', 'kind: ', 'metadata:', 'spec:', 'services:', 'image: ', '- name:', 'hosts:']],
  ['css', false, ['px;', 'color:', 'margin:', 'padding:', 'font-size:', 'display:', '@media', 'background:']],
];

// La lingua indovinata dalle righe: un id, 'text' se nessuna.
export function guessLanguage(lines) {
  const code = lines.join('\n');
  const trimmed = code.replace(/^[ \t\r\n]+|[ \t\r\n]+$/g, '');
  if (!trimmed) return 'text';
  const a = trimmed[0];
  const z = trimmed[trimmed.length - 1];
  if (((a === '{' && z === '}') || (a === '[' && z === ']')) && trimmed.includes('":')) return 'json';
  if (a === '<' && z === '>' && (trimmed.includes('</') || trimmed.includes('/>'))) return 'xml';
  const lower = asciiLower(code);
  let best = 'text';
  let most = 0;
  for (const [id, cased, signs] of SIGNS) {
    const score = signs.filter((sign) => (cased ? code.includes(sign) : lower.includes(asciiLower(sign)))).length;
    if (score > most) { best = id; most = score; }
  }
  return most >= 2 ? best : 'text';
}

function guessedSyntax(lines) {
  const id = guessLanguage(lines);
  return id === 'text' ? FALLBACK : byName.get(id).syntax;
}

const PS_OPERATORS = words(
  'and as band bnot bor bxor ceq cge cgt cle clike clt cmatch cne cnotlike cnotmatch contains creplace ' +
  'csplit eq f ge gt ieq ige igt ile ilike ilt imatch in ine inotlike inotmatch ireplace is isnot isplit ' +
  'join le like lt match ne not notcontains notin notlike notmatch or replace shl shr split xor');

// ------------------------------------------------------------------ caratteri

const blank = (c) => c === ' ' || c === '\t';
const isLetter = (c) => /^\p{L}$/u.test(c);
const isLetterOrDigit = (c) => /^[\p{L}\p{Nd}]$/u.test(c);
const isAsciiLetter = (c) => /^[A-Za-z]$/.test(c);
const isAsciiDigit = (c) => /^[0-9]$/.test(c);
const isAsciiLetterOrDigit = (c) => /^[A-Za-z0-9]$/.test(c);
const isAsciiHexDigit = (c) => /^[0-9A-Fa-f]$/.test(c);
const isName = (c) => isLetterOrDigit(c) || c === '_';
const isAsciiName = (c) => isAsciiLetterOrDigit(c) || c === '_';
const isCssName = (c) => isLetterOrDigit(c) || c === '_' || c === '-';
const isXmlName = (c) => isLetterOrDigit(c) || c === '-' || c === '_' || c === ':' || c === '.';

const charAt = (text, at) => (at >= 0 && at < text.length ? text[at] : '\0');

function run(line, at, belongs) {
  let walk = at;
  while (walk < line.length && belongs(line[walk])) walk++;
  return walk - at;
}

const any = (line, at, marks) => marks.some((mark) => line.startsWith(mark, at));

function find(line, from, shut, escape) {
  for (let i = from; i < line.length;) {
    if (escape !== '\0' && line[i] === escape) { i += 2; continue; }
    if (line.startsWith(shut, i)) return i + shut.length;
    i++;
  }
  return -1;
}

function opened(line, at, skip, shut, escaped, ink, carry) {
  const end = find(line, at + skip, shut, escaped ? '\\' : '\0');
  if (end < 0) {
    carry.shut = shut;
    carry.ink = ink;
    carry.escaped = escaped;
    return line.length - at;
  }
  return end - at;
}

function verbatim(line, quote) {
  for (let i = quote + 1; i < line.length; i++) {
    if (line[i] !== '"') continue;
    if (charAt(line, i + 1) === '"') { i++; continue; }
    return i + 1;
  }
  return line.length;
}

function keySpot(line, at) {
  for (let i = 0; i < at; i++) if (!(blank(line[i]) || line[i] === '-')) return false;
  return true;
}

function propertySpot(line, at) {
  let i = at - 1;
  while (i >= 0 && blank(line[i])) i--;
  return i < 0 || line[i] === '{' || line[i] === ';';
}

function followedBy(line, at, wanted) {
  while (at < line.length && blank(line[at])) at++;
  return charAt(line, at) === wanted;
}

function indexOfAny(line, chars, from) {
  for (let i = from; i < line.length; i++) if (chars.includes(line[i])) return i;
  return -1;
}

// ------------------------------------------------------------------ righe

const NOTHING = Object.freeze([0, 'plain']);

// Quel che una riga lascia aperto per la successiva (CodeCarry in C#). nest: le graffe aperte
// di un foglio di stile, 'g' un gruppo di regole come @media, 'd' le dichiarazioni di una regola;
// grouping: si sta scrivendo la testa di un gruppo.
export const freshCarry = () => ({ shut: null, ink: 'plain', escaped: false, nest: '', grouping: false, inTag: false });

const selectors = (carry) => carry.nest === '' || carry.nest[carry.nest.length - 1] === 'g';

const CSS_GROUPS = words('media supports layer container document scope starting-style keyframes -webkit-keyframes');
const CSS_JOINS = words('and not only or');

// I pezzi di una riga, [{text, ink}], pezzi vicini dello stesso colore uniti.
export function lexLine(line, syntax, carry) {
  const spans = [];
  if (syntax.flavour === 'bare') {
    if (line.length > 0) spans.push({ text: line, ink: 'plain' });
    return spans;
  }
  let first = 0;
  while (first < line.length && blank(line[first])) first++;
  for (let at = 0; at < line.length;) {
    let [length, ink] = next(line, at, first, syntax, carry);
    length = Math.min(Math.max(length, 1), line.length - at);
    const text = line.slice(at, at + length);
    const last = spans[spans.length - 1];
    if (last && last.ink === ink) last.text += text;
    else spans.push({ text, ink });
    at += length;
  }
  return spans;
}

// Le righe di un blocco nei loro pezzi. language: l'id scelto nella barra; '' per "Automatica".
export function paintLines(lines, language) {
  const chosen = languageOf(language);
  const rules = chosen ? chosen.syntax : guessedSyntax(lines);
  const carry = freshCarry();
  return lines.map((line) => lexLine(line, rules, carry));
}

function next(line, at, first, s, carry) {
  const rest = line.length - at;

  if (carry.shut) {
    const open = carry.ink;
    const end = find(line, at, carry.shut, carry.escaped ? '\\' : '\0');
    if (end >= 0) { carry.shut = null; carry.ink = 'plain'; carry.escaped = false; }
    return [(end < 0 ? line.length : end) - at, open];
  }

  const here = line[at];
  const prev = charAt(line, at - 1);
  const wordStart = at === 0 || blank(prev);

  if (at === first && any(line, at, s.start)) return [rest, 'comment'];

  for (const [open, shut] of s.block) {
    if (line.startsWith(open, at)) return [opened(line, at, open.length, shut, false, 'comment', carry), 'comment'];
  }

  if (any(line, at, s.line) || ((wordStart || prev === ';') && any(line, at, s.word))) return [rest, 'comment'];

  for (const [open, shut, escaped] of s.long) {
    if (line.startsWith(open, at)) return [opened(line, at, open.length, shut, escaped, 'quote', carry), 'quote'];
  }

  if (s.flavour === 'xml') return xml(line, at, carry);

  const special = specialRule(line, at, first, s, carry);
  if (special[0] > 0) return special;

  if (s.quotes.includes(here) && (!(s.flavour === 'yaml' || s.flavour === 'ini') || wordStart || '[{,:=('.includes(prev))) {
    const end = find(line, at + 1, here, s.escape);
    const length = (end < 0 ? line.length : end) - at;
    return [length, (s.flavour === 'json' || s.flavour === 'yaml') && end >= 0 && followedBy(line, end, ':') ? 'attribute' : 'quote'];
  }

  if (isAsciiDigit(here) && !(isLetterOrDigit(prev) || prev === '_' || prev === '$' || prev === '@')) {
    let length = run(line, at, (c) => isAsciiLetterOrDigit(c) || c === '.' || c === '_');
    if (s.flavour === 'css' && charAt(line, at + length) === '%') length++;
    return [length, 'number'];
  }

  if (wordStartAt(line, at, s.flavour)) return word(line, at, first, s, carry);

  return [1, 'plain'];
}

// ------------------------------------------------------------------ parole

function word(line, at, first, s, carry) {
  const flavour = s.flavour;
  const length = run(line, at, (c) => wordChar(c, flavour));
  const text = line.slice(at, at + length);

  if (flavour === 'css') {
    if (charAt(line, at + length) === '(') return [length, 'call'];
    if (carry.grouping) {
      return [length, CSS_JOINS.has(asciiLower(text)) ? 'keyword' : charAt(line, at + length) === ':' ? 'attribute' : 'plain'];
    }
    if (selectors(carry)) return [length, 'tag'];
    if (propertySpot(line, at) && followedBy(line, at + length, ':')) return [length, 'attribute'];
    if (text.startsWith('--')) return [length, 'variable'];
  }

  const keyword = s.keywords.has(s.caseless ? asciiLower(text) : text)
    && (flavour !== 'docker' || at === first || asciiLower(text) === 'as');
  if (keyword) return [length, 'keyword'];

  if (flavour === 'powershell') {
    const dash = text.indexOf('-');
    if (dash > 0 && isLetter(charAt(text, dash + 1))) return [length, 'call'];
  }

  if (flavour === 'rust' && charAt(line, at + length) === '!' && charAt(line, at + length + 1) !== '=') return [length + 1, 'call'];

  return [length, followedBy(line, at + length, '(') ? 'call' : 'plain'];
}

function wordStartAt(line, at, flavour) {
  const c = line[at];
  if (isLetter(c) || c === '_') return true;
  if (c === '$') return flavour === 'generic';
  if (c === '-' && flavour === 'css') {
    const n = charAt(line, at + 1);
    return isLetter(n) || n === '-' || n === '_';
  }
  return false;
}

const wordChar = (c, flavour) =>
  isLetterOrDigit(c) || c === '_'
  || (c === '$' && flavour === 'generic')
  || (c === '-' && (flavour === 'powershell' || flavour === 'css'));

// ------------------------------------------------------------------ regole delle lingue

function specialRule(line, at, first, s, carry) {
  const here = line[at];
  const next = charAt(line, at + 1);
  const prev = charAt(line, at - 1);
  const wordStart = at === 0 || blank(prev);

  switch (s.flavour) {
    case 'shell':
    case 'docker':
      return here === '$' ? dollar(line, at) : NOTHING;

    case 'ini':
      if (at === first && here === '[') {
        let shut = line.indexOf(']', at + 1);
        if (shut > 0) {
          while (charAt(line, shut + 1) === ']') shut++;
          return [shut + 1 - at, 'tag'];
        }
      } else if (at === first && !s.quotes.includes(here)) {
        const sign = indexOfAny(line, '=:', at);
        let end = sign;
        while (end > at && blank(line[end - 1])) end--;
        if (sign > at && end > at) return [end - at, 'attribute'];
      }
      return here === '$' ? dollar(line, at) : NOTHING;

    case 'powershell':
      return powershell(line, at, wordStart);

    case 'batch':
      return batch(line, at, first, wordStart);

    case 'sql':
      if (here === '@') {
        const start = next === '@' ? at + 2 : at + 1;
        if (isAsciiLetter(charAt(line, start)) || charAt(line, start) === '_') {
          return [start - at + run(line, start, isAsciiName), 'variable'];
        }
      }
      if (here === '$' && isAsciiDigit(next)) return [1 + run(line, at + 1, isAsciiDigit), 'variable'];
      return NOTHING;

    case 'python':
    case 'generic':
      return here === '@' && at === first && (isLetter(next) || next === '_')
        ? [1 + run(line, at + 1, (c) => isName(c) || c === '.'), 'tag']
        : NOTHING;

    case 'csharp':
      if (here === '#' && at === first && isAsciiLetter(next)) return [1 + run(line, at + 1, isAsciiLetter), 'keyword'];
      if (here === '@' && next === '"') return [verbatim(line, at + 1) - at, 'quote'];
      if (((here === '@' && next === '$') || (here === '$' && next === '@')) && charAt(line, at + 2) === '"') {
        return [verbatim(line, at + 2) - at, 'quote'];
      }
      return NOTHING;

    case 'rust':
      if (here === '#' && (next === '[' || (next === '!' && charAt(line, at + 2) === '['))) {
        let depth = 0;
        for (let i = at; i < line.length; i++) {
          if (line[i] === '[') depth++;
          else if (line[i] === ']' && --depth === 0) return [i + 1 - at, 'tag'];
        }
        return [line.length - at, 'tag'];
      }
      return here === '\'' && next !== '\\' && charAt(line, at + 2) !== '\'' && (isLetter(next) || next === '_')
        ? [1 + run(line, at + 1, isName), 'keyword']
        : NOTHING;

    case 'yaml':
      return yaml(line, at, here, next, wordStart);

    case 'css':
      return css(line, at, here, next, carry);

    default:
      return NOTHING;
  }
}

function dollar(line, at) {
  const next = charAt(line, at + 1);
  if (next === '{') {
    const shut = line.indexOf('}', at + 2);
    return shut < 0 ? NOTHING : [shut + 1 - at, 'variable'];
  }
  if (isAsciiLetter(next) || next === '_') return [1 + run(line, at + 1, isAsciiName), 'variable'];
  return isAsciiDigit(next) || '@#?$!*-'.includes(next) ? [2, 'variable'] : NOTHING;
}

function powershell(line, at, wordStart) {
  const here = line[at];
  const next = charAt(line, at + 1);

  if (here === '$') {
    if (next === '{') {
      const shut = line.indexOf('}', at + 2);
      return shut < 0 ? NOTHING : [shut + 1 - at, 'variable'];
    }
    if (isAsciiLetterOrDigit(next) || next === '_') {
      let end = at + 1 + run(line, at + 1, isAsciiName);
      if (charAt(line, end) === ':' && isAsciiLetter(charAt(line, end + 1))) end = end + 1 + run(line, end + 1, isAsciiName);
      return [end - at, 'variable'];
    }
    return '?^$'.includes(next) ? [2, 'variable'] : NOTHING;
  }

  if (here === '-' && isAsciiLetter(next) && (wordStart || charAt(line, at - 1) === '(')) {
    const length = 1 + run(line, at + 1, isAsciiName);
    const name = asciiLower(line.slice(at + 1, at + length));
    return [length, PS_OPERATORS.has(name) ? 'keyword' : 'attribute'];
  }

  if (here === '[' && isAsciiLetter(next)) {
    let depth = 0;
    for (let i = at; i < line.length; i++) {
      const c = line[i];
      if (c === '[') depth++;
      else if (c === ']') {
        if (--depth === 0) return [i + 1 - at, 'tag'];
      } else if (!(isAsciiLetterOrDigit(c) || c === '.' || c === '_' || c === ',')) break;
    }
  }

  return NOTHING;
}

function batch(line, at, first, wordStart) {
  const here = line[at];
  const next = charAt(line, at + 1);

  if ((at === first || (at === first + 1 && line[first] === '@'))
    && asciiLower(line.slice(at, at + Math.min(3, line.length - at))) === 'rem'
    && (at + 3 >= line.length || blank(line[at + 3]))) {
    return [line.length - at, 'comment'];
  }

  if (here === ':' && (isAsciiLetter(next) || next === '_') && wordStart) {
    return [1 + run(line, at + 1, (c) => isAsciiName(c) || c === '-' || c === '.'), 'tag'];
  }

  if (here === '%') {
    if (next === '%') {
      const third = charAt(line, at + 2);
      if (third === '~') {
        const letters = run(line, at + 3, isAsciiLetter);
        return letters > 0 ? [3 + letters, 'variable'] : NOTHING;
      }
      return isAsciiLetter(third) ? [3, 'variable'] : NOTHING;
    }
    if (isAsciiDigit(next) || next === '*') return [2, 'variable'];
    if (next === '~') {
      const letters = run(line, at + 2, isAsciiLetter);
      return isAsciiDigit(charAt(line, at + 2 + letters)) ? [3 + letters, 'variable'] : NOTHING;
    }
    if (isAsciiLetter(next) || next === '_') {
      const shut = line.indexOf('%', at + 1);
      return shut > 0 ? [shut + 1 - at, 'variable'] : NOTHING;
    }
    return NOTHING;
  }

  if (here === '!' && (isAsciiLetter(next) || next === '_')) {
    const shut = line.indexOf('!', at + 1);
    return shut > 0 ? [shut + 1 - at, 'variable'] : NOTHING;
  }

  return NOTHING;
}

function yaml(line, at, here, next, wordStart) {
  if (keySpot(line, at) && !blank(here) && !'"\'#&*!|>[]{},%@`-'.includes(here)) {
    for (let i = at; i < line.length; i++) {
      if (line[i] === ':' && (i + 1 === line.length || blank(line[i + 1]))) return i > at ? [i - at, 'attribute'] : NOTHING;
      if (line[i] === '#' && blank(line[i - 1])) break;
    }
  }
  if ((here === '&' || here === '*') && wordStart && (isLetterOrDigit(next) || next === '_')) {
    return [1 + run(line, at + 1, (c) => !blank(c) && c !== ',' && c !== ']' && c !== '}'), 'variable'];
  }
  if (here === '!' && wordStart && (next === '!' || isLetter(next))) {
    return [1 + run(line, at + 1, (c) => !blank(c)), 'tag'];
  }
  return NOTHING;
}

function css(line, at, here, next, carry) {
  if (here === '{') { carry.nest += carry.grouping ? 'g' : 'd'; carry.grouping = false; return [1, 'plain']; }
  if (here === '}') { carry.nest = carry.nest.slice(0, -1); carry.grouping = false; return [1, 'plain']; }
  if (here === ';') { carry.grouping = false; return [1, 'plain']; }
  if (here === '@' && (isAsciiLetter(next) || next === '-')) {
    const length = 1 + run(line, at + 1, isCssName);
    if (CSS_GROUPS.has(asciiLower(line.slice(at + 1, at + length)))) carry.grouping = true;
    return [length, 'keyword'];
  }
  if (here === '!' && isAsciiLetter(next)) return [1 + run(line, at + 1, isCssName), 'keyword'];
  if (selectors(carry)) {
    if ((here === '.' || here === '#') && (isLetter(next) || next === '_' || next === '-')) {
      return [1 + run(line, at + 1, isCssName), 'attribute'];
    }
    if (here === ':' && (isLetter(next) || next === ':')) {
      const start = next === ':' ? at + 2 : at + 1;
      return [start - at + run(line, start, isCssName), 'keyword'];
    }
  } else if (here === '#' && isAsciiHexDigit(next)) {
    return [1 + run(line, at + 1, isAsciiLetterOrDigit), 'number'];
  }
  return NOTHING;
}

function xml(line, at, carry) {
  const here = line[at];
  const next = charAt(line, at + 1);

  if (here === '<' && (isLetter(next) || next === '/' || next === '?' || next === '!' || next === '_')) {
    let end = at + 1;
    if (next === '/' || next === '?' || next === '!') end++;
    end += run(line, end, isXmlName);
    carry.inTag = true;
    return [end - at, 'tag'];
  }

  if (carry.inTag) {
    if (here === '>') { carry.inTag = false; return [1, 'tag']; }
    if ((here === '/' || here === '?') && next === '>') { carry.inTag = false; return [2, 'tag']; }
    if (here === '"' || here === '\'') {
      const end = find(line, at + 1, here, '\0');
      return [(end < 0 ? line.length : end) - at, 'quote'];
    }
    if (isLetter(here) || here === '_' || here === ':' || here === '@') return [run(line, at, isXmlName), 'attribute'];
    return [1, 'plain'];
  }

  if (here === '&') {
    const end = at + 1 + run(line, at + 1, (c) => isAsciiLetterOrDigit(c) || c === '#');
    if (end > at + 1 && charAt(line, end) === ';') return [end + 1 - at, 'keyword'];
  }

  return [1, 'plain'];
}
