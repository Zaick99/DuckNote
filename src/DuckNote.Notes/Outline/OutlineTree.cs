using System.Text.RegularExpressions;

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

    /// <summary>Per ogni livello sopra questo: la linea verticale prosegue sotto?</summary>
    public IReadOnlyList<bool> Continues { get; init; } = [];
}

/// <summary>
/// La struttura delle pagine (e, se ci sono, dei libri: sotto ogni libro le sue pagine). Sotto ogni pagina i suoi titoli di primo grado, sotto ognuno
/// quelli di secondo grado che lo seguono. Un secondo grado senza un primo davanti sta sotto
/// la pagina: nessun titolo sparisce per come e' scritta la nota. Il terzo grado e' dettaglio
/// e resta fuori. Il filtro cerca nei nomi, nei titoli e nel testo; una pagina trovata solo nel
/// testo dice quante volte.
/// </summary>
public static class OutlineTree
{
    private sealed class Node
    {
        public required OutlineRow Row;
        public List<Node> Children { get; } = [];
    }

    public static IReadOnlyList<OutlineRow> Build(
        IEnumerable<OutlinePage> pages, string? currentPageId, string? filter, IReadOnlyDictionary<string, bool> open)
    {
        string wanted = (filter ?? string.Empty).Trim();
        List<Node> roots = [];

        foreach (OutlinePage page in pages)
        {
            if (Branch(page, currentPageId, wanted, open) is { } root)
            {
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
        string wanted = (filter ?? string.Empty).Trim();
        List<Node> roots = [];

        foreach (OutlineVolume volume in volumes)
        {
            bool named = wanted.Length > 0 && Matches(wanted, volume.Title);
            string inner = named ? string.Empty : wanted;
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
                    IsOpen = !open.TryGetValue(key, out bool unfolded) || unfolded
                }
            };

            foreach (OutlinePage page in volume.Pages)
            {
                if (Branch(page, currentPageId, inner, open) is { } branch)
                {
                    Tag(branch, volume.Id);
                    root.Children.Add(branch);
                }
            }

            if (wanted.Length == 0 || named || root.Children.Count > 0)
            {
                roots.Add(root);
            }
        }

        List<OutlineRow> rows = [];
        Flatten(roots, rows, []);

        return rows;
    }

    public static bool Matches(string filter, string text) =>
        filter.Length == 0 || text.Contains(filter, StringComparison.OrdinalIgnoreCase);

    public static int Count(string text, string word) =>
        word.Length == 0 ? 0 : Regex.Matches(text, Regex.Escape(word), RegexOptions.IgnoreCase).Count;

    private static Node? Branch(OutlinePage page, string? current, string filter, IReadOnlyDictionary<string, bool> open)
    {
        string key = $"p:{page.Id}";
        bool named = Matches(filter, page.Title);
        string inner = named ? string.Empty : filter;

        Node root = Make(key, page.Id, true, page.Title, 0, -1, open, page.Id == current);
        Node? head = null;

        foreach (Heading heading in page.Headings.Where(h => h.Level is 1 or 2))
        {
            if (!Matches(inner, heading.Text))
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

        if (filter.Length == 0 || named || root.Children.Count > 0)
        {
            return root;
        }

        int hits = Count(page.Body, filter);

        return hits == 0 ? null : new Node { Row = root.Row with { Hits = hits } };
    }

    private static void Tag(Node node, string volumeId)
    {
        node.Row = node.Row with { VolumeId = volumeId };

        foreach (Node child in node.Children)
        {
            Tag(child, volumeId);
        }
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
