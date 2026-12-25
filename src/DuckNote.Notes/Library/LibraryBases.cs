using System.Text.Json.Nodes;
using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Library;

/// <summary>
/// Com'erano la mappa, il calendario e i gruppi le ultime volte che sono cambiati, ognuno con la
/// sua storia. Quando due computer vanno avanti senza vedersi, qui sta il punto da cui sono
/// partiti: senza, di un apparato spostato da uno dei due non si saprebbe quale dei due posti e'
/// il nuovo. Le recenti ci sono tutte, le vecchie sempre piu' rade.
/// <para>
/// Sta nel segno della copia intera (<see cref="CopyMark"/>), quindi nella cassaforte quando la
/// nota e' cifrata. Il cestino non c'e': unendolo non si toglie mai niente.
/// </para>
/// </summary>
public sealed class LibraryBases
{
    /// <summary>Quante in memoria, mentre DuckNote e' aperto.</summary>
    private const int Most = 24;

    /// <summary>Quante, e fino a che peso, nella copia intera.</summary>
    private const int MostWritten = 6;

    private const long MaxBytes = 2L * 1024 * 1024;

    private sealed record Base(long Turn, LibraryHistory History, byte[] Data);

    /// <summary>Per dato, dalla piu' recente.</summary>
    private readonly Dictionary<string, List<Base>> _bases = new(StringComparer.Ordinal);

    public int Count(string entry) => _bases.GetValueOrDefault(entry)?.Count ?? 0;

    public bool IsEmpty => _bases.Count == 0;

    /// <summary>Il dato adesso e' cosi': la prossima unione puo' partire da qui.</summary>
    public void Add(string entry, LibraryHistory history, byte[]? data)
    {
        ArgumentNullException.ThrowIfNull(history);

        if (entry == NoteArchive.TrashEntry || history.IsEmpty)
        {
            return;
        }

        if (!_bases.TryGetValue(entry, out List<Base>? known))
        {
            _bases[entry] = known = [];
        }

        data ??= DataStory.Nothing;

        // lo stesso contenuto di prima vale gia' con la storia di prima, che piu' note contengono
        if (known.Count > 0 && (known[0].Data.AsSpan().SequenceEqual(data) || known[0].History.Covers(history)))
        {
            return;
        }

        known.Insert(0, new Base(known.Count == 0 ? 1 : known[0].Turn + 1, history.Copy(), data));
        Thin(known, Most);
    }

    /// <summary>
    /// Il dato piu' recente che chi ha la storia <paramref name="seen"/> aveva di sicuro visto;
    /// null se non se ne sa niente, e allora unendo non si toglie niente.
    /// </summary>
    public byte[]? For(string entry, LibraryHistory seen)
    {
        ArgumentNullException.ThrowIfNull(seen);
        return _bases.GetValueOrDefault(entry)?.Find(known => seen.Covers(known.History))?.Data;
    }

    /// <summary>La nota <paramref name="app"/> coi dati <paramref name="data"/>: da qui sono partite due note che non si erano viste.</summary>
    public static NoteArchive Under(NoteArchive app, IReadOnlyDictionary<string, byte[]?> data)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(data);
        NoteArchive common = new();
        common.Volumes.AddRange(app.Volumes);
        common.Pages.AddRange(app.Pages);

        foreach ((string entry, byte[] bytes) in app.Insets)
        {
            common.Insets[entry] = bytes;
        }

        foreach ((string entry, byte[] bytes) in app.Extras)
        {
            common.Extras[entry] = bytes;
        }

        foreach (string entry in NoteArchive.DataEntryNames)
        {
            common.SetData(entry, data.TryGetValue(entry, out byte[]? bytes) ? bytes : app.DataOf(entry));
        }

        return common;
    }

    public JsonObject Write()
    {
        JsonObject written = [];

        foreach ((string entry, List<Base> known) in _bases.OrderBy(pair => pair.Key, StringComparer.Ordinal))
        {
            List<Base> kept = [.. known];
            Thin(kept, MostWritten);
            long total = 0;
            written[entry] = new JsonArray([.. kept.TakeWhile(one => (total += one.Data.Length) <= MaxBytes)
                .Select(one => (JsonNode)new JsonObject { ["storia"] = one.History.Write(), ["dato"] = Convert.ToBase64String(one.Data) })]);
        }

        return written;
    }

    public static LibraryBases Read(JsonNode? node)
    {
        LibraryBases bases = new();

        foreach ((string entry, JsonNode? list) in node as JsonObject ?? [])
        {
            if (!NoteArchive.DataEntryNames.Contains(entry) || entry == NoteArchive.TrashEntry)
            {
                continue;
            }

            List<Base> known = [];

            foreach (JsonObject written in (list as JsonArray ?? []).OfType<JsonObject>().Take(MostWritten))
            {
                LibraryHistory history = LibraryHistory.Read(written["storia"]);

                if (!history.IsEmpty && written["dato"] is JsonValue value && value.TryGetValue(out string? coded) && Bytes(coded) is { } data)
                {
                    known.Add(new Base(MostWritten - known.Count, history, data));
                }
            }

            if (known.Count > 0)
            {
                bases._bases[entry] = known;
            }
        }

        return bases;
    }

    private static byte[]? Bytes(string coded)
    {
        byte[] bytes = new byte[(coded.Length / 4 * 3) + 3];
        return Convert.TryFromBase64String(coded, bytes, out int length) ? bytes[..length] : null;
    }

    /// <summary>Oltre <paramref name="most"/> se ne va quella che lascia il vuoto piu' piccolo rispetto a quanto e' vecchia; la prima e l'ultima restano.</summary>
    private static void Thin(List<Base> bases, int most)
    {
        while (bases.Count > most)
        {
            int at = Enumerable.Range(1, bases.Count - 2)
                .MinBy(i => (double)(bases[i - 1].Turn - bases[i + 1].Turn) / (bases[0].Turn - bases[i + 1].Turn + 1));
            bases.RemoveAt(at);
        }
    }
}
