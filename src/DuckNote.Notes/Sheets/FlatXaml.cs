using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace DuckNote.Notes.Sheets;

/// <summary>
/// I colori nello XAML che salva WPF. I pennelli del tema sono vivi (sfumano quando il tema
/// cambia), e un pennello cosi' TextRange.Save non lo scrive come attributo ma come elemento:
/// <c>&lt;Paragraph.Background&gt;&lt;SolidColorBrush Color="#FFF1F1F3"/&gt;&lt;/Paragraph.Background&gt;</c>.
/// Chi legge il foglio cerca <c>Background="#FFF1F1F3"</c>: senza riportarli li', un blocco di
/// codice, un testo evidenziato o colorato scritti da Windows fuori da WPF sono testo e basta.
/// </summary>
public static class FlatXaml
{
    /// <summary>Riporta ad attributi i colori scritti come elementi. Torna quanti ne ha trovati.</summary>
    public static int Flatten(XElement root)
    {
        int found = 0;

        foreach (XElement element in root.DescendantsAndSelf().Where(one => one.Name.LocalName.Contains('.', StringComparison.Ordinal)).ToList())
        {
            if (element.Parent is not { } owner
                || element.Elements().ToList() is not [{ Name.LocalName: "SolidColorBrush" } brush]
                || (string?)brush.Attribute("Color") is not { Length: > 0 } colour)
            {
                continue;
            }

            string[] name = element.Name.LocalName.Split('.', 2);
            string property = name[0] == owner.Name.LocalName ? name[1] : element.Name.LocalName;

            if (owner.Attribute(property) is null)
            {
                owner.SetAttributeValue(property, Faded(colour, (string?)brush.Attribute("Opacity")));
            }

            element.Remove();
            found++;
        }

        return found;
    }

    /// <summary>Lo XAML di un foglio coi colori ad attributi; com'era se non ce n'erano da riportare, o se non si legge.</summary>
    public static byte[] Flatten(byte[] xaml)
    {
        if (xaml.AsSpan().IndexOf("SolidColorBrush"u8) < 0)
        {
            return xaml;
        }

        try
        {
            XDocument document = XDocument.Parse(Encoding.UTF8.GetString(xaml).TrimStart('\uFEFF'), LoadOptions.PreserveWhitespace);
            return document.Root is { } root && Flatten(root) > 0 ? Encoding.UTF8.GetBytes(document.ToString(SaveOptions.DisableFormatting)) : xaml;
        }
        catch (XmlException)
        {
            return xaml;
        }
    }

    /// <summary>Un colore con l'opacita' del suo pennello, tutta nel colore.</summary>
    private static string Faded(string colour, string? opacity)
    {
        if (!double.TryParse(opacity, NumberStyles.Float, CultureInfo.InvariantCulture, out double part) || part >= 1)
        {
            return colour;
        }

        string argb = ThemeColours.Argb(colour);
        return argb.Length == 9 && byte.TryParse(argb.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out byte alpha)
            ? $"#{(byte)Math.Round(alpha * Math.Max(0, part)):X2}{argb[3..]}"
            : colour;
    }
}
