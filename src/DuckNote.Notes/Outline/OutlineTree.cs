using DuckNote.Notes.Search;

namespace DuckNote.Notes.Outline;

/// <summary>Un titolo del testo: cosa dice, di che grado (1 o 2), in che posizione nella pagina.</summary>
public sealed record Heading(string Text, int Level, int Index);

/// <summary>Quel che serve sapere di una pagina per metterla nella struttura.</summary>
public sealed record OutlinePage(string Id, string Title, IReadOnlyList<Heading> Headings, string Body);

/// <summary>Un libro, con le sue pagine nell'ordine della nota.</summary>
public sealed record OutlineVolume(string Id, string Title, IReadOnlyList<OutlinePage> Pages);

/// <summary>Una riga della struttura, gia' messa in fila per essere mostrata.</summary>
public sealed record OutlineRow
{
    public required string Key { get; init; }

    /// <summary>La pagina della riga (vuoto per la riga di un libro).</summary>
    public required string PageId { get; init; }

    public required bool IsPage { get; init; }

    /// <summary>La riga di un libro: sotto ha le sue pagine.</summary>
    public bool IsVolume { get; init; }

    /// <summary>Il libro in cui sta la riga (vuoto se la struttura e' fatta senza libri).</summary>
    public string VolumeId { get; init; } = string.Empty;
    public required string Title { get; init; }
    public required int Depth { get; init; }

    /// <summary>0 per il libro e la pagina, 1 o 2 per i titoli.</summary>
    public int Level { get; init; }

    /// <summary>Indice del titolo nella pagina (-1 per la pagina stessa).</summary>
    public int HeadingIndex { get; init; } = -1;

    public bool HasChildren { get; init; }
    public bool IsOpen { get; init; }
    public bool IsCurrent { get; init; }
    public bool IsLast { get; init; }

    /// <summary>Quante volte il filtro compare nel testo della pagina (0 = non mostrarlo).</summary>
    public int Hits { get; init; }

    /// <summary>Niente era uguale a quello che si e' cercato: questa riga ci somiglia.</summary>
    public bool Near { get; init; }

    /// <summary>
    /// Sotto il nome di una pagina, come nelle Note: la prima riga del testo che non e' il titolo,
    /// o con la ricerca la riga in cui si e' trovata la parola. Vuota se la pagina non ha testo.
    /// </summary>
    public string Preview { get; init; } = string.Empty;

    /// <summary>Quante pagine ha il libro (tutte, anche quelle che il filtro nasconde).</summary>
    public int Pages { get; init; }

    /// <summary>Per ogni livello sopra questo: la linea verticale prosegue sotto?</summary>
    public IReadOnlyList<bool> Continues { get; init; } = [];

    /// <summary>
    /// Il colore della tessera, fra i <see cref="OutlineTree.Palette"/> della barra laterale: ogni
    /// libro il suo, e le pagine (con i loro titoli) quello del loro libro.
    /// </summary>
    public int Colour { get; init; }
}

/// <summary>
/// La struttura delle pagine (e, se ci sono, dei libri: sotto ogni libro le sue pagine). Sotto ogni pagina i suoi titoli di primo grado, sotto ognuno
/// quelli di secondo grado che lo seguono. Un secondo grado senza un primo davanti sta sotto
/// la pagina: nessun titolo sparisce per come e' scritta la nota. Il terzo grado e' dettaglio
/// e resta fuori. Il filtro cerca nei nomi, nei titoli e nel testo, come la palette
/// (<see cref="WordSearch"/>): tutte le parole, in qualsiasi ordine, anche una nel nome e una nel
/// testo; se non c'e' niente di uguale, quello che somiglia. Una pagina trovata nel testo dice
/// quante volte.
/// </summary>
public static class OutlineTree
{
    /// <summary>Quanti colori hanno le tessere: arancio, blu, verde, rosa, viola, verde acqua, rosso, indaco, giallo.</summary>
    public const int Palette = 9;

    private sealed class Node
    {
        public required OutlineRow Row;
        public List<Node> Children { get; } = [];
    }

    public static IReadOnlyList<OutlineRow> Build(
        IEnumerable<OutlinePage> pages, string? currentPageId, string? filter, IReadOnlyDictionary<string, bool> open)
    {
        OutlinePage[] all = [.. pages];
        string[] words = WordSearch.Words(filter);
        IReadOnlyList<OutlineRow> found = Pages(all, currentPageId, new Wanted(words, false), open);
        return found.Count > 0 || words.Length == 0 ? found : Pages(all, currentPageId, new Wanted(words, true), open);
    }

    /// <summary>Le parole cercate, uguali o anche solo somiglianti.</summary>
    private sealed record Wanted(string[] Words, bool Near)
    {
        public static readonly Wanted Everything = new([], false);

        public bool IsEmpty => Words.Length == 0;

        public bool In(params ReadOnlySpan<string> folded) => IsEmpty || WordSearch.All(Words, Near, folded);
    }

    private static List<OutlineRow> Pages(OutlinePage[] pages, string? currentPageId, Wanted wanted, IReadOnlyDictionary<string, bool> open)
    {
        List<Node> roots = [];

        foreach (OutlinePage page in pages)
        {
            if (Branch(page, currentPageId, wanted, string.Empty, open) is { } root)
            {
                Tag(root, string.Empty, Stable(page.Id) % Palette);
                roots.Add(root);
            }
        }

        List<OutlineRow> rows = [];
        Flatten(roots, rows, []);

        return rows;
    }

    /// <summary>
    /// La struttura per libri: ogni libro e' una riga, aperta finche' non la si chiude, con sotto
    /// le sue pagine e i loro titoli. Col filtro restano i libri con qualcosa di trovato; un libro
    /// trovato per nome mostra tutte le sue pagine.
    /// </summary>
    public static IReadOnlyList<OutlineRow> Build(
        IEnumerable<OutlineVolume> volumes, string? currentPageId, string? filter, IReadOnlyDictionary<string, bool> open)
    {
        OutlineVolume[] shelf = [.. volumes];
        string[] words = WordSearch.Words(filter);
        IReadOnlyList<OutlineRow> found = Books(shelf, currentPageId, new Wanted(words, false), open);
        return found.Count > 0 || words.Length == 0 ? found : Books(shelf, currentPageId, new Wanted(words, true), open);
    }

    private static List<OutlineRow> Books(OutlineVolume[] shelf, string? currentPageId, Wanted wanted, IReadOnlyDictionary<string, bool> open)
    {
        List<Node> roots = [];
        IReadOnlyDictionary<string, int> colours = Colours(shelf.Select(volume => volume.Id));

        foreach (OutlineVolume volume in shelf)
        {
            string title = PaletteIndex.Fold(volume.Title);
            bool named = !wanted.IsEmpty && wanted.In(title);
            Wanted inner = named ? Wanted.Everything : wanted;
            string key = $"v:{volume.Id}";

            Node root = new()
            {
                Row = new OutlineRow
                {
                    Key = key,
                    PageId = string.Empty,
                    IsPage = false,
                    IsVolume = true,
                    VolumeId = volume.Id,
                    Title = volume.Title.Length > 0 ? volume.Title : Library.LibraryNames.UntitledVolume,
                    Depth = 0,
                    IsOpen = !open.TryGetValue(key, out bool unfolded) || unfolded,
                    Colour = colours[volume.Id],
                    Pages = volume.Pages.Count,
                    Near = wanted.Near
                }
            };

            foreach (OutlinePage page in volume.Pages)
            {
                if (Branch(page, currentPageId, inner, title, open) is { } branch)
                {
                    Tag(branch, volume.Id, colours[volume.Id]);
                    root.Children.Add(branch);
                }
            }

            if (wanted.IsEmpty || named || root.Children.Count > 0)
            {
                roots.Add(root);
            }
        }

        List<OutlineRow> rows = [];
        Flatten(roots, rows, []);

        return rows;
    }

    /// <summary>Al massimo tante chiavi chiuse da ricordare: un settings.json scritto a mano non cresce senza fine.</summary>
    public const int MostClosed = 2000;

    /// <summary>
    /// I rami chiusi da ricordare al prossimo avvio: solo le chiavi di libri e pagine che ci sono
    /// ancora, in ordine, cosi' un confronto basta per sapere se c'e' da salvare. Le chiavi hanno
    /// solo gli identificativi (casuali), mai un titolo: stanno bene anche nelle impostazioni in chiaro.
    /// </summary>
    public static List<string> Closed(IReadOnlyDictionary<string, bool> open, IEnumerable<OutlineVolume> volumes)
    {
        HashSet<string> books = new(StringComparer.Ordinal);
        HashSet<string> pages = new(StringComparer.Ordinal);

        foreach (OutlineVolume volume in volumes)
        {
            books.Add(volume.Id);

            foreach (OutlinePage page in volume.Pages)
            {
                pages.Add(page.Id);
            }
        }

        List<string> closed = [];

        foreach ((string key, bool isOpen) in open)
        {
            if (!isOpen && Exists(key, books, pages))
            {
                closed.Add(key);
            }
        }

        closed.Sort(StringComparer.Ordinal);
        return closed.Count > MostClosed ? closed[..MostClosed] : closed;
    }

    /// <summary>Riporta i rami chiusi salvati: tutto il resto torna aperto, com'e' di partenza.</summary>
    public static void Restore(IEnumerable<string>? closed, IDictionary<string, bool> open)
    {
        open.Clear();

        foreach (string key in (closed ?? []).Take(MostClosed))
        {
            if (key is { Length: > 2 and <= 80 })
            {
                open[key] = false;
            }
        }
    }

    /// <summary>Le sezioni in cima alla barra laterale: anche queste si ricordano chiuse.</summary>
    public const string FavoritesKey = "q:favorites";

    public const string RecentKey = "q:recent";

    /// <summary>
    /// La riga da mostrare sotto il titolo di una pagina: la prima del testo che dice qualcosa e
    /// non ripete il titolo ne' un titolo del testo (hanno gia' la loro riga) o, cercando, la prima che contiene la parola (tagliata attorno a lei).
    /// </summary>
    public static string Preview(string title, string body, string wanted = "", IReadOnlyList<Heading>? headings = null)
    {
        if (WordSearch.Words(wanted) is { Length: > 0 } words)
        {
            return Preview(title, body, new Wanted(words, false));
        }

        foreach (ReadOnlySpan<char> raw in body.AsSpan().EnumerateLines())
        {
            ReadOnlySpan<char> line = raw.Trim();

            if (line.IsEmpty || !Says(line))
            {
                continue;
            }

            if (!line.Equals(title.AsSpan().Trim(), StringComparison.OrdinalIgnoreCase) && !IsHeading(line, headings))
            {
                return Tidy(line);
            }
        }

        return string.Empty;
    }

    /// <summary>La riga che ha piu' parole fra quelle cercate, tagliata attorno alla prima.</summary>
    private static string Preview(string title, string body, Wanted wanted)
    {
        string best = string.Empty;
        int most = 0;

        foreach (ReadOnlySpan<char> raw in body.AsSpan().EnumerateLines())
        {
            ReadOnlySpan<char> line = raw.Trim();

            if (line.IsEmpty)
            {
                continue;
            }

            string folded = PaletteIndex.Fold(line.ToString());
            int[] spots = [.. wanted.Words.Select(word => WordSearch.Place(folded, word, wanted.Near).At).Where(at => at >= 0)];

            if (spots.Length <= most)
            {
                continue;
            }

            // la parola resta in vista anche in fondo a una riga lunga
            int at = spots.Min();
            most = spots.Length;
            best = at > 18 ? "…" + Tidy(line[(at - 12)..]) : Tidy(line);

            if (most == wanted.Words.Length)
            {
                break;
            }
        }

        return best;
    }

    private static bool IsHeading(ReadOnlySpan<char> line, IReadOnlyList<Heading>? headings)
    {
        foreach (Heading heading in headings ?? [])
        {
            if (line.Equals(heading.Text.AsSpan().Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Almeno una lettera o una cifra: righe di trattini e segnaposto di riquadri non contano.</summary>
    private static bool Says(ReadOnlySpan<char> line)
    {
        foreach (char ch in line)
        {
            if (char.IsLetterOrDigit(ch))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Spazi e tabulazioni ripetuti diventano uno; oltre 120 caratteri la barra laterale non ne mostra.</summary>
    private static string Tidy(ReadOnlySpan<char> line)
    {
        System.Text.StringBuilder text = new(Math.Min(line.Length, 120));

        foreach (char ch in line)
        {
            if (text.Length == 120)
            {
                break;
            }

            if (!char.IsWhiteSpace(ch))
            {
                text.Append(ch);
            }
            else if (text.Length > 0 && text[^1] != ' ')
            {
                text.Append(' ');
            }
        }

        return text.ToString().TrimEnd();
    }

    private static bool Exists(string key, HashSet<string> books, HashSet<string> pages)
    {
        if (key is FavoritesKey or RecentKey)
        {
            return true;
        }

        if (key.StartsWith("v:", StringComparison.Ordinal))
        {
            return books.Contains(key[2..]);
        }

        if (key.StartsWith("p:", StringComparison.Ordinal))
        {
            return pages.Contains(key[2..]);
        }

        // h:{pagina}:{indice}
        if (key.StartsWith("h:", StringComparison.Ordinal) && key.IndexOf(':', 2) is > 2 and int colon)
        {
            return pages.Contains(key[2..colon]);
        }

        return false;
    }

    private static Node? Branch(OutlinePage page, string? current, Wanted wanted, string book, IReadOnlyDictionary<string, bool> open)
    {
        string key = $"p:{page.Id}";
        string title = PaletteIndex.Fold(page.Title);
        bool named = wanted.In(title);
        Wanted inner = named ? Wanted.Everything : wanted;

        Node root = Make(key, page.Id, true, page.Title, 0, -1, open, page.Id == current);
        root.Row = root.Row with { Preview = Preview(page.Title, page.Body, string.Empty, page.Headings) };
        Node? head = null;

        foreach (Heading heading in page.Headings.Where(h => h.Level is 1 or 2))
        {
            if (!inner.In(inner.IsEmpty ? string.Empty : PaletteIndex.Fold(heading.Text)))
            {
                continue;
            }

            Node node = Make($"h:{page.Id}:{heading.Index}", page.Id, false, heading.Text, 0, heading.Index, open, false);
            node.Row = node.Row with { Level = heading.Level };

            if (heading.Level == 1)
            {
                root.Children.Add(node);
                head = node;
            }
            else
            {
                (head ?? root).Children.Add(node);
            }
        }

        if (wanted.IsEmpty || named || root.Children.Count > 0)
        {
            return root;
        }

        // le parole possono stare una nel nome del libro, una nel titolo e una nel testo
        string body = PaletteIndex.Fold(page.Body);

        if (!wanted.In(title, body, book))
        {
            return null;
        }

        string line = Preview(page.Title, page.Body, wanted);
        return new Node
        {
            Row = root.Row with { Hits = WordSearch.Count(body, wanted.Words), Near = wanted.Near, Preview = line.Length > 0 ? line : root.Row.Preview }
        };
    }

    private static void Tag(Node node, string volumeId, int colour)
    {
        node.Row = node.Row with { VolumeId = volumeId, Colour = colour };

        foreach (Node child in node.Children)
        {
            Tag(child, volumeId, colour);
        }
    }

    /// <summary>
    /// I colori dei libri, nell'ordine dello scaffale: ognuno prende quello che gli viene dal suo
    /// identificativo (sempre lo stesso, anche dopo un riavvio), e se e' gia' di un libro prima
    /// di lui il primo libero dopo. Finche' i libri sono al massimo <see cref="Palette"/> non ce
    /// ne sono due uguali; oltre, i colori ricominciano.
    /// </summary>
    public static IReadOnlyDictionary<string, int> Colours(IEnumerable<string> volumeIds)
    {
        Dictionary<string, int> colours = new(StringComparer.Ordinal);
        HashSet<int> taken = [];

        foreach (string id in volumeIds)
        {
            if (colours.ContainsKey(id))
            {
                continue;
            }

            if (taken.Count == Palette)
            {
                taken.Clear();
            }

            int colour = Stable(id) % Palette;

            while (!taken.Add(colour))
            {
                colour = (colour + 1) % Palette;
            }

            colours[id] = colour;
        }

        return colours;
    }

    /// <summary>Un numero dal testo, uguale a ogni avvio (FNV-1a), per scegliere un colore.</summary>
    public static int Stable(string text)
    {
        uint hash = 2166136261;

        foreach (char ch in text)
        {
            hash = (hash ^ ch) * 16777619;
        }

        return (int)(hash % int.MaxValue);
    }

    private static Node Make(string key, string pageId, bool isPage, string title, int depth, int index,
        IReadOnlyDictionary<string, bool> open, bool current) => new()
    {
        Row = new OutlineRow
        {
            Key = key,
            PageId = pageId,
            IsPage = isPage,
            Title = title.Length > 0 ? title : Notebook.PageIds.Untitled,
            Depth = depth,
            HeadingIndex = index,
            IsOpen = !open.TryGetValue(key, out bool wanted) || wanted,
            IsCurrent = current
        }
    };

    private static void Flatten(List<Node> nodes, List<OutlineRow> into, List<bool> lasts)
    {
        for (int i = 0; i < nodes.Count; i++)
        {
            Node node = nodes[i];
            bool last = i == nodes.Count - 1;
            bool unfolds = node.Row.IsOpen && node.Children.Count > 0;

            into.Add(node.Row with
            {
                Depth = lasts.Count,
                IsLast = last,
                HasChildren = node.Children.Count > 0,
                Continues = [.. lasts.Select(l => !l)]
            });

            if (!unfolds)
            {
                continue;
            }

            lasts.Add(last);
            Flatten(node.Children, into, lasts);
            lasts.RemoveAt(lasts.Count - 1);
        }
    }
}
