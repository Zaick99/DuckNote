using System.Text;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Pdf;

/// <summary>Come e' vestito un pezzo di testo sulla pagina.</summary>
internal sealed record PdfDress(PdfFace Face, double Size, uint Colour, uint? Back = null, bool Underline = false, bool Strike = false, string? Link = null);

/// <summary>Cosa si puo' fare di una lettera quando la riga e' piena.</summary>
internal enum PdfCut
{
    None,
    /// <summary>Dopo questa lettera si puo' andare a capo.</summary>
    After,
    /// <summary>Uno spazio: si va a capo dopo, e in fondo alla riga non conta.</summary>
    Space,
    /// <summary>Qui si va a capo comunque.</summary>
    Break
}

/// <summary>Da che parte si legge una lettera.</summary>
internal enum PdfWay : byte
{
    /// <summary>Spazi e punteggiatura: vanno dalla parte di chi hanno intorno.</summary>
    Either,
    Right,
    /// <summary>Ebraico e arabo.</summary>
    Left,
    /// <summary>Le cifre: da sinistra a destra anche in mezzo all'ebraico.</summary>
    Number,
    /// <summary>Un punto, due punti, una barra: fra due cifre sono del numero (10.0.0.5), se no punteggiatura.</summary>
    Joint,
    /// <summary>Una parentesi che si apre o si chiude: le due stanno dalla stessa parte.</summary>
    Open,
    Close
}

/// <summary>Una lettera pronta: il carattere, il segno, la larghezza in punti; per le parentesi anche il segno girato.</summary>
internal readonly record struct PdfCell(PdfFont Font, ushort Glyph, double Width, PdfDress Dress, PdfCut Cut, PdfWay Way = PdfWay.Either, ushort Mirror = 0);

/// <summary>Una riga impaginata: un tratto di un testo, con la sua larghezza e il corpo piu' grande.</summary>
internal sealed record PdfRow(IReadOnlyList<PdfCell> Cells, int From, int To, double Width, double Size);

/// <summary>Da un testo vestito alle righe che stanno in una larghezza, e le righe sulla pagina.</summary>
internal static class PdfText
{
    public static void Append(List<PdfCell> cells, PdfFonts fonts, string text, PdfDress dress)
    {
        int before = 0;
        bool turns = text.Any(one => WayOf(one) == PdfWay.Left);

        foreach (Rune rune in text.EnumerateRunes())
        {
            int letter = rune.Value;

            if (letter == '\n')
            {
                cells.Add(new PdfCell(fonts.Of(dress.Face), 0, 0, dress, PdfCut.Break));
                before = 0;
                continue;
            }

            if (letter == '\t')
            {
                for (int i = 0; i < 4; i++)
                {
                    Add(' ', PdfCut.Space);
                }

                before = ' ';
                continue;
            }

            // i segni che non si vedono: unioni e varianti delle faccine, controlli
            if (Rune.IsControl(rune) || letter is 0x200B or 0x200C or 0x200D or 0xFEFF or (>= 0xFE00 and <= 0xFE0F))
            {
                continue;
            }

            // fra due ideogrammi si va a capo ovunque
            if (cells.Count > 0 && Wide(letter) && before != 0 && cells[^1].Cut == PdfCut.None)
            {
                cells[^1] = cells[^1] with { Cut = PdfCut.After };
            }

            Add(letter, letter == ' ' ? PdfCut.Space : Wide(letter) || (letter is '/' or '-' && char.IsLetter((char)Math.Min(before, 0xFFFF))) ? PdfCut.After : PdfCut.None);
            before = letter;
        }

        void Add(int letter, PdfCut cut)
        {
            (PdfFont font, ushort glyph) = fonts.Pick(dress.Face, letter);
            ushort mirror = 0;

            if (turns && Mirrors.IndexOf((char)Math.Min(letter, 0xFFFF)) is >= 0 and var at)
            {
                (PdfFont other, ushort turned) = fonts.Pick(dress.Face, Mirrors[at ^ 1]);
                mirror = other == font ? turned : (ushort)0;
            }

            cells.Add(new PdfCell(font, glyph, font.Source.Advance(glyph) * dress.Size / 1000, dress, cut, WayOf(letter), mirror));
        }
    }

    private const string Mirrors = "()[]{}<>«»";

    private static PdfWay WayOf(int letter) => letter switch
    {
        (>= 0x0590 and <= 0x08FF) or (>= 0xFB1D and <= 0xFDFF) or (>= 0xFE70 and <= 0xFEFC) =>
            letter is (>= 0x0660 and <= 0x0669) or (>= 0x06F0 and <= 0x06F9) ? PdfWay.Number : PdfWay.Left,
        >= '0' and <= '9' => PdfWay.Number,
        '.' or ',' or ':' or '/' => PdfWay.Joint,
        '(' or '[' or '{' => PdfWay.Open,
        ')' or ']' or '}' => PdfWay.Close,
        < 0x10000 when char.IsLetter((char)letter) => PdfWay.Right,
        _ => PdfWay.Either
    };

    /// <summary>
    /// Le lettere di una riga nell'ordine in cui si vedono. L'ebraico e l'arabo si leggono da destra:
    /// scritti nell'ordine del testo uscirebbero al contrario. E' la regola di Unicode (UAX 9) ridotta
    /// a quello che serve a una riga: parole, cifre, e la punteggiatura dalla parte di chi ha intorno.
    /// </summary>
    private static List<PdfCell> Seen(List<PdfCell> cells, int from, int to, bool fromRight)
    {
        int count = to - from, ground = fromRight ? 1 : 0;
        int[] levels = new int[count];
        // vero: la lettera sta col testo che va da destra (le cifre seguono la parola che le precede)
        bool[] turned = new bool[count];
        PdfWay last = fromRight ? PdfWay.Left : PdfWay.Right;

        for (int i = 0; i < count; i++)
        {
            PdfWay way = cells[from + i].Way;
            way = way == PdfWay.Joint && i > 0 && i + 1 < count && cells[from + i - 1].Way == PdfWay.Number && cells[from + i + 1].Way == PdfWay.Number ? PdfWay.Number : way;
            last = way is PdfWay.Left or PdfWay.Right ? way : last;
            levels[i] = way switch
            {
                PdfWay.Left => 1,
                PdfWay.Right => fromRight ? 2 : 0,
                PdfWay.Number => last == PdfWay.Left || fromRight ? 2 : 0,
                _ => -1
            };
            turned[i] = last == PdfWay.Left;
        }

        // una coppia di parentesi va col verso della riga, a meno che dentro e prima ci sia solo l'altro
        Stack<int> opened = [];

        for (int i = 0; i < count; i++)
        {
            if (cells[from + i].Way == PdfWay.Open)
            {
                opened.Push(i);
            }
            else if (cells[from + i].Way == PdfWay.Close && opened.TryPop(out int open))
            {
                PdfWay other = fromRight ? PdfWay.Right : PdfWay.Left, ours = fromRight ? PdfWay.Left : PdfWay.Right;
                List<PdfWay> inside = [.. cells.GetRange(from + open, i - open).Select(cell => cell.Way).Where(way => way is PdfWay.Left or PdfWay.Right)];
                PdfWay previous = cells.GetRange(from, open).Select(cell => cell.Way).LastOrDefault(way => way is PdfWay.Left or PdfWay.Right, ours);

                if (inside.Count > 0)
                {
                    bool line = inside.Contains(ours) || previous == ours;
                    levels[open] = levels[i] = line ? ground : fromRight ? 2 : 1;
                    turned[open] = turned[i] = line == fromRight;
                }
            }
        }

        // uno spazio o un segno fra due parole dello stesso verso e' con loro, se no e' della riga
        for (int i = 0; i < count; i++)
        {
            if (levels[i] >= 0)
            {
                continue;
            }

            int end = i;

            while (end < count && levels[end] < 0)
            {
                end++;
            }

            bool Turned(int at) => at < 0 || at >= count ? fromRight : turned[at];
            int level = Turned(i - 1) == Turned(end) ? (Turned(end) ? 1 : fromRight ? 2 : 0) : ground;
            Array.Fill(levels, level, i, end - i);
            i = end - 1;
        }

        List<PdfCell> seen = [];

        for (int i = 0; i < count; i++)
        {
            PdfCell cell = cells[from + i];
            seen.Add(levels[i] == 1 && cell.Mirror != 0 ? cell with { Glyph = cell.Mirror, Width = cell.Font.Source.Advance(cell.Mirror) * cell.Dress.Size / 1000 } : cell);
        }

        for (int level = 2; level >= 1; level--)
        {
            for (int i = 0; i < count; i++)
            {
                int end = i;

                while (end < count && levels[end] >= level)
                {
                    end++;
                }

                if (end > i)
                {
                    seen.Reverse(i, end - i);
                    Array.Reverse(levels, i, end - i);
                    i = end;
                }
            }
        }

        return seen;
    }

    private static bool Wide(int letter) => letter is (>= 0x2E80 and <= 0x9FFF) or (>= 0xAC00 and <= 0xD7AF) or (>= 0xF900 and <= 0xFAFF) or (>= 0xFF00 and <= 0xFF60) or (>= 0x20000 and <= 0x3FFFF);

    public static double Measure(PdfFonts fonts, string text, PdfDress dress)
    {
        List<PdfCell> cells = [];
        Append(cells, fonts, text, dress);
        return cells.Sum(cell => cell.Width);
    }

    /// <summary>Le righe di un testo in una larghezza: a capo fra le parole, e dentro solo a quelle che non ci stanno.</summary>
    public static List<PdfRow> Wrap(List<PdfCell> cells, double width, double emptySize)
    {
        List<PdfRow> rows = [];
        int start = 0, cut = -1;
        double used = 0;
        bool turns = cells.Exists(cell => cell.Way == PdfWay.Left);
        bool fromRight = turns && cells.Find(cell => cell.Way is PdfWay.Left or PdfWay.Right).Way == PdfWay.Left;

        for (int i = 0; i < cells.Count; i++)
        {
            PdfCell cell = cells[i];

            if (cell.Cut == PdfCut.Break)
            {
                Close(i);
                start = i + 1;
                (cut, used) = (-1, 0);
                continue;
            }

            while (used + cell.Width > width + 0.01 && i > start && cell.Cut != PdfCut.Space)
            {
                int end = cut >= start ? cut + 1 : i;
                Close(end);
                start = end;
                cut = -1;
                used = 0;

                for (int j = start; j < i; j++)
                {
                    used += cells[j].Width;
                }
            }

            used += cell.Width;

            if (cell.Cut != PdfCut.None)
            {
                cut = i;
            }
        }

        Close(cells.Count);
        return rows;

        void Close(int end)
        {
            double size = 0;

            for (int i = start; i < end; i++)
            {
                size = Math.Max(size, cells[i].Dress.Size);
            }

            // gli spazi in fondo non contano (e non si sottolineano)
            int last = end;

            while (last > start && cells[last - 1].Cut == PdfCut.Space && cells[last - 1].Dress.Back is null)
            {
                last--;
            }

            double wide = 0;

            for (int i = start; i < last; i++)
            {
                wide += cells[i].Width;
            }

            rows.Add(turns ? new PdfRow(Seen(cells, start, last, fromRight), 0, last - start, wide, size > 0 ? size : emptySize)
                : new PdfRow(cells, start, last, wide, size > 0 ? size : emptySize));
        }
    }

    /// <summary>La larghezza della parola piu' lunga e del testo tutto su una riga: servono alle colonne delle tabelle.</summary>
    public static (double Least, double Most) Reach(List<PdfCell> cells)
    {
        double least = 0, most = 0, word = 0, line = 0;

        foreach (PdfCell cell in cells)
        {
            if (cell.Cut == PdfCut.Break)
            {
                (word, line) = (0, 0);
                continue;
            }

            line += cell.Width;
            word = cell.Cut == PdfCut.Space ? 0 : word + cell.Width;
            least = Math.Max(least, word);
            most = Math.Max(most, line);

            if (cell.Cut == PdfCut.After)
            {
                word = 0;
            }
        }

        return (least, most);
    }

    /// <summary>Disegna una riga alta <paramref name="height"/> dal punto dato.</summary>
    public static void Draw(PdfCanvas page, PdfRow row, double x, double top, double height)
    {
        PdfFont? main = row.From < row.To ? row.Cells[row.From].Font : null;

        if (main is null)
        {
            return;
        }

        // la base e' una sola per tutta la riga: il testo e il codice piu' piccolo poggiano insieme
        double tall = (main.Source.Ascent - main.Source.Descent) * row.Size / 1000;
        double baseline = top + ((height - tall) / 2) + (main.Source.Ascent * row.Size / 1000);

        for (int from = row.From; from < row.To;)
        {
            PdfDress dress = row.Cells[from].Dress;
            int to = from;
            double wide = 0;

            while (to < row.To && row.Cells[to].Dress == dress)
            {
                wide += row.Cells[to++].Width;
            }

            if (dress.Back is { } back)
            {
                page.Rect(x - 1, baseline - (dress.Size * 0.92), wide + 2, dress.Size * 1.24, back, 2);
            }

            double at = x;

            for (int i = from; i < to;)
            {
                PdfFont font = row.Cells[i].Font;
                List<ushort> glyphs = [];
                double start = at;

                while (i < to && row.Cells[i].Font == font)
                {
                    glyphs.Add(row.Cells[i].Glyph);
                    at += row.Cells[i++].Width;
                }

                page.Text(font, dress.Size, start, baseline, glyphs, dress.Colour);
            }

            if (dress.Underline)
            {
                page.Line(x, baseline + (dress.Size * 0.13), x + wide, baseline + (dress.Size * 0.13), dress.Colour, dress.Size * 0.055);
            }

            if (dress.Strike)
            {
                page.Line(x, baseline - (dress.Size * 0.27), x + wide, baseline - (dress.Size * 0.27), dress.Colour, dress.Size * 0.055);
            }

            if (dress.Link is { } link)
            {
                page.Links.Add((x, top, wide, height, link));
            }

            x += wide;
            from = to;
        }
    }
}
