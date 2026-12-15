// I colori del codice sul Mac (src/lexer.js) uguali a quelli di Windows (CodeLexer.cs): gli
// esempi e i risultati attesi stanno in tests/DuckNote.Notes.Tests/Fixtures/code-ink.json, scritti
// dal C# (DUCKNOTE_WRITE_FIXTURES=1 dotnet test). Si prova con Node da solo: node test/lexer.mjs
import { readFileSync } from 'node:fs';
import { guessLanguage, paintLines, languages, languageOf, tidyLanguage } from '../src/lexer.js';

const fixture = new URL('../../../../tests/DuckNote.Notes.Tests/Fixtures/code-ink.json', import.meta.url);
const cases = JSON.parse(readFileSync(fixture, 'utf8'));
let failed = 0;

const show = (rows) => rows.map((row) => row.map(([text, ink]) => (ink === 'plain' ? text : `⟦${ink}:${text}⟧`)).join('')).join('\n    ');

for (const example of cases) {
  const name = `${example.language || 'automatica'}: ${example.lines[0]}`;
  const guess = guessLanguage(example.lines);
  const painted = paintLines(example.lines, example.language).map((row) => row.map((span) => [span.text, span.ink]));

  if (guess !== example.guess) {
    failed++;
    console.log(`✗ ${name}\n    indovinata ${guess}, attesa ${example.guess}`);
  }
  if (JSON.stringify(painted) !== JSON.stringify(example.spans)) {
    failed++;
    console.log(`✗ ${name}\n    JS: ${show(painted)}\n    C#: ${show(example.spans)}`);
  }
}

// i nomi delle lingue: quelli del file, e i soliti alias
const ids = languages.map((language) => language.id);
const expect = (ok, what) => { if (!ok) { failed++; console.log(`✗ ${what}`); } };
expect(ids.join(' ') === 'text bash powershell batch python csharp javascript typescript json yaml xml sql css ini dockerfile rust go', 'ordine delle lingue');
expect(languageOf('PS1')?.id === 'powershell' && languageOf(' yml ')?.id === 'yaml' && languageOf('c#')?.id === 'csharp', 'alias');
expect(tidyLanguage('cobol') === '' && tidyLanguage('') === '' && tidyLanguage('sh') === 'bash', 'lingua sconosciuta = automatica');

console.log(failed ? `${failed} differenze su ${cases.length} esempi` : `✓ ${cases.length} esempi colorati come in C#`);
process.exit(failed ? 1 : 0);
