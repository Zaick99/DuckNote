using System.Globalization;
using System.Text;
using DuckNote.Notes.Charts;
using DuckNote.Notes.Code;
using DuckNote.Notes.Links;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Pdf;

/// <summary>Un'esportazione in PDF: il file, quante pagine e fogli, e cosa non si e' potuto mettere.</summary>
public sealed record PdfExport(byte[] Bytes, int Pages, int Sheets, IReadOnlyList<string> Notes, string Name)
{
    /// <summary>L'avviso dopo il salvataggio: quante pagine, e la prima cosa che manca, se manca.</summary>
    public string Summary(string file)
    {
        string done = Pages == 1 ? L.F($"{file}, 1 pagina.") : L.F($"{file}, {Pages} pagine.");
        return Notes.Count switch
        {
            0 => done,
            1 => $"{done} {Notes[0]}",
            _ => $"{done} {Notes[0]} {(Notes.Count == 2 ? L.T("E un'altra cosa da controllare.") : L.F($"E altre {Notes.Count - 1} cose da controllare."))}"
        };
    }
}

/// <summary>
/// Un foglio o un libro in PDF: coi colori del tema chiaro, testo che si cerca e si
/// copia, codice colorato, tabelle che ripetono l'intestazione, disegni e grafici vettoriali,
/// segnalibri e collegamenti fra i fogli. Lo stesso file da Windows e dal Mac: qui non c'e' nessun
/// motore di stampa, e niente esce dal computer.
/// </summary>
public static class SheetPdf
{
    /// <summary>Un foglio solo.</summary>
    /// <param name="archive">La nota.</param>
    /// <param name="pageId">Il foglio.</param>
    /// <param name="convert">
    /// Quello che sa leggere solo il sistema: un'immagine in un formato che il PDF non ha (gif, webp,
    /// bmp) come PNG, un disegno della versione di prima nel formato di adesso; null se non si legge.
    /// </param>
    /// <exception cref="IOException">Mancano i caratteri del sistema.</exception>
    public static PdfExport Page(NoteArchive archive, string pageId, Func<InsetKind, byte[], byte[]?>? convert = null) => Page(archive, pageId, convert, PdfFonts.System(), PdfPaper.Here);

    /// <summary>Un libro: la prima pagina con l'indice, poi un foglio dopo l'altro.</summary>
    /// <inheritdoc cref="Page(NoteArchive, string, Func{InsetKind, byte[], byte[]})"/>
    public static PdfExport Book(NoteArchive archive, string volumeId, Func<InsetKind, byte[], byte[]?>? convert = null) => Book(archive, volumeId, convert, PdfFonts.System(), PdfPaper.Here);

    internal static PdfExport Page(NoteArchive archive, string pageId, Func<InsetKind, byte[], byte[]?>? convert, PdfFonts fonts, PdfPaper paper)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArchivedPage page = archive.Pages.FirstOrDefault(one => one.Id == pageId) ?? throw new ArgumentException(L.T("La pagina non c'è."), nameof(pageId));
        string book = archive.Volumes.FirstOrDefault(one => one.Id == page.VolumeId)?.Name ?? string.Empty;
        return new PdfLayout(archive, fonts, paper, convert).Write(PageIds.Title(page.Name), book, [page], index: false);
    }

    internal static PdfExport Book(NoteArchive archive, string volumeId, Func<InsetKind, byte[], byte[]?>? convert, PdfFonts fonts, PdfPaper paper)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArchivedVolume volume = archive.Volumes.FirstOrDefault(one => one.Id == volumeId) ?? throw new ArgumentException(L.T("Il libro non c'e'."), nameof(volumeId));
        string name = volume.Name.Length > 0 ? volume.Name : L.T("Libro");
        return new PdfLayout(archive, fonts, paper, convert).Write(name, name, [.. archive.Pages.Where(page => page.VolumeId == volumeId)], index: true);
    }
}

/// <summary>Il foglio di carta, in punti: Letter in Nord America, A4 nel resto del mondo.</summary>
internal readonly record struct PdfPaper(double Width, double Height)
{
    public static PdfPaper A4 { get; } = new(595.28, 841.89);

    public static PdfPaper Letter { get; } = new(612, 792);

    /// <summary>La carta del paese scelto nel sistema (non della lingua di DuckNote).</summary>
    public static PdfPaper Here => For(L.System);

    public static PdfPaper For(CultureInfo culture)
    {
        try
        {
            return new RegionInfo(culture.Name).TwoLetterISORegionName is "US" or "CA" or "MX" ? Letter : A4;
        }
        catch (ArgumentException)
        {
            // una lingua senza paese
            return A4;
        }
    }
}

/// <summary>Impagina i fogli: il posto di ogni riga, tabella e riquadro, una pagina dopo l'altra.</summary>
internal sealed class PdfLayout(NoteArchive archive, PdfFonts fonts, PdfPaper paper, Func<InsetKind, byte[], byte[]?>? convert)
{
    // in punti: il testo sta in una colonna di circa 90 lettere
    private const double Side = 56, Top = 54, Bottom = 62;
    private readonly double _inner = paper.Width - (2 * Side), _floor = paper.Height - Bottom;

    /// <summary>Un punto dello schermo (1/96 di pollice) in punti tipografici.</summary>
    private const double Pixel = 0.75;

    private const double Body = 10.5, Small = 9, CodeSize = 8.8, CellSize = 9.6;

    private readonly PdfFile _file = new();
    private readonly List<PdfCanvas> _pages = [];
    private readonly List<(string Title, int Level, int Page, double Y)> _marks = [];
    private readonly Dictionary<string, (int Page, double Y)> _places = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PdfPicture?> _pictures = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _notes = new(StringComparer.Ordinal);
    private HashSet<string> _inside = [];
    private string _title = string.Empty;
    private double _y = Top;

    private PdfCanvas Now => _pages[^1];

    private bool AtTop => _y <= Top + 0.01;

    public PdfExport Write(string title, string book, IReadOnlyList<ArchivedPage> sheets, bool index)
    {
        List<(ArchivedPage Page, string Title, SheetDoc Doc)> read = [];

        foreach (ArchivedPage sheet in sheets)
        {
            SheetDoc doc = SheetXaml.Read(sheet.Xaml, out bool readable);
            string name = PageIds.Title(sheet.Name);

            if (readable)
            {
                read.Add((sheet, name, doc));
            }
            else
            {
                _notes.Add(L.F($"«{name}»: la pagina non si legge, non esportata."));
            }
        }

        _inside = [.. read.Select(one => one.Page.Id)];
        string date = DateTime.Now.ToString("d MMMM yyyy", CultureInfo.CurrentCulture);
        List<string> footers = [];
        Action? contents = null;

        if (index)
        {
            contents = Contents(title, date, [.. read.Select(one => (one.Page.Id, one.Title))]);
            footers.AddRange(Enumerable.Repeat(title, _pages.Count));
        }

        foreach ((ArchivedPage page, string name, SheetDoc doc) in read)
        {
            NewPage();
            _title = name;
            _places[page.Id] = (_pages.Count - 1, 0);

            if (index)
            {
                _marks.Add((name, 0, _pages.Count - 1, 0));
            }

            Write(name, new PdfDress(PdfFace.Bold, 21, Token("Label")), 0, _inner, 1.25);
            Write(index || book.Length == 0 ? date : $"{book} · {date}", new PdfDress(PdfFace.Regular, Small, Token("LabelTertiary")), 0, _inner, 1.5);
            _y += 8;
            Blocks(doc, name, index ? 1 : 0);
            footers.AddRange(Enumerable.Repeat(index || book.Length > 0 ? $"{book} · {name}" : name, _pages.Count - footers.Count));
        }

        if (_pages.Count == 0)
        {
            NewPage();
            footers.Add(title);
        }

        contents?.Invoke();
        Footers(footers);
        byte[] bytes = Save(title);

        // quello che si vedra' come un quadratino (le faccine su un Mac, una scrittura che manca)
        if (fonts.Missing.Count > 0)
        {
            string some = string.Join(' ', fonts.Missing.Take(8).Select(char.ConvertFromUtf32)) + (fonts.Missing.Count > 8 ? " …" : string.Empty);
            _notes.Add(fonts.Missing.Count == 1 ? L.F($"Un segno non c'è nei caratteri di questo computer e nel PDF è un quadratino: {some}") : L.F($"{fonts.Missing.Count} segni non ci sono nei caratteri di questo computer e nel PDF sono un quadratino: {some}"));
        }

        return new PdfExport(bytes, _pages.Count, read.Count, [.. _notes], BookMarkdown.FileName(title));
    }

    // ------------------------------------------------------------------ pagine

    private void NewPage()
    {
        _pages.Add(new PdfCanvas(paper.Width, paper.Height));
        _y = Top;
    }

    /// <summary>C'e' ancora posto per un pezzo alto tanto? Se no, pagina nuova.</summary>
    private void Room(double height)
    {
        if (_y + height > _floor && !AtTop)
        {
            NewPage();
        }
    }

    private void Gap(double height)
    {
        if (!AtTop)
        {
            _y += height;
        }
    }

    private static uint Token(string? token)
    {
        string argb = ThemeColours.Hex("light", token ?? "Label") ?? "#FF1F2328";
        return uint.Parse(argb.AsSpan(argb.Length - 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
    }

    /// <summary>L'indice: i fogli coi loro numeri di pagina, che si scrivono alla fine, quando si sanno.</summary>
    private Action Contents(string title, string date, List<(string Id, string Title)> sheets)
    {
        const double Step = 21;
        NewPage();
        Write(title, new PdfDress(PdfFace.Bold, 26, Token("Label")), 0, _inner, 1.25);
        Write((sheets.Count == 1 ? L.T("1 pagina") : L.F($"{sheets.Count} pagine")) + " · " + date, new PdfDress(PdfFace.Regular, Small + 1, Token("LabelTertiary")), 0, _inner, 1.6);
        _y += 14;
        List<(PdfCanvas Page, double Y, string Id, string Title)> lines = [];

        foreach ((string id, string name) in sheets)
        {
            Room(Step);
            lines.Add((Now, _y, id, name));
            _y += Step;
        }

        return () =>
        {
            PdfDress dress = new(PdfFace.Regular, 11, Token("Label")), number = new(PdfFace.Regular, 10, Token("LabelSecondary"));

            foreach ((PdfCanvas page, double y, string id, string name) in lines)
            {
                string at = (_places[id].Page + 1).ToString(CultureInfo.InvariantCulture);
                double wide = PdfText.Measure(fonts, at, number);
                Fit(page, name, dress, Side, y, Step, _inner - 40);
                Fit(page, at, number, Side + _inner - wide, y, Step, wide + 1);
                page.Line(Side, y + Step - 1, Side + _inner, y + Step - 1, Token("SeparatorSoft"), 0.6);
                page.Links.Add((Side, y, _inner, Step, SheetLinks.ToSheet(id)));
            }
        };
    }

    private void Footers(List<string> names)
    {
        PdfDress dress = new(PdfFace.Regular, 8, Token("LabelTertiary"));

        for (int i = 0; i < _pages.Count; i++)
        {
            string number = $"{i + 1} / {_pages.Count}";
            double wide = PdfText.Measure(fonts, number, dress);
            Fit(_pages[i], names[i], dress, Side, paper.Height - 40, 12, _inner - 60);
            Fit(_pages[i], number, dress, paper.Width - Side - wide, paper.Height - 40, 12, wide + 1);
        }
    }

    /// <summary>Un testo su una riga sola, coi puntini se non ci sta.</summary>
    private void Fit(PdfCanvas page, string text, PdfDress dress, double x, double y, double height, double room)
    {
        List<PdfCell> cells = [];
        PdfText.Append(cells, fonts, text.ReplaceLineEndings(" "), dress);
        double wide = cells.Sum(cell => cell.Width);

        if (wide > room)
        {
            List<PdfCell> dots = [];
            PdfText.Append(dots, fonts, "…", dress);
            double left = room - dots.Sum(cell => cell.Width);
            int keep = 0;

            for (double used = 0; keep < cells.Count && used + cells[keep].Width <= left; keep++)
            {
                used += cells[keep].Width;
            }

            cells = [.. cells.Take(keep), .. dots];
        }

        PdfText.Draw(page, new PdfRow(cells, 0, cells.Count, wide, dress.Size), x, y, height);
    }

    // ------------------------------------------------------------------ blocchi

    private void Blocks(SheetDoc doc, string name, int level)
    {
        int number = 0;

        for (int i = 0; i < doc.Blocks.Count; i++)
        {
            if (doc.Blocks[i] is SheetTable table)
            {
                number = 0;
                Table(table);
                continue;
            }

            SheetLine line = (SheetLine)doc.Blocks[i];
            number = line.Kind == LineKind.Number ? number + 1 : 0;

            switch (line.Kind)
            {
                // il titolo in testa uguale al nome del foglio c'e' gia'
                case LineKind.Heading1 when i == 0 && line.Text.Trim().Equals(name, StringComparison.OrdinalIgnoreCase):
                    break;

                case LineKind.Heading1 or LineKind.Heading2 or LineKind.Heading3:
                    Heading(line, level);
                    break;

                case LineKind.Rule:
                    Gap(6);
                    Room(8);
                    Now.Line(Side, _y, Side + _inner, _y, Token("Separator"), 0.8);
                    _y += 8;
                    break;

                case LineKind.Code:
                    Code(line);
                    break;

                case LineKind.Quote:
                    // una citazione di piu' righe e' una barra sola
                    bool first = i == 0 || doc.Blocks[i - 1] is not SheetLine { Kind: LineKind.Quote };
                    bool last = i == doc.Blocks.Count - 1 || doc.Blocks[i + 1] is not SheetLine { Kind: LineKind.Quote };
                    Gap(first ? 4 : 0);
                    Paragraph(line.Pieces, new PdfDress(PdfFace.Italic, Body, Token("LabelSecondary")), 14, bar: true);
                    Gap(last ? 5 : 0);
                    break;

                case LineKind.Bullet or LineKind.Number or LineKind.Todo:
                    Item(line, number);
                    break;

                default:
                    if (line.Pieces.Count == 0)
                    {
                        Gap(Body * 0.8);
                        break;
                    }

                    Paragraph(line.Pieces, new PdfDress(PdfFace.Regular, Body, Token("Label")), 0);
                    Gap(3);
                    break;
            }
        }
    }

    private void Heading(SheetLine line, int level)
    {
        int rank = line.Kind - LineKind.Heading1;
        (double size, double before) = rank switch { 0 => (16.0, 14.0), 1 => (13.2, 12.0), _ => (11.6, 10.0) };
        Gap(before);
        // un titolo non resta da solo in fondo alla pagina
        Room((size * 1.35) + 34);

        if (line.Text.Trim() is { Length: > 0 } text)
        {
            _marks.Add((text.ReplaceLineEndings(" "), level + rank, _pages.Count - 1, _y));
        }

        Paragraph(line.Pieces, new PdfDress(PdfFace.Bold, size, Token("Label")), 0);
        Gap(3);
    }

    private void Item(SheetLine line, int number)
    {
        const double Indent = 17;
        bool done = line.Kind == LineKind.Todo && line.Done;
        PdfDress dress = new(PdfFace.Regular, Body, Token(done ? "LabelTertiary" : "Label"), Strike: done);

        Paragraph(line.Pieces, dress, Indent, mark: (page, x, top, height) =>
        {
            double middle = top + (height / 2);

            switch (line.Kind)
            {
                case LineKind.Bullet:
                    page.Circle(x + 6.5, middle, 1.7, Token("LabelSecondary"));
                    break;

                case LineKind.Number:
                    string sign = number.ToString(CultureInfo.InvariantCulture) + ".";
                    PdfDress small = new(PdfFace.Regular, Body - 0.5, Token("LabelSecondary"));
                    double wide = PdfText.Measure(fonts, sign, small);
                    Fit(page, sign, small, x + Math.Max(0, Indent - 4.5 - wide), top, height, Math.Max(Indent, wide + 1));
                    break;

                default:
                    page.Frame(x + 2.2, middle - 4.2, 8.4, 8.4, Token(done ? "Green" : "LabelTertiary"), 0.9, 2);

                    if (done)
                    {
                        page.Poly([(x + 4.2, middle + 0.1), (x + 5.8, middle + 1.8), (x + 8.7, middle - 1.9)], null, Token("Green"), 1.1, closed: false);
                    }

                    break;
            }
        });
        Gap(1.5);
    }

    /// <summary>I pezzi di una riga come lettere vestite; i riquadri si lasciano a chi impagina.</summary>
    private List<PdfCell> Cells(IEnumerable<Piece> pieces, PdfDress dress)
    {
        List<PdfCell> cells = [];

        foreach (Piece piece in pieces)
        {
            switch (piece)
            {
                case BreakPiece:
                    PdfText.Append(cells, fonts, "\n", dress);
                    break;

                case TextPiece { Text.Length: > 0 } text:
                    PdfText.Append(cells, fonts, text.Text, Dress(text, dress));
                    break;
            }
        }

        return cells;
    }

    private PdfDress Dress(TextPiece text, PdfDress dress)
    {
        PdfFace face = dress.Face
            | (text.Marks.HasFlag(TextMarks.Bold) ? PdfFace.Bold : 0)
            | (text.Marks.HasFlag(TextMarks.Italic) ? PdfFace.Italic : 0)
            | (text.Marks.HasFlag(TextMarks.Code) ? PdfFace.Mono : 0);
        bool code = text.Marks.HasFlag(TextMarks.Code);
        string? link = Target(text.Link);
        uint colour = text.Colour is { Length: > 0 } token ? Token(token) : link is not null ? Token("Blue") : code ? Token("CodeFg") : dress.Colour;
        uint? back = text.Marks.HasFlag(TextMarks.Highlight) ? Token("Highlight") : code ? Token("CodeBg") : dress.Back;
        return new PdfDress(face, code ? dress.Size * 0.92 : dress.Size, colour, back,
            dress.Underline || link is not null || text.Marks.HasFlag(TextMarks.Underline), dress.Strike || text.Marks.HasFlag(TextMarks.Strike), link ?? dress.Link);
    }

    /// <summary>Dove porta un collegamento nel PDF: un sito, una posta, un foglio che c'e' nel documento.</summary>
    private string? Target(string? link)
    {
        if (link is not { Length: > 0 })
        {
            return null;
        }

        if (SheetLinks.SheetOf(link) is { } sheet)
        {
            return _inside.Contains(sheet) ? link : null;
        }

        return Uri.TryCreate(link, UriKind.Absolute, out Uri? address) && WebAddress.Safe(address) ? address.AbsoluteUri : null;
    }

    private void Write(string text, PdfDress dress, double indent, double width, double leading)
    {
        List<PdfCell> cells = [];
        PdfText.Append(cells, fonts, text, dress);

        foreach (PdfRow row in PdfText.Wrap(cells, width, dress.Size))
        {
            double height = row.Size * leading;
            Room(height);
            PdfText.Draw(Now, row, Side + indent, _y, height);
            _y += height;
        }
    }

    /// <summary>Un paragrafo coi suoi riquadri: il testo prima, i riquadri vicini fianco a fianco, il testo dopo.</summary>
    private void Paragraph(IReadOnlyList<Piece> pieces, PdfDress dress, double indent, bool bar = false, Action<PdfCanvas, double, double, double>? mark = null)
    {
        List<Piece> text = [];
        List<InsetAddress> insets = [];

        foreach (Piece piece in pieces)
        {
            if (piece is InsetPiece inset)
            {
                Flush();
                insets.Add(inset.Address);
            }
            else if (insets.Count == 0 || piece is TextPiece { Text: { } written } && written.Trim().Length > 0)
            {
                Row();
                text.Add(piece);
            }
        }

        Flush();
        Row();

        if (mark is not null)
        {
            // una voce vuota ha comunque il suo segno
            text.Add(new TextPiece(" "));
            Flush();
        }

        void Flush()
        {
            if (text.Count == 0)
            {
                return;
            }

            List<PdfCell> cells = Cells(text, dress);
            text.Clear();

            foreach (PdfRow row in PdfText.Wrap(cells, _inner - indent, dress.Size))
            {
                double height = Math.Max(row.Size, dress.Size * 0.9) * (dress.Size > 12 ? 1.3 : 1.48);
                Room(height);

                if (bar)
                {
                    Now.Rect(Side + 2, _y, 2.2, height, Token("Separator"));
                }

                mark?.Invoke(Now, Side, _y, height);
                mark = null;
                PdfText.Draw(Now, row, Side + indent, _y, height);
                _y += height;
            }
        }

        void Row()
        {
            if (insets.Count > 0)
            {
                Insets(insets, indent);
                insets.Clear();
            }
        }
    }

    // ------------------------------------------------------------------ codice

    private void Code(SheetLine line)
    {
        const double Leading = CodeSize * 1.42, Pad = 9, Head = 17;
        string[] lines = line.Text.TrimEnd('\n', ' ').Split('\n');
        CodeHead head = line.Code ?? CodeHead.Plain;
        CodeSyntax syntax = head.Chosen is { } chosen ? CodeLanguages.Syntax(chosen) : CodeLanguages.Guessed(lines);
        List<PdfCell> cells = [];

        foreach (IReadOnlyList<CodeSpan> spans in CodeLexer.Paint(lines, syntax))
        {
            if (cells.Count > 0)
            {
                PdfText.Append(cells, fonts, "\n", new PdfDress(PdfFace.Mono, CodeSize, Token("Label")));
            }

            foreach (CodeSpan span in spans)
            {
                PdfText.Append(cells, fonts, span.Text, new PdfDress(PdfFace.Mono | (span.Ink == CodeInk.Keyword ? PdfFace.Bold : 0), CodeSize, Token(Ink(span.Ink))));
            }

            // una riga vuota in testa e' comunque una riga
            if (cells.Count == 0)
            {
                PdfText.Append(cells, fonts, " ", new PdfDress(PdfFace.Mono, CodeSize, Token("Label")));
            }
        }

        List<PdfRow> rows = PdfText.Wrap(cells, _inner - (2 * Pad), CodeSize);
        string language = head.Chosen is { } known && known != CodeLanguage.Plain ? CodeLanguages.Label(known) : string.Empty;
        bool titled = head.Name.Length > 0 || language.Length > 0;
        Gap(4);
        Room((titled ? Head : 0) + (2 * Pad) + (Math.Min(3, rows.Count) * Leading));

        for (int at = 0; at < rows.Count;)
        {
            double above = at == 0 && titled ? Head : 0;
            int fit = Math.Clamp((int)((_floor - _y - (2 * Pad) - above + 0.01) / Leading), 1, rows.Count - at);
            double height = above + (2 * Pad) - (above > 0 ? 3 : 0) + (fit * Leading);
            Now.Rect(Side, _y, _inner, height, Token("CodeBg"), 7);

            if (above > 0)
            {
                PdfDress name = new(PdfFace.Bold, 8, Token("LabelSecondary")), kind = new(PdfFace.Regular, 8, Token("LabelTertiary"));
                double wide = language.Length > 0 ? PdfText.Measure(fonts, language, kind) : 0;
                Fit(Now, head.Name, name, Side + Pad, _y + 5, 12, _inner - (2 * Pad) - wide - 12);
                Fit(Now, language, kind, Side + _inner - Pad - wide, _y + 5, 12, wide + 1);
            }

            double y = _y + above + Pad - (above > 0 ? 3 : 0);

            for (int i = 0; i < fit; i++)
            {
                PdfText.Draw(Now, rows[at + i], Side + Pad, y + (i * Leading), Leading);
            }

            _y += height;
            at += fit;

            if (at < rows.Count)
            {
                NewPage();
            }
        }

        Gap(7);

        if (line.Pieces.OfType<InsetPiece>().Any())
        {
            _notes.Add(L.F($"«{_title}»: un riquadro dentro un blocco di codice non è esportato."));
        }
    }

    private static string Ink(CodeInk ink) => ink switch
    {
        CodeInk.Keyword => "Purple",
        CodeInk.Quote => "Green",
        CodeInk.Number => "AccentInk",
        CodeInk.Comment => "LabelTertiary",
        CodeInk.Call => "Blue",
        CodeInk.Variable => "Teal",
        CodeInk.Tag => "Red",
        CodeInk.Attribute => "Indigo",
        _ => "Label"
    };

    // ------------------------------------------------------------------ tabelle

    /// <summary>Una riga dentro una cella: il testo, il rientro, il segno dell'elenco.</summary>
    private sealed record CellRow(PdfRow Row, double Indent, double Height, string Sign, bool Done);

    private void Table(SheetTable table)
    {
        const double PadX = 7, PadY = 4.5;
        int columns = table.Columns;

        if (columns == 0)
        {
            return;
        }

        PdfDress plain = new(PdfFace.Regular, CellSize, Token("Label")), strong = plain with { Face = PdfFace.Bold };
        List<List<List<(List<PdfCell> Cells, LineKind Kind, bool Done, int Number)>>> texts = [];
        double[] least = new double[columns], most = new double[columns];

        foreach (IReadOnlyList<IReadOnlyList<SheetLine>> row in table.Rows)
        {
            List<List<(List<PdfCell>, LineKind, bool, int)>> read = [];

            for (int c = 0; c < columns; c++)
            {
                List<(List<PdfCell>, LineKind, bool, int)> cell = [];
                int number = 0;

                foreach (SheetLine line in c < row.Count ? row[c] : [])
                {
                    number = line.Kind == LineKind.Number ? number + 1 : 0;
                    PdfDress dress = texts.Count == 0 || line.Kind is LineKind.Heading1 or LineKind.Heading2 or LineKind.Heading3 ? strong
                        : line.Kind == LineKind.Code ? plain with { Face = PdfFace.Mono, Size = CodeSize }
                        : line.Kind == LineKind.Todo && line.Done ? plain with { Strike = true, Colour = Token("LabelTertiary") } : plain;
                    List<PdfCell> cells = Cells(line.Pieces, dress);
                    (double word, double all) = PdfText.Reach(cells);
                    double indent = Indent(line.Kind);
                    least[c] = Math.Max(least[c], word + indent + (2 * PadX));
                    most[c] = Math.Max(most[c], all + indent + (2 * PadX));
                    cell.Add((cells, line.Kind, line.Done, number));

                    if (line.Pieces.OfType<InsetPiece>().Any())
                    {
                        _notes.Add(L.F($"«{_title}»: un riquadro dentro una tabella non è esportato."));
                    }
                }

                read.Add(cell);
            }

            texts.Add(read);
        }

        double[] widths = Widths(least, most);
        List<List<List<CellRow>>> rows = [.. texts.Select(row => row.Select((cell, c) => cell.SelectMany(line =>
            PdfText.Wrap(line.Cells, Math.Max(8, widths[c] - (2 * PadX) - Indent(line.Kind)), CellSize).Select((one, i) =>
                new CellRow(one, Indent(line.Kind), one.Size * 1.42, i > 0 ? "" : line.Kind switch { LineKind.Bullet => "•", LineKind.Number => line.Number + ".", LineKind.Todo => "☐", _ => "" }, line.Done))).ToList()).ToList())];

        double Tall(List<List<CellRow>> row) => (2 * PadY) + row.Max(cell => Math.Max(CellSize * 1.42, cell.Sum(one => one.Height)));

        Gap(5);
        double headed = Tall(rows[0]);
        Room(headed + (rows.Count > 1 ? Math.Min(60, Tall(rows[1])) : 0));
        bool repeat = headed < 120;

        for (int r = 0; r < rows.Count; r++)
        {
            List<List<CellRow>> left = rows[r];

            // la riga va intera nella pagina dopo; se e' piu' alta di una pagina si continua
            if (_y + Tall(left) > _floor && !AtTop && (Tall(left) < (_floor - Top) * 0.5 || _floor - _y < 60))
            {
                NewPage();

                if (repeat && r > 0)
                {
                    Strip(rows[0], widths, header: true, PadX, PadY);
                }
            }

            while (true)
            {
                double room = _floor - _y - (2 * PadY);
                List<List<CellRow>> now = [], rest = [];

                foreach (List<CellRow> cell in left)
                {
                    int keep = 0;

                    for (double used = 0; keep < cell.Count && (used + cell[keep].Height <= room + 0.01 || (keep == 0 && AtTop)); keep++)
                    {
                        used += cell[keep].Height;
                    }

                    now.Add(cell[..keep]);
                    rest.Add(cell[keep..]);
                }

                Strip(now, widths, r == 0, PadX, PadY);

                if (rest.All(cell => cell.Count == 0))
                {
                    break;
                }

                left = rest;
                NewPage();

                if (repeat && r > 0)
                {
                    Strip(rows[0], widths, header: true, PadX, PadY);
                }
            }
        }

        Gap(8);
    }

    private static double Indent(LineKind kind) => kind is LineKind.Bullet or LineKind.Number or LineKind.Todo ? 13 : kind == LineKind.Quote ? 8 : 0;

    /// <summary>
    /// Le colonne: chi sta nella sua parte ha tutto il suo testo su una riga (un indirizzo, il nome
    /// di un computer); le altre si dividono il resto, ognuna almeno la sua parola piu' lunga.
    /// </summary>
    private double[] Widths(double[] least, double[] most)
    {
        double[] widths = new double[most.Length];
        List<int> open = [.. Enumerable.Range(0, most.Length)];
        double left = _inner;

        while (open.Count > 0 && open.Where(i => most[i] <= left / open.Count).ToList() is { Count: > 0 } fit)
        {
            foreach (int i in fit)
            {
                widths[i] = most[i];
                left -= most[i];
                open.Remove(i);
            }
        }

        if (open.Count == 0)
        {
            return [.. widths.Select(width => width + (left / widths.Length))];
        }

        double needed = open.Sum(i => least[i]), wanted = open.Sum(i => most[i]), fair = left / open.Count;

        if (needed < left)
        {
            foreach (int i in open)
            {
                widths[i] = least[i] + ((left - needed) * (most[i] - least[i]) / Math.Max(1, wanted - needed));
            }

            return widths;
        }

        // parole piu' larghe della pagina: chi puo' tiene le sue, le altre si spezzano
        double kept = open.Where(i => least[i] <= fair).Sum(i => least[i]), over = open.Where(i => least[i] > fair).Sum(i => least[i]);

        foreach (int i in open)
        {
            widths[i] = least[i] <= fair ? least[i] : (left - kept) * least[i] / over;
        }

        return widths;
    }

    /// <summary>Una riga della tabella (o la parte che sta in questa pagina), coi suoi bordi.</summary>
    private void Strip(List<List<CellRow>> cells, double[] widths, bool header, double padX, double padY)
    {
        double height = (2 * padY) + cells.Max(cell => Math.Max(CellSize * 1.42, cell.Sum(one => one.Height)));
        uint border = Token("TableBorder");
        double x = Side;

        if (header)
        {
            Now.Rect(Side, _y, _inner, height, Token("TableHeaderBg"));
        }

        for (int c = 0; c < widths.Length; c++)
        {
            double y = _y + padY;

            foreach (CellRow row in cells[c])
            {
                double middle = y + (row.Height / 2);

                switch (row.Sign)
                {
                    case "•":
                        Now.Circle(x + padX + 4, middle, 1.5, Token("LabelSecondary"));
                        break;
                    case "☐":
                        Now.Frame(x + padX + 0.5, middle - 3.6, 7.2, 7.2, Token(row.Done ? "Green" : "LabelTertiary"), 0.8, 1.8);

                        if (row.Done)
                        {
                            Now.Poly([(x + padX + 2.2, middle), (x + padX + 3.6, middle + 1.5), (x + padX + 6, middle - 1.6)], null, Token("Green"), 1, closed: false);
                        }

                        break;
                    case { Length: > 0 } sign:
                        Fit(Now, sign, new PdfDress(PdfFace.Regular, CellSize, Token("LabelSecondary")), x + padX, y, row.Height, 20);
                        break;
                }

                PdfText.Draw(Now, row.Row, x + padX + row.Indent, y, row.Height);
                y += row.Height;
            }

            Now.Frame(x, _y, widths[c], height, border, 0.6);
            x += widths[c];
        }

        _y += height;
    }

    // ------------------------------------------------------------------ riquadri

    /// <summary>I riquadri vicini, fianco a fianco finche' ci stanno, come nel foglio.</summary>
    private void Insets(List<InsetAddress> addresses, double indent)
    {
        const double Space = 10;
        double inner = _inner - indent;
        List<(InsetAddress Address, double Width, double Height)> row = [];
        Gap(4);

        foreach (InsetAddress address in addresses)
        {
            double width = address.Full ? inner : Math.Min(inner, address.Width * Pixel);
            double height = address.Height * Pixel;

            // un'immagine prende solo il posto che riempie
            if (address.Kind == InsetKind.Picture && Picture(address) is { } picture)
            {
                (double w, double h) = picture.Turn >= 5 ? (picture.Height, picture.Width) : (picture.Width, picture.Height);
                double scale = Math.Min(width / w, height / h);
                (width, height) = (w * scale, h * scale);
            }

            double most = _floor - Top;

            if (height > most)
            {
                (width, height) = (width * most / height, most);
            }

            if (row.Count > 0 && row.Sum(one => one.Width + Space) + width > inner + 0.5)
            {
                Close();
            }

            row.Add((address, width, height));
        }

        Close();
        Gap(2);

        void Close()
        {
            double tall = row.Max(one => one.Height);
            Room(tall);
            double x = Side + indent;

            foreach ((InsetAddress address, double width, double height) in row)
            {
                Inset(address, x, _y, width, height);
                x += width + Space;
            }

            _y += tall + 6;
            row.Clear();
        }
    }

    private PdfPicture? Picture(InsetAddress address)
    {
        if (!_pictures.TryGetValue(address.Entry, out PdfPicture? picture))
        {
            byte[]? bytes = archive.Insets.GetValueOrDefault(address.Entry);

            if (bytes is { Length: > 0 })
            {
                picture = PdfPicture.Add(_file, bytes) ?? (convert?.Invoke(InsetKind.Picture, bytes) is { } png ? PdfPicture.Add(_file, png) : null);
            }

            _pictures[address.Entry] = picture;
        }

        return picture;
    }

    private void Inset(InsetAddress address, double x, double y, double width, double height)
    {
        byte[] bytes = archive.Insets.GetValueOrDefault(address.Entry) ?? [];

        switch (address.Kind)
        {
            case InsetKind.Picture when Picture(address) is { } picture:
                Now.Picture(picture, x, y, width, height);
                return;

            case InsetKind.Drawing when (DrawingDoc.Read(bytes) ?? (convert?.Invoke(address.Kind, bytes) is { } unified ? DrawingDoc.Read(unified) : null)) is { } drawing:
                Now.Frame(x, y, width, height, Token("Separator"), 0.6, 6);
                Drawing(drawing, address, x, y, width, height);
                return;

            case InsetKind.Chart when bytes.Length > 0:
                Now.Frame(x, y, width, height, Token("Separator"), 0.6, 6);
                Chart(ChartSpec.Read(Encoding.UTF8.GetString(bytes)), x, y, width, height);
                return;
        }

        _notes.Add(bytes.Length == 0
            ? L.F($"«{_title}»: un riquadro senza contenuto non è esportato.")
            : L.F($"«{_title}»: un riquadro in un formato che fuori da DuckNote non si apre (un disegno della versione per Windows di prima, un'immagine sconosciuta) non è esportato."));
        Now.Frame(x, y, width, height, Token("Separator"), 0.6, 6);
        Fit(Now, address.Title, new PdfDress(PdfFace.Regular, Small, Token("LabelTertiary")), x + 10, y + (height / 2) - 7, 14, width - 20);
    }

    private void Drawing(DrawingDoc drawing, InsetAddress address, double x, double y, double width, double height)
    {
        // lo spazio del disegno e' quello del riquadro; se qualche tratto esce, si rimpicciolisce tutto
        double right = address.Full ? 1 : address.Width, bottom = address.Height;

        foreach (DrawingStroke stroke in drawing.Strokes)
        {
            for (int i = 0; i + 1 < stroke.Points.Count; i += 2)
            {
                right = Math.Max(right, stroke.Points[i] + stroke.Width);
                bottom = Math.Max(bottom, stroke.Points[i + 1] + stroke.Width);
            }
        }

        double scale = Math.Min(Pixel, Math.Min(width / right, height / bottom));
        PdfCanvas page = Now;
        page.Clipped(x, y, width, height, () =>
        {
            foreach (DrawingStroke stroke in drawing.Strokes)
            {
                List<(double, double)> points = [];

                for (int i = 0; i + 1 < stroke.Points.Count; i += 2)
                {
                    points.Add((x + (stroke.Points[i] * scale), y + (stroke.Points[i + 1] * scale)));
                }

                page.Poly(points, null, Token(stroke.Colour), stroke.Width * scale, closed: false, stroke.Highlighter ? 0.35 : 1);
            }
        });
    }

    private void Chart(ChartSpec spec, double x, double y, double width, double height)
    {
        PdfCanvas page = Now;
        const uint White = 0xFFFFFF;

        uint Colour(string key) => key switch
        {
            "label" => Token("Label"),
            "secondary" => Token("LabelSecondary"),
            "tertiary" => Token("LabelTertiary"),
            "grid" => Token("Separator"),
            "axis" => Token("TableBorder"),
            "surface" => White,
            _ => uint.Parse((ChartPalette.Hex(key, dark: false) ?? ChartPalette.OtherLight).AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture)
        };

        List<(double, double)> Points(IReadOnlyList<ChartXY> points) => [.. points.Select(point => (x + (point.X * Pixel), y + (point.Y * Pixel)))];

        // le misure del grafico sono quelle dello schermo, poi tutto in scala
        foreach (ChartMark mark in ChartLayout.Build(spec, width / Pixel, height / Pixel).Marks)
        {
            switch (mark)
            {
                case ChartRule rule:
                    page.Line(x + (rule.X1 * Pixel), y + (rule.Y1 * Pixel), x + (rule.X2 * Pixel), y + (rule.Y2 * Pixel), Colour(rule.Ink), 0.6);
                    break;

                case ChartBar { Width: > 0.2, Height: > 0.2 } bar:
                    page.Bar(x + (bar.X * Pixel), y + (bar.Y * Pixel), bar.Width * Pixel, bar.Height * Pixel, Colour(bar.Ink), 3, bar.End == ChartEnd.Top);
                    break;

                case ChartArea { Points.Count: > 1 } area:
                    page.Poly(Points([.. area.Points, new ChartXY(area.Points[^1].X, area.Floor), new ChartXY(area.Points[0].X, area.Floor)]), Colour(area.Ink), null, 0, closed: true, area.Opacity);
                    break;

                case ChartLine { Points.Count: > 1 } line:
                    page.Poly(Points(line.Points), null, Colour(line.Ink), line.Width * Pixel, closed: false);
                    break;

                case ChartDot dot:
                    page.Circle(x + (dot.X * Pixel), y + (dot.Y * Pixel), (dot.Radius + 2) * Pixel, White);
                    page.Circle(x + (dot.X * Pixel), y + (dot.Y * Pixel), dot.Radius * Pixel, Colour(dot.Ink));
                    break;

                case ChartSlice { Sweep: > 0 } slice:
                    page.Slice(x + (slice.X * Pixel), y + (slice.Y * Pixel), slice.Radius * Pixel, slice.Inner * Pixel, slice.Start, slice.Sweep, Colour(slice.Ink), White, 1.5);
                    break;

                case ChartSwatch swatch:
                    page.Rect(x + (swatch.X * Pixel), y + (swatch.Y * Pixel), swatch.Size * Pixel, swatch.Size * Pixel, Colour(swatch.Ink), 2);
                    break;

                case ChartText { Text.Length: > 0, Room: > 4 } text:
                    PdfDress dress = new(text.Bold ? PdfFace.Bold : PdfFace.Regular, text.Size * Pixel, Colour(text.Ink));
                    double wide = Math.Min(PdfText.Measure(fonts, text.Text, dress), text.Room * Pixel);
                    double from = x + (text.X * Pixel) - (text.Anchor switch { ChartAnchor.Middle => wide / 2, ChartAnchor.End => wide, _ => 0 });
                    Fit(page, text.Text, dress, from, y + (text.Y * Pixel) - 8, 16, wide + 0.1);
                    break;
            }
        }
    }

    // ------------------------------------------------------------------ il file

    private byte[] Save(string title)
    {
        int tree = _file.Reserve(), resources = _file.Reserve();
        int[] ids = [.. _pages.Select(_ => _file.Reserve())];
        string Place(int page, double y) => $"[{ids[page]} 0 R /XYZ 0 {PdfFile.N(paper.Height - Math.Max(0, y - 10))} 0]";

        for (int i = 0; i < _pages.Count; i++)
        {
            PdfCanvas page = _pages[i];
            int content = _file.Stream(page.Bytes);
            List<int> links = [];

            foreach ((double x, double y, double width, double height, string link) in page.Links)
            {
                string? action = SheetLinks.SheetOf(link) is { } sheet
                    ? _places.TryGetValue(sheet, out (int Page, double Y) place) ? "/Dest " + Place(place.Page, place.Y) : null
                    : $"/A << /S /URI /URI {PdfFile.Ascii(link)} >>";

                if (action is not null)
                {
                    links.Add(_file.Add($"<< /Type /Annot /Subtype /Link /Border [0 0 0] /F 4 /Rect [{PdfFile.N(x)} {PdfFile.N(paper.Height - y - height)} {PdfFile.N(x + width)} {PdfFile.N(paper.Height - y)}] {action} >>"));
                }
            }

            string annots = links.Count > 0 ? $" /Annots [{string.Join(' ', links.Select(id => $"{id} 0 R"))}]" : string.Empty;
            _file.Set(ids[i], $"<< /Type /Page /Parent {tree} 0 R /MediaBox [0 0 {PdfFile.N(paper.Width)} {PdfFile.N(paper.Height)}] /Resources {resources} 0 R /Contents {content} 0 R{annots} >>");
        }

        string fontList = string.Join(' ', fonts.Used.Select(font => $"/{font.Name} {Font(font)} 0 R"));
        string pictures = string.Join(' ', _pictures.Values.OfType<PdfPicture>().Select(picture => $"/I{picture.Id} {picture.Id} 0 R"));
        string veils = string.Join(' ', _pages.SelectMany(page => page.Veils).Distinct().Order().Select(veil => $"/G{veil} << /ca {PdfFile.N(veil / 100.0)} /CA {PdfFile.N(veil / 100.0)} >>"));
        _file.Set(resources, $"<< /ProcSet [/PDF /Text /ImageB /ImageC /ImageI] /Font << {fontList} >> /XObject << {pictures} >> /ExtGState << {veils} >> >>");
        _file.Set(tree, $"<< /Type /Pages /Count {_pages.Count} /Kids [{string.Join(' ', ids.Select(id => $"{id} 0 R"))}] >>");

        int? outline = Outline(Place);
        string marks = outline is { } marked ? $" /Outlines {marked} 0 R /PageMode /UseOutlines" : string.Empty;
        int catalog = _file.Add($"<< /Type /Catalog /Pages {tree} 0 R /Lang ({L.Code}) /ViewerPreferences << /DisplayDocTitle true >>{marks} >>");
        string date = DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        int info = _file.Add($"<< /Title {PdfFile.Text(title)} /Creator (DuckNote) /Producer (DuckNote) /CreationDate (D:{date}Z) >>");
        return _file.Save(catalog, info);
    }

    /// <summary>I segnalibri: i fogli, e sotto ognuno i suoi titoli.</summary>
    private int? Outline(Func<int, double, string> place)
    {
        if (_marks.Count == 0)
        {
            return null;
        }

        int root = _file.Reserve();
        int[] ids = [.. _marks.Select(_ => _file.Reserve())];
        int[] parents = new int[_marks.Count];
        Stack<int> open = new();

        for (int i = 0; i < _marks.Count; i++)
        {
            while (open.Count > 0 && _marks[open.Peek()].Level >= _marks[i].Level)
            {
                open.Pop();
            }

            parents[i] = open.Count > 0 ? open.Peek() : -1;
            open.Push(i);
        }

        ILookup<int, int> children = Enumerable.Range(0, _marks.Count).ToLookup(i => parents[i]);

        for (int i = 0; i < _marks.Count; i++)
        {
            List<int> around = [.. children[parents[i]]];
            int at = around.IndexOf(i);
            List<int> inside = [.. children[i]];
            string links = (at > 0 ? $" /Prev {ids[around[at - 1]]} 0 R" : "") + (at < around.Count - 1 ? $" /Next {ids[around[at + 1]]} 0 R" : "")
                + (inside.Count > 0 ? $" /First {ids[inside[0]]} 0 R /Last {ids[inside[^1]]} 0 R /Count -{inside.Count}" : "");
            _file.Set(ids[i], $"<< /Title {PdfFile.Text(_marks[i].Title)} /Parent {(parents[i] < 0 ? root : ids[parents[i]])} 0 R /Dest {place(_marks[i].Page, _marks[i].Y)}{links} >>");
        }

        List<int> top = [.. children[-1]];
        _file.Set(root, $"<< /Type /Outlines /First {ids[top[0]]} 0 R /Last {ids[top[^1]]} 0 R /Count {top.Count} >>");
        return root;
    }

    private int Font(PdfFont font)
    {
        TrueTypeFont source = font.Source;
        // sei lettere davanti al nome: il carattere e' una parte sola
        int seed = font.Used.Keys.Aggregate(17, (sum, glyph) => unchecked((sum * 31) + glyph)) & int.MaxValue;
        string tag = string.Concat(Enumerable.Range(0, 6).Select(i => (char)('A' + (seed / (int)Math.Pow(26, i) % 26))));
        string name = $"{tag}+{source.Name}";
        byte[] subset = source.Subset(font.Used.Keys);
        int data = _file.Stream(subset, $"/Length1 {subset.Length}");
        bool mono = font == fonts.Of(PdfFace.Mono) || font == fonts.Of(PdfFace.Mono | PdfFace.Bold);
        // 32: lettere comuni; 1: tutte larghe uguali; 64: corsivo
        int flags = 32 | (mono ? 1 : 0) | (source.ItalicAngle != 0 ? 64 : 0);
        int descriptor = _file.Add($"<< /Type /FontDescriptor /FontName /{name} /Flags {flags} /FontBBox [{string.Join(' ', source.Box)}] /ItalicAngle {source.ItalicAngle} /Ascent {source.Ascent} /Descent {source.Descent} /CapHeight {source.CapHeight} /StemV 80 /FontFile2 {data} 0 R >>");
        string widths = string.Join(' ', font.Used.Keys.Select(glyph => $"{glyph} [{PdfFile.N(source.Advance(glyph))}]"));
        int inner = _file.Add($"<< /Type /Font /Subtype /CIDFontType2 /BaseFont /{name} /CIDSystemInfo << /Registry (Adobe) /Ordering (Identity) /Supplement 0 >> /FontDescriptor {descriptor} 0 R /DW 0 /W [{widths}] /CIDToGIDMap /Identity >>");
        int map = _file.Stream(Encoding.ASCII.GetBytes(Letters(font)));
        return _file.Add($"<< /Type /Font /Subtype /Type0 /BaseFont /{name} /Encoding /Identity-H /DescendantFonts [{inner} 0 R] /ToUnicode {map} 0 R >>");
    }

    /// <summary>Quale lettera e' ogni segno: serve per cercare e copiare il testo.</summary>
    private static string Letters(PdfFont font)
    {
        StringBuilder map = new("/CIDInit /ProcSet findresource begin\n12 dict begin\nbegincmap\n/CIDSystemInfo << /Registry (Adobe) /Ordering (UCS) /Supplement 0 >> def\n/CMapName /Adobe-Identity-UCS def\n/CMapType 2 def\n1 begincodespacerange\n<0000> <FFFF>\nendcodespacerange\n");

        foreach (KeyValuePair<ushort, int>[] some in font.Used.Chunk(100))
        {
            map.Append(some.Length).Append(" beginbfchar\n");

            foreach ((ushort glyph, int letter) in some)
            {
                map.Append('<').Append(glyph.ToString("X4", CultureInfo.InvariantCulture)).Append("> <").Append(Convert.ToHexString(Encoding.BigEndianUnicode.GetBytes(char.ConvertFromUtf32(letter)))).Append(">\n");
            }

            map.Append("endbfchar\n");
        }

        return map.Append("endcmap\nCMapName currentdict /CMap defineresource pop\nend\nend\n").ToString();
    }
}
