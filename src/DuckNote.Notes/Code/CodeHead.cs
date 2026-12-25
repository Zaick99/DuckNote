using System.Text;

namespace DuckNote.Notes.Code;

/// <summary>
/// La testa di un blocco di codice: la lingua scelta nella barra (<see cref="Language"/>, vuota
/// per "Automatica"), il nome dello script e se il blocco e' chiuso (si vede solo la barra).
/// <para>
/// Nel file sta in un collegamento all'inizio del blocco, seguito da un a capo:
/// <c>ducknote://codice?l=python&amp;n=backup.py&amp;f=1</c>. NavigateUri e' l'unica cosa
/// appesa a un pezzo di testo che sopravvive al salvataggio in XAML (come per i riquadri). Il
/// testo del collegamento e' <see cref="Label"/>: una versione di prima lo mostra come una riga
/// in cima al codice, e il codice resta com'era. Un blocco senza lingua scelta, senza nome e
/// aperto non scrive niente: le note di prima restano identiche.
/// </para>
/// </summary>
public sealed record CodeHead(string Language = "", string Name = "", bool Folded = false)
{
    public const int MostName = 120;

    private const string Scheme = "ducknote";
    private const string Host = "codice";

    public static CodeHead Plain { get; } = new();

    /// <summary>Niente da scrivere nel file.</summary>
    public bool IsPlain => Language.Length == 0 && Name.Length == 0 && !Folded;

    /// <summary>La lingua scelta; null per "Automatica".</summary>
    public CodeLanguage? Chosen => CodeLanguages.FromId(Language);

    /// <summary>Il nome dello script, o della lingua, o "Codice": la riga che vede chi non conosce la testa.</summary>
    public string Label => Name.Length > 0 ? Name : Chosen is { } language ? CodeLanguages.Label(language) : L.T("Codice");

    /// <summary>La lingua col suo nome ufficiale ("ps1" diventa "powershell", una sconosciuta "Automatica") e il nome in ordine.</summary>
    public CodeHead Tidy() => new(Chosen is { } language ? CodeLanguages.Id(language) : "", TidyName(Name), Folded);

    /// <summary>Il nome su una riga: niente a capo, spazi in fila ridotti a uno, al massimo <see cref="MostName"/> caratteri.</summary>
    public static string TidyName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "";
        }

        StringBuilder tidy = new(name.Length);
        foreach (char c in name.Trim())
        {
            bool blank = char.IsWhiteSpace(c) || char.IsControl(c);
            if (!blank)
            {
                tidy.Append(c);
            }
            else if (tidy.Length > 0 && tidy[^1] != ' ')
            {
                tidy.Append(' ');
            }
        }

        string written = tidy.ToString();
        if (written.Length > MostName)
        {
            written = written[..MostName];

            // non tagliare a meta' una coppia di caratteri (un'emoji)
            if (char.IsHighSurrogate(written[^1]))
            {
                written = written[..^1];
            }
        }

        return written.TrimEnd();
    }

    public Uri ToUri()
    {
        List<string> fields = [];

        if (Language.Length > 0)
        {
            fields.Add("l=" + Uri.EscapeDataString(Language));
        }

        if (Name.Length > 0)
        {
            fields.Add("n=" + Uri.EscapeDataString(Name));
        }

        if (Folded)
        {
            fields.Add("f=1");
        }

        return new Uri($"{Scheme}://{Host}/" + (fields.Count > 0 ? "?" + string.Join('&', fields) : ""));
    }

    /// <summary>E' l'indirizzo di una testa (e non un link vero o un riquadro)?</summary>
    public static bool IsAddress(Uri? address) =>
        address is { IsAbsoluteUri: true }
        && address.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase)
        && address.Host.Equals(Host, StringComparison.OrdinalIgnoreCase);

    /// <summary>Legge la testa da un indirizzo; null se non e' una testa.</summary>
    public static CodeHead? Parse(Uri? address)
    {
        if (!IsAddress(address))
        {
            return null;
        }

        Dictionary<string, string> fields = new(StringComparer.Ordinal);

        foreach (string pair in address!.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = pair.Split('=', 2);
            if (parts.Length == 2)
            {
                fields[parts[0]] = Unescape(parts[1]);
            }
        }

        return new CodeHead(
            fields.GetValueOrDefault("l", ""),
            fields.GetValueOrDefault("n", ""),
            fields.TryGetValue("f", out string? folded) && folded == "1").Tidy();
    }

    public static CodeHead? Parse(string? address) =>
        Uri.TryCreate(address, UriKind.Absolute, out Uri? uri) ? Parse(uri) : null;

    private static string Unescape(string written)
    {
        try
        {
            return Uri.UnescapeDataString(written.Replace('+', ' '));
        }
        catch (UriFormatException)
        {
            return written;
        }
    }
}
