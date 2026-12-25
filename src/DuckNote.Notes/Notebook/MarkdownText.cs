using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using DuckNote.Notes.Code;
using DuckNote.Notes.Links;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Notebook;

/// <summary>
/// Un testo Markdown come foglio di DuckNote: titoli, elenchi, spunte, citazioni, tabelle, codice,
/// collegamenti e immagini (CommonMark e le estensioni di GitHub e Obsidian che si incontrano di
/// solito). Quello che un foglio non sa tenere si semplifica, e <paramref name="note"/> lo dice.
/// </summary>
/// <param name="link">Dove porta un collegamento (vero se e' un [[nome]]): l'indirizzo per il foglio, o null se resta testo.</param>
/// <param name="stop">Chi importa ha cambiato idea: la lettura si ferma alla riga dopo.</param>
/// <param name="picture">Il riquadro di un'immagine (vero se e' un ![[nome]]), o null se non si puo' avere.</param>
internal sealed partial class MarkdownText(Func<string, bool, string?> link, Func<string, bool, InsetAddress?> picture, Action<string> note, CancellationToken stop = default)
{
    /// <summary>Oltre, elenchi e citazioni uno dentro l'altro restano testo: un file fatto apposta non esaurisce lo stack.</summary>
    private const int MostDepth = 24;

    /// <summary>Quanto lontano si cerca la fine di un collegamento o di un pezzo di codice nella riga.</summary>
    private const int Reach = 4000;

    private const int MostDelimiters = 2000;

    private readonly Dictionary<string, string> _references = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Il titolo scritto nell'intestazione YAML ("title: …"), se c'e'.</summary>
    public string? Title { get; private set; }

    public SheetDoc Read(string text)
    {
        List<string> lines = [.. text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n').Select(Expand)];
        FrontMatter(lines);
        References(lines);
        SheetDoc doc = new();
        doc.Blocks.AddRange(Blocks(lines, 0));

        if (doc.Blocks.Count == 0)
        {
            doc.Blocks.Add(SheetLine.Empty());
        }

        return doc;
    }

    // ------------------------------------------------------------------ righe

    /// <summary>I tab in testa come spazi (a passi di quattro) e via i caratteri di controllo.</summary>
    private static string Expand(string line)
    {
        if (line.All(letter => letter >= ' '))
        {
            return line;
        }

        StringBuilder clean = new(line.Length + 8);
        bool head = true;

        foreach (char letter in line)
        {
            if (letter == '\t' && head)
            {
                clean.Append(' ', 4 - (clean.Length % 4));
            }
            else if (letter is >= ' ' or '\t')
            {
                clean.Append(letter);
                head &= letter == ' ';
            }
        }

        return clean.ToString();
    }

    private void FrontMatter(List<string> lines)
    {
        if (lines.Count < 3 || lines[0].TrimEnd() != "---")
        {
            return;
        }

        int end = lines.FindIndex(1, line => line.TrimEnd() is "---" or "...");

        if (end < 0 || !lines.Skip(1).Take(end - 1).Any(line => FrontKey().IsMatch(line)))
        {
            return;
        }

        foreach (string line in lines.Skip(1).Take(end - 1))
        {
            if (FrontKey().Match(line) is { Success: true } key && key.Groups[1].Value.Equals("title", StringComparison.OrdinalIgnoreCase))
            {
                Title = key.Groups[2].Value.Trim().Trim('"', '\'').Trim();
            }
            else if (line.Trim().Length > 0)
            {
                note(L.T("L'intestazione YAML in testa ai file (etichette, date) non ha un posto nella pagina: si tiene solo il titolo."));
            }
        }

        lines.RemoveRange(0, end + 1);
    }

    /// <summary>Le definizioni «[nome]: indirizzo» stanno dove capita nel file: si raccolgono prima.</summary>
    private void References(List<string> lines)
    {
        string? fence = null;

        for (int i = 0; i < lines.Count; i++)
        {
            if (Fence().Match(lines[i]) is { Success: true } mark)
            {
                string signs = mark.Groups[2].Value;
                fence = fence is null ? signs : signs[0] == fence[0] && signs.Length >= fence.Length && mark.Groups[3].Value.Length == 0 ? null : fence;
            }
            else if (fence is null && Reference().Match(lines[i]) is { Success: true } found && !found.Groups[1].Value.StartsWith('^'))
            {
                _references.TryAdd(found.Groups[1].Value.Trim(), found.Groups[2].Value);
                lines[i] = string.Empty;
            }
        }
    }

    // ------------------------------------------------------------------ blocchi

    private static bool Blank(string line) => string.IsNullOrWhiteSpace(line);

    private static int IndentOf(string line) => line.Length - line.TrimStart(' ').Length;

    private static string Unindent(string line, int by) => line[Math.Min(by, IndentOf(line))..];

    /// <summary>La riga comincia qualcosa di suo: chiude il paragrafo (o la citazione) di prima.</summary>
    private static bool Starts(string line) =>
        Heading().IsMatch(line) || Fence().IsMatch(line) || Rule().IsMatch(line) || QuoteMark().IsMatch(line)
        || (ItemMark().Match(line) is { Success: true } item && item.Groups[4].Value.Trim().Length > 0
            && (!char.IsAsciiDigit(item.Groups[2].Value[0]) || item.Groups[2].Value is "1." or "1)"));

    private List<SheetBlock> Blocks(List<string> lines, int depth)
    {
        List<SheetBlock> blocks = [];
        List<string> open = [];
        bool unclosed = false;

        void Close()
        {
            if (open.Count > 0)
            {
                IReadOnlyList<Piece> pieces = Inline(string.Join('\n', open));

                if (pieces.Count > 0)
                {
                    blocks.Add(new SheetLine(LineKind.Text, pieces));
                }

                open.Clear();
            }
        }

        for (int i = 0; i < lines.Count; i++)
        {
            stop.ThrowIfCancellationRequested();
            string line = lines[i];

            if (Blank(line))
            {
                Close();
                continue;
            }

            if (Fence().Match(line) is { Success: true } fence && !(fence.Groups[2].Value[0] == '`' && fence.Groups[3].Value.Contains('`')))
            {
                string? name = open.Count == 0 ? CodeName(blocks) : null;
                Close();
                i = FencedCode(lines, i, fence, name, blocks);
                continue;
            }

            if (open.Count > 0 && Underline().Match(line) is { Success: true } under)
            {
                IReadOnlyList<Piece> title = Inline(string.Join('\n', open));
                open.Clear();
                blocks.Add(new SheetLine(under.Groups[1].Value[0] == '=' ? LineKind.Heading1 : LineKind.Heading2, title));
                continue;
            }

            if (Heading().Match(line) is { Success: true } heading)
            {
                Close();
                int level = heading.Groups[1].Value.Length;

                if (level > 3)
                {
                    note(L.T("I titoli oltre il terzo livello diventano titoli di terzo livello."));
                }

                blocks.Add(new SheetLine(LineKind.Heading1 + Math.Min(level, 3) - 1, Inline(heading.Groups[2].Value)));
                continue;
            }

            if (Rule().IsMatch(line))
            {
                Close();
                blocks.Add(SheetLine.Empty(LineKind.Rule));
                continue;
            }

            if (depth < MostDepth && QuoteMark().IsMatch(line))
            {
                Close();
                i = Quote(lines, i, depth, blocks);
                continue;
            }

            if (depth < MostDepth && ItemMark().Match(line) is { Success: true } item && (open.Count == 0 || Starts(line)))
            {
                Close();
                i = Item(lines, i, item, depth, blocks);
                continue;
            }

            if (open.Count == 0 && IndentOf(line) >= 4)
            {
                i = IndentedCode(lines, i, blocks);
                continue;
            }

            if (open.Count == 0 && i + 1 < lines.Count && line.Contains('|') && Divider().IsMatch(lines[i + 1])
                && Cells(line).Count == Cells(lines[i + 1]).Count)
            {
                i = Table(lines, i, blocks);
                continue;
            }

            if (!unclosed && line.TrimStart().StartsWith("<!--", StringComparison.Ordinal))
            {
                Close();
                int end = lines.FindIndex(i, row => row.Contains("-->", StringComparison.Ordinal));

                if (end >= 0)
                {
                    string rest = lines[end][(lines[end].IndexOf("-->", StringComparison.Ordinal) + 3)..];

                    if (!Blank(rest))
                    {
                        open.Add(rest.TrimStart());
                    }

                    i = end;
                    continue;
                }

                // nessuna chiusura da qui in fondo: chi viene dopo non la ricerca
                unclosed = true;
            }

            open.Add(open.Count == 0 ? line.TrimStart() : line.TrimStart(' '));
        }

        Close();
        return blocks;
    }

    /// <summary>
    /// Il nome di uno script, come lo scrive l'esportazione di DuckNote: una riga in corsivo, da
    /// sola, subito prima del codice. La riga diventa il nome del blocco.
    /// </summary>
    private static string? CodeName(List<SheetBlock> blocks)
    {
        if (blocks.Count > 0 && blocks[^1] is SheetLine { Kind: LineKind.Text, Pieces: [TextPiece { Marks: TextMarks.Italic, Link: null, Text: { Length: <= CodeHead.MostName } name }] })
        {
            blocks.RemoveAt(blocks.Count - 1);
            return name;
        }

        return null;
    }

    private static SheetLine CodeLine(IEnumerable<string> rows, CodeHead? head)
    {
        List<Piece> pieces = [];

        foreach (string row in rows)
        {
            if (pieces.Count > 0)
            {
                pieces.Add(new BreakPiece());
            }

            pieces.Add(new TextPiece(row));
        }

        return new SheetLine(LineKind.Code, pieces, Code: head is { IsPlain: false } ? head : null);
    }

    private static int FencedCode(List<string> lines, int i, Match fence, string? name, List<SheetBlock> blocks)
    {
        int indent = fence.Groups[1].Value.Length;
        string signs = fence.Groups[2].Value;
        // "```python title=…" e "```{.python}": la lingua e' la prima parola
        string info = fence.Groups[3].Value.Trim().TrimStart('{', '.').Split([' ', ',', '}', '{', ':'], 2)[0];
        List<string> rows = [];
        int at = i + 1;

        for (; at < lines.Count; at++)
        {
            if (Fence().Match(lines[at]) is { Success: true } end && end.Groups[2].Value[0] == signs[0] && end.Groups[2].Value.Length >= signs.Length
                && end.Groups[3].Value.Length == 0)
            {
                break;
            }

            rows.Add(Unindent(lines[at], indent));
        }

        blocks.Add(CodeLine(rows, new CodeHead(info, name ?? string.Empty).Tidy()));
        return at;
    }

    private static int IndentedCode(List<string> lines, int i, List<SheetBlock> blocks)
    {
        List<string> rows = [];
        int at = i;

        for (; at < lines.Count && (Blank(lines[at]) || IndentOf(lines[at]) >= 4); at++)
        {
            rows.Add(Unindent(lines[at], 4));
        }

        while (rows.Count > 0 && Blank(rows[^1]))
        {
            rows.RemoveAt(rows.Count - 1);
        }

        blocks.Add(CodeLine(rows, null));
        return at - 1;
    }

    private int Quote(List<string> lines, int i, int depth, List<SheetBlock> blocks)
    {
        List<string> inner = [];
        int at = i;

        for (; at < lines.Count; at++)
        {
            Match mark = QuoteMark().Match(lines[at]);

            if (mark.Success)
            {
                inner.Add(lines[at][mark.Length..]);
            }
            else if (!Blank(lines[at]) && inner.Count > 0 && !Blank(inner[^1]) && !Starts(lines[at]) && !Fence().IsMatch(inner[^1]))
            {
                // una riga che continua la citazione senza ripetere il segno
                inner.Add(lines[at]);
            }
            else
            {
                break;
            }
        }

        // i riquadri di Obsidian e GitHub: > [!warning] Titolo
        if (Callout().Match(inner[0]) is { Success: true } callout)
        {
            string title = callout.Groups[2].Value.Trim();
            string kind = callout.Groups[1].Value;
            inner[0] = string.Empty;
            blocks.Add(new SheetLine(LineKind.Quote, [new TextPiece(title.Length > 0 ? title : char.ToUpperInvariant(kind[0]) + kind[1..].ToLowerInvariant(), TextMarks.Bold)]));
        }

        foreach (SheetBlock block in Blocks(inner, depth + 1))
        {
            blocks.Add(block is SheetLine { Kind: LineKind.Text } line ? line with { Kind = LineKind.Quote } : block);
        }

        return at - 1;
    }

    /// <summary>
    /// Una voce di elenco con tutto quello che contiene (righe rientrate). Un foglio ha elenchi a
    /// un livello: le voci dentro una voce vengono dopo di lei, nello stesso ordine.
    /// </summary>
    private int Item(List<string> lines, int i, Match item, int depth, List<SheetBlock> blocks)
    {
        string marker = item.Groups[2].Value;
        string rest = item.Groups[4].Value;
        int gap = item.Groups[3].Value.Length;
        int width = item.Groups[1].Value.Length + marker.Length + (gap is 0 or > 4 ? 1 : gap);
        LineKind kind = char.IsAsciiDigit(marker[0]) ? LineKind.Number : LineKind.Bullet;
        bool done = false;

        if (TodoMark().Match(rest) is { Success: true } todo)
        {
            kind = LineKind.Todo;
            done = todo.Groups[1].Value != " ";
            rest = rest[todo.Length..];
        }

        List<string> inner = [gap > 4 ? new string(' ', gap - 1) + rest : rest];
        string? fence = OpenFence(null, inner[0]);
        int at = i + 1;

        for (; at < lines.Count; at++)
        {
            string line = lines[at];

            if (Blank(line))
            {
                inner.Add(string.Empty);
                continue;
            }

            if (IndentOf(line) >= width)
            {
                inner.Add(line[width..]);
                fence = OpenFence(fence, inner[^1]);
                continue;
            }

            // una riga del paragrafo che va avanti senza rientro
            if (fence is null && !Blank(inner[^1]) && !Starts(line) && !ItemMark().IsMatch(line) && !Underline().IsMatch(line))
            {
                inner.Add(line.TrimStart());
                continue;
            }

            break;
        }

        // le righe vuote in fondo sono dell'elenco, non della voce
        int last = inner.FindLastIndex(line => !Blank(line));
        at -= inner.Count - 1 - Math.Max(last, 0);
        inner.RemoveRange(last + 1, inner.Count - last - 1);

        List<SheetBlock> content = Blocks(inner, depth + 1);
        List<Piece> pieces = [];
        int taken = 0;

        // il testo della voce, coi suoi paragrafi uno sotto l'altro. Quello che sta sotto un punto
        // numerato resta nel punto, una riga per voce: in un elenco solo i numeri ripartirebbero da 1
        int count = 0;

        while (taken < content.Count && content[taken] is SheetLine text
            && (text.Kind == LineKind.Text || (kind == LineKind.Number && text.Kind is LineKind.Bullet or LineKind.Number && pieces.Count > 0)))
        {
            if (pieces.Count > 0)
            {
                pieces.Add(new BreakPiece());
            }

            if (text.Kind == LineKind.Text)
            {
                pieces.AddRange(text.Pieces);
            }
            else
            {
                note(L.T("Le voci sotto un punto numerato restano nel punto, una riga per voce."));
                count = text.Kind == LineKind.Number ? count + 1 : 0;
                string sign = text.Kind == LineKind.Number ? string.Create(CultureInfo.InvariantCulture, $"{count}) ") : "– ";
                IReadOnlyList<Piece> inside = text.Pieces;

                // il segno sta col primo pezzo se e' testo semplice: un pezzo in meno
                if (inside.Count > 0 && inside[0] is TextPiece { Marks: TextMarks.None, Link: null } head)
                {
                    pieces.Add(head with { Text = sign + head.Text });
                    pieces.AddRange(inside.Skip(1));
                }
                else
                {
                    pieces.Add(new TextPiece(sign));
                    pieces.AddRange(inside);
                }
            }

            taken++;
        }

        if (taken > 0 || content.Count == 0)
        {
            blocks.Add(new SheetLine(kind, pieces, done));
        }

        if (content.Skip(taken).Any(block => block is SheetLine { Kind: LineKind.Bullet or LineKind.Number or LineKind.Todo }))
        {
            note(L.T("Gli elenchi uno dentro l'altro diventano un elenco solo, nello stesso ordine."));
        }

        blocks.AddRange(content.Skip(taken));
        return at - 1;
    }

    private static string? OpenFence(string? open, string line)
    {
        if (Fence().Match(line) is not { Success: true } mark)
        {
            return open;
        }

        string signs = mark.Groups[2].Value;
        return open is null ? signs : signs[0] == open[0] && signs.Length >= open.Length && mark.Groups[3].Value.Length == 0 ? null : open;
    }

    // ------------------------------------------------------------------ tabelle

    private int Table(List<string> lines, int i, List<SheetBlock> blocks)
    {
        List<InsetPiece> pictures = [];
        List<IReadOnlyList<IReadOnlyList<SheetLine>>> rows = [];
        int columns = Cells(lines[i]).Count;
        rows.Add(Row(lines[i], columns, pictures));
        int at = i + 2;

        for (; at < lines.Count && !Blank(lines[at]) && !(Starts(lines[at]) && !lines[at].TrimStart().StartsWith('|')); at++)
        {
            rows.Add(Row(lines[at], columns, pictures));
        }

        blocks.Add(new SheetTable(rows));

        // un riquadro sta nel testo, non in una cella: le immagini vengono subito sotto
        if (pictures.Count > 0)
        {
            note(L.T("Le immagini dentro una tabella stanno subito sotto la tabella."));
            blocks.AddRange(pictures.Select(one => new SheetLine(LineKind.Text, [one])));
        }

        return at - 1;
    }

    private IReadOnlyList<IReadOnlyList<SheetLine>> Row(string line, int columns, List<InsetPiece> pictures)
    {
        List<string> cells = Cells(line);
        List<IReadOnlyList<SheetLine>> row = [];

        for (int c = 0; c < columns; c++)
        {
            List<SheetLine> inside = [];
            List<Piece> current = [];

            foreach (Piece piece in c < cells.Count ? Inline(cells[c]) : [])
            {
                switch (piece)
                {
                    case InsetPiece inset:
                        pictures.Add(inset);
                        break;

                    case BreakPiece:
                        inside.Add(new SheetLine(LineKind.Text, current));
                        current = [];
                        break;

                    default:
                        current.Add(piece);
                        break;
                }
            }

            inside.Add(new SheetLine(LineKind.Text, current));
            row.Add(inside);
        }

        return row;
    }

    /// <summary>Le celle di una riga: divise dalle barre, tranne quelle scritte «\|».</summary>
    private static List<string> Cells(string line)
    {
        string text = line.Trim();
        List<string> cells = [];
        StringBuilder cell = new();

        for (int i = text.StartsWith('|') ? 1 : 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                // la barra perde il suo segno, gli altri li legge la riga
                cell.Append(text[i + 1] == '|' ? "|" : text.Substring(i, 2));
                i++;
            }
            else if (text[i] == '|')
            {
                cells.Add(cell.ToString().Trim());
                cell.Clear();
            }
            else
            {
                cell.Append(text[i]);
            }
        }

        if (cell.ToString().Trim().Length > 0 || cells.Count == 0)
        {
            cells.Add(cell.ToString().Trim());
        }

        return cells;
    }

    // ------------------------------------------------------------------ dentro la riga

    /// <summary>Un pezzo mentre si legge: testo, un a capo, un'immagine, o una fila di segni (*, _, ~, =) da accoppiare.</summary>
    private sealed class Node
    {
        public string Text = string.Empty;
        public TextMarks Marks;
        public string? Link;
        public InsetAddress? Inset;
        public bool Break;
        public char Sign;
        public int Count;
        public int Born;
        public bool Opens;
        public bool Closes;
    }

    private IReadOnlyList<Piece> Inline(string text) => Pieces(Nodes(text.Trim(), TextMarks.None, inLink: false, 0));

    private static IReadOnlyList<Piece> Pieces(List<Node> nodes)
    {
        List<Piece> pieces = [];
        StringBuilder text = new();
        Node? first = null;

        void Flush()
        {
            if (first is not null && text.Length > 0)
            {
                pieces.Add(new TextPiece(text.ToString(), first.Marks, Link: first.Link));
            }

            text.Clear();
            first = null;
        }

        // i pezzi vicini vestiti allo stesso modo sono un pezzo solo
        foreach (Node node in nodes.Where(node => node.Inset is not null || node.Break || node.Text.Length > 0))
        {
            bool written = node.Inset is null && !node.Break;

            if (!written || first is null || first.Marks != node.Marks || first.Link != node.Link)
            {
                Flush();
            }

            if (written)
            {
                first ??= node;
                text.Append(node.Text);
            }
            else
            {
                pieces.Add(node.Inset is { } inset ? new InsetPiece(inset) : new BreakPiece());
            }
        }

        Flush();

        // niente spazi in testa, in coda e attorno agli a capo
        for (int i = pieces.Count - 1; i >= 0; i--)
        {
            if (pieces[i] is TextPiece piece && !piece.Marks.HasFlag(TextMarks.Code))
            {
                string trimmed = piece.Text;
                trimmed = i == 0 || pieces[i - 1] is BreakPiece ? trimmed.TrimStart() : trimmed;
                trimmed = i == pieces.Count - 1 || pieces[i + 1] is BreakPiece ? trimmed.TrimEnd() : trimmed;

                if (trimmed.Length == 0)
                {
                    pieces.RemoveAt(i);
                }
                else if (trimmed.Length != piece.Text.Length)
                {
                    pieces[i] = piece with { Text = trimmed };
                }
            }
        }

        while (pieces.Count > 0 && pieces[^1] is BreakPiece)
        {
            pieces.RemoveAt(pieces.Count - 1);
        }

        return pieces;
    }

    private List<Node> Nodes(string text, TextMarks html, bool inLink, int depth)
    {
        List<Node> nodes = [];
        StringBuilder plain = new();
        int i = 0;

        void Flush()
        {
            if (plain.Length > 0)
            {
                nodes.Add(new Node { Text = plain.ToString(), Marks = html });
                plain.Clear();
            }
        }

        while (i < text.Length)
        {
            char letter = text[i];

            switch (letter)
            {
                case '\\' when i + 1 < text.Length && text[i + 1] == '\n':
                    Flush();
                    nodes.Add(new Node { Break = true });
                    i += 2;
                    continue;

                case '\\' when i + 1 < text.Length && (char.IsAsciiLetterOrDigit(text[i + 1]) || text[i + 1] <= ' ' || text[i + 1] > '~') is false:
                    plain.Append(text[i + 1]);
                    i += 2;
                    continue;

                case '\n':
                    if (plain.Length >= 2 && plain[^1] == ' ' && plain[^2] == ' ')
                    {
                        Flush();
                        nodes.Add(new Node { Break = true });
                    }
                    else if (plain.Length > 0 || nodes.Count > 0)
                    {
                        plain.Append(' ');
                    }

                    i++;
                    continue;

                case '`':
                {
                    int count = Run(text, i, '`');
                    int end = CloseTicks(text, i + count, count);

                    if (end < 0)
                    {
                        plain.Append('`', count);
                        i += count;
                        continue;
                    }

                    string code = text[(i + count)..end].Replace('\n', ' ');

                    if (code.Length > 2 && code[0] == ' ' && code[^1] == ' ' && code.Trim().Length > 0)
                    {
                        code = code[1..^1];
                    }

                    Flush();
                    nodes.Add(new Node { Text = code, Marks = html | TextMarks.Code });
                    i = end + count;
                    continue;
                }

                case '&' when Entity().Match(text, i) is { Success: true } entity &&  WebUtility.HtmlDecode(entity.Value) is var decoded && decoded != entity.Value:
                    plain.Append(string.Concat(decoded.Where(one => one >= ' ')));
                    i += entity.Length;
                    continue;

                case '!' when i + 1 < text.Length && text[i + 1] == '[' && Picture(text, i) is { } shown:
                    Flush();
                    nodes.Add(shown.Node);
                    shown.Node.Marks |= html;
                    i = shown.End;
                    continue;

                case '[' when !inLink && depth < 6 && Bracket(text, i, html, depth) is { } found:
                    Flush();
                    nodes.AddRange(found.Nodes);
                    i = found.End;
                    continue;

                case '<' when Angle(text, i, inLink, ref html) is { } angle:
                    // i segni del tag valgono da qui in poi: quello di prima e' gia' scritto coi suoi
                    if (plain.Length > 0)
                    {
                        nodes.Add(new Node { Text = plain.ToString(), Marks = angle.Before });
                        plain.Clear();
                    }

                    if (angle.Node is { } piece)
                    {
                        nodes.Add(piece);
                    }

                    i = angle.End;
                    continue;

                case '*' or '_' or '~' or '=':
                {
                    int count = Run(text, i, letter);

                    if (letter is '~' or '=' && count != 2)
                    {
                        plain.Append(letter, count);
                        i += count;
                        continue;
                    }

                    Flush();
                    nodes.Add(Signs(text, i, letter, count, html));
                    i += count;
                    continue;
                }

                case 'h' or 'H' when !inLink && (i == 0 || !char.IsLetterOrDigit(text[i - 1])) && BareAddress(text, i) is { } bare:
                    Flush();
                    nodes.Add(new Node { Text = bare, Marks = html, Link = link(bare, false) });
                    i += bare.Length;
                    continue;
            }

            plain.Append(letter);
            i++;
        }

        Flush();
        Pair(nodes);
        return nodes;
    }

    private static int Run(string text, int at, char sign)
    {
        int end = at;

        while (end < text.Length && text[end] == sign)
        {
            end++;
        }

        return end - at;
    }

    private static int CloseTicks(string text, int from, int count)
    {
        int limit = Math.Min(text.Length, from + Reach);

        for (int i = from; i < limit; i++)
        {
            if (text[i] == '`')
            {
                int run = Run(text, i, '`');

                if (run == count)
                {
                    return i;
                }

                i += run - 1;
            }
        }

        return -1;
    }

    /// <summary>Un indirizzo scritto da solo nel testo, senza la punteggiatura della frase in coda.</summary>
    private static string? BareAddress(string text, int at)
    {
        if (Bare().Match(text, at) is not { Success: true } match)
        {
            return null;
        }

        string address = match.Value;

        while (address.Length > 0 && (address[^1] is '.' or ',' or ';' or ':' or '!' or '?' or '\'' or '"' or '*' or '_' or '~'
            || (address[^1] == ')' && address.Count(one => one == ')') > address.Count(one => one == '('))))
        {
            address = address[..^1];
        }

        return WebAddress.Parse(address) is not null ? address : null;
    }

    // ------------------------------------------------------------------ collegamenti e immagini

    /// <summary>La parentesi quadra che chiude quella in <paramref name="open"/>, o -1.</summary>
    private static int CloseBracket(string text, int open)
    {
        int level = 0;
        int limit = Math.Min(text.Length, open + Reach);

        for (int i = open; i < limit; i++)
        {
            switch (text[i])
            {
                case '\\':
                    i++;
                    break;

                case '`':
                    int run = Run(text, i, '`');
                    int end = CloseTicks(text, i + run, run);
                    i = end < 0 ? i + run - 1 : end + run - 1;
                    break;

                case '[':
                    level++;
                    break;

                case ']' when --level == 0:
                    return i;
            }
        }

        return -1;
    }

    /// <summary>L'indirizzo fra parentesi tonde dopo le quadre: (indirizzo "titolo") o (&lt;indirizzo&gt;).</summary>
    private static (string Target, int End)? Destination(string text, int open)
    {
        if (open >= text.Length || text[open] != '(')
        {
            return null;
        }

        if (AngleTarget().Match(text, open) is { Success: true } angled)
        {
            return (Unescape(angled.Groups[1].Value), open + angled.Length);
        }

        int level = 0;
        int limit = Math.Min(text.Length, open + Reach);

        for (int i = open; i < limit; i++)
        {
            switch (text[i])
            {
                case '\\':
                    i++;
                    break;

                case '(':
                    level++;
                    break;

                case ')' when --level == 0:
                {
                    string inside = text[(open + 1)..i].Trim();
                    Match titled = TitledTarget().Match(inside);
                    return (Unescape(titled.Success ? titled.Groups[1].Value : inside), i + 1);
                }
            }
        }

        return null;
    }

    private static string Unescape(string written) => WebUtility.HtmlDecode(EscapedSign().Replace(written, "$1"));

    /// <summary>Un'immagine (o un file di Obsidian mostrato nel testo), o null se non e' ne' l'una ne' l'altro.</summary>
    private (Node Node, int End)? Picture(string text, int at)
    {
        if (WikiLink().Match(text, at + 1) is { Success: true } wiki)
        {
            string name = wiki.Groups[1].Value;
            return (Shown(name, true, name), at + 1 + wiki.Length);
        }

        int close = CloseBracket(text, at + 1);

        if (close < 0)
        {
            return null;
        }

        string alt = PlainOf(text[(at + 2)..close]);

        if (Destination(text, close + 1) is { } inline)
        {
            return (Shown(inline.Target, false, alt), inline.End);
        }

        return ReferenceAt(text, at + 1, close) is { } reference ? (Shown(reference.Target, false, alt), reference.End) : null;
    }

    private Node Shown(string target, bool wiki, string alt)
    {
        if (picture(target, wiki) is { } inset)
        {
            return new Node { Inset = inset };
        }

        // un'immagine che non c'e' (o su un sito, che DuckNote non contatta da solo) resta la sua descrizione
        string text = alt.Length > 0 ? alt : L.T("immagine");
        return new Node { Text = $"[{text}]", Link = WebAddress.Safe(Uri.TryCreate(target, UriKind.Absolute, out Uri? address) ? address : null) ? link(target, false) : null };
    }

    private static string PlainOf(string text) => string.Concat(text.Where(letter => letter is not ('*' or '_' or '`' or '[' or ']' or '\\' or '\n'))).Trim();

    private (string Target, int End)? ReferenceAt(string text, int open, int close)
    {
        int end = close + 1;
        string name = text[(open + 1)..close];

        if (end < text.Length && text[end] == '[' && CloseBracket(text, end) is > 0 and var second)
        {
            string given = text[(end + 1)..second];
            name = given.Length > 0 ? given : name;
            end = second + 1;
        }

        return _references.TryGetValue(name.Trim(), out string? target) ? (Unescape(target), end) : null;
    }

    private (List<Node> Nodes, int End)? Bracket(string text, int at, TextMarks html, int depth)
    {
        stop.ThrowIfCancellationRequested();

        // [[Foglio#titolo|come si legge]]
        if (WikiLink().Match(text, at) is { Success: true } wiki)
        {
            string target = wiki.Groups[1].Value;
            string shown = wiki.Groups[2].Success ? wiki.Groups[2].Value : target.TrimStart('#');
            return ([new Node { Text = shown, Marks = html, Link = link(target, true) }], at + wiki.Length);
        }

        // il richiamo di una nota a pie' di pagina: [^1]
        if (Footnote().Match(text, at) is { Success: true } foot)
        {
            return ([new Node { Text = $"[{foot.Groups[1].Value}]", Marks = html }], at + foot.Length);
        }

        int close = CloseBracket(text, at);

        if (close < 0)
        {
            return null;
        }

        (string Target, int End)? target2 = Destination(text, close + 1) ?? ReferenceAt(text, at, close);

        if (target2 is not { } destination)
        {
            return null;
        }

        string? address = link(destination.Target, false);
        List<Node> inner = Nodes(text[(at + 1)..close], html, inLink: true, depth + 1);

        foreach (Node node in inner)
        {
            node.Link = address;
        }

        return (inner, destination.End);
    }

    /// <summary>Il testo dove si e' gia' visto che un commento aperto non si chiude: non si cerca di nuovo a ogni «&lt;!--».</summary>
    private string? _unclosed;

    /// <summary>Un indirizzo fra &lt; &gt;, o un tag HTML: quelli di formattazione valgono, gli altri si tolgono e resta il testo.</summary>
    private (Node? Node, int End, TextMarks Before)? Angle(string text, int at, bool inLink, ref TextMarks html)
    {
        TextMarks before = html;

        if (string.CompareOrdinal(text, at, "<!--", 0, 4) == 0)
        {
            int close = ReferenceEquals(text, _unclosed) ? -1 : text.IndexOf("-->", at + 4, StringComparison.Ordinal);

            if (close < 0)
            {
                _unclosed = text;
                return null;
            }

            return (null, close + 3, before);
        }

        if (AutoLink().Match(text, at) is { Success: true } auto)
        {
            string address = auto.Groups[1].Value;
            return (new Node { Text = address, Marks = html, Link = inLink ? null : link(address, false) }, at + auto.Length, before);
        }

        if (Tag().Match(text, at) is not { Success: true } tag)
        {
            return null;
        }

        string name = tag.Groups["name"].Value.ToLowerInvariant();
        bool closing = tag.Groups["close"].Length > 0;
        int end = at + tag.Length;

        switch (name)
        {
            case "br":
                return (new Node { Break = true }, end, before);

            case "img" when Source().Match(tag.Value) is { Success: true } source:
                return (Shown(WebUtility.HtmlDecode(source.Groups[1].Value), false, Alt().Match(tag.Value) is { Success: true } alt ? WebUtility.HtmlDecode(alt.Groups[1].Value) : string.Empty), end, before);
        }

        TextMarks mark = name switch
        {
            "b" or "strong" => TextMarks.Bold,
            "i" or "em" => TextMarks.Italic,
            "u" or "ins" => TextMarks.Underline,
            "s" or "del" or "strike" => TextMarks.Strike,
            "mark" => TextMarks.Highlight,
            "code" or "kbd" or "samp" or "tt" => TextMarks.Code,
            _ => TextMarks.None
        };

        if (mark == TextMarks.None)
        {
            note(L.T("L'HTML dentro i file si semplifica: resta il testo."));
        }

        html = closing ? html & ~mark : html | mark;
        return (null, end, before);
    }

    // ------------------------------------------------------------------ grassetto, corsivo e gli altri

    private static Node Signs(string text, int at, char sign, int count, TextMarks html)
    {
        char previous = at == 0 ? ' ' : text[at - 1];
        char next = at + count >= text.Length ? ' ' : text[at + count];
        bool left = !char.IsWhiteSpace(next) && (!IsSign(next) || char.IsWhiteSpace(previous) || IsSign(previous));
        bool right = !char.IsWhiteSpace(previous) && (!IsSign(previous) || char.IsWhiteSpace(next) || IsSign(next));
        return new Node
        {
            Text = new string(sign, count),
            Marks = html,
            Sign = sign,
            Count = count,
            Born = count,
            Opens = left && (sign != '_' || !right || IsSign(previous)),
            Closes = right && (sign != '_' || !left || IsSign(next))
        };
    }

    private static bool IsSign(char letter) => char.IsPunctuation(letter) || char.IsSymbol(letter);

    /// <summary>Accoppia le file di segni come vuole CommonMark: ogni chiusura con l'apertura piu' vicina che le va bene.</summary>
    private static void Pair(List<Node> nodes)
    {
        for (int c = 0; c < nodes.Count; c++)
        {
            Node closer = nodes[c];

            while (closer.Sign != '\0' && closer.Closes && closer.Count > 0)
            {
                int o = c - 1;

                for (int seen = 0; o >= 0; o--)
                {
                    Node node = nodes[o];

                    if (node.Sign == '\0')
                    {
                        continue;
                    }

                    if (++seen > MostDelimiters)
                    {
                        o = -1;
                        break;
                    }

                    if (node.Sign == closer.Sign && node.Opens && node.Count > 0
                        && !((node.Closes || closer.Opens) && (node.Born + closer.Born) % 3 == 0 && (node.Born % 3 != 0 || closer.Born % 3 != 0)))
                    {
                        break;
                    }
                }

                if (o < 0)
                {
                    break;
                }

                Node opener = nodes[o];
                int used = opener.Count >= 2 && closer.Count >= 2 ? 2 : 1;
                TextMarks mark = closer.Sign switch
                {
                    '~' => TextMarks.Strike,
                    '=' => TextMarks.Highlight,
                    _ => used == 2 ? TextMarks.Bold : TextMarks.Italic
                };

                for (int between = o + 1; between < c; between++)
                {
                    nodes[between].Marks |= mark;
                    // un segno rimasto in mezzo non si accoppia piu': e' testo
                    nodes[between].Sign = '\0';
                }

                opener.Count -= used;
                closer.Count -= used;
                opener.Text = new string(opener.Sign, opener.Count);
                closer.Text = new string(closer.Sign, closer.Count);
            }
        }
    }

    // ------------------------------------------------------------------ forme

    [GeneratedRegex(@"^([A-Za-z][\w -]*):\s*(.*)$")]
    private static partial Regex FrontKey();

    [GeneratedRegex(@"^ {0,3}\[([^\]\n]+)\]:\s*<?([^\s>]+)>?(?:\s+(?:""[^""]*""|'[^']*'|\([^)]*\)))?\s*$")]
    private static partial Regex Reference();

    [GeneratedRegex(@"^( {0,3})(`{3,}|~{3,})\s*(.*?)\s*$")]
    private static partial Regex Fence();

    [GeneratedRegex(@"^ {0,3}(#{1,6})(?:[ \t]+(.*?))?(?:[ \t]+#+)?[ \t]*$")]
    private static partial Regex Heading();

    [GeneratedRegex(@"^ {0,3}(=+|-+)\s*$")]
    private static partial Regex Underline();

    [GeneratedRegex(@"^ {0,3}([-*_])(?:\s*\1){2,}\s*$")]
    private static partial Regex Rule();

    [GeneratedRegex(@"^ {0,3}> ?")]
    private static partial Regex QuoteMark();

    [GeneratedRegex(@"^\[!([A-Za-z]+)\][-+]?(.*)$")]
    private static partial Regex Callout();

    [GeneratedRegex(@"^( {0,3})([-*+]|\d{1,9}[.)])(?:( +)(.*)|()())$")]
    private static partial Regex ItemMark();

    [GeneratedRegex(@"^\[([ xX])\](?: +|$)")]
    private static partial Regex TodoMark();

    [GeneratedRegex(@"^\s*(?=.*\|)\|?\s*:?-+:?\s*(?:\|\s*:?-+:?\s*)*\|?\s*$")]
    private static partial Regex Divider();

    [GeneratedRegex(@"\G&(?:#[0-9]{1,7}|#[xX][0-9A-Fa-f]{1,6}|[A-Za-z][A-Za-z0-9]{1,31});")]
    private static partial Regex Entity();

    [GeneratedRegex(@"\Ghttps?://[^\s<>]+", RegexOptions.IgnoreCase)]
    private static partial Regex Bare();

    [GeneratedRegex(@"\G\(\s*<([^<>\n]*)>(?:\s+(?:""[^""]*""|'[^']*'))?\s*\)")]
    private static partial Regex AngleTarget();

    [GeneratedRegex(@"^(\S+)\s+(?:""[^""]*""|'[^']*'|\([^)]*\))$")]
    private static partial Regex TitledTarget();

    [GeneratedRegex(@"\\([!-/:-@\[-`{-~])")]
    private static partial Regex EscapedSign();

    [GeneratedRegex(@"\G\[\[([^\[\]|\n]+)(?:\|([^\[\]\n]*))?\]\]")]
    private static partial Regex WikiLink();

    [GeneratedRegex(@"\G\[\^([^\]\s]{1,40})\]:?")]
    private static partial Regex Footnote();

    [GeneratedRegex(@"\G<((?:https?://|mailto:)[^\s<>]+|[\w.+-]+@[\w-]+(?:\.[\w-]+)+)>", RegexOptions.IgnoreCase)]
    private static partial Regex AutoLink();

    [GeneratedRegex(@"\G(?:<(?<close>/?)(?<name>[A-Za-z][A-Za-z0-9-]*)(?:\s[^<>]*)?/?>)")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\ssrc\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex Source();

    [GeneratedRegex(@"\salt\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex Alt();
}
