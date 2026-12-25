using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using DuckNote.Notes.Code;
using DuckNote.Notes.Links;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Pdf;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Tests;

/// <summary>
/// Il PDF di un foglio e di un libro, riletto con un piccolo lettore scritto qui: gli oggetti
/// dall'indice del file, i flussi scompattati, il testo coi segni ritradotti in lettere.
/// </summary>
public sealed partial class SheetPdfTests
{
    private static SheetLine Line(LineKind kind, params Piece[] pieces) => new(kind, pieces);

    private static IReadOnlyList<SheetLine> Cell(string text) => [SheetLine.Of(LineKind.Text, text)];

    private static NoteArchive Archive(params (string Id, string Title, SheetBlock[] Blocks)[] sheets)
    {
        NoteArchive archive = new();
        archive.Volumes.Add(new ArchivedVolume("v", "Manuale"));

        foreach ((string id, string title, SheetBlock[] blocks) in sheets)
        {
            SheetDoc doc = new();
            doc.Blocks.AddRange(blocks);
            archive.Pages.Add(new ArchivedPage(id, title, SheetXaml.Write(doc), "v"));
        }

        return archive;
    }

    private static Pdf Page(NoteArchive archive, string id = "a") => new(SheetPdf.Page(archive, id).Bytes);

    [Fact]
    public void A_sheet_keeps_its_text_whatever_the_script_and_the_marks()
    {
        Pdf pdf = Page(Archive(("a", "Perché città", [
            Line(LineKind.Text, new TextPiece("Caffè "), new TextPiece("forte", TextMarks.Bold), new TextPiece(" e "), new TextPiece("10.0.0.5", TextMarks.Code), new TextPiece(" Ελλάδα")),
            SheetLine.Of(LineKind.Bullet, "primo punto"),
            new SheetLine(LineKind.Todo, [new TextPiece("fatto")], Done: true),
            new SheetTable([[Cell("Host"), Cell("Indirizzo")], [Cell("nas-01"), Cell("10.0.0.5")]])])));

        string text = pdf.Text(0);
        Assert.Contains("Perché città", text, StringComparison.Ordinal);
        Assert.Contains("Caffè ", text, StringComparison.Ordinal);
        Assert.Contains("forte", text, StringComparison.Ordinal);
        Assert.Contains("Ελλάδα", text, StringComparison.Ordinal);
        Assert.Contains("primo punto", text, StringComparison.Ordinal);
        // il nome di un computer nella sua colonna resta su una riga
        Assert.Contains("nas-01", text, StringComparison.Ordinal);
        Assert.Equal(1, pdf.Pages);
    }

    [Fact]
    public void Text_from_right_to_left_is_in_the_order_it_is_seen()
    {
        PdfFonts fonts = PdfFonts.System();
        PdfDress dress = new(PdfFace.Regular, 10, 0);

        // le lettere di una riga da sinistra a destra, come le vede chi apre il file
        string Seen(string text)
        {
            List<PdfCell> cells = [];
            PdfText.Append(cells, fonts, text, dress);
            PdfRow row = Assert.Single(PdfText.Wrap(cells, 10_000, 10));
            return string.Concat(row.Cells.Skip(row.From).Take(row.To - row.From).Select(cell => char.ConvertFromUtf32(cell.Font.Used[cell.Glyph])));
        }

        if (fonts.Pick(PdfFace.Regular, 0x05E9).Glyph == 0)
        {
            return;
        }

        Assert.Equal("il server risponde", Seen("il server risponde"));
        Assert.Equal("host םולש ok", Seen("host שלום ok"));
        // il numero in mezzo resta un numero, e la parentesi si gira
        Assert.Equal("a םלוע 10.0.0.5 םולש b", Seen("a שלום 10.0.0.5 עולם b"));
        Assert.Equal("a (בא) גד b", Seen("a (אב) דג b"));
        Assert.Equal("a (גד) בא b", Seen("a אב (דג) b"));
        // una riga che comincia da destra: il latino resta leggibile, a sinistra di quello che lo precede
        Assert.Equal("srv01 םולש", Seen("שלום srv01"));
    }

    [Fact]
    public void Signs_no_font_has_are_said_and_do_not_become_another_letter()
    {
        // due segni di uso privato: non li ha nessun carattere
        PdfExport made = SheetPdf.Page(Archive(("a", "Segni", [SheetLine.Of(LineKind.Text, "a\U000F1234b\U000F1235c")])), "a");
        string text = new Pdf(made.Bytes).Text(0);

        Assert.Contains(made.Notes, one => one.StartsWith("2 segni", StringComparison.Ordinal));
        Assert.Contains("a\uFFFDb\uFFFDc", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_book_has_contents_bookmarks_page_numbers_and_links_between_its_sheets()
    {
        NoteArchive archive = Archive(
            ("a", "Rete", [SheetLine.Of(LineKind.Heading1, "Piano terra"), SheetLine.Of(LineKind.Heading2, "Switch"),
                Line(LineKind.Text, new TextPiece("vedi il NAS", Link: SheetLinks.ToSheet("b")), new TextPiece(" altrove", Link: SheetLinks.ToSheet("via")), new TextPiece(" sito", Link: "https://example.local/a(b)"), new TextPiece(" trucco", Link: "javascript:alert(1)"))]),
            ("b", "NAS", [SheetLine.Of(LineKind.Text, "due dischi")]));
        PdfExport export = SheetPdf.Book(archive, "v");
        Pdf pdf = new(export.Bytes);

        Assert.Equal((3, 2, "Manuale"), (export.Pages, export.Sheets, export.Name));
        Assert.Contains("Manuale", pdf.Text(0), StringComparison.Ordinal);
        Assert.Contains("2 pagine", pdf.Text(0), StringComparison.Ordinal);
        Assert.Contains("Manuale · NAS", pdf.Text(2), StringComparison.Ordinal);
        Assert.Contains("3 / 3", pdf.Text(2), StringComparison.Ordinal);
        Assert.Equal(["Rete", "Piano terra", "Switch", "NAS"], pdf.Bookmarks());

        // l'indice porta ai due fogli; nel foglio, un salto e un sito: niente fogli di altri libri, niente javascript
        Assert.Equal(2, pdf.Links(0).Count(link => link.Contains("/Dest", StringComparison.Ordinal)));
        List<string> links = pdf.Links(1);
        Assert.Equal(2, links.Count);
        Assert.Contains(links, link => link.Contains("/Dest", StringComparison.Ordinal));
        Assert.Contains(links, link => link.Contains(@"/URI (https://example.local/a\(b\))", StringComparison.Ordinal));
        Assert.DoesNotContain("javascript", Encoding.Latin1.GetString(export.Bytes), StringComparison.Ordinal);
    }

    [Fact]
    public void Long_code_and_long_tables_go_on_and_the_header_comes_back()
    {
        string code = string.Join('\n', Enumerable.Range(1, 150).Select(i => $"interface Gi1/0/{i}"));
        List<IReadOnlyList<IReadOnlyList<SheetLine>>> rows = [[Cell("Porta"), Cell("Dove")]];
        rows.AddRange(Enumerable.Range(1, 90).Select(i => (IReadOnlyList<IReadOnlyList<SheetLine>>)[Cell($"p{i}"), Cell($"stanza-{i:000}")]));
        rows.Add([Cell("alta"), Cell(string.Join(' ', Enumerable.Repeat("cella più alta di una pagina", 500)) + " fine")]);
        Pdf pdf = Page(Archive(("a", "Porte", [new SheetLine(LineKind.Code, [new TextPiece(code)], Code: new CodeHead("cisco", "Config")), new SheetTable(rows)])));

        string[] pages = [.. Enumerable.Range(0, pdf.Pages).Select(pdf.Text)];
        // i colori del codice dividono la riga in pezzi: qui si guarda il testo di seguito
        string all = string.Concat(pages).Replace("\n", string.Empty, StringComparison.Ordinal);

        for (int i = 1; i <= 150; i++)
        {
            Assert.Contains($"Gi1/0/{i}", all, StringComparison.Ordinal);
        }

        for (int i = 1; i <= 90; i++)
        {
            Assert.Contains($"stanza-{i:000}", all, StringComparison.Ordinal);
        }

        Assert.Contains("fine", pages[^1], StringComparison.Ordinal);
        // ogni pagina con le righe della tabella ha la sua intestazione
        Assert.All(pages.Where(page => page.Contains("stanza-", StringComparison.Ordinal)), page => Assert.Contains("Porta", page, StringComparison.Ordinal));
        // e niente esce dal foglio
        Assert.All(Enumerable.Range(0, pdf.Pages), i => Assert.All(pdf.Baselines(i), y => Assert.InRange(y, 20, 820)));
    }

    [Fact]
    public void Drawings_charts_and_pictures_go_in_and_what_does_not_is_said()
    {
        InsetAddress drawing = InsetAddress.Fresh(InsetKind.Drawing), chart = InsetAddress.Fresh(InsetKind.Chart), picture = InsetAddress.Fresh(InsetKind.Picture),
            old = InsetAddress.Fresh(InsetKind.Drawing), gif = InsetAddress.Fresh(InsetKind.Picture), empty = InsetAddress.Fresh(InsetKind.Picture);
        NoteArchive archive = Archive(("a", "Riquadri", [Line(LineKind.Text, [.. new[] { drawing, chart, picture, old, gif, empty }.Select(address => new InsetPiece(address))])]));
        byte[] strokes = Encoding.UTF8.GetBytes("{\"v\":1,\"strokes\":[{\"c\":\"Red\",\"w\":2,\"p\":[10,10,40,30]},{\"c\":\"Yellow\",\"w\":12,\"h\":1,\"p\":[10,50,90,50]}]}");
        archive.Insets[drawing.Entry] = strokes;
        archive.Insets[chart.Entry] = Encoding.UTF8.GetBytes("tipo: ciambella\ntitolo: Dischi\n\npieni 3\nvuoti 1");
        archive.Insets[picture.Entry] = Png(4, 3, 2);
        archive.Insets[old.Entry] = [0, 9, 9];
        archive.Insets[gif.Entry] = Encoding.ASCII.GetBytes("GIF89a-non-un-png");

        // senza chi li sa leggere, il vecchio disegno e la gif restano un riquadro vuoto e lo si dice
        PdfExport plain = SheetPdf.Page(archive, "a");
        Assert.Equal(2, plain.Notes.Count);
        Assert.Contains("Dischi", new Pdf(plain.Bytes).Text(0), StringComparison.Ordinal);

        PdfExport full = SheetPdf.Page(archive, "a", (kind, _) => kind == InsetKind.Drawing ? strokes : Png(5, 5, 6));
        Pdf pdf = new(full.Bytes);
        Assert.Single(full.Notes);
        Assert.Contains("senza contenuto", full.Notes[0], StringComparison.Ordinal);
        // l'evidenziatore e' trasparente; la png col velo ha il suo velo
        Assert.Contains(" /ca 0.35", pdf.All, StringComparison.Ordinal);
        Assert.Contains("/SMask", pdf.All, StringComparison.Ordinal);
        Assert.Contains("/Width 4 /Height 3", pdf.All, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(0, 8)]
    [InlineData(0, 16)]
    [InlineData(2, 8)]
    [InlineData(2, 16)]
    [InlineData(3, 2)]
    [InlineData(3, 8)]
    [InlineData(4, 8)]
    [InlineData(6, 8)]
    [InlineData(6, 16)]
    public void Every_kind_of_png_goes_in(int kind, int depth)
    {
        PdfFile file = new();
        PdfPicture? picture = PdfPicture.Add(file, Png(13, 7, kind, depth));
        Assert.Equal((13, 7), (picture?.Width, picture?.Height));
        // rovinata a meta': niente immagine, non un errore
        byte[] cut = Png(300, 200, kind, depth);
        Assert.Null(PdfPicture.Add(file, [.. cut.Take(60)]));
    }

    [Fact]
    public void The_letters_kept_are_only_the_ones_used_and_the_font_still_reads()
    {
        byte[] bytes = SheetPdf.Page(Archive(("a", "Tè", [SheetLine.Of(LineKind.Text, "è")])), "a").Bytes;
        Pdf pdf = new(bytes);
        Assert.True(bytes.Length < 60_000, $"{bytes.Length} byte per due lettere");

        TrueTypeFont font = Assert.IsType<TrueTypeFont>(PdfFonts.System().Of(PdfFace.Regular).Source);
        ushort glyph = font.Glyph('è');
        byte[] subset = font.Subset([glyph]);
        Assert.True(subset.Length < 80_000);
        // la somma di controllo del file intero, come la vuole il formato
        uint sum = 0;

        for (int i = 0; i + 4 <= subset.Length; i += 4)
        {
            sum = unchecked(sum + BinaryPrimitives.ReadUInt32BigEndian(subset.AsSpan(i)));
        }

        Assert.Equal(0xB1B0AFBA, sum);
        Assert.Contains("Tè", pdf.Text(0), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("it-IT", 595)]
    [InlineData("en-GB", 595)]
    [InlineData("en-US", 612)]
    [InlineData("fr-CA", 612)]
    [InlineData("en", 595)]
    [InlineData("", 595)]
    public void The_paper_is_the_one_of_the_country(string culture, int width) =>
        Assert.Equal(width, (int)PdfPaper.For(CultureInfo.GetCultureInfo(culture)).Width);

    [Fact]
    public void Broken_fonts_are_skipped()
    {
        Assert.Null(TrueTypeFont.Read([]));
        Assert.Null(TrueTypeFont.Read([0, 1, 0, 0, 0, 200, 1, 2, 3]));
        Assert.Null(TrueTypeFont.Read(Encoding.ASCII.GetBytes("ttcf\0\u0001\0\0\0\0\0\u0009" + new string('x', 40))));
    }

    /// <summary>Un PNG vero, coi punti presi a caso ma sempre gli stessi, un filtro diverso per riga.</summary>
    private static byte[] Png(int width, int height, int kind, int depth = 8)
    {
        int channels = kind switch { 2 => 3, 4 => 2, 6 => 4, _ => 1 };
        int stride = ((width * channels * depth) + 7) / 8;
        Random dice = new(7);
        using MemoryStream raw = new();

        for (int y = 0; y < height; y++)
        {
            byte[] line = new byte[stride];
            dice.NextBytes(line);
            raw.WriteByte((byte)(y % 5));
            raw.Write(line);
        }

        using MemoryStream file = new();
        file.Write([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10]);
        byte[] head = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(head, width);
        BinaryPrimitives.WriteInt32BigEndian(head.AsSpan(4), height);
        (head[8], head[9]) = ((byte)depth, (byte)kind);
        Chunk("IHDR", head);

        if (kind == 3)
        {
            byte[] palette = new byte[(1 << depth) * 3];
            dice.NextBytes(palette);
            Chunk("PLTE", palette);
            Chunk("tRNS", [0, 128]);
        }

        Chunk("IDAT", PdfFile.Pack(raw.ToArray()));
        Chunk("IEND", []);
        return file.ToArray();

        void Chunk(string type, byte[] data)
        {
            byte[] length = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(length, data.Length);
            file.Write(length);
            file.Write(Encoding.ASCII.GetBytes(type));
            file.Write(data);
            // la somma di controllo qui non la guarda nessuno
            file.Write(new byte[4]);
        }
    }

    private sealed partial class Pdf
    {
        private readonly Dictionary<int, string> _objects = [];
        private readonly List<int> _pages = [];

        public Pdf(byte[] bytes)
        {
            string file = Encoding.Latin1.GetString(bytes);
            int index = int.Parse(Last().Match(file).Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.StartsWith("xref\n", file[index..], StringComparison.Ordinal);
            string[] lines = file[index..].Split('\n');
            int count = int.Parse(lines[1].Split(' ')[1], CultureInfo.InvariantCulture);

            for (int i = 1; i < count; i++)
            {
                int at = int.Parse(lines[2 + i].AsSpan(0, 10), CultureInfo.InvariantCulture);
                Assert.StartsWith($"{i} 0 obj\n", file[at..], StringComparison.Ordinal);
                // i flussi hanno la loro lunghezza: "endobj" puo' stare anche nei dati
                int stream = file.IndexOf("stream\n", at, StringComparison.Ordinal), end = file.IndexOf("\nendobj", at, StringComparison.Ordinal);

                if (stream > 0 && stream < end && Long().Match(file[at..stream]) is { Success: true } wide)
                {
                    end = file.IndexOf("\nendobj", stream + 7 + int.Parse(wide.Groups[1].Value, CultureInfo.InvariantCulture), StringComparison.Ordinal);
                }

                _objects[i] = file[(file.IndexOf('\n', at) + 1)..end];
            }

            _pages.AddRange(Refs().Matches(Kids().Match(_objects.Values.Single(one => one.Contains("/Type /Pages", StringComparison.Ordinal))).Groups[1].Value).Select(Number));
        }

        public int Pages => _pages.Count;

        /// <summary>Gli oggetti senza i flussi.</summary>
        public string All => string.Join('\n', _objects.Values.Select(one => one.Split("stream\n")[0]));

        public string Text(int page) => string.Concat(Shown().Matches(Content(page)).Select(match =>
        {
            Dictionary<string, string> letters = Letters(match.Groups[1].Value);
            return string.Concat(match.Groups[2].Value.Chunk(4).Select(glyph => letters[new string(glyph)])) + "\n";
        }));

        public List<double> Baselines(int page) => [.. Placed().Matches(Content(page)).Select(match => double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture))];

        public List<string> Links(int page) => Annots().Match(_objects[_pages[page]]) is { Success: true } match
            ? [.. Refs().Matches(match.Groups[1].Value).Select(link => _objects[Number(link)])]
            : [];

        public List<string> Bookmarks()
        {
            List<string> titles = [];
            Walk(First(_objects.Values.Single(one => one.Contains("/Type /Outlines", StringComparison.Ordinal))));
            return titles;

            void Walk(int? id)
            {
                for (; id is { } at; id = Next().Match(_objects[at]) is { Success: true } next ? Number(next) : null)
                {
                    titles.Add(Encoding.BigEndianUnicode.GetString(System.Convert.FromHexString(Titled().Match(_objects[at]).Groups[1].Value)));
                    Walk(First(_objects[at]));
                }
            }

            static int? First(string body) => Inside().Match(body) is { Success: true } first ? Number(first) : null;
        }

        private string Content(int page) => Unpacked(Number(Contents().Match(_objects[_pages[page]])));

        private Dictionary<string, string> Letters(string font)
        {
            string resources = _objects[Number(Resources().Match(_objects[_pages[0]]))];
            string body = _objects[Number(Regex.Match(resources, $@"/{font} (\d+) 0 R"))];
            // dopo «endcodespacerange»: quello prima e' l'intervallo dei segni, non una lettera
            return Pairs().Matches(Unpacked(Number(Unicode().Match(body))).Split("endcodespacerange")[1]).ToDictionary(
                pair => pair.Groups[1].Value, pair => Encoding.BigEndianUnicode.GetString(System.Convert.FromHexString(pair.Groups[2].Value)));
        }

        private string Unpacked(int id)
        {
            string body = _objects[id];
            int at = body.IndexOf("stream\n", StringComparison.Ordinal) + 7;
            byte[] packed = Encoding.Latin1.GetBytes(body.Substring(at, int.Parse(Long().Match(body[..at]).Groups[1].Value, CultureInfo.InvariantCulture)));
            using ZLibStream zlib = new(new MemoryStream(packed), CompressionMode.Decompress);
            using MemoryStream open = new();
            zlib.CopyTo(open);
            return Encoding.Latin1.GetString(open.ToArray());
        }

        private static int Number(Match match) => int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);

        [GeneratedRegex(@"startxref\n(\d+)\n%%EOF\n$")] private static partial Regex Last();
        [GeneratedRegex(@"/Length (\d+) >>\n(?:stream\n)?$")] private static partial Regex Long();
        [GeneratedRegex(@"/Kids \[([^\]]*)\]")] private static partial Regex Kids();
        [GeneratedRegex(@"(\d+) 0 R")] private static partial Regex Refs();
        [GeneratedRegex(@"/(F\d+) [\d.]+ Tf [^<]*<([0-9A-F]*)>")] private static partial Regex Shown();
        [GeneratedRegex(@" (-?[\d.]+) Tm <")] private static partial Regex Placed();
        [GeneratedRegex(@"/Annots \[([^\]]*)\]")] private static partial Regex Annots();
        [GeneratedRegex(@"/Next (\d+) 0 R")] private static partial Regex Next();
        [GeneratedRegex(@"/First (\d+) 0 R")] private static partial Regex Inside();
        [GeneratedRegex(@"/Title <FEFF([0-9A-F]*)>")] private static partial Regex Titled();
        [GeneratedRegex(@"/Contents (\d+) 0 R")] private static partial Regex Contents();
        [GeneratedRegex(@"/Resources (\d+) 0 R")] private static partial Regex Resources();
        [GeneratedRegex(@"/ToUnicode (\d+) 0 R")] private static partial Regex Unicode();
        [GeneratedRegex(@"<([0-9A-F]{4})> <([0-9A-F]+)>\n")] private static partial Regex Pairs();
    }
}
