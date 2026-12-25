using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Library;

/// <summary>
/// Una pagina cambiata da tutte e due le parti: nella nota resta quella di qui, e questa e'
/// l'altra, da tenere fra le versioni precedenti.
/// </summary>
public sealed record PageClash(string Id, string Name, byte[] Other, IReadOnlyDictionary<string, byte[]> Insets);

/// <summary>L'unione e cosa e' successo: le pagine arrivate, tolte, cambiate dall'altra parte, e quelle cambiate da tutte e due.</summary>
public sealed record MergeResult(NoteArchive Archive, IReadOnlyList<string> Added, IReadOnlyList<string> Removed, IReadOnlyList<string> Updated, IReadOnlyList<PageClash> Clashes)
{
    /// <summary>L'altra parte ha portato qualcosa.</summary>
    public bool Brought => Added.Count + Removed.Count + Updated.Count + Clashes.Count > 0 || DataBrought;

    public bool DataBrought { get; init; }
}

/// <summary>
/// L'unione di due note partite dalla stessa: quella di qui e quella di un altro computer (una
/// cartella sincronizzata), o la cartella e la copia intera andate avanti ognuna per conto suo.
/// Non si perde niente: quello che ha cambiato una parte sola vale, una pagina cambiata da tutte e
/// due resta com'e' qui e l'altra si tiene fra le versioni.
/// </summary>
public static class LibraryMerge
{
    /// <param name="common">La nota da cui sono partite; null se non si sa: allora quello che manca a una parte non e' "tolto", torna.</param>
    /// <param name="mine">Quella di qui.</param>
    /// <param name="theirs">L'altra.</param>
    public static MergeResult Combine(NoteArchive? common, NoteArchive mine, NoteArchive theirs)
    {
        ArgumentNullException.ThrowIfNull(mine);
        ArgumentNullException.ThrowIfNull(theirs);

        NoteArchive merged = new();
        Dictionary<string, ArchivedPage> before = Pages(common);
        Dictionary<string, ArchivedPage> here = Pages(mine);
        Dictionary<string, ArchivedPage> there = Pages(theirs);
        List<string> added = [];
        List<string> removed = [];
        List<string> updated = [];
        List<PageClash> clashes = [];
        // una pagina che l'altra parte ha nel cestino l'ha tolta apposta: non torna
        HashSet<string> binned = common is null ? [.. NoteTrash.Of(mine).Items.SelectMany(item => item.Pages).Select(page => page.Id)] : [];

        foreach (string id in Ordered(common?.Pages.Select(page => page.Id), mine.Pages.Select(page => page.Id), theirs.Pages.Select(page => page.Id)))
        {
            ArchivedPage? was = before.GetValueOrDefault(id);
            here.TryGetValue(id, out ArchivedPage? my);
            there.TryGetValue(id, out ArchivedPage? their);

            if (my is null)
            {
                // solo dall'altra parte: nuova, o tolta qui mentre la' la cambiavano
                if (their is not null && (was is null ? !binned.Contains(id) : !SameText(was, their)))
                {
                    merged.Pages.Add(their);
                    TakeInsets(merged, theirs, their);
                    added.Add(their.Name);
                }

                continue;
            }

            if (their is null)
            {
                if (was is not null && SameText(was, my))
                {
                    removed.Add(my.Name);
                    continue;
                }

                merged.Pages.Add(my);
                TakeInsets(merged, mine, my);
                continue;
            }

            bool same = SameText(my, their) && SameInsets(mine, theirs, my);
            bool theyChanged = !same && (was is null || !SameText(was, their) || !SameInsets(common!, theirs, was));
            bool iChanged = !same && (was is null || !SameText(was, my) || !SameInsets(common!, mine, was));
            ArchivedPage kept = theyChanged && !iChanged ? their : my;
            kept = kept with
            {
                Name = Pick(was?.Name, my.Name, their.Name),
                VolumeId = Pick(was?.VolumeId, my.VolumeId, their.VolumeId)
            };
            merged.Pages.Add(kept);
            TakeInsets(merged, theyChanged && !iChanged ? theirs : mine, kept);

            if (theyChanged && iChanged)
            {
                clashes.Add(new PageClash(id, my.Name, their.Xaml, NoteTrash.InsetsOf(theirs, their.Xaml)));
            }
            else if (theyChanged || my.Name != kept.Name || my.VolumeId != kept.VolumeId)
            {
                updated.Add(kept.Name);
            }
        }

        MergeVolumes(common, mine, theirs, merged);

        // i riquadri che nessuna pagina mostra (una versione piu' nuova, un Annulla) restano
        foreach ((string entry, byte[] bytes) in mine.Insets)
        {
            merged.Insets.TryAdd(entry, bytes);
        }

        // e quelli arrivati prima della loro pagina: non sono di nessuno, ancora
        List<string> early = [.. theirs.Insets.Keys.Where(entry => common?.Insets.ContainsKey(entry) != true && !merged.Insets.ContainsKey(entry))];

        if (early.Count > 0)
        {
            HashSet<string> shown = [.. theirs.Pages.SelectMany(page => NoteTrash.InsetsOf(theirs, page.Xaml).Keys)];

            foreach (string entry in early.Where(entry => !shown.Contains(entry)))
            {
                merged.Insets.TryAdd(entry, theirs.Insets[entry]);
            }
        }

        bool brought = false;

        foreach (string entry in NoteArchive.DataEntryNames)
        {
            byte[]? now = JsonMerge.Merge(common?.DataOf(entry), mine.DataOf(entry), theirs.DataOf(entry));
            merged.SetData(entry, now);
            brought |= !Equal(now, mine.DataOf(entry));
        }

        foreach (string entry in mine.Extras.Keys.Concat(theirs.Extras.Keys).Distinct(StringComparer.Ordinal))
        {
            if (JsonMergeBytes(common?.Extras.GetValueOrDefault(entry), mine.Extras.GetValueOrDefault(entry), theirs.Extras.GetValueOrDefault(entry),
                entry.StartsWith(NoteTrash.FilesFolder, StringComparison.Ordinal)) is { } bytes)
            {
                merged.Extras[entry] = bytes;
            }
        }

        // il cestino unito dice lui quali contenuti pesanti servono ancora
        NoteTrash.Of(merged).Into(merged);
        merged.KeepInVolumes();
        return new MergeResult(merged, added, removed, updated, clashes) { DataBrought = brought };
    }

    private static byte[]? JsonMergeBytes(byte[]? common, byte[]? mine, byte[]? theirs, bool keepAll)
    {
        if (keepAll)
        {
            return mine ?? theirs;
        }

        if (common is not null && Equal(common, mine))
        {
            return theirs;
        }

        return mine is null && common is not null && Equal(common, theirs) ? null : mine ?? theirs;
    }

    private static void MergeVolumes(NoteArchive? common, NoteArchive mine, NoteArchive theirs, NoteArchive merged)
    {
        HashSet<string> used = [.. merged.Pages.Select(page => page.VolumeId)];

        foreach (string id in Ordered(common?.Volumes.Select(volume => volume.Id), mine.Volumes.Select(volume => volume.Id), theirs.Volumes.Select(volume => volume.Id)))
        {
            ArchivedVolume? was = common?.Volumes.FirstOrDefault(volume => volume.Id == id);
            ArchivedVolume? my = mine.Volumes.FirstOrDefault(volume => volume.Id == id);
            ArchivedVolume? their = theirs.Volumes.FirstOrDefault(volume => volume.Id == id);

            if (my is not null && their is not null)
            {
                merged.Volumes.Add(my with { Name = Pick(was?.Name, my.Name, their.Name) });
            }
            else if ((was is null || used.Contains(id)) && (my ?? their) is { } only)
            {
                merged.Volumes.Add(only);
            }
        }
    }

    /// <summary>
    /// L'ordine: quello della parte che l'ha cambiato (la mia, se tutte e due), e le cose che ha
    /// solo l'altra dopo quella che la' le precede.
    /// </summary>
    private static List<string> Ordered(IEnumerable<string>? common, IEnumerable<string> mine, IEnumerable<string> theirs)
    {
        List<string> before = [.. common ?? []];
        List<string> my = [.. mine];
        List<string> their = [.. theirs];
        bool iMoved = common is null || !Among(before, my).SequenceEqual(Among(my, before));
        (List<string> first, List<string> second) = iMoved ? (my, their) : (their, my);
        List<string> order = [.. first];
        HashSet<string> placed = [.. first];
        string? previous = null;

        foreach (string id in second)
        {
            if (placed.Add(id))
            {
                order.Insert(previous is null ? 0 : order.IndexOf(previous) + 1, id);
            }

            previous = id;
        }

        return order;
    }

    private static IEnumerable<string> Among(List<string> list, List<string> other)
    {
        HashSet<string> known = [.. other];
        return list.Where(known.Contains);
    }

    private static string Pick(string? was, string mine, string theirs) => was is not null && was == mine ? theirs : mine;

    private static Dictionary<string, ArchivedPage> Pages(NoteArchive? archive)
    {
        Dictionary<string, ArchivedPage> pages = new(StringComparer.Ordinal);

        foreach (ArchivedPage page in archive?.Pages ?? [])
        {
            pages.TryAdd(page.Id, page);
        }

        return pages;
    }

    private static bool SameText(ArchivedPage one, ArchivedPage other) => one.Xaml.AsSpan().SequenceEqual(other.Xaml);

    /// <summary>I riquadri che la pagina mostra sono gli stessi nelle due note (un disegno cambia senza che cambi il testo).</summary>
    private static bool SameInsets(NoteArchive one, NoteArchive other, ArchivedPage page)
    {
        Dictionary<string, byte[]> left = NoteTrash.InsetsOf(one, page.Xaml);
        Dictionary<string, byte[]> right = NoteTrash.InsetsOf(other, page.Xaml);
        return left.Count == right.Count && left.All(pair => right.TryGetValue(pair.Key, out byte[]? bytes) && Equal(pair.Value, bytes));
    }

    private static void TakeInsets(NoteArchive merged, NoteArchive from, ArchivedPage page)
    {
        foreach ((string entry, byte[] bytes) in NoteTrash.InsetsOf(from, page.Xaml))
        {
            merged.Insets.TryAdd(entry, bytes);
        }
    }

    private static bool Equal(byte[]? one, byte[]? other) =>
        one is null ? other is null : other is not null && one.AsSpan().SequenceEqual(other);
}
