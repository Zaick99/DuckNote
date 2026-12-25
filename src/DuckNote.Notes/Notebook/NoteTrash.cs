using System.Globalization;
using System.Security.Cryptography;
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
/// <para>
/// Le voci pesanti (un libro con tante foto) non stanno nel JSON ma in voci a parte della nota,
/// <see cref="FilesFolder"/>, e il JSON dice quali: cosi' il cestino non passa mai la misura
/// massima di una voce, che bloccherebbe ogni salvataggio.
/// </para>
/// </summary>
public sealed partial class NoteTrash
{
    public static readonly TimeSpan Keep = TimeSpan.FromDays(30);

    /// <summary>Il peso massimo dei fogli e dei riquadri tenuti: oltre, se ne vanno i piu' vecchi.</summary>
    public const long MaxBytes = 160L * 1024 * 1024;

    /// <summary>Le voci della nota che tengono i contenuti pesanti del cestino.</summary>
    public const string FilesFolder = "cestino/";

    /// <summary>Una voce fino a questo peso sta nel JSON (come la leggono le versioni di prima)...</summary>
    private const long InlineItem = 1024 * 1024;

    /// <summary>...finche' il JSON intero non passa questo.</summary>
    private const long InlineTotal = 16L * 1024 * 1024;

    public List<TrashedItem> Items { get; } = [];

    public bool IsEmpty => Items.Count == 0;

    /// <summary>Quello che nell'ultima raccolta non c'e' stato: da solo pesa piu' di tutto il cestino.</summary>
    public IReadOnlyList<TrashedItem> TooHeavy { get; private set; } = [];

    /// <summary>In <paramref name="after"/> manca qualche foglio che in <paramref name="before"/> c'era.</summary>
    public static bool Misses(NoteArchive? before, NoteArchive after)
    {
        ArgumentNullException.ThrowIfNull(after);

        if (before is null || before.Pages.Count == 0)
        {
            return false;
        }

        HashSet<string> kept = new(after.Pages.Select(page => page.Id), StringComparer.Ordinal);
        return before.Pages.Any(page => !kept.Contains(page.Id));
    }

    public static NoteTrash Read(byte[]? json) => Read(json, null);

    /// <summary>Il cestino di una nota: il suo JSON e i contenuti pesanti fra le altre voci.</summary>
    public static NoteTrash Of(NoteArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        return Read(archive.Trash, archive.Extras);
    }

    /// <summary>
    /// Una pagina tolta altrove resta nella nota (qui intanto l'avevano cambiata): quella del
    /// cestino diventa un'altra pagina, col suo testo di allora.
    /// </summary>
    public void Release(string page)
    {
        for (int i = 0; i < Items.Count; i++)
        {
            if (Items[i].Pages.Any(one => one.Id == page))
            {
                Items[i] = Items[i] with { Pages = [.. Items[i].Pages.Select(one => one.Id == page ? one with { Id = PageIds.Fresh() } : one)] };
            }
        }
    }

    /// <summary>Rimette il cestino nella nota, JSON e contenuti pesanti.</summary>
    public void Into(NoteArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);
        archive.Trash = Write(archive.Extras);
    }

    /// <param name="json">Il cestino scritto nella nota.</param>
    /// <param name="files">Le altre voci della nota, dove stanno i contenuti pesanti.</param>
    public static NoteTrash Read(byte[]? json, IReadOnlyDictionary<string, byte[]>? files)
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
                        if (entry.StartsWith("riquadri/", StringComparison.Ordinal) && Bytes(data, files) is { } bytes)
                        {
                            insets[entry] = bytes;
                        }
                    }

                    if (Text(page["id"]) is { Length: > 0 } pageId && Bytes(page["xaml"], files) is { } xaml)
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

    private static long Weight(TrashedItem item) => item.Pages.Sum(page => page.Xaml.Length + page.Insets.Values.Sum(bytes => (long)bytes.Length));

    /// <summary>Il peso di tutto quello che c'e' nel cestino.</summary>
    public long Bytes() => Items.Sum(Weight);

    /// <summary>
    /// Il cestino in JSON; null se e' vuoto (la nota non ne scrive). Con <paramref name="files"/> i
    /// contenuti pesanti vanno li', in voci <see cref="FilesFolder"/>, e quelli che non servono piu'
    /// se ne vanno; senza, sta tutto nel JSON.
    /// </summary>
    public byte[]? Write(IDictionary<string, byte[]>? files = null)
    {
        Dictionary<string, byte[]> heavy = new(StringComparer.Ordinal);
        byte[]? json = IsEmpty ? null : Write(files is null ? null : heavy);

        if (files is not null)
        {
            foreach (string gone in files.Keys.Where(name => name.StartsWith(FilesFolder, StringComparison.Ordinal) && !heavy.ContainsKey(name)).ToList())
            {
                files.Remove(gone);
            }

            foreach ((string name, byte[] bytes) in heavy)
            {
                files[name] = bytes;
            }
        }

        return json;
    }

    private byte[] Write(Dictionary<string, byte[]>? heavy)
    {
        JsonArray items = [];
        long inline = 0;

        foreach (TrashedItem item in Items)
        {
            JsonArray pages = [];
            long weight = Weight(item);
            bool apart = heavy is not null && (weight > InlineItem || inline + weight > InlineTotal);
            inline += apart ? 0 : weight;

            JsonNode Put(byte[] bytes)
            {
                if (!apart)
                {
                    return Convert.ToBase64String(bytes);
                }

                string name = FilesFolder + Convert.ToHexStringLower(SHA256.HashData(bytes))[..24];
                heavy![name] = bytes;
                return new JsonObject { ["voce"] = name };
            }

            foreach (TrashedPage page in item.Pages)
            {
                JsonObject insets = [];

                foreach ((string entry, byte[] bytes) in page.Insets)
                {
                    insets[entry] = Put(bytes);
                }

                pages.Add(new JsonObject { ["id"] = page.Id, ["name"] = page.Name, ["xaml"] = Put(page.Xaml), ["insets"] = insets });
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
        List<TrashedItem> added = [];

        foreach (IGrouping<string, ArchivedPage> group in gone.GroupBy(page => page.VolumeId))
        {
            ArchivedVolume? volume = before.Volumes.FirstOrDefault(one => one.Id == group.Key);
            string bookName = volume?.Name ?? string.Empty;
            List<TrashedPage> pages = [.. group.Select(page => new TrashedPage(page.Id, page.Name, page.Xaml, InsetsOf(before, page.Xaml)))];

            // il libro intero e' sparito: una voce sola, che si riprende tutta insieme
            if (volume is not null && !books.Contains(volume.Id) && before.Pages.Where(page => page.VolumeId == volume.Id).All(page => !kept.Contains(page.Id)))
            {
                added.Insert(0, new TrashedItem(PageIds.Fresh(), TrashedItem.BookKind, bookName, volume.Id, bookName, nowUtc, pages));
                continue;
            }

            foreach (TrashedPage page in pages)
            {
                added.Insert(0, new TrashedItem(PageIds.Fresh(), TrashedItem.PageKind, page.Name, group.Key, bookName, nowUtc, [page]));
            }
        }

        Items.InsertRange(0, added);
        Trim(nowUtc, Room(after));
        TooHeavy = [.. added.Where(item => !Items.Contains(item))];
        return added.Count - TooHeavy.Count;
    }

    /// <summary>
    /// Quanto puo' pesare il cestino di questa nota: il suo massimo, o quello che resta della misura
    /// massima della nota. Il cestino fa posto alla nota, mai il contrario.
    /// </summary>
    private static long Room(NoteArchive note)
    {
        long used = note.Pages.Sum(page => (long)page.Xaml.Length) + note.Insets.Values.Sum(bytes => (long)bytes.Length)
            + note.Extras.Where(pair => !pair.Key.StartsWith(FilesFolder, StringComparison.Ordinal)).Sum(pair => (long)pair.Value.Length)
            + NoteArchive.DataEntryNames.Where(name => name != NoteArchive.TrashEntry).Sum(name => (long)(note.DataOf(name)?.Length ?? 0));
        return Math.Clamp(NoteArchive.MaxTotalBytes - used - (24L * 1024 * 1024), 0, MaxBytes);
    }

    /// <summary>
    /// Via quello che e' nel cestino da piu' di 30 giorni, e i piu' vecchi oltre il peso massimo.
    /// Una voce che da sola non ci sta (piu' di <paramref name="room"/>) lascia posto alle altre.
    /// </summary>
    public void Trim(DateTime nowUtc, long room = MaxBytes)
    {
        Items.RemoveAll(item => nowUtc - item.Deleted > Keep);
        long total = 0;

        for (int i = 0; i < Items.Count; i++)
        {
            long weight = Weight(Items[i]);

            if (weight > room)
            {
                Items.RemoveAt(i--);
                continue;
            }

            total += weight;

            if (total > room)
            {
                Items.RemoveRange(i, Items.Count - i);
                break;
            }
        }
    }

    public TrashedItem? Find(string id) => Items.FirstOrDefault(item => item.Id == id);

    private static string[] Months => [L.T("gen"), L.T("feb"), L.T("mar"), L.T("apr"), L.T("mag"), L.T("giu"), L.T("lug"), L.T("ago"), L.T("set"), L.T("ott"), L.T("nov"), L.T("dic")];

    /// <summary>
    /// Una voce del cestino in una riga: «Rete» · Lavoro · 14 apr, oppure Libro «Casa» · 3 fogli · 14 apr
    /// (il giorno con l'ora, se e' oggi).
    /// </summary>
    public static string Label(TrashedItem item, DateTime nowLocal)
    {
        DateTime when = item.Deleted.ToLocalTime();
        string day = when.Date == nowLocal.Date
            ? L.T("oggi alle ") + when.ToString("HH:mm", CultureInfo.InvariantCulture)
            : $"{when.Day} {Months[when.Month - 1]}{(when.Year != nowLocal.Year ? " " + when.Year.ToString(CultureInfo.InvariantCulture) : string.Empty)}";
        string name = item.Name.Trim().Length > 0 ? item.Name.Trim() : L.T("Senza titolo");

        if (item.Kind == TrashedItem.BookKind)
        {
            return L.F($"Libro «{name}» · {(item.Pages.Count == 1 ? L.T("1 pagina") : L.F($"{item.Pages.Count} pagine"))} · {day}");
        }

        return item.BookName.Trim().Length > 0 ? $"{L.Quote(name)} · {item.BookName.Trim()} · {day}" : $"{L.Quote(name)} · {day}";
    }

    /// <summary>Che cosa e' entrato nel cestino, per l'avviso: il foglio, o il libro con quanti fogli.</summary>
    public static string Arrived(TrashedItem item)
    {
        string name = item.Name.Trim().Length > 0 ? item.Name.Trim() : L.T("Senza titolo");
        return item.Kind == TrashedItem.BookKind
            ? L.F($"Libro «{name}» nel Cestino, con {(item.Pages.Count == 1 ? L.T("la sua pagina") : L.F($"le sue {item.Pages.Count} pagine"))}")
            : L.F($"«{name}» è nel Cestino");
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
            string name = item.BookName.Length > 0 ? item.BookName : L.T("Recuperati");
            ArchivedVolume fresh = new(PageIds.Fresh(), into.Volumes.Any(volume => volume.Name == name) ? L.F($"{name} (recuperato)") : name);
            into.Volumes.Add(fresh);
            bookId = fresh.Id;
        }

        List<string> restored = [];

        foreach (TrashedPage page in item.Pages)
        {
            // il foglio torna col suo id, se nessuno l'ha preso: i legami per id (la voce del
            // calendario di un intervento) lo ritrovano; se no uno nuovo
            string pageId = PageIds.IsValid(page.Id) && !into.Pages.Any(other => other.Id == page.Id) && !restored.Contains(page.Id)
                ? page.Id
                : PageIds.Fresh();
            into.Pages.Add(new ArchivedPage(pageId, page.Name, Unpack(page, into), bookId));
            restored.Add(pageId);
        }

        Remove(id);
        return restored;
    }

    /// <summary>
    /// Mette nella nota i riquadri di un foglio, ognuno con un id nuovo, e torna il foglio che li
    /// indica: chi cambia un disegno qui non lo cambia nella pagina da cui e' stato copiato.
    /// </summary>
    /// <param name="page">Il foglio coi suoi riquadri.</param>
    /// <param name="into">La nota.</param>
    /// <param name="only">Solo questi riquadri (null: tutti).</param>
    public static byte[] Unpack(TrashedPage page, NoteArchive into, Func<string, bool>? only = null)
    {
        ArgumentNullException.ThrowIfNull(page);
        ArgumentNullException.ThrowIfNull(into);
        string xaml = Encoding.UTF8.GetString(page.Xaml);

        foreach ((string entry, byte[] bytes) in page.Insets.Where(pair => only?.Invoke(pair.Key) != false))
        {
            string old = InsetId(entry);
            string renamed = PageIds.Fresh();
            into.Insets["riquadri/" + renamed + entry["riquadri/".Length..][old.Length..]] = bytes;
            xaml = Regex.Replace(xaml, "ducknote://riquadro/" + Regex.Escape(old) + "(?![A-Za-z0-9_-])", "ducknote://riquadro/" + renamed);
        }

        return Encoding.UTF8.GetBytes(xaml);
    }

    /// <summary>
    /// Una pagina torna a una versione di prima, disegni e grafici compresi: al posto di quelli di
    /// adesso, o con un id nuovo se li mostra anche un'altra pagina, che resta com'e'.
    /// </summary>
    public static void PutBack(TrashedPage old, NoteArchive into)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(into);
        int at = into.Pages.FindIndex(page => page.Id == old.Id);
        HashSet<string> elsewhere = [.. into.Pages.Where(page => page.Id != old.Id).SelectMany(page => InsetsOf(into, page.Xaml).Keys)];
        byte[] xaml = Unpack(old, into, entry => elsewhere.Contains(entry) && !into.Insets[entry].AsSpan().SequenceEqual(old.Insets[entry]));

        foreach ((string entry, byte[] bytes) in old.Insets.Where(pair => !elsewhere.Contains(pair.Key)))
        {
            into.Insets[entry] = bytes;
        }

        into.Pages[at] = into.Pages[at] with { Name = old.Name, Xaml = xaml };
    }

    /// <summary>I riquadri che un foglio mostra, presi dall'archivio di prima.</summary>
    public static Dictionary<string, byte[]> InsetsOf(NoteArchive archive, byte[] xaml)
    {
        Dictionary<string, byte[]> found = new(StringComparer.Ordinal);

        if (archive.Insets.Count == 0 || xaml.AsSpan().IndexOf("ducknote://riquadro/"u8) < 0)
        {
            return found;
        }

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

    private static byte[]? Bytes(JsonNode? node, IReadOnlyDictionary<string, byte[]>? files)
    {
        if (node is JsonObject apart)
        {
            return Text(apart["voce"]) is { } name ? files?.GetValueOrDefault(name) : null;
        }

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
