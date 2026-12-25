namespace DuckNote.Notes.Charts;

/// <summary>
/// I colori dei grafici: le tinte del tema Duck in gradini fatti per riempire (barre, fette),
/// in chiaro e in scuro. L'ordine e i gradini sono passati dal validatore della guida ai grafici
/// (banda di luminosita', saturazione minima, differenza per i daltonici sulle fette vicine,
/// anche l'ultima con la prima, e contrasto 3:1 col foglio) in tutti e due i modi:
///   chiaro su #FFFFFF: daltonici dE &gt;= 14,7, vista normale &gt;= 20,2
///   scuro su #1C1C1F:  daltonici dE &gt;= 14,1, vista normale &gt;= 19,1
/// Un grafico a una serie usa un colore solo (quello scelto); le fette le prendono in ordine,
/// mai in giro: oltre la sesta si raccoglie tutto in "Altro", grigio.
/// </summary>
public static class ChartPalette
{
    /// <summary>Le tinte, nell'ordine delle fette.</summary>
    public static readonly string[] Hues = ["Blue", "Orange", "Pink", "Yellow", "Purple", "Green"];

    /// <summary>I nomi delle tinte nel testo del grafico ("colore: viola"): sempre questi, qualunque lingua.</summary>
    private static readonly string[] Words = ["blu", "arancio", "rosa", "giallo", "viola", "verde"];

    /// <summary>I nomi delle tinte nel wizard, nella lingua dell'interfaccia.</summary>
    public static string[] Names => [L.T("Blu"), L.T("Arancio"), L.T("Rosa"), L.T("Giallo"), L.T("Viola"), L.T("Verde")];

    public static readonly string[] Light = ["#2E6BE6", "#DE7900", "#D6337A", "#C28B02", "#6D5FD6", "#1F9D45"];

    public static readonly string[] Dark = ["#5B8DEF", "#D88003", "#E9609E", "#C09000", "#9385F0", "#44B262"];

    /// <summary>"Altro": quello che resta oltre la quinta fetta, quando sono piu' di sei.</summary>
    public const string OtherLight = "#8D949C";

    public const string OtherDark = "#7B8188";

    /// <summary>Quante fette al massimo: oltre, le piu' piccole vanno in "Altro".</summary>
    public const int MostSlices = 6;

    /// <summary>La tinta di un nome (italiano o del tema, maiuscole o no); null se non c'e'.</summary>
    public static string? HueOf(string? name)
    {
        string wanted = (name ?? string.Empty).Trim();

        for (int i = 0; i < Hues.Length; i++)
        {
            if (Hues[i].Equals(wanted, StringComparison.OrdinalIgnoreCase) || Words[i].Equals(wanted, StringComparison.OrdinalIgnoreCase))
            {
                return Hues[i];
            }
        }

        return null;
    }

    /// <summary>La parola di una tinta nel testo del grafico.</summary>
    public static string WordOf(string hue) => Words[Math.Max(0, Array.IndexOf(Hues, hue))];

    public static string NameOf(string hue) => Names[Math.Max(0, Array.IndexOf(Hues, hue))];

    /// <summary>La chiave di una serie nei segni del grafico: "s1" ... "s6", "other" per Altro.</summary>
    public static string KeyOf(string hue) => $"s{Math.Max(0, Array.IndexOf(Hues, hue)) + 1}";

    /// <summary>Il colore di una chiave di serie ("s1".."s6", "other") nel modo dato; null se non e' una serie.</summary>
    public static string? Hex(string key, bool dark)
    {
        if (key == "other")
        {
            return dark ? OtherDark : OtherLight;
        }

        if (key.Length == 2 && key[0] == 's' && key[1] is >= '1' and <= '6')
        {
            int i = key[1] - '1';
            return dark ? Dark[i] : Light[i];
        }

        return null;
    }
}
