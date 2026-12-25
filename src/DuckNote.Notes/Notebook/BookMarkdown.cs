using System.Globalization;
using System.Text;
using DuckNote.Notes.Charts;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Notebook;

/// <summary>
/// Un libro in Markdown, per un wiki o un archivio: un file .md per foglio, gli allegati
/// (immagini, disegni in SVG) in "allegati/", e un README.md con l'indice e quello che non si e'
/// tradotto bene. Solo il libro scelto: i collegamenti a fogli di altri libri restano testo, e
/// le attivita' del calendario non escono. Niente impostazioni ne' credenziali: solo i fogli.
/// </summary>
public sealed record MarkdownExport(IReadOnlyDictionary<string, byte[]> Files, IReadOnlyList<string> Notes, int Sheets, string Folder);

public static class BookMarkdown
{
    private static string Attachments => L.T("allegati");

    public static MarkdownExport Export(NoteArchive archive, string volumeId, Func<InsetKind, byte[], byte[]?>? convert = null)
    {
        ArgumentNullException.ThrowIfNull(archive);

        ArchivedVolume volume = archive.Volumes.FirstOrDefault(one => one.Id == volumeId)
            ?? throw new ArgumentException(L.T("Il libro non c'e'."), nameof(volumeId));
        string folder = FileName(volume.Name.Length > 0 ? volume.Name : L.T("Libro"));
        List<ArchivedPage> pages = [.. archive.Pages.Where(page => page.VolumeId == volumeId)];

        // un nome di file per foglio, unico nel libro: i collegamenti fra fogli lo usano
        Dictionary<string, string> files = new(StringComparer.Ordinal);
        HashSet<string> taken = new(StringComparer.OrdinalIgnoreCase) { "README.md" };

        foreach (ArchivedPage page in pages)
        {
            string stem = FileName(PageIds.Title(page.Name));
            string name = stem + ".md";

            for (int n = 2; !taken.Add(name); n++)
            {
                name = $"{stem} ({n}).md";
            }

            files[page.Id] = name;
        }

        Dictionary<string, byte[]> output = new(StringComparer.Ordinal);
        SortedSet<string> notes = new(StringComparer.Ordinal);
        StringBuilder index = new();
        index.Append("# ").Append(Escape(volume.Name.Length > 0 ? volume.Name : L.T("Libro"))).Append("\n\n");
        int written = 0;

        foreach (ArchivedPage page in pages)
        {
            SheetDoc doc = SheetXaml.Read(page.Xaml, out bool readable);
            string title = PageIds.Title(page.Name);

            if (!readable)
            {
                notes.Add(L.F($"«{title}»: la pagina non si legge, non esportata."));
                continue;
            }

            Writer writer = new(archive, files, folder, output, notes, title, convert);
            string text = writer.Sheet(doc);
            output[$"{folder}/{files[page.Id]}"] = Encoding.UTF8.GetBytes(text);
            index.Append("- [").Append(Escape(title)).Append("](").Append(Href(files[page.Id])).Append(")\n");
            written++;
        }

        if (notes.Count > 0)
        {
            index.Append(L.T("\n## Conversioni da controllare\n\n"));

            foreach (string note in notes)
            {
                index.Append("- ").Append(Escape(note)).Append('\n');
            }
        }

        output[$"{folder}/README.md"] = Encoding.UTF8.GetBytes(index.ToString());
        return new MarkdownExport(output, [.. notes], written, folder);
    }

    /// <summary>Un nome che va bene come file su Windows, macOS e Linux.</summary>
    public static string FileName(string name)
    {
        StringBuilder safe = new();

        foreach (char letter in name.Trim())
        {
            safe.Append(char.IsControl(letter) || letter is '/' or '\\' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '-' : letter);
        }

        string clean = safe.ToString().Trim().TrimEnd('.', ' ');

        if (clean.Length > 80)
        {
            clean = clean[..80].TrimEnd();
        }

        return clean.Length == 0 || clean is "." or ".." ? L.T("Senza titolo") : clean;
    }

    private static string Href(string file) => Uri.EscapeDataString(file).Replace("%2F", "/", StringComparison.Ordinal);

    /// <summary>Il testo come testo: i segni del Markdown non diventano formattazione.</summary>
    public static string Escape(string text)
    {
        StringBuilder escaped = new();

        foreach (char letter in text)
        {
            if (letter is '\\' or '*' or '_' or '`' or '[' or ']' or '<' or '>' or '#' or '|' or '~')
            {
                escaped.Append('\\');
            }

            escaped.Append(letter);
        }

        return escaped.ToString();
    }

    private sealed class Writer(NoteArchive archive, Dictionary<string, string> files, string folder, Dictionary<string, byte[]> output, SortedSet<string> notes, string title, Func<InsetKind, byte[], byte[]?>? convert)
    {
        public string Sheet(SheetDoc doc)
        {
            StringBuilder md = new();
            List<SheetBlock> blocks = doc.Blocks;

            // il nome del foglio in testa, se il foglio non comincia gia' con un titolo
            if (blocks.OfType<SheetLine>().FirstOrDefault(line => line.Text.Trim().Length > 0) is not { Kind: LineKind.Heading1 })
            {
                md.Append("# ").Append(Escape(title)).Append("\n\n");
            }

            string? previous = null;

            foreach (SheetBlock block in blocks)
            {
                string group = Group(block);

                // righe dello stesso elenco o della stessa citazione: una sotto l'altra; il resto staccato
                if (previous is not null && !(group == previous && group is "list" or "quote"))
                {
                    md.Append('\n');
                }

                switch (block)
                {
                    case SheetLine line:
                        md.Append(Line(line)).Append('\n');
                        break;

                    case SheetTable table:
                        md.Append(Table(table));
                        break;
                }

                previous = group;
            }

            return md.ToString().TrimEnd('\n') + "\n";
        }

        private static string Group(SheetBlock block) => block switch
        {
            SheetLine { Kind: LineKind.Bullet or LineKind.Number or LineKind.Todo } => "list",
            SheetLine { Kind: LineKind.Quote } => "quote",
            SheetTable => "table",
            _ => "text"
        };

        private string Line(SheetLine line)
        {
            switch (line.Kind)
            {
                case LineKind.Rule:
                    return "---";

                case LineKind.Code:
                    return Code(line);
            }

            string body = Pieces(line.Pieces, "  \n");

            return line.Kind switch
            {
                LineKind.Heading1 => "# " + body,
                LineKind.Heading2 => "## " + body,
                LineKind.Heading3 => "### " + body,
                LineKind.Bullet => "- " + body,
                LineKind.Number => "1. " + body,
                LineKind.Todo => (line.Done ? "- [x] " : "- [ ] ") + body,
                LineKind.Quote => "> " + body.Replace("  \n", "  \n> ", StringComparison.Ordinal),
                _ => body
            };
        }

        private string Code(SheetLine line)
        {
            string text = line.Text;
            string fence = text.Contains("```", StringComparison.Ordinal) ? "~~~~" : "```";
            StringBuilder code = new();

            if (line.Code is { Name.Length: > 0 } named)
            {
                code.Append('*').Append(Escape(named.Name)).Append("*\n\n");
            }

            code.Append(fence).Append(line.Code?.Language ?? string.Empty).Append('\n').Append(text.TrimEnd('\n')).Append('\n').Append(fence);

            if (line.Pieces.OfType<InsetPiece>().Any())
            {
                notes.Add(L.F($"«{title}»: un riquadro dentro un blocco di codice non è esportato."));
            }

            return code.ToString();
        }

        private string Table(SheetTable table)
        {
            int columns = Math.Max(1, table.Columns);
            StringBuilder md = new();

            for (int r = 0; r < table.Rows.Count; r++)
            {
                IReadOnlyList<IReadOnlyList<SheetLine>> row = table.Rows[r];
                md.Append('|');

                for (int c = 0; c < columns; c++)
                {
                    string cell = c < row.Count
                        ? string.Join("<br>", row[c].Select(line => Pieces(line.Pieces, "<br>")).Where(text => text.Length > 0))
                        : string.Empty;
                    md.Append(' ').Append(cell.Replace("\n", " ", StringComparison.Ordinal)).Append(" |");
                }

                md.Append('\n');

                if (r == 0)
                {
                    md.Append('|').Append(string.Concat(Enumerable.Repeat(" --- |", columns))).Append('\n');
                }
            }

            return md.ToString();
        }

        private string Pieces(IReadOnlyList<Piece> pieces, string lineBreak)
        {
            StringBuilder md = new();

            foreach (Piece piece in pieces)
            {
                switch (piece)
                {
                    case TextPiece text:
                        md.Append(Text(text));
                        break;

                    case BreakPiece:
                        md.Append(lineBreak);
                        break;

                    case InsetPiece inset:
                        md.Append(Inset(inset.Address));
                        break;
                }
            }

            return md.ToString();
        }

        private string Text(TextPiece piece)
        {
            if (piece.Text.Length == 0)
            {
                return string.Empty;
            }

            // gli spazi in testa e in coda stanno fuori dai segni: "** x**" non e' grassetto
            string core = piece.Text.Trim();
            string lead = piece.Text[..(piece.Text.Length - piece.Text.TrimStart().Length)];
            string tail = piece.Text[piece.Text.TrimEnd().Length..];

            if (core.Length == 0)
            {
                return piece.Text;
            }

            string body;

            if (piece.Marks.HasFlag(TextMarks.Code))
            {
                string ticks = core.Contains('`', StringComparison.Ordinal) ? "``" : "`";
                body = ticks + (ticks.Length > 1 ? " " + core + " " : core) + ticks;
            }
            else
            {
                body = Escape(core);
            }

            if (piece.Marks.HasFlag(TextMarks.Bold))
            {
                body = "**" + body + "**";
            }

            if (piece.Marks.HasFlag(TextMarks.Italic))
            {
                body = "*" + body + "*";
            }

            if (piece.Marks.HasFlag(TextMarks.Strike))
            {
                body = "~~" + body + "~~";
            }

            if (piece.Marks.HasFlag(TextMarks.Underline))
            {
                body = "<u>" + body + "</u>";
                notes.Add(L.T("Il sottolineato è scritto come <u>…</u>: non tutti i visori Markdown lo mostrano."));
            }

            if (piece.Marks.HasFlag(TextMarks.Highlight))
            {
                body = "<mark>" + body + "</mark>";
                notes.Add(L.T("L'evidenziato è scritto come <mark>…</mark>: non tutti i visori Markdown lo mostrano."));
            }

            if (piece.Colour is { Length: > 0 })
            {
                notes.Add(L.T("I colori del testo non hanno un equivalente in Markdown: il testo resta, il colore no."));
            }

            if (piece.Link is { Length: > 0 } link)
            {
                body = Link(body, link);
            }

            return lead + body + tail;
        }

        private string Link(string body, string link)
        {
            if (SheetLinks.SheetOf(link) is { } sheet)
            {
                if (files.TryGetValue(sheet, out string? file))
                {
                    return $"[{body}]({Href(file)})";
                }

                notes.Add(L.F($"«{title}»: un collegamento a una pagina di un altro libro (o tolta) resta solo testo."));
                return body;
            }

            if (SheetLinks.TaskOf(link) is not null)
            {
                notes.Add(L.F($"«{title}»: le righe legate al calendario restano testo (il calendario non è nell'esportazione)."));
                return body;
            }

            if (Uri.TryCreate(link, UriKind.Absolute, out Uri? address) && address.Scheme is "http" or "https" or "mailto")
            {
                return $"[{body}](<{address.AbsoluteUri}>)";
            }

            return body;
        }

        private string Inset(InsetAddress address)
        {
            if (!archive.Insets.TryGetValue(address.Entry, out byte[]? bytes) || bytes.Length == 0)
            {
                notes.Add(L.F($"«{title}»: un riquadro senza contenuto non è esportato."));
                return string.Empty;
            }

            switch (address.Kind)
            {
                case InsetKind.Picture when PictureType(bytes) is null && convert?.Invoke(address.Kind, bytes) is { } png:
                {
                    // un formato che i lettori di Markdown non mostrano (bmp, tiff): come PNG
                    string path = $"{Attachments}/{address.Id}.png";
                    output[$"{folder}/{path}"] = png;
                    return $"![{L.T("Immagine")}]({path})";
                }

                case InsetKind.Picture when PictureType(bytes) is { } extension:
                {
                    string path = $"{Attachments}/{address.Id}.{extension}";
                    output[$"{folder}/{path}"] = bytes;
                    return $"![{L.T("Immagine")}]({path})";
                }

                case InsetKind.Drawing when (DrawingDoc.Read(bytes) ?? (convert?.Invoke(address.Kind, bytes) is { } unified ? DrawingDoc.Read(unified) : null)) is { } drawing:
                {
                    string path = $"{Attachments}/{address.Id}.svg";
                    output[$"{folder}/{path}"] = Encoding.UTF8.GetBytes(Svg(drawing));
                    return $"![{L.T("Disegno")}]({path})";
                }

                case InsetKind.Chart:
                {
                    ChartSpec chart = ChartSpec.Read(Encoding.UTF8.GetString(bytes));
                    notes.Add(L.T("I grafici sono esportati come tabella dei loro valori."));
                    return "\n\n" + ChartTable(chart) + "\n";
                }

                default:
                    notes.Add(L.F($"«{title}»: un riquadro in un formato che fuori da DuckNote non si apre (un disegno della versione per Windows di prima, un'immagine sconosciuta) non è esportato."));
                    return string.Empty;
            }
        }

        private static string ChartTable(ChartSpec chart)
        {
            StringBuilder md = new();

            if (chart.Title.Length > 0)
            {
                md.Append("**").Append(Escape(chart.Title)).Append("**\n\n");
            }

            md.Append("| ").Append(L.T("Voce")).Append(" | ").Append(L.T("Valore")).Append(chart.Unit.Length > 0 ? $" ({Escape(chart.Unit)})" : string.Empty).Append(" |\n| --- | ---: |\n");

            foreach (ChartPoint point in chart.Points)
            {
                md.Append("| ").Append(Escape(point.Label)).Append(" | ").Append(point.Value.ToString("0.##", CultureInfo.InvariantCulture)).Append(" |\n");
            }

            return md.ToString().TrimEnd('\n');
        }
    }

    /// <summary>Il tipo di un'immagine dai suoi primi byte (png, jpg, gif, webp), o null.</summary>
    public static string? PictureType(byte[] bytes)
    {
        if (bytes.Length > 8 && bytes[0] == 0x89 && bytes[1] == 'P' && bytes[2] == 'N' && bytes[3] == 'G')
        {
            return "png";
        }

        if (bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
        {
            return "jpg";
        }

        if (bytes.Length > 6 && bytes[0] == 'G' && bytes[1] == 'I' && bytes[2] == 'F')
        {
            return "gif";
        }

        if (bytes.Length > 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' && bytes[8] == 'W' && bytes[9] == 'E' && bytes[10] == 'B' && bytes[11] == 'P')
        {
            return "webp";
        }

        return null;
    }

    /// <summary>Un disegno come SVG: i tratti col loro colore (del tema chiaro) e spessore, l'evidenziatore trasparente.</summary>
    public static string Svg(DrawingDoc drawing)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;

        foreach (DrawingStroke stroke in drawing.Strokes)
        {
            for (int i = 0; i + 1 < stroke.Points.Count; i += 2)
            {
                minX = Math.Min(minX, stroke.Points[i] - stroke.Width);
                minY = Math.Min(minY, stroke.Points[i + 1] - stroke.Width);
                maxX = Math.Max(maxX, stroke.Points[i] + stroke.Width);
                maxY = Math.Max(maxY, stroke.Points[i + 1] + stroke.Width);
            }
        }

        if (minX > maxX)
        {
            minX = minY = 0;
            maxX = maxY = 10;
        }

        static string N(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
        StringBuilder svg = new();
        svg.Append("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"").Append(N(minX)).Append(' ').Append(N(minY)).Append(' ')
            .Append(N(maxX - minX)).Append(' ').Append(N(maxY - minY)).Append("\" width=\"").Append(N(maxX - minX)).Append("\" height=\"").Append(N(maxY - minY)).Append("\">\n");

        foreach (DrawingStroke stroke in drawing.Strokes)
        {
            string argb = ThemeColours.Hex("light", stroke.Colour) ?? "#FF1F2328";
            string colour = "#" + argb[^6..];
            svg.Append("  <polyline fill=\"none\" stroke-linecap=\"round\" stroke-linejoin=\"round\" stroke=\"").Append(colour)
                .Append("\" stroke-width=\"").Append(N(stroke.Width)).Append('"');

            if (stroke.Highlighter)
            {
                svg.Append(" stroke-opacity=\"0.35\"");
            }

            svg.Append(" points=\"");

            for (int i = 0; i + 1 < stroke.Points.Count; i += 2)
            {
                svg.Append(i == 0 ? string.Empty : " ").Append(N(stroke.Points[i])).Append(',').Append(N(stroke.Points[i + 1]));
            }

            svg.Append("\"/>\n");
        }

        return svg.Append("</svg>\n").ToString();
    }

    /// <summary>I file dell'esportazione in uno zip (le cartelle come nel libro).</summary>
    public static byte[] Zip(MarkdownExport export)
    {
        using MemoryStream memory = new();

        using (System.IO.Compression.ZipArchive zip = new(memory, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string path, byte[] bytes) in export.Files.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                System.IO.Compression.ZipArchiveEntry entry = zip.CreateEntry(path, System.IO.Compression.CompressionLevel.Optimal);
                using Stream stream = entry.Open();
                stream.Write(bytes);
            }
        }

        return memory.ToArray();
    }
}
