namespace DuckNote.Notes.Notebook;

/// <summary>
/// I collegamenti interni della nota, per id e non per titolo o percorso: a un foglio
/// (ducknote://foglio/id) e a un'attivita' del calendario nata da una riga
/// (ducknote://attivita/id). Un foglio rinominato o spostato in un altro libro resta lo stesso
/// collegamento; uno che non c'e' piu' e' un riferimento interrotto, e lo si dice.
/// </summary>
public static class SheetLinks
{
    public const string SheetPrefix = "ducknote://foglio/";

    public const string TaskPrefix = "ducknote://attivita/";

    public static string ToSheet(string id) => SheetPrefix + id;

    public static string ToTask(string id) => TaskPrefix + id;

    /// <summary>L'id del foglio di un collegamento interno, o null.</summary>
    public static string? SheetOf(string? href) => Tail(href, SheetPrefix);

    /// <summary>L'id dell'attivita' di un collegamento interno, o null.</summary>
    public static string? TaskOf(string? href) => Tail(href, TaskPrefix);

    private static string? Tail(string? href, string prefix)
    {
        if (href is null || !href.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        string id = href[prefix.Length..].TrimEnd('/');
        return id.Length is > 0 and <= 32 && id.All(char.IsAsciiLetterOrDigit) ? id : null;
    }

    /// <summary>
    /// Chi cita chi: per ogni foglio, i fogli (diversi da lui) che hanno un collegamento a lui,
    /// nell'ordine della nota e una volta sola.
    /// </summary>
    public static Dictionary<string, List<string>> CitedBy(IEnumerable<(string Id, IEnumerable<string> Links)> sheets)
    {
        Dictionary<string, List<string>> cited = new(StringComparer.Ordinal);

        foreach ((string id, IEnumerable<string> links) in sheets)
        {
            foreach (string target in links.Select(SheetOf).OfType<string>().Distinct(StringComparer.Ordinal))
            {
                if (target == id)
                {
                    continue;
                }

                if (!cited.TryGetValue(target, out List<string>? from))
                {
                    cited[target] = from = [];
                }

                from.Add(id);
            }
        }

        return cited;
    }

    /// <summary>I collegamenti interni di un foglio che non portano piu' da nessuna parte (fogli o attivita' che non ci sono).</summary>
    public static IReadOnlyList<string> Broken(IEnumerable<string> links, Func<string, bool> sheetExists, Func<string, bool> taskExists)
    {
        List<string> broken = [];

        foreach (string link in links.Distinct(StringComparer.Ordinal))
        {
            if ((SheetOf(link) is { } sheet && !sheetExists(sheet)) || (TaskOf(link) is { } task && !taskExists(task)))
            {
                broken.Add(link);
            }
        }

        return broken;
    }
}
