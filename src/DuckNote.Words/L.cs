using System.Globalization;
using System.Text.Json;

namespace DuckNote.Words;

/// <summary>
/// La lingua dell'interfaccia. Il testo italiano scritto nel codice e' la chiave: in italiano
/// resta com'e', in inglese si cerca in en.json (una voce che manca resta in italiano, non
/// sparisce). Si sceglie una volta, all'avvio, dalle impostazioni; chi non la sceglie (i test, le
/// librerie da sole) legge l'italiano dei sorgenti.
/// </summary>
public static class L
{
    public const string English = "en";
    public const string Italian = "it";

    /// <summary>Le lingue che si possono scegliere, ognuna col suo nome nella sua lingua.</summary>
    public static readonly IReadOnlyList<(string Code, string Name)> Languages = [(English, "English"), (Italian, "Italiano")];

    private static readonly Lazy<IReadOnlyDictionary<string, string>> EnglishWords = new(Load);
    private static IReadOnlyDictionary<string, string>? s_words;

    /// <summary>La lingua in uso: "en" o "it".</summary>
    public static string Code { get; private set; } = Italian;

    /// <summary>Il catalogo inglese: testo italiano -> testo inglese.</summary>
    public static IReadOnlyDictionary<string, string> Catalogue => EnglishWords.Value;

    /// <summary>Una lingua che DuckNote ha: quella chiesta o, se non c'e', l'inglese.</summary>
    public static string Known(string? code) =>
        Languages.Any(language => language.Code == code) ? code! : English;

    /// <summary>Sceglie la lingua. Va fatto prima di costruire qualunque finestra.</summary>
    public static void Use(string? code)
    {
        Code = Known(code);
        s_words = Code == English ? EnglishWords.Value : null;
    }

    /// <summary>Le abitudini del computer, prima che la lingua scelta le cambi: da qui il paese.</summary>
    public static CultureInfo System { get; private set; } = CultureInfo.CurrentCulture;

    /// <summary>
    /// Date e numeri nella lingua scelta. Se il sistema parla gia' quella lingua valgono le sue
    /// abitudini (12/25 negli Stati Uniti, 25/12 nel Regno Unito); se no quelle di en-GB o it-IT.
    /// </summary>
    public static void UseCulture()
    {
        System = CultureInfo.CurrentCulture;
        CultureInfo culture = Culture(System, Code);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
    }

    /// <summary>Vedi <see cref="UseCulture"/>.</summary>
    public static CultureInfo Culture(CultureInfo system, string code) =>
        system.TwoLetterISOLanguageName == code ? system : CultureInfo.GetCultureInfo(code == Italian ? "it-IT" : "en-GB");

    /// <summary>Un testo fisso.</summary>
    public static string T(string text) =>
        s_words is { } words && words.TryGetValue(text, out string? said) ? said : text;

    /// <summary>
    /// Un testo che in italiano e' lo stesso ma in inglese no: «Annulla» e' Cancel in una
    /// finestra e Undo nel foglio. Nel catalogo la chiave e' "dove|testo".
    /// </summary>
    public static string In(string where, string text) =>
        s_words is { } words && words.TryGetValue($"{where}|{text}", out string? said) ? said : T(text);

    /// <summary>Un testo con dei pezzi dentro: la chiave e' la frase con {0}, {1}... al loro posto.</summary>
    public static string F(FormattableString text) => F(CultureInfo.CurrentCulture, text);

    public static string F(IFormatProvider culture, FormattableString text) =>
        string.Format(culture, T(text.Format), text.GetArguments());

    /// <summary>
    /// Vero se <paramref name="said"/> e' <paramref name="text"/> in una delle lingue: per i nomi
    /// che DuckNote da' da solo (il libro «Interventi», la prima mappa) e che restano scritti nella
    /// nota nella lingua di quel giorno.
    /// </summary>
    public static bool Same(string? said, string text) =>
        string.Equals(said, text, StringComparison.OrdinalIgnoreCase)
        || (EnglishWords.Value.TryGetValue(text, out string? english) && string.Equals(said, english, StringComparison.OrdinalIgnoreCase));

    /// <summary>Un nome fra virgolette: «Rete» in italiano, “Network” in inglese.</summary>
    public static string Quote(string name) => Code == English ? $"“{name}”" : $"«{name}»";

    /// <summary>Il segno dei decimali: 1.234,5 in italiano, 1,234.5 in inglese.</summary>
    public static char Comma => Code == English ? '.' : ',';

    /// <summary>Il segno delle migliaia: vedi <see cref="Comma"/>.</summary>
    public static char Thousands => Code == English ? ',' : '.';

    /// <summary>L'ora: 14.05 in italiano, 14:05 in inglese.</summary>
    public static string Clock(DateTime at) =>
        at.ToString(Code == English ? "HH':'mm" : "HH'.'mm", CultureInfo.InvariantCulture);

    private static IReadOnlyDictionary<string, string> Load()
    {
        using Stream? file = typeof(L).Assembly.GetManifestResourceStream("DuckNote.Words.en.json");
        return file is null ? new Dictionary<string, string>() : JsonSerializer.Deserialize<Dictionary<string, string>>(file) ?? [];
    }
}
