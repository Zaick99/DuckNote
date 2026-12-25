using System.IO.Compression;
using System.Text;
using DuckNote.Notes.Code;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Tests;

/// <summary>Dai file Markdown ai fogli: ogni forma al suo posto, e niente esce dalla cartella o verso la rete.</summary>
public sealed class MarkdownImportTests
{
    /// <summary>Un PNG di 2 per 1 (bastano la firma e l'intestazione: qui nessuno lo disegna).</summary>
    private static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, (byte)'I', (byte)'H', (byte)'D', (byte)'R', 0, 0, 0, 2, 0, 0, 0, 1, 8, 6, 0, 0, 0];

    private static byte[] Zip(params (string Path, object Content)[] files)
    {
        using MemoryStream memory = new();

        using (ZipArchive zip = new(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string path, object content) in files)
            {
                using Stream stream = zip.CreateEntry(path).Open();
                stream.Write(content as byte[] ?? Encoding.UTF8.GetBytes((string)content));
            }
        }

        return memory.ToArray();
    }

    private static MarkdownImport Import(params (string Path, object Content)[] files) =>
        MarkdownImport.Read(MarkdownSource.FromZip(Zip(files), "Prova"));

    private static SheetDoc Sheet(string text) => Import(("Foglio.md", text), ("altro.md", "x")).Pages.Single(page => page.Name == "Foglio").Doc;

    /// <summary>Un foglio in una riga per blocco, coi segni scritti: si confronta a colpo d'occhio.</summary>
    private static string Shape(SheetDoc doc) => string.Join('\n', doc.Blocks.Select(Shape));

    private static string Shape(SheetBlock block) => block switch
    {
        SheetTable table => string.Join('\n', table.Rows.Select(row => "| " + string.Join(" | ", row.Select(cell => string.Join('¶', cell.Select(line => Shape(line.Pieces))))) + " |")),
        SheetLine line => line.Kind switch
        {
            LineKind.Heading1 => "h1 ", LineKind.Heading2 => "h2 ", LineKind.Heading3 => "h3 ", LineKind.Bullet => "- ", LineKind.Number => "1. ",
            LineKind.Todo => line.Done ? "[x] " : "[ ] ", LineKind.Quote => "> ", LineKind.Rule => "---",
            LineKind.Code => $"code({line.Code?.Language}{(line.Code?.Name is { Length: > 0 } name ? ":" + name : "")}) ", _ => string.Empty
        } + (line.Kind == LineKind.Code ? line.Text.Replace("\n", "⏎", StringComparison.Ordinal) : Shape(line.Pieces)),
        _ => "?"
    };

    private static string Shape(IReadOnlyList<Piece> pieces) => string.Concat(pieces.Select(piece => piece switch
    {
        BreakPiece => "⏎",
        InsetPiece inset => $"{{{inset.Address.Kind}}}",
        TextPiece text => Marked(text),
        _ => "?"
    }));

    private static string Marked(TextPiece piece)
    {
        (TextMarks Mark, string Letter)[] letters = [(TextMarks.Bold, "b"), (TextMarks.Italic, "i"), (TextMarks.Underline, "u"), (TextMarks.Strike, "s"), (TextMarks.Highlight, "h"), (TextMarks.Code, "c")];
        string marks = string.Concat(letters.Where(one => piece.Marks.HasFlag(one.Mark)).Select(one => one.Letter));
        string link = piece.Link is { } address ? "→" + (SheetLinks.SheetOf(address) is not null ? "foglio" : address) : string.Empty;
        return marks.Length + link.Length == 0 ? piece.Text : $"<{marks}{link}:{piece.Text}>";
    }

    [Theory]
    [InlineData("# Uno\n## Due ##\n#### Quattro\nTitolo\n===\nSotto\n---", "h1 Uno\nh2 Due\nh3 Quattro\nh1 Titolo\nh2 Sotto")]
    [InlineData("riga uno\nriga due  \nriga tre\\\nquattro\n\naltro", "riga uno riga due⏎riga tre⏎quattro\naltro")]
    [InlineData("**grasso** *corsivo* ***tutti e due*** ~~via~~ ==luce== `x*y`", "<b:grasso> <i:corsivo> <bi:tutti e due> <s:via> <h:luce> <c:x*y>")]
    [InlineData("__a__ _b_ nome_di_file 2*3*4 **aperto", "<b:a> <i:b> nome_di_file 2<i:3>4 **aperto")]
    [InlineData("**a *b* c** e *a **b** c*", "<b:a ><bi:b><b: c> e <i:a ><bi:b><i: c>")]
    [InlineData("<u>sotto</u> <mark>luce</mark> <b>a<i>b</i></b> a<br>b &amp; &lt;c&gt; \\*no\\*", "<u:sotto> <h:luce> <b:a><bi:b> a⏎b & <c> *no*")]
    [InlineData("- uno\n- due\n  ancora\n\n  altro paragrafo\n- tre", "- uno\n- due ancora⏎altro paragrafo\n- tre")]
    [InlineData("1. uno\n   - dentro\n     - in fondo\n2) due", "1. uno⏎– dentro⏎– in fondo\n1. due")]
    [InlineData("1. uno\n   1. **a**\n   2. b\n\n   fine\n2. due", "1. uno⏎1) <b:a>⏎2) b⏎fine\n1. due")]
    [InlineData("1. uno\n   - [ ] fare\n2. due", "1. uno\n[ ] fare\n1. due")]
    [InlineData("- uno\n  - dentro\n- due", "- uno\n- dentro\n- due")]
    [InlineData("- [ ] da fare\n- [x] fatto\n* [X] anche\n- [y] no", "[ ] da fare\n[x] fatto\n[x] anche\n- [y] no")]
    [InlineData("> citazione\ncontinua\n> - voce\n\n> [!warning] Occhio\n> al gatto", "> citazione continua\n- voce\n> <b:Occhio>\n> al gatto")]
    [InlineData("a\n\n---\n***\n- - -\nb", "a\n---\n---\n---\nb")]
    [InlineData("```python title=\"x\"\nif a:\n\n    b\n```\nfine", "code(python) if a:⏎⏎    b\nfine")]
    [InlineData("- passo\n  ```sh\n  ls\n  - no\n  ```\n- poi", "- passo\ncode(bash) ls⏎- no\n- poi")]
    [InlineData("testo\n\n    rientrato\n      ancora\n\ndopo", "testo\ncode() rientrato⏎  ancora\ndopo")]
    [InlineData("~~~\n```\n~~~\n```\nmai chiuso", "code() ```\ncode() mai chiuso")]
    [InlineData("| a | b |\n|---|:-:|\n| 1 \\| 2 | x<br>y |\n| solo |\n\nfine", "| a | b |\n| 1 | 2 | x¶y |\n| solo |  |\nfine")]
    [InlineData("<!-- via\nvia -->\nresta <span class=\"x\">qui</span>", "resta qui")]
    [InlineData("[sito](https://example.local/a \"t\") <https://example.local> https://example.local/b_(c).", "<→https://example.local/a:sito> <→https://example.local/:https://example.local> <→https://example.local/b_(c):https://example.local/b_(c)>.")]
    [InlineData("[uno][r] [r] [non c'è][z]\n\n[r]: <https://example.local/r> \"t\"", "<→https://example.local/r:uno> <→https://example.local/r:r> [non c'è][z]")]
    [InlineData("[male](javascript:alert(1)) [peggio](ducknote://riquadro/abc?t=immagine) [file](file:///etc/passwd)", "male peggio file")]
    [InlineData("[foglio](altro.md) [[altro]] [[altro#Sezione|qui]] [[manca]]", "<→foglio:foglio> <→foglio:altro> <→foglio:qui> manca")]
    [InlineData("nota[^1]\n\n[^1]: la spiegazione", "nota[1]\n[1] la spiegazione")]
    [InlineData("---\ntags: [a]\ncreated: 2026-01-02\n---\ntesto", "testo")]
    [InlineData("", "")]
    public void Every_shape_finds_its_place(string markdown, string shape) => Assert.Equal(shape, Shape(Sheet(markdown)));

    [Theory]
    [InlineData("appunti-17", "# Piano delle VLAN\n\ntesto", "Piano delle VLAN", "testo")]
    [InlineData("appunti-17", "# Uno\n\n# Due", "appunti-17", "h1 Uno\nh1 Due")]
    [InlineData("Uno", "# Uno\n\n# Due", "Uno", "h1 Due")]
    [InlineData("appunti-17", "testo\n\n# In mezzo", "appunti-17", "testo\nh1 In mezzo")]
    [InlineData("appunti-17", "---\ntitle: Backup\n---\n# Ogni notte", "Backup", "h1 Ogni notte")]
    [InlineData("appunti-17", "# Solo il titolo", "Solo il titolo", "")]
    public void The_page_takes_its_name_from_the_title_or_the_file(string file, string markdown, string name, string shape)
    {
        ImportedPage page = Assert.Single(Import((file + ".md", markdown)).Pages);
        Assert.Equal((name, shape), (page.Name, Shape(page.Doc)));
    }

    [Fact]
    public void A_book_goes_out_and_comes_back_the_same()
    {
        InsetAddress picture = InsetAddress.Fresh(InsetKind.Picture);
        InsetAddress drawing = InsetAddress.Fresh(InsetKind.Drawing);
        SheetDoc nas = new();
        nas.Blocks.Add(SheetLine.Of(LineKind.Heading2, "Dischi"));
        nas.Blocks.Add(new SheetLine(LineKind.Text, [new TextPiece("Disco "), new TextPiece("quasi pieno", TextMarks.Bold), new TextPiece(" al 90% *davvero* a_b_c "), new TextPiece("sotto", TextMarks.Underline), new BreakPiece(), new TextPiece("a capo")]));
        nas.Blocks.Add(SheetLine.Of(LineKind.Todo, "cambiare il disco"));
        nas.Blocks.Add(new SheetLine(LineKind.Todo, [new TextPiece("backup fatto")], Done: true));
        nas.Blocks.Add(SheetLine.Of(LineKind.Number, "primo"));
        nas.Blocks.Add(SheetLine.Of(LineKind.Quote, "detto da altri"));
        nas.Blocks.Add(SheetLine.Empty(LineKind.Rule));
        nas.Blocks.Add(new SheetTable([
            [[SheetLine.Of(LineKind.Text, "Host")], [SheetLine.Of(LineKind.Text, "Stato")]],
            [[SheetLine.Of(LineKind.Text, "10.0.0.5")], [SheetLine.Of(LineKind.Text, "su | giù"), SheetLine.Of(LineKind.Text, "ieri")]]
        ]));
        nas.Blocks.Add(new SheetLine(LineKind.Code, [new TextPiece("Get-Disk"), new BreakPiece(), new TextPiece("  # fine")], Code: new CodeHead("powershell", "Dischi")));
        nas.Blocks.Add(new SheetLine(LineKind.Text, [new InsetPiece(picture)]));
        nas.Blocks.Add(new SheetLine(LineKind.Text, [new InsetPiece(drawing)]));
        nas.Blocks.Add(new SheetLine(LineKind.Text, [new TextPiece("vedi "), new TextPiece("lo switch", Link: SheetLinks.ToSheet("pagsw")), new TextPiece(" e "), new TextPiece("il sito", Link: "https://example.local/doc")]));

        NoteArchive before = new();
        before.Volumes.Add(new ArchivedVolume("vrete", "Rete: casa"));
        before.Pages.Add(new ArchivedPage("pagsw", "Switch: piano 1", SheetXaml.Write(SheetDoc.Blank()), "vrete"));
        before.Pages.Add(new ArchivedPage("pagnas", "NAS", SheetXaml.Write(nas), "vrete"));
        before.Insets[picture.Entry] = Png;
        before.Insets[drawing.Entry] = Encoding.UTF8.GetBytes("{\"v\":1,\"strokes\":[{\"c\":\"Red\",\"w\":2,\"p\":[10,10,40,30]},{\"c\":\"Yellow\",\"w\":12,\"h\":1,\"p\":[5,5,9,9]}]}");

        MarkdownImport import = MarkdownImport.Read(MarkdownSource.FromZip(BookMarkdown.Zip(BookMarkdown.Export(before, "vrete")), "qualunque"));
        ImportedBook book = Assert.Single(import.Books);
        // l'indice (README.md) da' nome e ordine, e non diventa un foglio
        Assert.Equal("Rete: casa", book.Name);
        Assert.Equal(["Switch: piano 1", "NAS"], book.Pages.Select(page => page.Name));
        Assert.Equal(Shape(nas), Shape(book.Pages[1].Doc));
        Assert.Equal(["10.0.0.5"], book.Pages[1].Hosts);
        Assert.Empty(import.Notes);

        // nella nota: un libro nuovo, col suo nome anche se ce n'e' gia' uno uguale, e i riquadri
        IReadOnlyList<string> added = import.Into(before, import.Pages.Select(page => page.Id).ToHashSet());
        Assert.Equal(2, added.Count);
        Assert.Equal(["Rete: casa", "Rete: casa (2)"], before.Volumes.Select(volume => volume.Name));
        ArchivedPage back = before.Pages.Single(page => page.Id == added[1]);
        SheetDoc read = SheetXaml.Read(back.Xaml);
        Assert.Equal(Shape(nas), Shape(read));
        InsetAddress[] insets = [.. read.Insets()];
        Assert.Equal(Png, before.Insets[insets[0].Entry]);
        DrawingDoc strokes = DrawingDoc.Read(before.Insets[insets[1].Entry])!;
        Assert.Equal([("Red", 2.0, false), ("Yellow", 12.0, true)], strokes.Strokes.Select(stroke => (stroke.Colour, stroke.Width, stroke.Highlighter)));
    }

    [Fact]
    public void Folders_become_books_and_only_the_chosen_pages_enter()
    {
        MarkdownImport import = Import(
            ("Vault/Diario.md", "vedi [[Router]] e ![[pianta.png]]"),
            ("Vault/Clienti/Rossi/Router.md", "# Router\nindirizzo 10.0.0.1 e 10.0.0.1, [diario](../../Diario.md)"),
            ("Vault/Clienti/Rossi/Piano 10.md", "x"), ("Vault/Clienti/Rossi/Piano 2.md", "x"),
            ("Vault/foto/pianta.png", Png), ("Vault/.obsidian/app.md", "no"), ("__MACOSX/Vault/._Diario.md", "no"));
        Assert.Equal(["Clienti - Rossi", "Vault"], import.Books.Select(book => book.Name).Order());
        ImportedBook rossi = import.Books.Single(book => book.Name.StartsWith("Clienti", StringComparison.Ordinal));
        Assert.Equal(["Piano 2", "Piano 10", "Router"], rossi.Pages.Select(page => page.Name));
        ImportedPage diary = import.Pages.Single(page => page.Name == "Diario"), router = rossi.Pages[2];
        Assert.Equal("vedi <→foglio:Router> e {Picture}", Shape(diary.Doc));
        Assert.Equal("indirizzo 10.0.0.1 e 10.0.0.1, <→foglio:diario>", Shape(router.Doc));
        Assert.Equal((1, 0), (import.HostsIn(new HashSet<string> { router.Id }), import.HostsIn(new HashSet<string> { diary.Id })));

        NoteArchive archive = new();
        archive.Volumes.Add(new ArchivedVolume("vcasa", "Casa"));
        Assert.Equal([router.Id], import.Into(archive, new HashSet<string> { router.Id }, "vcasa"));
        ArchivedPage page = Assert.Single(archive.Pages);
        Assert.Equal(("Router", "vcasa"), (page.Name, page.VolumeId));
        // il diario non e' stato scelto: il collegamento torna testo, e la sua immagine resta fuori
        Assert.Equal("indirizzo 10.0.0.1 e 10.0.0.1, diario", Shape(SheetXaml.Read(page.Xaml)));
        Assert.Empty(archive.Insets);
        Assert.Single(archive.Volumes);
    }

    [Fact]
    public void Pictures_never_come_from_the_network_or_from_outside_the_folder()
    {
        string home = Directory.CreateTempSubdirectory("dn-md").FullName;

        try
        {
            string folder = Path.Combine(home, "note");
            Directory.CreateDirectory(Path.Combine(folder, "img"));
            File.WriteAllBytes(Path.Combine(home, "fuori.png"), Png);
            File.WriteAllBytes(Path.Combine(folder, "img", "dentro.png"), Png);
            File.WriteAllText(Path.Combine(folder, "finta.png"), "non e' un'immagine");
            string page = Path.Combine(folder, "Uno.md");
            File.WriteAllText(page, $"""
                ![dentro](img/dentro.png)

                ![fuori](../fuori.png) ![assoluta]({Path.Combine(home, "fuori.png")}) ![finta](finta.png)

                ![sito](https://example.local/a.png)
                """);
            File.WriteAllText(Path.Combine(folder, "Due.md"), "x");

            MarkdownImport one = MarkdownImport.Read(MarkdownSource.FromFiles([page]));
            Assert.Equal(("Uno", "Uno"), (Assert.Single(one.Books).Name, Assert.Single(one.Pages).Name));
            Assert.Equal("{Picture}\n[fuori] [assoluta] [finta]\n<→https://example.local/a.png:[sito]>", Shape(one.Pages.Single().Doc));
            Assert.Equal(4, one.Notes.Count);

            Assert.Equal(["Due", "Uno"], MarkdownImport.Read(MarkdownSource.FromFolder(folder)).Pages.Select(sheet => sheet.Name));
        }
        finally
        {
            Directory.Delete(home, recursive: true);
        }
    }

    [Fact]
    public void Hostile_text_ends_quickly_and_loses_nothing()
    {
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        string[] hostile =
        [
            new string('[', 60_000), string.Concat(Enumerable.Repeat("*a ", 40_000)), string.Concat(Enumerable.Repeat("**a_b ", 20_000)), new string('>', 60_000) + " x",
            string.Concat(Enumerable.Range(0, 400).Select(n => new string(' ', n * 2) + "- x\n")), new string('`', 60_000) + "x", string.Concat(Enumerable.Repeat("<a ", 30_000)),
            string.Concat(Enumerable.Repeat("![](", 20_000)), string.Concat(Enumerable.Repeat("a`", 30_000)), "|" + new string('-', 60_000) + "|\n|" + new string('-', 60_000)
        ];

        foreach (string text in hostile)
        {
            Assert.NotEmpty(Sheet(text).Blocks);
        }

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20), $"{watch.Elapsed}");
    }

    [Fact]
    public void A_reading_stops_when_asked()
    {
        using CancellationTokenSource stop = new();
        MarkdownSource source = MarkdownSource.FromZip(Zip(("a.md", "# uno"), ("b.md", "# due")), "z");
        stop.Cancel();

        Assert.Throws<OperationCanceledException>(() => MarkdownImport.Read(source, stop.Token));
    }

    [Fact]
    public void Big_files_take_time_in_proportion()
    {
        string open = string.Concat(Enumerable.Repeat("a <!-- b ", 60_000));
        string rows = string.Concat(Enumerable.Repeat("<!-- riga\n", 60_000));
        string hosts = string.Concat(Enumerable.Repeat("il server 10.0.0.12 e srv.example.local, ", 40_000));
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        MarkdownImport import = Import(("aperti.md", open), ("righe.md", rows), ("host.md", hosts), ("x.md", "x"));

        // al quadrato erano decine di secondi: il margine e' per le macchine lente
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), watch.Elapsed.ToString());
        Assert.Equal(["10.0.0.12", "srv.example.local"], import.Pages.Single(page => page.Name == "host").Hosts);
        Assert.StartsWith("a <!-- b", import.Pages.Single(page => page.Name == "aperti").Doc.Lines().First().Text);
    }

    [Fact]
    public void Two_files_that_differ_only_in_capitals_are_two_pages()
    {
        MarkdownImport import = Import(
            ("README.md", "# Grande\n\nuno\n\naltro testo"), ("readme.md", "# Piccolo\n\ndue\n\naltro testo"),
            ("indice.md", "[a](README.md) [b](readme.md) [c](ReadMe.md)"));
        ImportedPage big = import.Pages.Single(page => page.Name == "Grande");
        ImportedPage small = import.Pages.Single(page => page.Name == "Piccolo");
        string[] links = [.. import.Pages.Single(page => page.Name == "indice").Doc.Lines().SelectMany(line => line.Pieces).OfType<TextPiece>().Where(piece => piece.Link is not null).Select(piece => piece.Link!)];

        // ognuno al suo; scritto in un altro modo ancora, al primo che c'e'
        Assert.Equal([SheetLinks.ToSheet(big.Id), SheetLinks.ToSheet(small.Id)], links[..2]);
        Assert.Contains(links[2], links[..2]);
    }

    [Fact]
    public void A_zip_that_swells_or_climbs_out_is_left_out()
    {
        MarkdownSource source = MarkdownSource.FromZip(Zip(("a/grande.md", new byte[MarkdownSource.MostText + 1]), ("a/bene.md", "ok"), ("../fuori.md", "no"), ("a/../../fuori.md", "no")), "z");
        Assert.Equal(["ok"], source.Pages.Values);
        Assert.Equal(1, source.Skipped);
        Assert.Throws<InvalidDataException>(() => MarkdownSource.FromZip([1, 2, 3], "z"));
        // un SVG di altri (qui con un'entita' che vorrebbe leggere un file) non e' un disegno
        MarkdownImport svg = Import(("a.md", "![x](x.svg)"), ("x.svg", "<!DOCTYPE svg [<!ENTITY a SYSTEM \"file:///etc/passwd\">]><svg>&a;</svg>"));
        Assert.Equal("[x]", Shape(svg.Pages.Single().Doc));
    }

    [Fact]
    public void The_size_of_a_picture_comes_from_its_header()
    {
        Assert.Equal((2, 1), PictureFile.Size(Png));
        Assert.Equal((300, 200), PictureFile.Size([.. "GIF89a"u8, 0x2C, 1, 200, 0, 0, 0, 0]));
        byte[] jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 4, 1, 2, 0xFF, 0xC2, 0, 11, 8, 0, 200, 1, 44, 1, 1, 0x11, 0, 0xFF, 0xD9];
        Assert.Equal((300, 200), PictureFile.Size(jpeg));
        Assert.Equal(1, PictureFile.Orientation(jpeg));
        Assert.Null(PictureFile.Size([0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13, 0, 0, 0, 0, 0x7F, 0xFF, 0xFF, 0xFF, 0, 0, 0, 1]));
    }
}
