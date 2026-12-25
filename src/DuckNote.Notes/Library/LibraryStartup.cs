using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Library;

/// <summary>Da dove viene la nota aperta.</summary>
public enum LibraryStart
{
    /// <summary>Dalla cartella dei libri, com'era.</summary>
    Tree,

    /// <summary>La prima volta: la nota di prima (un file solo) e' diventata la cartella dei libri.</summary>
    Migrated,

    /// <summary>La cartella non c'era o non si leggeva: rifatta dalla copia intera.</summary>
    Restored,

    /// <summary>La copia intera e' piu' nuova della cartella (l'ha scritta una versione di prima, o la cartella e' stata rimessa da un backup): vale lei.</summary>
    Newer,

    /// <summary>La cartella e la copia sono andate avanti ognuna per conto suo (una cartella sincronizzata fra due computer): unite.</summary>
    Merged,

    /// <summary>Niente da nessuna parte: una nota nuova.</summary>
    Empty
}

/// <summary>
/// La nota aperta, da dove viene, quante pagine sono arrivate dalla cartella senza essere nel
/// manifesto (<see cref="Adopted"/>) e quante del manifesto mancavano (<see cref="Lost"/>).
/// <see cref="WriteError"/>: la cartella non si e' potuta scrivere (Documenti non accessibile,
/// disco pieno): la nota c'e' lo stesso e intanto si salva solo la copia intera.
/// </summary>
public sealed record LibraryOpened(NoteArchive? Archive, LibraryStart Start, int Adopted, int Lost, Exception? WriteError)
{
    /// <summary>Le pagine il cui file era stato tolto dalla cartella: sono nel Cestino.</summary>
    public IReadOnlyList<string> Binned { get; init; } = [];

    /// <summary>Le pagine che mancavano nella cartella (tante insieme) e che sono tornate dalla copia.</summary>
    public IReadOnlyList<string> PutBack { get; init; } = [];

    /// <summary>Le pagine che mancavano e di cui non c'e' una copia.</summary>
    public IReadOnlyList<string> Missing { get; init; } = [];

    /// <summary>Le pagine il cui file adesso non si legge: mostrate com'erano nell'ultima copia.</summary>
    public IReadOnlyList<string> Borrowed { get; init; } = [];

    /// <summary>Le pagine il cui file adesso non si legge e di cui non c'e' una copia: il file resta dov'e'.</summary>
    public IReadOnlyList<string> Waiting { get; init; } = [];

    /// <summary>Le pagine che avevano due versioni: nella nota c'e' una, l'altra e' fra le versioni precedenti.</summary>
    public IReadOnlyList<ListedPage> Clashes { get; init; } = [];

    /// <summary>La cartella e' cifrata con la cassaforte di un altro computer: non si e' toccata.</summary>
    public bool Foreign { get; init; }

    /// <summary>
    /// Unite due copie senza sapere da dove erano partite, e la mappa o il calendario erano
    /// diversi: della stessa cosa cambiata da tutte e due vale quella della cartella.
    /// </summary>
    public bool DataGuessed { get; init; }

    /// <summary>
    /// Un computer nuovo, con la cartella che sta arrivando: l'elenco c'e' gia', le pagine no. Qui
    /// c'e' quello che e' arrivato finora (la mappa, il calendario), da unire alla nota nuova.
    /// </summary>
    public NoteArchive? Arriving { get; init; }

    /// <summary>I punti di partenza di mappa e calendario per le prossime unioni.</summary>
    public LibraryBases Bases { get; init; } = new();
}

/// <summary>
/// L'apertura della nota con i libri: la cartella (<see cref="LibraryFolder"/>) e la copia intera
/// (lo zip di <see cref="NoteArchive"/>, in note.xaml o nella cassaforte) che DuckNote scrive ogni
/// tanto e alla chiusura.
/// <para>
/// Quale delle due vale lo dice la loro storia (<see cref="LibraryHistory"/>): quella che contiene
/// l'altra e' la piu' nuova; se nessuna contiene l'altra si uniscono. Le versioni di prima leggono
/// e scrivono solo la copia, o tengono solo un segno nel manifesto: li' vale il segno, e quando
/// non torna l'ora in cui le due sono state scritte.
/// </para>
/// </summary>
public static class LibraryStartup
{
    /// <summary>Quante pagine mancanti insieme (e quale parte del totale) fanno pensare a una cartella arrivata a meta', non a file tolti a mano.</summary>
    private const int ManyLost = 3;

    /// <summary>
    /// Apre la nota. Una cartella cifrata con accanto i resti di una in chiaro (una cifratura
    /// interrotta) prende anche le pagine di quella, poi la toglie con <paramref name="shred"/>.
    /// Una cartella in chiaro con accanto i resti di una cifrata che non si potra' piu' aprire li
    /// toglie se <paramref name="dropSealed"/>, e solo se quei resti sono di qui (una
    /// decifratura interrotta): altrimenti sono la nota di un altro computer.
    /// </summary>
    /// <param name="folder">La cartella dei libri.</param>
    /// <param name="snapshot">La copia intera, com'e' sul disco.</param>
    /// <param name="shred">Come si toglie un file in chiaro.</param>
    /// <param name="dropSealed">Non c'e' piu' nessuna cassaforte che possa aprire i file cifrati.</param>
    /// <param name="copied">Quando e' stata scritta la copia intera (UTC); null se non si sa.</param>
    public static LibraryOpened Open(LibraryFolder folder, byte[]? snapshot, Action<string> shred, bool dropSealed = false, DateTime? copied = null)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(shred);

        LibraryRead read = folder.Read();
        string stamp = LibraryFolder.StampOf(snapshot);
        NoteArchive? copy = NoteArchive.Load(snapshot);
        CopyMark? mark = CopyMark.Read(copy?.Mark);
        bool usable = read.Archive is { Pages.Count: > 0 };

        if (!usable && copy is null)
        {
            return new LibraryOpened(null, LibraryStart.Empty, 0, read.Lost, null)
            {
                Missing = [.. read.LostPages.Where(page => read.JustMissed.Contains(page.Id)).Select(page => page.Name)],
                Waiting = [.. read.Held.Select(page => page.Name)],
                Arriving = read.HadManifest ? read.Archive : null
            };
        }

        List<string> borrowed = [];
        List<string> waiting = [];
        List<string> putBack = [];
        List<string> binned = [];
        List<string> missing = [];
        int relinked = 0;

        if (read.Archive is { } inFolder)
        {
            // un file che adesso non si legge: la pagina si mostra com'era nella copia
            foreach (ListedPage page in read.Held)
            {
                (copy is not null && folder.Borrow(page.Id, inFolder, copy) ? borrowed : waiting).Add(page.Name);
            }

            relinked = Relink(folder, inFolder, copy, read);

            // il file di una pagina che qui c'era non e' ancora arrivato dove dice l'altro computer
            if (copy is not null && mark is not null)
            {
                bool others = !mark.History.Covers(read.History);

                foreach (ListedPage page in read.LostPages.Where(page => (others || read.Expected.Contains(page.Id)) && inFolder.Pages.All(mine => mine.Id != page.Id)))
                {
                    if (folder.Borrow(page.Id, inFolder, copy))
                    {
                        borrowed.Add(page.Name);
                    }
                }
            }
        }

        // l'elenco e' arrivato e i file no: con le pagine della copia la cartella dice di nuovo qualcosa
        usable = read.Archive is { Pages.Count: > 0 };
        int forgotten = read.Archive is { } known ? Reunite(folder, known, copy, read) : 0;
        LibraryBases bases = mark?.Bases ?? new LibraryBases();
        Dictionary<string, byte[]?> folderData = NoteArchive.DataEntryNames.ToDictionary(entry => entry, entry => read.Archive?.DataOf(entry));

        Verdict verdict = Judge(read, copy, mark, stamp, usable, copied);
        List<ListedPage> clashes = [];
        NoteArchive archive;
        LibraryStart start;

        switch (verdict)
        {
            case Verdict.Folder:
                archive = read.Archive!;
                start = LibraryStart.Tree;

                if (copy is not null && mark is not null)
                {
                    KeepReplaced(folder, archive, copy, mark, read, borrowed, copied);
                }

                break;

            case Verdict.Both:
                MergeResult both = LibraryMerge.Combine(null, read.Archive!, copy!);
                archive = both.Archive;
                start = LibraryStart.Merged;

                foreach (PageClash clash in both.Clashes.Where(clash => !folder.KnowsVersion(clash.Id, clash.Other)))
                {
                    folder.KeepVersion(clash.Id, clash.Name, clash.Other, copied ?? folder.Clock(), clash.Insets, archive, VersionReason.OtherComputer);
                    clashes.Add(new ListedPage(clash.Id, clash.Name, string.Empty));
                }

                folder.Learn(mark?.History ?? new LibraryHistory());
                break;

            default:
                archive = copy!;
                start = !read.HadManifest ? LibraryStart.Migrated : usable ? LibraryStart.Newer : LibraryStart.Restored;

                if (read.Archive is { } found)
                {
                    clashes.AddRange(found.Pages.Where(page => !read.Adopted.Contains(page.Id) && !borrowed.Contains(page.Name)
                            && archive.Pages.Any(mine => mine.Id == page.Id && !mine.Xaml.AsSpan().SequenceEqual(page.Xaml)))
                        .Select(page => new ListedPage(page.Id, page.Name, page.VolumeId)));
                    Merge(archive, found, read.Adopted);

                    // quello che la copia non ha del tutto (la mappa, il calendario) resta quello della cartella
                    foreach (string entry in NoteArchive.DataEntryNames.Where(entry => archive.DataOf(entry) is null))
                    {
                        archive.SetData(entry, found.DataOf(entry));
                    }

                    foreach ((string entry, byte[] bytes) in found.Extras)
                    {
                        archive.Extras.TryAdd(entry, bytes);
                    }

                    // i fogli che la cartella aveva e la copia no (una copia di una versione di prima,
                    // o rimessa da un backup) lasciano la cartella, ma non si perdono: vanno nel cestino
                    NoteTrash trash = NoteTrash.Of(archive);

                    if (trash.Collect(found, archive, DateTime.UtcNow) > 0)
                    {
                        trash.Into(archive);
                    }
                }

                folder.Learn(mark?.History ?? new LibraryHistory());
                break;
        }

        if (start == LibraryStart.Tree && read.LostPages.Count > 0)
        {
            Recover(archive, copy, read, putBack, binned, missing);
        }

        bool guessed = Reconcile(folder, archive, folderData, copy, mark, bases, start);
        bool dataChanged = read.HadManifest && NoteArchive.DataEntryNames.Any(entry => !Same(folderData[entry], archive.DataOf(entry)));
        LibraryFolder? plainLeft = null;

        if (folder.IsSealed && LibraryFolder.HasPlain(folder.Root))
        {
            plainLeft = new LibraryFolder(folder.Root);

            if (plainLeft.Read().Archive is { } left)
            {
                Merge(archive, left, [.. left.Pages.Select(page => page.Id).Where(id => archive.Pages.All(page => page.Id != id))]);
            }
        }

        // i resti cifrati sono di qui solo se la cartella in chiaro accanto e' quella della copia:
        // e' cosi' che la lascia una decifratura interrotta
        bool leftovers = !folder.IsSealed && dropSealed && LibraryFolder.HasSealed(folder.Root) && verdict == Verdict.Folder && read.Stamp == stamp && stamp.Length > 0;
        Exception? error = null;

        if (start != LibraryStart.Tree || read.Adopted.Count > 0 || read.Lost > 0 || plainLeft is not null || dataChanged)
        {
            try
            {
                folder.Write(archive, start == LibraryStart.Merged ? null : stamp, start is LibraryStart.Newer or LibraryStart.Merged ? VersionReason.OtherComputer : null);

                if (start is LibraryStart.Restored or LibraryStart.Newer)
                {
                    folder.Sweep();
                }

                if (start != LibraryStart.Tree || plainLeft is not null)
                {
                    if (read.Held.Count == 0 && !folder.IsWaiting && !folder.Verify(archive))
                    {
                        throw new IOException(L.T("La cartella dei libri appena scritta non si rilegge uguale."));
                    }

                    if (plainLeft is not null)
                    {
                        plainLeft.CopyVersionsTo(folder);
                        plainLeft.Remove(shred);
                    }
                }
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                error = problem;
            }
        }

        if (leftovers)
        {
            LibraryFolder.RemoveSealed(folder.Root);
        }

        foreach (string entry in error is null ? NoteArchive.DataEntryNames : [])
        {
            bases.Add(entry, folder.FileHistory(entry), archive.DataOf(entry));
        }

        return new LibraryOpened(archive, start, read.Adopted.Count - relinked - forgotten, read.Lost - relinked, error)
        {
            Bases = bases,
            DataGuessed = guessed,
            Binned = binned,
            PutBack = putBack,
            Missing = missing,
            Borrowed = borrowed,
            Waiting = waiting,
            Clashes = clashes
        };
    }

    /// <summary>
    /// A DuckNote chiuso qualcuno ha cambiato il file di una pagina (un backup rimesso a mano, un
    /// altro programma): vale il file, e il testo che c'era resta fra le versioni precedenti. Si sa
    /// che non e' stato DuckNote perche' la cartella e la copia hanno la stessa storia.
    /// </summary>
    private static void KeepReplaced(LibraryFolder folder, NoteArchive archive, NoteArchive copy, CopyMark mark, LibraryRead read, List<string> borrowed, DateTime? copied)
    {
        if (read.History.IsEmpty || !mark.History.Covers(read.History) || !read.History.Covers(mark.History) || mark.Digest != copy.Digest())
        {
            return;
        }

        foreach (ArchivedPage page in archive.Pages.Where(page => !borrowed.Contains(page.Name)))
        {
            if (copy.Pages.Find(old => old.Id == page.Id) is { } before && !before.Xaml.AsSpan().SequenceEqual(page.Xaml) && !folder.KnowsVersion(page.Id, before.Xaml))
            {
                folder.KeepVersion(page.Id, before.Name, before.Xaml, copied ?? folder.Clock(), NoteTrash.InsetsOf(copy, before.Xaml), archive, VersionReason.Outside);
            }
        }
    }

    private static bool Same(byte[]? one, byte[]? other) => one is null ? other is null : other is not null && one.AsSpan().SequenceEqual(other);

    /// <summary>
    /// La mappa, il calendario, i gruppi e il cestino vanno avanti ognuno per conto suo: la
    /// sincronizzazione puo' aver tenuto l'elenco di un computer e la mappa dell'altro. Per ognuno
    /// vale quello che contiene l'altro, o la loro unione.
    /// </summary>
    /// <returns>Qualcosa si e' unito senza sapere da dove si era partiti.</returns>
    private static bool Reconcile(LibraryFolder folder, NoteArchive archive, Dictionary<string, byte[]?> folderData, NoteArchive? copy, CopyMark? mark, LibraryBases bases, LibraryStart start)
    {
        if (copy is null || mark is null)
        {
            return start == LibraryStart.Merged;
        }

        // una versione di prima ha cambiato la copia: di quella non si sa la storia
        bool edited = mark.Digest != copy.Digest();
        bool guessed = false;

        foreach (string entry in NoteArchive.DataEntryNames)
        {
            LibraryHistory there = folder.FileHistory(entry);
            LibraryHistory here = edited ? new LibraryHistory() : mark.Data.GetValueOrDefault(entry) ?? new LibraryHistory();
            byte[]? inFolder = folderData[entry];
            byte[]? inCopy = copy.DataOf(entry);
            byte[]? now = archive.DataOf(entry);

            if (there.IsEmpty || here.IsEmpty)
            {
                // un file che manca non e' un dato tolto (quello lascia la sua storia): non e' ancora arrivato
                now = inFolder is null && there.IsEmpty ? now ?? inCopy : now;
                guessed |= start == LibraryStart.Merged && entry != NoteArchive.TrashEntry && inFolder is not null && inCopy is not null && !Same(inFolder, inCopy);
            }
            else if (there.Covers(here))
            {
                now = inFolder;
            }
            else if (here.Covers(there))
            {
                now = inCopy;
            }
            else
            {
                byte[]? common = bases.For(entry, there);
                now = start == LibraryStart.Newer ? JsonMerge.Merge(common, inCopy, inFolder) : JsonMerge.Merge(common, inFolder, inCopy);
            }

            archive.SetData(entry, now);
            bases.Add(entry, there, inFolder);
            folder.Learn(entry, here);
        }

        foreach ((string entry, byte[] bytes) in copy.Extras.Where(pair => pair.Key.StartsWith(NoteTrash.FilesFolder, StringComparison.Ordinal)))
        {
            archive.Extras.TryAdd(entry, bytes);
        }

        // il cestino dice lui quali contenuti pesanti servono
        NoteTrash.Of(archive).Into(archive);
        return guessed;
    }

    private enum Verdict
    {
        Folder,
        Copy,
        Both
    }

    /// <summary>Quale vale: la cartella, la copia, o tutte e due.</summary>
    private static Verdict Judge(LibraryRead read, NoteArchive? copy, CopyMark? mark, string stamp, bool usable, DateTime? copied)
    {
        if (copy is null)
        {
            return Verdict.Folder;
        }

        if (!usable || !read.HadManifest)
        {
            return Verdict.Copy;
        }

        if (read.Stamp == stamp)
        {
            return Verdict.Folder;
        }

        if (mark is not null && !read.History.IsEmpty)
        {
            // un'impronta che non torna: dopo DuckNote la copia l'ha cambiata una versione di prima
            bool edited = mark.Digest != copy.Digest();
            bool folderHasAll = read.History.Covers(mark.History);

            if (folderHasAll && !edited)
            {
                return Verdict.Folder;
            }

            return mark.History.Covers(read.History) ? Verdict.Copy : Verdict.Both;
        }

        // una delle due e' di una versione che non tiene la storia: se la cartella e' stata scritta
        // dopo la copia non e' "vecchia", e non si butta
        return copied is { } when && read.Written > when + TimeSpan.FromSeconds(5) ? Verdict.Both : Verdict.Copy;
    }

    /// <summary>
    /// Un file spostato (uno spostamento interrotto a meta', un libro rinominato nel gestore dei
    /// file) sembra una pagina che manca e una nuova: se il contenuto e' lo stesso e' la stessa.
    /// </summary>
    private static int Relink(LibraryFolder folder, NoteArchive found, NoteArchive? copy, LibraryRead read)
    {
        if (copy is null || read.LostPages.Count == 0 || read.Adopted.Count == 0)
        {
            return 0;
        }

        HashSet<string> free = [.. read.Adopted];

        foreach (ListedPage lost in read.LostPages)
        {
            if (copy.Pages.FirstOrDefault(page => page.Id == lost.Id) is not { } was)
            {
                continue;
            }

            int at = found.Pages.FindIndex(page => free.Contains(page.Id) && page.Xaml.AsSpan().SequenceEqual(was.Xaml));

            if (at >= 0)
            {
                free.Remove(found.Pages[at].Id);
                folder.Recognise(found.Pages[at].Id, lost);
                found.Pages[at] = found.Pages[at] with { Id = lost.Id, Name = lost.Name };
            }
        }

        return read.Adopted.Count - free.Count;
    }

    /// <summary>
    /// Una pagina presa dalla cartella che qui c'era gia', ma che il manifesto non nomina: l'ha
    /// riscritto un altro computer prima di vederla. Riprende il suo id, cosi' i collegamenti, i
    /// preferiti e il calendario la trovano ancora.
    /// </summary>
    private static int Reunite(LibraryFolder folder, NoteArchive found, NoteArchive? copy, LibraryRead read)
    {
        List<ArchivedPage> adopted = [.. found.Pages.Where(page => read.Adopted.Contains(page.Id))];

        if (copy is null || adopted.Count == 0)
        {
            return 0;
        }

        HashSet<string> taken = [.. found.Pages.Select(page => page.Id), .. read.LostPages.Select(page => page.Id), .. read.Held.Select(page => page.Id),
            .. NoteTrash.Of(found).Items.Concat(NoteTrash.Of(copy).Items).SelectMany(item => item.Pages).Select(page => page.Id)];
        List<ArchivedPage> forgotten = [.. copy.Pages.Where(page => !taken.Contains(page.Id))];
        int count = 0;

        // prima quelle con lo stesso testo, poi quelle col posto e il nome di prima (cambiate altrove)
        foreach (Func<ArchivedPage, ArchivedPage, bool> same in (Func<ArchivedPage, ArchivedPage, bool>[])[
            (page, was) => page.Xaml.AsSpan().SequenceEqual(was.Xaml),
            (page, was) => page.VolumeId == was.VolumeId && LibraryNames.Fits(page.Name, LibraryNames.Page(was.Name))])
        {
            foreach (ArchivedPage was in forgotten.ToList())
            {
                if (adopted.Find(page => same(page, was)) is not { } page)
                {
                    continue;
                }

                folder.Recognise(page.Id, new ListedPage(was.Id, was.Name, page.VolumeId));
                found.Pages[found.Pages.IndexOf(page)] = page with { Id = was.Id, Name = was.Name };
                adopted.Remove(page);
                forgotten.Remove(was);
                count++;
            }
        }

        return count;
    }

    /// <summary>
    /// Le pagine del manifesto il cui file non c'e' piu'. Una o due: il file e' stato tolto a mano,
    /// e la pagina va nel Cestino. Tante insieme: la cartella e' arrivata a meta' (una
    /// sincronizzazione, un backup), e tornano dalla copia.
    /// </summary>
    private static void Recover(NoteArchive archive, NoteArchive? copy, LibraryRead read, List<string> putBack, List<string> binned, List<string> missing)
    {
        List<ListedPage> gone = [.. read.LostPages.Where(page => archive.Pages.All(mine => mine.Id != page.Id))];
        HashSet<string> inCopy = [.. copy?.Pages.Select(page => page.Id) ?? []];
        // queste non le ha mai viste nessuno qui: il manifesto le tiene, e arrivano quando arriva il file
        missing.AddRange(gone.Where(page => !inCopy.Contains(page.Id) && read.JustMissed.Contains(page.Id)).Select(page => page.Name));
        List<ListedPage> known = [.. gone.Where(page => inCopy.Contains(page.Id))];

        if (known.Count == 0 || copy is null)
        {
            return;
        }

        if (gone.Count >= ManyLost && gone.Count * 3 >= read.Listed)
        {
            Merge(archive, copy, [.. known.Select(page => page.Id)]);
            putBack.AddRange(known.Select(page => page.Name));
            return;
        }

        NoteArchive before = new();
        before.Volumes.AddRange(copy.Volumes);
        before.Pages.AddRange(copy.Pages.Where(page => known.Any(one => one.Id == page.Id)));

        foreach ((string entry, byte[] bytes) in copy.Insets)
        {
            before.Insets[entry] = bytes;
        }

        NoteTrash trash = NoteTrash.Of(archive);

        if (trash.Collect(before, archive, DateTime.UtcNow) > 0)
        {
            trash.Into(archive);
        }

        binned.AddRange(known.Select(page => page.Name));
    }

    /// <summary>
    /// Aggiunge a <paramref name="archive"/> le pagine <paramref name="ids"/> di
    /// <paramref name="found"/>, nel loro libro (che si aggiunge se la nota non ce l'ha) e con i
    /// riquadri che mostrano.
    /// </summary>
    public static void Merge(NoteArchive archive, NoteArchive found, IReadOnlyCollection<string> ids)
    {
        archive.KeepInVolumes();

        foreach (ArchivedPage page in found.Pages.Where(page => ids.Contains(page.Id) && archive.Pages.All(mine => mine.Id != page.Id)))
        {
            if (archive.Volumes.All(volume => volume.Id != page.VolumeId) && found.Volumes.FirstOrDefault(volume => volume.Id == page.VolumeId) is { } volume)
            {
                archive.Volumes.Add(volume);
            }

            archive.Pages.Add(page);
        }

        foreach ((string entry, byte[] bytes) in found.Insets)
        {
            archive.Insets.TryAdd(entry, bytes);
        }

        archive.KeepInVolumes();
    }
}
