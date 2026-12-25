using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace DuckNote.Notes.Sheets;

/// <summary>
/// Il testo che entra in una pagina e la pagina che si rilegge. L'XML non accetta tutti i
/// caratteri: i codici di controllo (i colori di un terminale, il salto pagina di un RFC o di un
/// PDF) lo renderebbero illeggibile, e alla riapertura il foglio non ci sarebbe piu'.
/// </summary>
public static partial class XmlText
{
    /// <summary>Oltre questi livelli una pagina non e' una pagina: nessun foglio vero ne ha piu' di qualche decina.</summary>
    public const int MaxDepth = 250;

    /// <summary>
    /// Il testo senza i caratteri che l'XML non accetta e senza le sequenze di un terminale (colori,
    /// titoli: "\x1B[31m"). Il resto resta com'e'; se non c'e' niente da togliere torna la stessa stringa.
    /// </summary>
    public static string Clean(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (FirstBad(text) < 0)
        {
            return text;
        }

        string plain = text.Contains('\x1B', StringComparison.Ordinal) ? Terminal().Replace(text, string.Empty) : text;
        StringBuilder clean = new(plain.Length);

        for (int i = 0; i < plain.Length; i++)
        {
            if (char.IsHighSurrogate(plain[i]) && i + 1 < plain.Length && char.IsLowSurrogate(plain[i + 1]))
            {
                clean.Append(plain[i]).Append(plain[i + 1]);
                i++;
            }
            else if (XmlConvert.IsXmlChar(plain[i]))
            {
                clean.Append(plain[i]);
            }
        }

        return clean.ToString();
    }

    private static int FirstBad(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char letter = text[i];

            if (letter is >= ' ' and < '\uD800' or '\t' or '\n' or '\r')
            {
                continue;
            }

            if (char.IsHighSurrogate(letter) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1]))
            {
                i++;
                continue;
            }

            if (!XmlConvert.IsXmlChar(letter))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// La pagina senza quello che la rende illeggibile: i caratteri vietati e i loro codici
    /// ("&amp;#x1B;"), scritti da una versione di prima o da un altro programma. Se non c'e' niente
    /// da togliere tornano gli stessi byte: una pagina sana resta identica.
    /// </summary>
    public static byte[] Repair(byte[] xaml)
    {
        ArgumentNullException.ThrowIfNull(xaml);

        if (!Suspect(xaml))
        {
            return xaml;
        }

        string text = Encoding.UTF8.GetString(xaml);
        // i codici vietati tornano caratteri: cosi' una sequenza di terminale se ne va intera
        // ("&#x1B;[31m"), e non lascia nel testo la sua coda
        string clean = Clean(Code().Replace(text, match => IsAllowed(match) ? match.Value : Value(match) is 0x1B ? "\x1B" : Value(match) is 0x07 ? "\a" : string.Empty));
        return clean == text ? xaml : Encoding.UTF8.GetBytes(clean);
    }

    /// <summary>Uno sguardo ai byte: codici di controllo, U+FFFE e U+FFFF, o un carattere scritto col suo numero.</summary>
    private static bool Suspect(ReadOnlySpan<byte> xaml)
    {
        for (int i = 0; i < xaml.Length; i++)
        {
            byte one = xaml[i];

            if (one < 0x20 && one is not (0x09 or 0x0A or 0x0D))
            {
                return true;
            }

            if (one == (byte)'&' && i + 1 < xaml.Length && xaml[i + 1] == (byte)'#')
            {
                return true;
            }

            if (one == 0xEF && i + 2 < xaml.Length && xaml[i + 1] == 0xBF && xaml[i + 2] is 0xBE or 0xBF)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsAllowed(Match match) =>
        Value(match) is >= 0 and int code && (code <= 0xFFFF ? XmlConvert.IsXmlChar((char)code) : code <= 0x10FFFF);

    private static int Value(Match match)
    {
        bool hex = match.Groups[1].Success;
        string digits = hex ? match.Groups[1].Value : match.Groups[2].Value;

        return int.TryParse(digits, hex ? System.Globalization.NumberStyles.AllowHexSpecifier : System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int code) ? code : -1;
    }

    /// <summary>
    /// La pagina ha un annidamento da pagina? Decine di migliaia di elementi uno dentro l'altro (un
    /// file rovinato o fatto apposta) esaurirebbero la pila del programma, che si chiuderebbe.
    /// </summary>
    public static bool Fits(ReadOnlySpan<byte> xaml)
    {
        int depth = 0;

        for (int i = 0; i + 1 < xaml.Length; i++)
        {
            if (xaml[i] != (byte)'<')
            {
                continue;
            }

            byte next = xaml[i + 1];

            if (next == (byte)'!' || next == (byte)'?')
            {
                // commenti, CDATA, istruzioni: dentro i segni non sono elementi
                ReadOnlySpan<byte> end = xaml[i..].StartsWith("<!--"u8) ? "-->"u8 : xaml[i..].StartsWith("<![CDATA["u8) ? "]]>"u8 : ">"u8;
                int closed = xaml[i..].IndexOf(end);

                if (closed < 0)
                {
                    return true;
                }

                i += closed + end.Length - 1;
                continue;
            }

            byte quote = 0;
            int at = i + 1;

            while (at < xaml.Length && (quote != 0 || xaml[at] != (byte)'>'))
            {
                if (quote != 0)
                {
                    quote = xaml[at] == quote ? (byte)0 : quote;
                }
                else if (xaml[at] is (byte)'"' or (byte)'\'')
                {
                    quote = xaml[at];
                }

                at++;
            }

            if (next == (byte)'/')
            {
                depth--;
            }
            else if (at < xaml.Length && xaml[at - 1] != (byte)'/' && ++depth > MaxDepth)
            {
                return false;
            }

            i = at;
        }

        return true;
    }

    /// <summary>Le sequenze di un terminale: CSI (colori, cursore), OSC (titolo, collegamenti) e quelle di due caratteri.</summary>
    [GeneratedRegex("\x1B(?:\\[[0-?]*[ -/]*[@-~]|\\][^\x07\x1B<\n]*(?:\x07|\x1B\\\\)?|[()][0-9A-Za-z]|[@-Z\\\\-_=>])")]
    private static partial Regex Terminal();

    [GeneratedRegex("&#(?:x([0-9A-Fa-f]{1,8})|([0-9]{1,8}));")]
    private static partial Regex Code();
}
