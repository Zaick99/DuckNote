using System.Globalization;
using System.Text;

namespace DuckNote.Notes.Search;

/// <summary>I gruppi della palette, nell'ordine in cui si mostrano.</summary>
public enum PaletteKind
{
    Command,
    Sheet,
    Device,
    Map,
    Item,
    Host
}

/// <summary>
/// Una voce che la palette sa trovare: il titolo (il nome del foglio, dell'apparato...), il
/// dettaglio (dove sta, che cos'e'), il testo in cui si cerca anche dentro (il corpo del foglio,
/// gli appunti della voce) e dove porta: <see cref="Target"/> (un id) ed <see cref="Extra"/> (la
/// mappa dell'apparato, il giorno della voce).
/// </summary>
public sealed record PaletteEntry(PaletteKind Kind, string Title, string Detail, string Body, string Target, string Extra = "");

/// <summary>
/// Una voce trovata: con il pezzo di testo attorno alla parola, se l'ha trovata nel corpo.
/// <see cref="Near"/>: niente era uguale a quello che si e' scritto, questa ci somiglia.
/// </summary>
public sealed record PaletteHit(PaletteEntry Entry, string Snippet, int Score, bool Near = false);

/// <summary>
/// La palette dei comandi (Ctrl/⌘+P): un indice in memoria di fogli, apparati, mappe, voci del
/// calendario, host e comandi, fatto quando la palette si apre e buttato quando si chiude o la
/// nota si blocca. Niente su disco. Si cerca come nella barra laterale (<see cref="WordSearch"/>).
/// </summary>
public sealed class PaletteIndex
{
    private readonly List<(PaletteEntry Entry, string Title, string Detail, string Body)> _entries = [];

    public int Count => _entries.Count;

    public static string GroupName(PaletteKind kind) => kind switch
    {
        PaletteKind.Command => L.T("Comandi"),
        PaletteKind.Sheet => L.T("Pagine"),
        PaletteKind.Device => L.T("Apparati"),
        PaletteKind.Map => L.T("Mappe"),
        PaletteKind.Item => L.T("Calendario"),
        _ => L.In("gruppo", "Host")
    };

    public void Add(PaletteEntry entry) =>
        _entries.Add((entry, Fold(entry.Title), Fold(entry.Detail), Fold(entry.Body)));

    public void Clear() => _entries.Clear();

    /// <summary>
    /// Le voci con tutte le parole (nel titolo, nel dettaglio o nel corpo), per gruppo, le
    /// migliori prima: il titolo che comincia con la parola, poi il titolo che la contiene, poi il
    /// dettaglio, poi il corpo. Senza parole: solo i comandi. Se non c'e' niente, quello che somiglia.
    /// </summary>
    public IReadOnlyList<PaletteHit> Find(string query, int perGroup = 6)
    {
        string[] words = WordSearch.Words(query);
        List<PaletteHit> found = Find(words, perGroup, near: false);
        return found.Count > 0 || words.Length == 0 ? found : Find(words, perGroup, near: true);
    }

    private List<PaletteHit> Find(string[] words, int perGroup, bool near)
    {
        List<PaletteHit> hits = [];

        foreach ((PaletteEntry entry, string title, string detail, string body) in _entries)
        {
            if (words.Length == 0)
            {
                if (entry.Kind == PaletteKind.Command)
                {
                    hits.Add(new PaletteHit(entry, string.Empty, 0));
                }

                continue;
            }

            int score = 0;
            bool all = true;
            (int At, int Length) inBody = (-1, 0);

            foreach (string word in words)
            {
                if (WordSearch.Place(title, word, near) is { At: 0 })
                {
                    score += 100;
                }
                else if (WordSearch.Place(title, word, near).At > 0)
                {
                    score += 70;
                }
                else if (WordSearch.Place(detail, word, near).At >= 0)
                {
                    score += 40;
                }
                else if (WordSearch.Place(body, word, near) is { At: >= 0 } spot)
                {
                    score += 15;
                    inBody = inBody.At < 0 ? spot : inBody;
                }
                else
                {
                    all = false;
                    break;
                }
            }

            if (all)
            {
                hits.Add(new PaletteHit(entry, inBody.At >= 0 ? Snippet(entry.Body, inBody.At, inBody.Length) : string.Empty, score, near));
            }
        }

        return [.. hits
            .GroupBy(hit => hit.Entry.Kind)
            .OrderBy(group => group.Key)
            .SelectMany(group => group
                .OrderByDescending(hit => hit.Score)
                .ThenBy(hit => hit.Entry.Title, StringComparer.CurrentCultureIgnoreCase)
                .Take(perGroup))];
    }

    /// <summary>Il pezzo di testo attorno a una parola trovata, su una riga sola, con i puntini.</summary>
    public static string Snippet(string body, int at, int length)
    {
        const int Before = 28;
        const int After = 60;
        int from = Math.Max(0, at - Before);
        int to = Math.Min(body.Length, at + Math.Max(length, 1) + After);

        // non si taglia una parola a meta' se c'e' uno spazio vicino
        if (from > 0 && body.IndexOf(' ', from, Math.Min(12, at - from)) is var space and >= 0)
        {
            from = space + 1;
        }

        string piece = string.Join(' ', body[from..to].Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return (from > 0 ? "…" : string.Empty) + piece + (to < body.Length ? "…" : string.Empty);
    }

    /// <summary>
    /// Minuscole e senza accenti, un carattere per carattere (la stessa lunghezza: le posizioni
    /// trovate valgono anche nel testo vero).
    /// </summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        StringBuilder folded = new(text.Length);

        foreach (char letter in text)
        {
            char lower = char.ToLower(letter, CultureInfo.InvariantCulture);
            int at = lower < 128 ? -1 : Accented.IndexOf(lower, StringComparison.Ordinal);
            folded.Append(at >= 0 ? Plain[at] : lower);
        }

        return folded.ToString();
    }

    // le lettere accentate delle lingue latine e la loro lettera semplice (una tabella, non la
    // normalizzazione Unicode: con la globalizzazione invariante quella non toglie gli accenti)
    private const string Accented = "àáâãäåāèéêëēìíîïīòóôõöøōùúûüūçñýÿš";
    private const string Plain = "aaaaaaaeeeeeiiiiiooooooouuuuucnyys";
}
