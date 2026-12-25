using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using DuckNote.Notes.Hosts;
using DuckNote.Notes.Links;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Notebook;

/// <summary>Un foglio letto da un file, prima di entrare nella nota: si guarda e si sceglie.</summary>
public sealed record ImportedPage(string Id, string BookId, string Name, SheetDoc Doc, IReadOnlyList<string> Hosts, string Path)
{
    /// <summary>L'inizio del testo, su una riga.</summary>
    public string Preview
    {
        get
        {
            string text = string.Join(' ', Doc.Lines().Where(line => line.Kind is not LineKind.Code and not LineKind.Rule).Select(line => line.Text.Replace('\n', ' ').Trim()).Where(line => line.Length > 0).Take(6));
            return text.Length > 160 ? text[..160].TrimEnd() + "…" : text;
        }
    }
}

public sealed record ImportedBook(string Id, string Name, IReadOnlyList<ImportedPage> Pages);

/// <summary>
/// Dei file Markdown come libri e fogli (il contrario di <see cref="BookMarkdown"/>): un libro per
/// cartella, un foglio per file, le immagini nei loro riquadri, i collegamenti fra file che
/// diventano collegamenti fra fogli. Si legge tutto prima, per l'anteprima; nella nota entra solo
/// quello che si sceglie (<see cref="Into"/>). Niente parte verso la rete: le immagini sui siti
/// restano collegamenti, e degli indirizzi scritti si dice quanti sono.
/// </summary>
public sealed class MarkdownImport
{
    private readonly Dictionary<string, byte[]> _insets = new(StringComparer.Ordinal);
    private readonly SortedSet<string> _notes = new(StringComparer.Ordinal);

    public IReadOnlyList<ImportedBook> Books { get; private set; } = [];

    /// <summary>Quello che non si e' tradotto alla lettera, una frase per cosa.</summary>
    public IReadOnlyList<string> Notes => [.. _notes];

    public IEnumerable<ImportedPage> Pages => Books.SelectMany(book => book.Pages);

    /// <summary>Quanti indirizzi (host) ci sono nei fogli scelti: DuckNote li controlla solo se lo si chiede.</summary>
    public int HostsIn(IReadOnlySet<string> chosen) =>
        Pages.Where(page => chosen.Contains(page.Id)).SelectMany(page => page.Hosts).Distinct(StringComparer.OrdinalIgnoreCase).Count();

    /// <exception cref="OperationCanceledException">Chi importa ha annullato.</exception>
    public static MarkdownImport Read(MarkdownSource source, CancellationToken stop = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        MarkdownImport import = new();
        import.Fill(source, stop);
        return import;
    }

    private void Fill(MarkdownSource source, CancellationToken stop)
    {
        Dictionary<string, string> ids = source.Pages.Keys.ToDictionary(path => path, _ => PageIds.Fresh(), StringComparer.Ordinal);
        List<(string Folder, ImportedPage Page)> read = [];
        Dictionary<string, (string Name, List<string> Order)> indexes = new(StringComparer.OrdinalIgnoreCase);

        foreach ((string path, string text) in source.Pages)
        {
            stop.ThrowIfCancellationRequested();
            string folder = path.Contains('/') ? path[..path.LastIndexOf('/')] : string.Empty;
            MarkdownText reader = new((target, wiki) => LinkOf(source, ids, path, target, wiki), (target, wiki) => PictureOf(source, path, target, wiki), note => _notes.Add(note), stop);
            SheetDoc doc = reader.Read(text);

            // l'indice che DuckNote scrive accanto ai fogli esportati non e' un foglio: da' nome e ordine
            if (IndexOf(path, doc) is { } index)
            {
                indexes[folder] = index;
                continue;
            }

            string name = NameOf(path, reader.Title, doc);
            string[] hosts = [.. doc.Lines().Where(line => line.Kind != LineKind.Code).SelectMany(line => line.Text.Split('\n')).SelectMany(HostTokens.Find).Select(token => token.Value).Distinct(StringComparer.OrdinalIgnoreCase)];
            read.Add((folder, new ImportedPage(ids[path], string.Empty, name, doc, hosts, path)));
        }

        List<ImportedBook> books = [];

        foreach (IGrouping<string, (string Folder, ImportedPage Page)> group in read.GroupBy(one => one.Folder, StringComparer.OrdinalIgnoreCase))
        {
            indexes.TryGetValue(group.Key, out (string Name, List<string> Order) index);
            string id = PageIds.Fresh();
            string name = index.Name is { Length: > 0 } titled ? titled
                : group.Key.Length > 0 ? group.Key.Replace("/", " - ", StringComparison.Ordinal)
                : source.Name;
            IEnumerable<ImportedPage> pages = group.Select(one => one.Page with { BookId = id });

            if (index.Order is { } order)
            {
                pages = pages.OrderBy(page => order.IndexOf(page.Id) is >= 0 and var place ? place : int.MaxValue);
            }

            books.Add(new ImportedBook(id, PageIds.Title(name), [.. pages]));
        }

        Books = books;

        if (source.Skipped > 0)
        {
            _notes.Add(source.Skipped == 1 ? L.T("1 file è troppo grande o in più: non si importa.") : L.F($"{source.Skipped} file sono troppo grandi o in più: non si importano."));
        }
    }

    // ------------------------------------------------------------------ nomi

    /// <summary>
    /// Il nome del foglio: quello scritto nell'intestazione, o il titolo in testa al testo quando
    /// parla del file intero (e' l'unico di primo livello, o e' il nome del file: l'esportazione lo
    /// scrive cosi'), o il nome del file. Un titolo diventato nome nel foglio non si ripete.
    /// </summary>
    private static string NameOf(string path, string? given, SheetDoc doc)
    {
        string stem = Path.GetFileNameWithoutExtension(path);
        SheetLine? first = doc.Blocks[0] as SheetLine;
        string head = first is { Kind: LineKind.Heading1 } ? first.Text.Trim() : string.Empty;
        string name = given is { Length: > 0 } ? given : stem;

        bool only = given is not { Length: > 0 } && doc.Lines().Count(line => line.Kind == LineKind.Heading1) == 1;

        if (head.Length > 0 && (only || head.Equals(name, StringComparison.OrdinalIgnoreCase) || SameFile(head, stem)))
        {
            name = given is { Length: > 0 } ? given : head;
            doc.Blocks.RemoveAt(0);

            if (doc.Blocks.Count == 0)
            {
                doc.Blocks.Add(SheetLine.Empty());
            }
        }

        return PageIds.Title(name);
    }

    /// <summary>Il titolo da' quel nome di file (tolti i segni che un file non ha, e il «(2)» dei doppioni).</summary>
    private static bool SameFile(string title, string stem)
    {
        string file = BookMarkdown.FileName(title);
        return stem.Equals(file, StringComparison.OrdinalIgnoreCase)
            || (stem.StartsWith(file + " (", StringComparison.OrdinalIgnoreCase) && stem.EndsWith(')') && stem[(file.Length + 2)..^1].All(char.IsAsciiDigit));
    }

    /// <summary>
    /// Un README.md che e' solo un titolo e l'elenco dei fogli (come lo scrive
    /// <see cref="BookMarkdown.Export"/>): il nome del libro e l'ordine. Null se dice altro.
    /// </summary>
    private static (string Name, List<string> Order)? IndexOf(string path, SheetDoc doc)
    {
        if (!Path.GetFileName(path).Equals("README.md", StringComparison.OrdinalIgnoreCase)
            || doc.Blocks[0] is not SheetLine { Kind: LineKind.Heading1 } title)
        {
            return null;
        }

        List<string> order = [];

        foreach (SheetBlock block in doc.Blocks.Skip(1))
        {
            switch (block)
            {
                // da qui in poi, le conversioni che l'esportazione segnala
                case SheetLine { Kind: LineKind.Heading2 } notes when notes.Text.Trim() is "Conversioni da controllare" || notes.Text.Trim() == L.T("\n## Conversioni da controllare\n\n").Trim('\n', '#', ' '):
                    return order.Count > 0 ? (title.Text.Trim(), order) : null;

                case SheetLine { Kind: LineKind.Bullet, Pieces: [TextPiece { Link: { } link }] } when SheetLinks.SheetOf(link) is { } id:
                    order.Add(id);
                    break;

                default:
                    return null;
            }
        }

        return order.Count > 0 ? (title.Text.Trim(), order) : null;
    }

    // ------------------------------------------------------------------ collegamenti e immagini

    private string? LinkOf(MarkdownSource source, Dictionary<string, string> ids, string from, string target, bool wiki)
    {
        if (WebAddress.Safe(Uri.TryCreate(target, UriKind.Absolute, out Uri? address) ? address : null))
        {
            return address!.AbsoluteUri;
        }

        string file = target.Split('#')[0];

        // un titolo dello stesso foglio: resta testo
        if (file.Length == 0)
        {
            return null;
        }

        foreach (string candidate in wiki ? (string[])[file + ".md", file] : [Decoded(file), file])
        {
            if (source.Find(from, candidate, wiki) is { } found && ids.TryGetValue(found, out string? id))
            {
                return SheetLinks.ToSheet(id);
            }
        }

        _notes.Add(L.T("I collegamenti a file che non sono fra quelli importati restano testo."));
        return null;
    }

    private static string Decoded(string target)
    {
        try
        {
            return Uri.UnescapeDataString(target);
        }
        catch (UriFormatException)
        {
            return target;
        }
    }

    private InsetAddress? PictureOf(MarkdownSource source, string from, string target, bool wiki)
    {
        if (target.StartsWith("data:image/", StringComparison.OrdinalIgnoreCase))
        {
            int comma = target.IndexOf(";base64,", StringComparison.OrdinalIgnoreCase);
            byte[] buffer = new byte[comma < 0 ? 0 : (target.Length - comma) * 3 / 4];
            return comma > 0 && Convert.TryFromBase64String(target[(comma + 8)..], buffer, out int written) ? Keep(buffer[..written]) : null;
        }

        if (WebAddress.Safe(Uri.TryCreate(target, UriKind.Absolute, out Uri? address) ? address : null))
        {
            _notes.Add(L.T("Le immagini che stanno su un sito restano un collegamento: DuckNote non le scarica da solo."));
            return null;
        }

        string file = target.Split('#')[0];

        if (wiki && MarkdownSource.IsText(file.Contains('.') ? file : file + ".md"))
        {
            return null;
        }

        if ((source.Find(from, Decoded(file), wiki) ?? source.Find(from, file, wiki)) is not { } path || source.Picture(path) is not { } bytes || Keep(bytes) is not { } inset)
        {
            _notes.Add(L.F($"«{file}»: l'immagine non c'è o non si legge, resta la sua descrizione."));
            return null;
        }

        return inset;
    }

    /// <summary>I byte di un'immagine (o di un disegno esportato da DuckNote) in un riquadro nuovo; null se non sono ne' l'una ne' l'altro.</summary>
    private InsetAddress? Keep(byte[] bytes)
    {
        if (BookMarkdown.PictureType(bytes) is not null && PictureFile.Size(bytes) is { } size)
        {
            bool full = size.Width >= 480;
            double width = full ? 600 : Math.Clamp(size.Width + 24, InsetAddress.LeastWidth, 520);
            double height = Math.Clamp(((width - 14) * size.Height / size.Width) + 44, InsetAddress.LeastHeight, InsetAddress.MostHeight);
            InsetAddress picture = InsetAddress.Fresh(InsetKind.Picture) with { Width = width, Height = height, Full = full };
            _insets[picture.Entry] = bytes;
            return picture;
        }

        if (Strokes(bytes) is { } drawing)
        {
            double right = drawing.Strokes.SelectMany(stroke => stroke.Points.Where((_, i) => i % 2 == 0)).Max();
            double bottom = drawing.Strokes.SelectMany(stroke => stroke.Points.Where((_, i) => i % 2 == 1)).Max();
            InsetAddress inset = InsetAddress.Fresh(InsetKind.Drawing) with
            {
                Width = Math.Clamp(right + 30, InsetAddress.BornWidth, InsetAddress.MostWidth),
                Height = Math.Clamp(bottom + 50, InsetAddress.BornHeight, InsetAddress.MostHeight)
            };
            _insets[inset.Entry] = drawing.Write();
            return inset;
        }

        return null;
    }

    /// <summary>I tratti di un disegno come li scrive <see cref="BookMarkdown.Svg"/>; un SVG di altri non e' un disegno di DuckNote.</summary>
    private static DrawingDoc? Strokes(byte[] bytes)
    {
        if (bytes.Length is 0 or > 8 * 1024 * 1024 || !Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 256)).Contains("<svg", StringComparison.Ordinal))
        {
            return null;
        }

        try
        {
            using XmlReader reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            XElement root = XDocument.Load(reader).Root!;
            DrawingDoc drawing = new();

            foreach (XElement line in root.Elements())
            {
                if (line.Name.LocalName != "polyline" || (string?)line.Attribute("fill") != "none")
                {
                    return null;
                }

                List<double> points = [.. ((string?)line.Attribute("points") ?? string.Empty).Split([' ', ',', '\n'], StringSplitOptions.RemoveEmptyEntries)
                    .Take(DrawingDoc.MaxCoordinates).Select(value => double.Parse(value, NumberStyles.Float, CultureInfo.InvariantCulture))];
                string hex = ((string?)line.Attribute("stroke") ?? string.Empty).TrimStart('#');

                if (points.Count < 2 || points.Count % 2 == 1 || points.Any(value => !double.IsFinite(value)) || drawing.Strokes.Count >= DrawingDoc.MaxStrokes)
                {
                    return null;
                }

                string colour = DrawingDoc.Colours.FirstOrDefault(token => hex.Length == 6
                    && (ThemeColours.Written(token).EndsWith(hex, StringComparison.OrdinalIgnoreCase) || ThemeColours.Hex("light", token)?.EndsWith(hex, StringComparison.OrdinalIgnoreCase) == true)) ?? "Label";
                double width = double.TryParse((string?)line.Attribute("stroke-width"), NumberStyles.Float, CultureInfo.InvariantCulture, out double given) ? given : 2.2;
                drawing.Strokes.Add(new DrawingStroke(colour, Math.Clamp(width, 0.5, 40), line.Attribute("stroke-opacity") is not null, points));
            }

            return drawing.Strokes.Count > 0 ? drawing : null;
        }
        catch (Exception problem) when (problem is XmlException or FormatException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ nella nota

    /// <summary>
    /// Mette nella nota i fogli scelti: in libri nuovi, o tutti in fondo a un libro che c'e'
    /// (<paramref name="volumeId"/>). Un collegamento a un foglio non scelto torna testo, e i
    /// riquadri entrano solo se un foglio scelto li mostra. Torna gli id dei fogli entrati.
    /// </summary>
    public IReadOnlyList<string> Into(NoteArchive archive, IReadOnlySet<string> chosen, string? volumeId = null)
    {
        ArgumentNullException.ThrowIfNull(archive);
        List<string> added = [];

        foreach (ImportedBook book in Books)
        {
            ImportedPage[] pages = [.. book.Pages.Where(page => chosen.Contains(page.Id))];

            if (pages.Length == 0)
            {
                continue;
            }

            string home = volumeId is not null && archive.Volumes.Any(volume => volume.Id == volumeId) ? volumeId : book.Id;

            if (home == book.Id)
            {
                archive.Volumes.Add(new ArchivedVolume(book.Id, FreeName(archive, book.Name)));
            }

            foreach (ImportedPage page in pages)
            {
                foreach (InsetAddress inset in page.Doc.Insets())
                {
                    if (_insets.TryGetValue(inset.Entry, out byte[]? bytes))
                    {
                        archive.Insets[inset.Entry] = bytes;
                    }
                }

                archive.Pages.Add(new ArchivedPage(page.Id, page.Name, SheetXaml.Write(Kept(page.Doc, chosen)), home));
                added.Add(page.Id);
            }
        }

        return added;
    }

    private static string FreeName(NoteArchive archive, string name)
    {
        string free = name;

        for (int n = 2; archive.Volumes.Any(volume => volume.Name.Equals(free, StringComparison.CurrentCultureIgnoreCase)); n++)
        {
            free = $"{name} ({n})";
        }

        return free;
    }

    private static SheetDoc Kept(SheetDoc doc, IReadOnlySet<string> chosen)
    {
        SheetDoc kept = new();

        SheetLine Line(SheetLine line) => line.Pieces.Any(Gone)
            ? line with { Pieces = [.. line.Pieces.Select(piece => Gone(piece) ? (TextPiece)piece with { Link = null } : piece)] }
            : line;

        bool Gone(Piece piece) => piece is TextPiece { Link: { } link } && SheetLinks.SheetOf(link) is { } id && !chosen.Contains(id);

        kept.Blocks.AddRange(doc.Blocks.Select(block => block switch
        {
            SheetLine line => Line(line),
            SheetTable table => new SheetTable([.. table.Rows.Select(row => (IReadOnlyList<IReadOnlyList<SheetLine>>)[.. row.Select(cell => (IReadOnlyList<SheetLine>)[.. cell.Select(Line)])])]),
            _ => block
        }));

        return kept;
    }
}
