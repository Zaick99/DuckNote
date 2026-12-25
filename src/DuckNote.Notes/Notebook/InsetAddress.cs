using System.Globalization;

namespace DuckNote.Notes.Notebook;

public enum InsetKind
{
    Drawing,
    Picture,
    Chart
}

/// <summary>
/// Dove sta un riquadro (disegno, immagine, grafico) e quanto e' grande. Nel documento salvato
/// il riquadro e' un collegamento con questo indirizzo, perche' NavigateUri e' l'unica cosa
/// appesa a un elemento di testo che sopravvive al salvataggio in XAML; i byte stanno nello
/// zip della nota sotto <see cref="Entry"/>.
/// <para>
/// <see cref="Full"/>: a tutta larghezza (<c>f=1</c>), cioe' la colonna intera e nessun testo
/// accanto, anche se la finestra cambia misura. <see cref="Width"/> resta la misura dell'ultima
/// volta: una versione precedente non conosce <c>f</c> e lo mette di fianco al testo, largo cosi'.
/// </para>
/// </summary>
public sealed record InsetAddress(string Id, InsetKind Kind, double Height, double Width, bool Full = false)
{
    /// <summary>
    /// Sotto questa striscia il testo accanto a un riquadro non si legge (qualche lettera per
    /// riga): un riquadro allargato fin li' va a tutta larghezza.
    /// </summary>
    public const double LeastText = 100;

    public const double LeastHeight = 90;
    public const double MostHeight = 1200;
    public const double LeastWidth = 120;
    public const double MostWidth = 1600;
    public const double BornHeight = 230;
    public const double BornWidth = 360;

    private const string Scheme = "ducknote";
    private const string Host = "riquadro";

    public static InsetAddress Fresh(InsetKind kind) => new(PageIds.Fresh(), kind, BornHeight, BornWidth);

    public string Entry => $"riquadri/{Id}.{Suffix(Kind)}";

    public string Title => Kind switch
    {
        InsetKind.Drawing => L.T("Disegno"),
        InsetKind.Picture => L.T("Immagine"),
        _ => L.T("Grafico")
    };

    public Uri ToUri() => new(string.Create(CultureInfo.InvariantCulture,
        $"{Scheme}://{Host}/{Id}?t={Suffix(Kind)}&h={Math.Round(Height)}&w={Math.Round(Width)}{(Full ? "&f=1" : "")}"));

    /// <summary>Legge un segnaposto; null per qualunque altro collegamento (ci sono anche i link veri).</summary>
    public static InsetAddress? Parse(Uri? address)
    {
        if (address is not { IsAbsoluteUri: true }
            || !address.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase)
            || !address.Host.Equals(Host, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string id = address.AbsolutePath.Trim('/');
        Dictionary<string, string> fields = new(StringComparer.Ordinal);

        foreach (string pair in address.Query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] parts = pair.Split('=', 2);
            if (parts.Length == 2)
            {
                fields[parts[0]] = parts[1];
            }
        }

        if (!PageIds.IsValid(id) || !fields.TryGetValue("t", out string? suffix) || KindOf(suffix) is not { } kind)
        {
            return null;
        }

        return new InsetAddress(
            id, kind,
            Size(fields, "h", BornHeight, LeastHeight, MostHeight),
            Size(fields, "w", BornWidth, LeastWidth, MostWidth),
            fields.TryGetValue("f", out string? full) && full == "1");
    }

    private static double Size(Dictionary<string, string> fields, string name, double born, double least, double most) =>
        fields.TryGetValue(name, out string? written)
        && double.TryParse(written, NumberStyles.Float, CultureInfo.InvariantCulture, out double size)
            ? Math.Clamp(size, least, most)
            : born;

    private static string Suffix(InsetKind kind) => kind switch
    {
        InsetKind.Drawing => "disegno",
        InsetKind.Picture => "immagine",
        _ => "grafico"
    };

    private static InsetKind? KindOf(string suffix) => suffix switch
    {
        "disegno" => InsetKind.Drawing,
        "immagine" => InsetKind.Picture,
        "grafico" => InsetKind.Chart,
        _ => null
    };
}
