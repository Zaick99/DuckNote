using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DuckNote.Notes.Notebook;

/// <summary>Un foglio nel cestino: il suo testo (XAML) e i riquadri che mostrava.</summary>
public sealed record TrashedPage(string Id, string Name, byte[] Xaml, IReadOnlyDictionary<string, byte[]> Insets);

/// <summary>
/// Una voce del cestino: un foglio tolto, o un libro tolto con i suoi fogli. Si ricorda il libro
/// da cui veniva (per rimetterci il foglio, se c'e' ancora) e quando e' stato tolto.
/// </summary>
public sealed record TrashedItem(string Id, string Kind, string Name, string BookId, string BookName, DateTime Deleted, IReadOnlyList<TrashedPage> Pages)
{
    public const string PageKind = "page";
    public const string BookKind = "book";
}

/// <summary>
/// Il cestino della nota: i fogli e i libri tolti, per 30 giorni (e fino a un peso), da
/// riprendere come copia senza toccare il resto. Sta dentro la nota (cestino.json), quindi nella
/// cassaforte quando la nota e' cifrata, e nella copia intera. Si riempie da se': a ogni
/// salvataggio i fogli che c'erano e non ci sono piu' ci entrano, con i loro riquadri, da
/// qualunque parte siano stati tolti.
/// </summary>
public sealed partial class NoteTrash
{
    public static readonly TimeSpan Keep = TimeSpan.FromDays(30);

    /// <summary>Il peso massimo dei fogli e dei riquadri tenuti: oltre, se ne vanno i piu' vecchi.</summary>
    public const long MaxBytes = 48L * 1024 * 1024;

    public List<TrashedItem> Items { get; } = [];

    public bool IsEmpty => Items.Count == 0;

    public static NoteTrash Read(byte[]? json)
    {
        NoteTrash trash = new();

        if (json is not { Length: > 0 })
        {
            return trash;
        }

        try
        {
            if (JsonNode.Parse(json) is not JsonObject root || root["items"] is not JsonArray items)
            {
                return trash;
            }

            foreach (JsonObject item in items.OfType<JsonObject>())
            {
                List<TrashedPage> pages = [];

                foreach (JsonObject page in (item["pages"] as JsonArray ?? []).OfType<JsonObject>())
                {
                    Dictionary<string, byte[]> insets = new(StringComparer.Ordinal);

                    foreach ((string entry, JsonNode? data) in page["insets"] as JsonObject ?? [])
                    {
                        if (entry.StartsWith("riquadri/", StringComparison.Ordinal) && Bytes(data) is { } bytes)
                        {
                            insets[entry] = bytes;
                        }
                    }

                    if (Text(page["id"]) is { Length: > 0 } pageId && Bytes(page["xaml"]) is { } xaml)
                    {
                        pages.Add(new TrashedPage(pageId, Text(page["name"]) ?? string.Empty, xaml, insets));
                    }
                }

                if (Text(item["id"]) is { Length: > 0 } id && pages.Count > 0
                    && DateTime.TryParse(Text(item["deleted"]), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out DateTime deleted))
                {
                    string kind = Text(item["kind"]) == TrashedItem.BookKind ? TrashedItem.BookKind : TrashedItem.PageKind;
                    trash.Items.Add(new TrashedItem(id, kind, Text(item["name"]) ?? string.Empty, Text(item["book"]) ?? string.Empty,
                        Text(item["bookName"]) ?? string.Empty, deleted.ToUniversalTime(), pages));
                }
            }
        }
        catch (JsonException)
        {
            // un cestino rovinato e' un cestino vuoto: la nota si apre lo stesso
        }

        return trash;
    }

    /// <summary>Il cestino in JSON; null se e' vuoto (la nota non ne scrive).</summary>
    public byte[]? Write()
    {
        if (IsEmpty)
        {
            return null;
        }

        JsonArray items = [];

        foreach (TrashedItem item in Items)
        {
            JsonArray pages = [];

            foreach (TrashedPage page in item.Pages)
            {
                JsonObject insets = [];

                foreach ((string entry, byte[] bytes) in page.Insets)
                {
                    insets[entry] = Convert.ToBase64String(bytes);
                }

                pages.Add(new JsonObject { ["id"] = page.Id, ["name"] = page.Name, ["xaml"] = Convert.ToBase64String(page.Xaml), ["insets"] = insets });
            }

            items.Add(new JsonObject
            {
                ["id"] = item.Id,
                ["kind"] = item.Kind,
                ["name"] = item.Name,
                ["book"] = item.BookId,
                ["bookName"] = item.BookName,
                ["deleted"] = item.Deleted.ToUniversalTime().ToString("o", CultureInfo.InvariantCulture),
                ["pages"] = pages
            });
        }

        return Encoding.UTF8.GetBytes(new JsonObject { ["v"] = 1, ["items"] = items }.ToJsonString());
    }

    /// <summary>
    /// Quello che c'era in <paramref name="before"/> e in <paramref name="after"/> non c'e' piu'
    /// entra nel cestino: un libro tolto con tutti i suoi fogli e' una voce sola, ogni altro foglio
    /// una voce a se'. Torna quante voci sono entrate.
    /// </summary>
    public int Collect(NoteArchive? before, NoteArchive after, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(after);

        if (before is null)
        {
            return 0;
        }

        HashSet<string> kept = new(after.Pages.Select(page => page.Id), StringComparer.Ordinal);
        List<ArchivedPage> gone = [.. before.Pages.Where(page => !kept.Contains(page.Id))];

        if (gone.Count == 0)
        {
            return 0;
        }

        HashSet<string> books = new(after.Volumes.Select(volume => volume.Id), StringComparer.Ordinal);
        int added = 0;

        foreach (IGrouping<string, ArchivedPage> group in gone.GroupBy(page => page.VolumeId))
        {
            ArchivedVolume? volume = before.Volumes.FirstOrDefault(one => one.Id == group.Key);
            string bookName = volume?.Name ?? string.Empty;
            List<TrashedPage> pages = [.. group.Select(page => new TrashedPage(page.Id, page.Name, page.Xaml, InsetsOf(before, page.Xaml)))];

            // il libro intero e' sparito: una voce sola, che si riprende tutta insieme
            if (volume is not null && !books.Contains(volume.Id) && before.Pages.Where(page => page.VolumeId == volume.Id).All(page => !kept.Contains(page.Id)))
            {
                Items.Insert(0, new TrashedItem(PageIds.Fresh(), TrashedItem.BookKind, bookName, volume.Id, bookName, nowUtc, pages));
                added++;
                continue;
            }

            foreach (TrashedPage page in pages)
            {
                Items.Insert(0, new TrashedItem(PageIds.Fresh(), TrashedItem.PageKind, page.Name, group.Key, bookName, nowUtc, [page]));
                added++;
            }
        }

        Trim(nowUtc);
        return added;
    }

    /// <summary>Via quello che e' nel cestino da piu' di 30 giorni, e i piu' vecchi oltre il peso massimo.</summary>
    public void Trim(DateTime nowUtc)
    {
        Items.RemoveAll(item => nowUtc - item.Deleted > Keep);
        long total = 0;

        for (int i = 0; i < Items.Count; i++)
        {
            total += Items[i].Pages.Sum(page => page.Xaml.Length + page.Insets.Values.Sum(bytes => (long)bytes.Length));

            if (total > MaxBytes && i > 0)
            {
                Items.RemoveRange(i, Items.Count - i);
                break;
            }
        }
    }

    public TrashedItem? Find(string id) => Items.FirstOrDefault(item => item.Id == id);

    private static readonly string[] Months = ["gen", "feb", "mar", "apr", "mag", "giu", "lug", "ago", "set", "ott", "nov", "dic"];

    /// <summary>
    /// Una voce del cestino in una riga: «Rete» · Lavoro · 14 apr, oppure Libro «Casa» · 3 fogli · 14 apr
    /// (il giorno con l'ora, se e' oggi).
    /// </summary>
    public static string Label(TrashedItem item, DateTime nowLocal)
    {
        DateTime when = item.Deleted.ToLocalTime();
        string day = when.Date == nowLocal.Date
            ? "oggi alle " + when.ToString("HH:mm", CultureInfo.InvariantCulture)
            : $"{when.Day} {Months[when.Month - 1]}{(when.Year != nowLocal.Year ? " " + when.Year.ToString(CultureInfo.InvariantCulture) : string.Empty)}";
        string name = item.Name.Trim().Length > 0 ? item.Name.Trim() : "Senza titolo";

        if (item.Kind == TrashedItem.BookKind)
        {
            return $"Libro «{name}» · {(item.Pages.Count == 1 ? "1 foglio" : $"{item.Pages.Count} fogli")} · {day}";
        }

        return item.BookName.Trim().Length > 0 ? $"«{name}» · {item.BookName.Trim()} · {day}" : $"«{name}» · {day}";
    }

    /// <summary>Che cosa e' entrato nel cestino, per l'avviso: il foglio, o il libro con quanti fogli.</summary>
    public static string Arrived(TrashedItem item)
    {
        string name = item.Name.Trim().Length > 0 ? item.Name.Trim() : "Senza titolo";
        return item.Kind == TrashedItem.BookKind
            ? $"Libro «{name}» nel Cestino, con {(item.Pages.Count == 1 ? "il suo foglio" : $"i suoi {item.Pages.Count} fogli")}"
            : $"«{name}» è nel Cestino";
    }

    /// <summary>Via per sempre una voce.</summary>
    public bool Remove(string id) => Items.RemoveAll(item => item.Id == id) > 0;

    /// <summary>
    /// Rimette una voce nella nota, come copia: i fogli col loro id se e' ancora libero (cosi' i
    /// legami per id li ritrovano), i riquadri con id nuovi (cosi' non si scontrano con quello che
    /// c'e'), nel libro da cui veniva se c'e' ancora, altrimenti in un libro nuovo col suo nome.
    /// Torna gli id dei fogli rimessi (vuoto se la voce non c'e').
    /// </summary>
    public IReadOnlyList<string> Restore(string id, NoteArchive into)
    {
        ArgumentNullException.ThrowIfNull(into);

        if (Find(id) is not { } item)
        {
            return [];
        }

        string bookId = into.Volumes.Any(volume => volume.Id == item.BookId) ? item.BookId : string.Empty;

        if (bookId.Length == 0)
        {
            string name = item.BookName.Length > 0 ? item.BookName : "Recuperati";
            ArchivedVolume fresh = new(PageIds.Fresh(), into.Volumes.Any(volume => volume.Name == name) ? $"{name} (recuperato)" : name);
            into.Volumes.Add(fresh);
            bookId = fresh.Id;
        }

        List<string> restored = [];

        foreach (TrashedPage page in item.Pages)
        {
            string xaml = Encoding.UTF8.GetString(page.Xaml);

            foreach ((string entry, byte[] bytes) in page.Insets)
            {
                // ogni riquadro con un id nuovo, e il foglio che lo indica con lui
                string old = InsetId(entry);
                string renamed = PageIds.Fresh();
                into.Insets["riquadri/" + renamed + entry["riquadri/".Length..][old.Length..]] = bytes;
                xaml = xaml.Replace("ducknote://riquadro/" + old, "ducknote://riquadro/" + renamed, StringComparison.Ordinal);
            }

            // il foglio torna col suo id, se nessuno l'ha preso: i legami per id (la voce del
            // calendario di un intervento) lo ritrovano; se no uno nuovo
            string pageId = PageIds.IsValid(page.Id) && !into.Pages.Any(other => other.Id == page.Id) && !restored.Contains(page.Id)
                ? page.Id
                : PageIds.Fresh();
            into.Pages.Add(new ArchivedPage(pageId, page.Name, Encoding.UTF8.GetBytes(xaml), bookId));
            restored.Add(pageId);
        }

        Remove(id);
        return restored;
    }

    /// <summary>I riquadri che un foglio mostra, presi dall'archivio di prima.</summary>
    private static Dictionary<string, byte[]> InsetsOf(NoteArchive archive, byte[] xaml)
    {
        Dictionary<string, byte[]> found = new(StringComparer.Ordinal);
        string text = Encoding.UTF8.GetString(xaml);

        foreach (Match match in InsetLink().Matches(text))
        {
            string id = match.Groups[1].Value;

            foreach ((string entry, byte[] bytes) in archive.Insets)
            {
                if (InsetId(entry) == id)
                {
                    found[entry] = bytes;
                }
            }
        }

        return found;
    }

    /// <summary>L'id di un riquadro dal nome della sua voce ("riquadri/ab12.disegno" -> "ab12").</summary>
    private static string InsetId(string entry)
    {
        string name = entry.StartsWith("riquadri/", StringComparison.Ordinal) ? entry["riquadri/".Length..] : entry;
        int dot = name.IndexOf('.', StringComparison.Ordinal);
        return dot < 0 ? name : name[..dot];
    }

    [GeneratedRegex("ducknote://riquadro/([A-Za-z0-9_-]+)")]
    private static partial Regex InsetLink();

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static byte[]? Bytes(JsonNode? node)
    {
        try
        {
            return Text(node) is { } text ? Convert.FromBase64String(text) : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
