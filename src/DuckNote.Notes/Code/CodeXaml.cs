using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Code;

/// <summary>
/// I blocchi di codice nello XAML che salva la versione WPF. Nell'editor aperto la testa del
/// blocco (nome, lingua, chiuso) sta in una proprieta' del paragrafo, fuori dal testo, e il
/// blocco e' vestito per la barra che gli sta sopra: piu' spazio in cima e, da chiuso, il
/// codice ridotto a niente. TextRange.Save scrive il vestito e non la testa. Qui, a salvataggio
/// fatto, ogni blocco torna come lo leggono tutte le versioni: il margine di sempre, il codice
/// a grandezza normale, e la testa come collegamento in cima al blocco (vedi <see cref="CodeHead"/>).
/// Il documento aperto non si tocca: niente passi in piu' nella cronologia di Annulla.
/// </summary>
public static class CodeXaml
{
    /// <summary>Il margine interno di un blocco di codice nel file.</summary>
    public const string Padding = "12,8,12,8";

    /// <summary>
    /// Riscrive lo XAML di un foglio. <paramref name="heads"/> ha una testa per ogni blocco di
    /// codice (un paragrafo con lo sfondo, come lo riconosce Looks), nell'ordine del documento.
    /// Se i blocchi nello XAML non sono tanti quante le teste, le teste non si scrivono: meglio
    /// un blocco senza nome che il nome sul blocco sbagliato. Il resto si sistema comunque. Uno
    /// XAML illeggibile, o senza blocchi di codice, torna com'era.
    /// </summary>
    public static byte[] Wrap(byte[] xaml, IReadOnlyList<CodeHead>? heads)
    {
        if (xaml.Length == 0)
        {
            return xaml;
        }

        XDocument document;
        bool bom = xaml.Length >= 3 && xaml[0] == 0xEF && xaml[1] == 0xBB && xaml[2] == 0xBF;

        try
        {
            document = XDocument.Parse(Encoding.UTF8.GetString(xaml).TrimStart('﻿'), LoadOptions.PreserveWhitespace);
        }
        catch (XmlException)
        {
            return xaml;
        }

        if (document.Root is not { } root)
        {
            return xaml;
        }

        FlatXaml.Flatten(root);
        List<XElement> blocks = [.. Blocks(root)];

        if (blocks.Count == 0)
        {
            return xaml;
        }

        bool headed = heads is not null && heads.Count == blocks.Count;

        for (int i = 0; i < blocks.Count; i++)
        {
            Tidy(blocks[i]);

            if (headed && heads![i].Tidy() is { IsPlain: false } head && !HasHead(blocks[i]))
            {
                XNamespace ns = blocks[i].Name.Namespace;
                blocks[i].AddFirst(
                    new XElement(ns + "Hyperlink", new XAttribute("NavigateUri", head.ToUri().AbsoluteUri), new XElement(ns + "Run", head.Label)),
                    new XElement(ns + "LineBreak"));
            }
        }

        byte[] written = Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting));

        return bom ? [0xEF, 0xBB, 0xBF, .. written] : written;
    }

    /// <summary>Quanti blocchi di codice ci sono nello XAML (0 se non si legge).</summary>
    public static int Count(byte[] xaml)
    {
        try
        {
            if (XDocument.Parse(Encoding.UTF8.GetString(xaml).TrimStart('﻿')).Root is not { } root)
            {
                return 0;
            }

            FlatXaml.Flatten(root);
            return Blocks(root).Count();
        }
        catch (XmlException)
        {
            return 0;
        }
    }

    /// <summary>I paragrafi con uno sfondo, in ordine di lettura: per WPF (Looks) sono blocchi di codice.</summary>
    private static IEnumerable<XElement> Blocks(XElement root) =>
        root.DescendantsAndSelf().Where(element => element.Name.LocalName == "Paragraph" && element.Attribute("Background") is not null);

    /// <summary>
    /// Il blocco come lo vestono tutte le versioni: il margine di sempre (lo spazio della barra e'
    /// solo dell'editor aperto), niente carattere e righe minuscole ne' inchiostro trasparente
    /// (il codice di un blocco chiuso: chiuso lo dice la testa).
    /// </summary>
    private static void Tidy(XElement block)
    {
        block.SetAttributeValue("Padding", Padding);

        if (Number(block, "FontSize") is < 1)
        {
            block.Attribute("FontSize")?.Remove();
        }

        if (Number(block, "LineHeight") is < 1)
        {
            block.Attribute("LineHeight")?.Remove();
            block.Attribute("LineStackingStrategy")?.Remove();
        }

        foreach (XElement element in block.DescendantsAndSelf())
        {
            if (element.Attribute("Foreground") is { } ink && ThemeColours.IsClear(ink.Value))
            {
                ink.Remove();
            }
        }
    }

    /// <summary>Il blocco comincia gia' con una testa (non ancora ripresa dall'editor): non se ne aggiunge un'altra.</summary>
    private static bool HasHead(XElement block) =>
        block.Nodes().FirstOrDefault(node => node is not XText text || !string.IsNullOrWhiteSpace(text.Value)) is XElement { Name.LocalName: "Hyperlink" } link
        && CodeHead.IsAddress(Uri.TryCreate((string?)link.Attribute("NavigateUri"), UriKind.Absolute, out Uri? address) ? address : null);

    private static double? Number(XElement element, string name) =>
        element.Attribute(name)?.Value is { } written
        && double.TryParse(written, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value
            : null;
}
