namespace DuckNote.Notes.Outline;

/// <summary>
/// Preferiti e recenti della barra laterale: id di fogli (non titoli: un foglio rinominato o
/// spostato resta lui), i preferiti nell'ordine in cui si fissano, i recenti dal piu' nuovo.
/// </summary>
public static class SheetShelf
{
    public const int MostFavorites = 12;

    public const int MostRecent = 8;

    /// <summary>Il foglio aperto va in testa ai recenti. Torna true se l'elenco e' cambiato.</summary>
    public static bool Visit(List<string> recent, string id)
    {
        if (id.Length == 0 || (recent.Count > 0 && recent[0] == id))
        {
            return false;
        }

        recent.Remove(id);
        recent.Insert(0, id);

        if (recent.Count > MostRecent)
        {
            recent.RemoveRange(MostRecent, recent.Count - MostRecent);
        }

        return true;
    }

    /// <summary>
    /// Il foglio con cui si riparte (riaprendo l'app, o la nota dopo il blocco): l'ultimo che si
    /// guardava fra quelli che ci sono ancora. Vuoto se non se ne ricorda nessuno.
    /// </summary>
    public static string Last(IEnumerable<string> recent, Func<string, bool> exists) => recent.FirstOrDefault(exists) ?? string.Empty;

    /// <summary>Fissa o toglie un preferito. Torna true se adesso e' fra i preferiti.</summary>
    public static bool Toggle(List<string> favorites, string id)
    {
        if (favorites.Remove(id))
        {
            return false;
        }

        if (favorites.Count >= MostFavorites)
        {
            favorites.RemoveAt(0);
        }

        favorites.Add(id);
        return true;
    }

    /// <summary>
    /// Cosa mostrare: i preferiti che ci sono ancora, poi i recenti che non sono preferiti ne' il
    /// foglio aperto, al piu' <paramref name="recentShown"/>.
    /// </summary>
    public static (IReadOnlyList<string> Favorites, IReadOnlyList<string> Recent) Shown(
        IEnumerable<string> favorites, IEnumerable<string> recent, Func<string, bool> exists, string? current, int recentShown = 4)
    {
        List<string> pinned = [.. favorites.Where(exists).Distinct(StringComparer.Ordinal)];
        List<string> last = [.. recent.Where(id => exists(id) && id != current && !pinned.Contains(id)).Distinct(StringComparer.Ordinal).Take(recentShown)];
        return (pinned, last);
    }
}
