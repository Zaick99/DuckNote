using System.Text;
using System.Xml;
using System.Xml.Linq;
using DuckNote.Notes.Hosts;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Outline;

namespace DuckNote.Notes.Sheets;

/// <summary>
/// Quello che serve sapere di un foglio senza aprirlo nell'editor: il testo, i titoli, gli
/// indirizzi, i collegamenti e i riquadri. Per la versione Windows costruire il documento WPF di
/// ogni pagina all'avvio costa secondi su una nota grande, e serve solo per quella che si guarda:
/// le altre restano come sono nel file, e di loro si sa questo.
/// </summary>
public sealed class SheetGlance
{
    /// <summary>
    /// Gli elementi di un foglio di DuckNote. Uno XAML con altro dentro non e' detto che WPF lo
    /// legga: chi guarda lo deve aprire davvero per saperlo.
    /// </summary>
    private static readonly HashSet<string> Known = new(StringComparer.Ordinal)
    {
        "Section", "FlowDocument", "Paragraph", "Table", "TableColumn", "TableRowGroup", "TableRow", "TableCell",
        "Run", "Span", "Bold", "Italic", "Underline", "Hyperlink", "LineBreak",
        "SolidColorBrush", "TextDecoration", "TextDecorationCollection"
    };

    private SheetGlance(SheetDoc doc, IReadOnlyList<InsetAddress> insets)
    {
        List<string> rows = [];
        List<Heading> headings = [];
        int number = 0;

        foreach (SheetBlock block in doc.Blocks)
        {
            number = block is SheetLine { Kind: LineKind.Number } ? number + 1 : 0;

            foreach (SheetLine line in block is SheetTable table ? table.Rows.SelectMany(row => row).SelectMany(cell => cell) : [(SheetLine)block])
            {
                string text = line.Text;

                if (line.Kind is LineKind.Heading1 or LineKind.Heading2 or LineKind.Heading3)
                {
                    headings.Add(new Heading(text.Trim(), line.Kind - LineKind.Heading1 + 1, rows.Count));
                }

                // nel documento di Windows il segno di una voce e' testo della riga
                rows.Add(SheetXaml.MarkOf(line, number) + text);
            }
        }

        Text = string.Join('\n', rows);
        Headings = headings;
        Hosts = [.. doc.Hosts()];
        Links = [.. doc.Links()];
        Insets = insets;
    }

    /// <summary>Il testo, una riga per riga, col segno davanti alle voci degli elenchi.</summary>
    public string Text { get; }

    /// <summary>I titoli; l'indice e' la posizione della riga fra tutte quelle del foglio.</summary>
    public IReadOnlyList<Heading> Headings { get; }

    /// <summary>Gli indirizzi scritti, non quelli dentro il codice.</summary>
    public IReadOnlyList<HostToken> Hosts { get; }

    /// <summary>Gli indirizzi dei collegamenti, ognuno una volta.</summary>
    public IReadOnlyList<string> Links { get; }

    /// <summary>
    /// Tutti i riquadri che il file nomina, ovunque siano: chi riscrive la nota senza aver aperto
    /// il foglio deve tenerne i byte.
    /// </summary>
    public IReadOnlyList<InsetAddress> Insets { get; }

    /// <summary>Uno sguardo al foglio; null se non e' uno XAML fatto come i fogli di DuckNote.</summary>
    public static SheetGlance? Of(byte[] xaml)
    {
        XElement root;

        try
        {
            if (!XmlText.Fits(xaml))
            {
                return null;
            }

            root = XDocument.Parse(Encoding.UTF8.GetString(xaml).TrimStart('\uFEFF'), LoadOptions.PreserveWhitespace).Root!;
        }
        catch (XmlException)
        {
            return null;
        }

        if (root.Name.LocalName is not ("Section" or "FlowDocument") || root.Name.Namespace != SheetXaml.Ns
            || root.DescendantsAndSelf().Any(element => element.Name.Namespace != SheetXaml.Ns
                || !(Known.Contains(element.Name.LocalName) || element.Name.LocalName.Contains('.'))))
        {
            return null;
        }

        IReadOnlyList<InsetAddress> insets = InsetsIn(root);

        return new SheetGlance(SheetXaml.Read(root), insets);
    }

    /// <summary>I riquadri nominati in uno XAML, anche dove il lettore dei fogli non li cerca.</summary>
    public static IReadOnlyList<InsetAddress> InsetsIn(byte[] xaml)
    {
        try
        {
            // quasi nessun foglio ne ha: si apre lo XAML solo se ce n'e' traccia
            return xaml.AsSpan().IndexOf("://riquadro/"u8) < 0 ? []
                : InsetsIn(XDocument.Parse(Encoding.UTF8.GetString(xaml).TrimStart('\uFEFF')).Root!);
        }
        catch (XmlException)
        {
            return [];
        }
    }

    private static IReadOnlyList<InsetAddress> InsetsIn(XElement root) =>
    [
        .. root.Descendants(SheetXaml.Ns + "Hyperlink")
            .Select(link => Uri.TryCreate(link.Attribute("NavigateUri")?.Value, UriKind.Absolute, out Uri? address) ? InsetAddress.Parse(address) : null)
            .OfType<InsetAddress>()
    ];
}
