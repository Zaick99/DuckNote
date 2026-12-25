using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Library;

/// <summary>
/// Quello che <see cref="LibraryFolder.Read"/> ha trovato: la nota (null se nella cartella non
/// c'e' niente), se c'era il manifesto, se il manifesto non si leggeva (cifrato con un'altra
/// chiave, rovinato), il segno della copia intera, le pagine prese dalla cartella senza essere
/// nel manifesto (file messi li' a mano) e quelle del manifesto che non ci sono piu'.
/// </summary>
public sealed record LibraryRead(NoteArchive? Archive, bool HadManifest, bool Unreadable, string Stamp, IReadOnlyList<string> Adopted, int Lost)
{
    public static LibraryRead Nothing { get; } = new(null, false, false, string.Empty, [], 0);

    /// <summary>Le pagine del manifesto il cui file non c'e' piu'.</summary>
    public IReadOnlyList<ListedPage> LostPages { get; init; } = [];

    /// <summary>
    /// Le pagine il cui file c'e' ma adesso non si legge (occupato da un altro programma, non
    /// ancora scaricato dalla sincronizzazione, rovinato): non sono perse, restano nel manifesto.
    /// </summary>
    public IReadOnlyList<ListedPage> Held { get; init; } = [];

    /// <summary>
    /// Di quelle senza file, le pagine viste mancare da poco: chi apre la nota lo dice, ma non a
    /// ogni avvio per un mese.
    /// </summary>
    public IReadOnlySet<string> JustMissed { get; init; } = new HashSet<string>();

    /// <summary>Di quelle senza file, quelle che si stavano gia' aspettando: il file non l'ha tolto nessuno, non e' mai arrivato.</summary>
    public IReadOnlySet<string> Expected { get; init; } = new HashSet<string>();

    /// <summary>Quante volte ogni computer aveva cambiato la cartella.</summary>
    public LibraryHistory History { get; init; } = new();

    /// <summary>Quando il manifesto e' stato scritto l'ultima volta (UTC).</summary>
    public DateTime Written { get; init; }

    /// <summary>Quante pagine dice il manifesto.</summary>
    public int Listed { get; init; }
}

/// <summary>Una pagina come la dice il manifesto.</summary>
public sealed record ListedPage(string Id, string Name, string VolumeId);

/// <summary>
/// La nota come cartella: ogni libro e' una cartella, ogni pagina un file ".xaml" (lo stesso XAML
/// che sta nello zip della nota), i riquadri in "riquadri" dentro il libro, e in ".ducknote" il
/// manifesto (ordine, id, nomi veri) e i dati che non sono pagine (mappa, gruppi, calendario).
/// <para>
/// In chiaro comanda la cartella: un ".xaml" messo a mano in un libro diventa una pagina, una
/// cartella con almeno un ".xaml" diventa un libro, un file tolto a mano sparisce dalla nota. I
/// file che DuckNote non conosce restano dove sono.
/// </para>
/// <para>
/// Cifrata (<see cref="LibrarySeal"/>) ogni file e' cifrato e anche i nomi: cartelle e file
/// hanno un codice a caso ("3f9a...") e i nomi veri stanno solo nel manifesto, cifrato anche lui.
/// Dalla cartella si vede quanti libri e quanti file ci sono, non come si chiamano ne' cosa dicono.
/// </para>
/// <para>
/// Si scrivono solo i file cambiati (ogni scrittura e' tutto-o-niente), poi il manifesto, poi si
/// tolgono i file che non servono piu': un'interruzione lascia al massimo un file in piu'.
/// </para>
/// </summary>
public sealed partial class LibraryFolder
{
    public const string MetaFolder = ".ducknote";

    public const string PlainManifest = "libri.json";

    public const string SealedManifest = "libri.dn";

    public const string InsetFolder = "riquadri";

    public const string ExtrasFile = "altro.zip";

    public const string SealedSuffix = ".dn";

    private const string ExtrasEntry = "altro";

    /// <summary>In .ducknote, i contenuti pesanti del cestino (vedi <see cref="NoteTrash.FilesFolder"/>).</summary>
    private const string BinFolder = "cestino";

    private const string ManifestBinding = "libri";

    /// <summary>Su Linux i nomi distinguono maiuscole e minuscole; su Windows e su macOS no.</summary>
    private static readonly StringComparer Paths = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private static readonly DateTimeOffset Pinned = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly LibrarySeal? _seal;

    private LibraryManifest _manifest = new();

    private byte[]? _manifestHash;

    /// <summary>L'impronta del contenuto in chiaro di un file, e com'era il file (per accorgersi se lo cambia qualcun altro).</summary>
    private readonly record struct Known(byte[] Hash, DateTime Time, long Length);

    /// <summary>I file che questa cartella ha letto o scritto.</summary>
    private readonly Dictionary<string, Known> _known = new(Paths);

    /// <summary>Le pagine che il manifesto dice e che adesso non si leggono: restano dove sono.</summary>
    private readonly Dictionary<string, (ManifestVolume Volume, ManifestPage Page)> _held = new(StringComparer.Ordinal);

    /// <summary>
    /// Le pagine che il manifesto dice e il cui file non c'e': di solito le ha scritte un altro
    /// computer e la sincronizzazione ha portato prima l'elenco. Restano nel manifesto, col loro
    /// nome di file, finche' non arrivano (o per <see cref="WaitDays"/> giorni): toglierle vorrebbe
    /// dire toglierle anche a chi le ha scritte.
    /// </summary>
    private readonly Dictionary<string, (ManifestVolume Volume, ManifestPage Page)> _awaited = new(StringComparer.Ordinal);

    /// <summary>
    /// Di quelle in attesa, le pagine che qui c'erano gia' (spostate o rinominate altrove): si
    /// mostra il testo di prima, e per un po' non lo si scrive al posto di quello che sta arrivando.
    /// </summary>
    private readonly Dictionary<string, (byte[] Hash, DateTime Until, string Old)> _patient = new(StringComparer.Ordinal);

    /// <summary>I riquadri che una pagina mostra e che nella cartella non ci sono (ancora): la cartella del libro e l'id.</summary>
    private readonly List<(string Folder, string Id)> _awaitedInsets = [];

    /// <summary>Per quanti giorni una pagina senza file resta nel manifesto.</summary>
    private const int WaitDays = 30;

    /// <summary>Per quanti giorni, all'apertura, si dice che una pagina manca.</summary>
    private const int TellDays = 3;

    private static readonly TimeSpan Patience = TimeSpan.FromMinutes(10);

    /// <summary>La storia di ogni dato com'e' nel suo file.</summary>
    private readonly Dictionary<string, LibraryHistory> _dataHistory = new(StringComparer.Ordinal);

    /// <summary>Quello che la nota dell'app sa in piu' del file: finisce nella storia alla prossima scrittura che lo cambia.</summary>
    private readonly Dictionary<string, LibraryHistory> _learned = new(StringComparer.Ordinal);

    private readonly LibraryVersions _versions;

    private readonly List<ListedPage> _overwritten = [];

    /// <summary>Quanto si puo' ancora aspettare i file occupati, in questa lettura.</summary>
    private int _patienceMs;

    private Known _manifestFile;

    /// <summary>La storia e' gia' avanti rispetto all'ultima copia intera.</summary>
    private bool _ahead;

    private bool _swept;

    public LibraryFolder(string root, LibrarySeal? seal = null)
    {
        Root = Path.GetFullPath(root);
        _seal = seal;
        _versions = new LibraryVersions(Path.Combine(Root, MetaFolder), seal, () => Computer);
    }

    /// <summary>Chi scrive (un codice di questo computer, vedi <see cref="LibraryHistory"/>); vuoto: non si conta.</summary>
    public string Computer { get; init; } = string.Empty;

    /// <summary>Quante volte ogni computer ha cambiato la cartella.</summary>
    public LibraryHistory History { get; private set; } = new();

    /// <summary>L'ora, che le prove possono spostare.</summary>
    public Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;

    public string Root { get; }

    public bool IsSealed => _seal is not null;

    /// <summary>Il segno dell'ultima copia intera della nota scritto nel manifesto.</summary>
    public string Stamp => _manifest.Stamp;

    private string Meta => Path.Combine(Root, MetaFolder);

    private string ManifestPath => Path.Combine(Meta, IsSealed ? SealedManifest : PlainManifest);

    public static bool HasPlain(string root) => File.Exists(Path.Combine(root, MetaFolder, PlainManifest));

    public static bool HasSealed(string root) => File.Exists(Path.Combine(root, MetaFolder, SealedManifest));

    /// <summary>Il segno di una copia intera della nota (lo zip): l'impronta SHA-256 in esadecimale.</summary>
    public static string StampOf(byte[]? snapshot) =>
        snapshot is { Length: > 0 } ? Convert.ToHexStringLower(SHA256.HashData(snapshot)) : string.Empty;

    // ------------------------------------------------------------------ lettura

    /// <summary>
    /// Legge la cartella. Non scrive niente: le pagine prese dalla cartella prendono un id nuovo
    /// che resta solo se poi si scrive (<see cref="Write"/>).
    /// </summary>
    /// <param name="adopt">I file messi a mano diventano pagine; no mentre DuckNote e' aperto (possono essere pagine di un altro computer il cui manifesto non e' ancora arrivato).</param>
    /// <param name="patienceMs">Quanto aspettare in tutto i file occupati da un altro programma.</param>
    public LibraryRead Read(bool adopt = true, int patienceMs = 2500)
    {
        _manifest = new LibraryManifest();
        _manifestHash = null;
        _known.Clear();
        _held.Clear();
        _awaited.Clear();
        _patient.Clear();
        _awaitedInsets.Clear();
        _dataHistory.Clear();
        _learned.Clear();
        _patienceMs = patienceMs;
        History = new LibraryHistory();
        _ahead = false;

        if (!Directory.Exists(Root))
        {
            return LibraryRead.Nothing;
        }

        LibraryManifest? listed = null;

        if (File.Exists(ManifestPath))
        {
            byte[]? bytes = ReadFile(ManifestPath);
            byte[]? plain = bytes is null ? null : _seal is null ? bytes : _seal.Open(ManifestBinding, bytes);
            listed = plain is null ? null : LibraryManifest.Read(plain);

            if (listed is null)
            {
                return LibraryRead.Nothing with { HadManifest = true, Unreadable = true };
            }

            _manifestHash = SHA256.HashData(plain!);
            _manifestFile = Look(ManifestPath, _manifestHash);
            History = listed.History.Copy();
        }

        NoteArchive archive = new();
        LibraryManifest effective = new() { Stamp = listed?.Stamp ?? string.Empty, History = listed?.History ?? new LibraryHistory() };
        List<string> adopted = [];
        List<ListedPage> lost = [];
        List<ListedPage> held = [];

        foreach (ManifestVolume volume in listed?.Volumes ?? [])
        {
            string folder = Path.Combine(Root, volume.Folder);

            if (!Directory.Exists(folder))
            {
                ManifestVolume coming = new(volume.Id, volume.Name, volume.Folder);

                foreach (ManifestPage page in volume.Pages)
                {
                    lost.Add(new ListedPage(page.Id, page.Name, volume.Id));
                    Await(coming, page);
                }

                if (coming.Pages.Count > 0)
                {
                    effective.Volumes.Add(coming);
                }

                continue;
            }

            ManifestVolume kept = new(volume.Id, volume.Name, volume.Folder);
            effective.Volumes.Add(kept);
            archive.Volumes.Add(new ArchivedVolume(volume.Id, volume.Name));

            foreach (ManifestPage page in volume.Pages)
            {
                if (ReadContent(Path.Combine(folder, page.File), PageBinding(page.Id)) is { } xaml)
                {
                    archive.Pages.Add(new ArchivedPage(page.Id, page.Name, xaml, volume.Id));
                    kept.Pages.Add(page with { Awaited = null });
                }
                else if (File.Exists(Path.Combine(folder, page.File)))
                {
                    // c'e' ma adesso non si legge: resta nel manifesto, e il file non si tocca
                    kept.Pages.Add(page);
                    _held[page.Id] = (kept, page);
                    held.Add(new ListedPage(page.Id, page.Name, volume.Id));
                }
                else
                {
                    lost.Add(new ListedPage(page.Id, page.Name, volume.Id));
                    Await(kept, page);
                }
            }

            if (IsSealed)
            {
                foreach ((string entry, string file) in volume.Insets)
                {
                    if (ReadContent(Path.Combine(folder, file), InsetBinding(entry)) is { } inset)
                    {
                        archive.Insets.TryAdd(entry, inset);
                        kept.Insets[entry] = file;
                    }
                }
            }
            else
            {
                if (adopt)
                {
                    Adopt(kept, archive, adopted);
                }

                ReadPlainInsets(folder, archive);
            }
        }

        if (!IsSealed && adopt)
        {
            HashSet<string> taken = new(effective.Volumes.Select(volume => volume.Folder), Paths);

            foreach (string folder in LibraryDisk.Folders(Root).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                string name = Path.GetFileName(folder);

                if (LibraryDisk.Ignored(name) || taken.Contains(name) || !LibraryManifest.IsPlainName(name) || !PageFiles(folder).Any())
                {
                    continue;
                }

                ManifestVolume found = new(PageIds.Fresh(), PageIds.Clean(name), name);
                effective.Volumes.Add(found);
                archive.Volumes.Add(new ArchivedVolume(found.Id, found.Name));
                Adopt(found, archive, adopted);
                ReadPlainInsets(folder, archive);
            }
        }

        ReadData(listed, effective, archive);
        _manifest = effective;

        // una pagina che il cestino della cartella ha gia' non sta arrivando: l'hanno tolta
        foreach (string gone in _awaited.Count == 0 ? [] : Binned(archive).Where(_awaited.ContainsKey).ToList())
        {
            _awaited[gone].Volume.Pages.RemoveAll(page => page.Id == gone);
            _awaited.Remove(gone);
        }

        effective.Volumes.RemoveAll(volume => volume.Pages.Count == 0 && archive.Volumes.All(one => one.Id != volume.Id));

        if (!IsSealed)
        {
            HashSet<string> there = new(archive.Insets.Keys.Select(InsetId), StringComparer.OrdinalIgnoreCase);

            foreach (ArchivedPage page in archive.Pages)
            {
                foreach (string id in Links(page.Xaml).Where(id => !there.Contains(id)))
                {
                    _awaitedInsets.Add((Path.Combine(Root, effective.Volume(page.VolumeId)!.Folder, InsetFolder), id));
                }
            }
        }

        return new LibraryRead(listed is null && archive.Pages.Count == 0 ? null : archive, listed is not null, false, effective.Stamp, adopted, lost.Count)
        {
            LostPages = lost,
            Held = held,
            Expected = (listed?.Volumes ?? []).SelectMany(volume => volume.Pages).Where(page => page.Awaited is not null && _awaited.ContainsKey(page.Id)).Select(page => page.Id).ToHashSet(),
            JustMissed = _awaited.Where(pair => Today.DayNumber - pair.Value.Page.Awaited!.Value.DayNumber < TellDays).Select(pair => pair.Key).ToHashSet(),
            History = History.Copy(),
            Written = listed is null ? default : _manifestFile.Time,
            Listed = listed?.Volumes.Sum(volume => volume.Pages.Count) ?? 0
        };
    }

    private DateOnly Today => DateOnly.FromDateTime(Clock());

    /// <summary>Il file di una pagina non c'e': la pagina resta nel manifesto, a meno che manchi da troppo.</summary>
    private void Await(ManifestVolume volume, ManifestPage page)
    {
        DateOnly since = page.Awaited is { } known && known <= Today ? known : Today;

        if (Today.DayNumber - since.DayNumber <= WaitDays)
        {
            ManifestPage coming = page with { Awaited = since };
            volume.Pages.Add(coming);
            _awaited[page.Id] = (volume, coming);
        }
    }

    /// <summary>Le pagine che sono nel cestino della nota: tolte apposta.</summary>
    private static HashSet<string> Binned(NoteArchive archive) =>
        [.. NoteTrash.Of(archive).Items.SelectMany(item => item.Pages).Select(page => page.Id)];

    /// <summary>
    /// Una pagina che un altro manifesto non nomina ma il cui file, letto o scritto da
    /// <paramref name="before"/>, e' ancora qui com'era: chi ha scritto quel manifesto non l'aveva
    /// ancora vista. Torna in <paramref name="archive"/> e nel manifesto, col suo id e il suo file.
    /// </summary>
    /// <returns>False: il file non c'e' piu' (la pagina l'hanno tolta) o non e' piu' il suo.</returns>
    public bool Recall(string id, LibraryFolder before, NoteArchive archive, NoteArchive old)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(old);

        if (before._manifest.Page(id) is not { } was || old.Pages.Find(page => page.Id == id) is not { } page || _manifest.Page(id) is not null)
        {
            return false;
        }

        string path = Path.Combine(Root, was.Volume.Folder, was.Page.File);

        if (_known.ContainsKey(path) || _awaited.Values.Any(coming => Paths.Equals(Path.Combine(Root, coming.Volume.Folder, coming.Page.File), path))
            || _manifest.Volumes.Any(volume => volume.Id != was.Volume.Id && Paths.Equals(volume.Folder, was.Volume.Folder))
            || !before._known.TryGetValue(path, out Known known) || !File.Exists(path) || Peek(path, PageBinding(id)) is not { } xaml)
        {
            return false;
        }

        byte[] hash = SHA256.HashData(xaml);
        _known[path] = hash.AsSpan().SequenceEqual(known.Hash) ? known : Look(path, hash);

        ManifestVolume? volume = _manifest.Volume(was.Volume.Id);

        if (volume is null)
        {
            volume = new ManifestVolume(was.Volume.Id, was.Volume.Name, was.Volume.Folder);
            _manifest.Volumes.Add(volume);
        }
        else if (!Paths.Equals(volume.Folder, was.Volume.Folder))
        {
            // il libro ha cambiato cartella: la pagina ci va col prossimo salvataggio, e il file di prima si toglie
            return false;
        }

        HashSet<string> earlier = [.. old.Pages.TakeWhile(one => one.Id != id).Where(one => one.VolumeId == page.VolumeId).Select(one => one.Id)];
        volume.Pages.Insert(volume.Pages.FindLastIndex(one => earlier.Contains(one.Id)) + 1, was.Page with { Awaited = null });
        Seat(archive, volume);
        Place(archive, page with { Xaml = xaml, VolumeId = volume.Id }, earlier);

        foreach ((string entry, byte[] bytes) in NoteTrash.InsetsOf(old, page.Xaml))
        {
            archive.Insets.TryAdd(entry, bytes);
        }

        return true;
    }

    /// <summary>Il file di una pagina c'e' ancora, dove questa cartella l'aveva letto o scritto.</summary>
    public bool HasFile(string id) =>
        _manifest.Page(id) is { } listed && Path.Combine(Root, listed.Volume.Folder, listed.Page.File) is var path && _known.ContainsKey(path) && File.Exists(path);

    /// <summary>Una pagina nella nota, dopo quelle del suo libro che la precedono.</summary>
    private static void Place(NoteArchive archive, ArchivedPage page, IReadOnlySet<string> earlier)
    {
        int at = archive.Pages.FindLastIndex(one => earlier.Contains(one.Id)) + 1;

        if (at == 0 && archive.Pages.FindIndex(one => one.VolumeId == page.VolumeId) is >= 0 and int first)
        {
            at = first;
        }

        archive.Pages.Insert(at, page);
    }

    /// <summary>Il libro nella nota, al posto che gli da' il manifesto.</summary>
    private void Seat(NoteArchive archive, ManifestVolume volume)
    {
        if (archive.Volumes.Any(one => one.Id == volume.Id))
        {
            return;
        }

        HashSet<string> before = [.. _manifest.Volumes.TakeWhile(one => one.Id != volume.Id).Select(one => one.Id)];
        archive.Volumes.Insert(archive.Volumes.FindLastIndex(one => before.Contains(one.Id)) + 1, new ArchivedVolume(volume.Id, volume.Name));
    }

    /// <summary>
    /// Una pagina che adesso non si legge, o il cui file non e' ancora arrivato, si mostra com'era
    /// in un'altra copia della nota. Il suo file resta com'e' finche' la pagina non cambia, e uno
    /// che sta arrivando non trova al suo posto il testo vecchio.
    /// </summary>
    /// <param name="id">La pagina.</param>
    /// <param name="archive">La nota in cui metterla.</param>
    /// <param name="copy">L'altra copia della nota.</param>
    /// <param name="before">La cartella com'era: se il file di prima c'e' ancora, resta finche' non si scrive quello nuovo.</param>
    public bool Borrow(string id, NoteArchive archive, NoteArchive copy, LibraryFolder? before = null)
    {
        ArgumentNullException.ThrowIfNull(archive);
        ArgumentNullException.ThrowIfNull(copy);

        if ((!_held.TryGetValue(id, out (ManifestVolume Volume, ManifestPage Page) held) && !_awaited.TryGetValue(id, out held))
            || copy.Pages.FirstOrDefault(page => page.Id == id) is not { } page)
        {
            return false;
        }

        Seat(archive, held.Volume);

        Place(archive, page with { Name = held.Page.Name, VolumeId = held.Volume.Id }, held.Volume.Pages.TakeWhile(one => one.Id != id).Select(one => one.Id).ToHashSet());

        foreach ((string entry, byte[] bytes) in NoteTrash.InsetsOf(copy, page.Xaml))
        {
            archive.Insets.TryAdd(entry, bytes);
        }

        byte[] hash = SHA256.HashData(page.Xaml);

        if (_awaited.ContainsKey(id))
        {
            string old = before?._manifest.Page(id) is { } was ? Path.Combine(Root, was.Volume.Folder, was.Page.File) : string.Empty;

            if (old.Length > 0 && !_known.ContainsKey(old) && before!._known.TryGetValue(old, out Known known) && File.Exists(old))
            {
                _known[old] = known;
            }
            else
            {
                old = string.Empty;
            }

            // un'attesa cominciata ieri non finira': allora si scrive
            if (held.Page.Awaited >= Today)
            {
                // e una cominciata prima di questa lettura non ricomincia
                DateTime until = before is not null && before._patient.TryGetValue(id, out (byte[] Hash, DateTime Until, string Old) earlier) ? earlier.Until : Clock() + Patience;
                _patient[id] = (hash, until, old);
            }

            return true;
        }

        string path = Path.Combine(Root, held.Volume.Folder, held.Page.File);
        _known[path] = Look(path, hash);
        return true;
    }

    /// <summary>Qualche pagina si mostra com'era altrove, in attesa del suo file.</summary>
    public bool IsWaiting => _patient.Count > 0;

    /// <summary>
    /// Una pagina presa dalla cartella e' in realta' una del manifesto, col file spostato (uno
    /// spostamento interrotto): riprende il suo id e il suo nome.
    /// </summary>
    public void Recognise(string adopted, ListedPage page)
    {
        ArgumentNullException.ThrowIfNull(page);

        if (_awaited.Remove(page.Id, out (ManifestVolume Volume, ManifestPage Page) coming))
        {
            // il file c'e', solo in un altro posto: non si aspetta piu'
            coming.Volume.Pages.RemoveAll(one => one.Id == page.Id);
            _manifest.Volumes.RemoveAll(volume => volume == coming.Volume && volume.Pages.Count == 0);
        }

        foreach (ManifestVolume volume in _manifest.Volumes)
        {
            int at = volume.Pages.FindIndex(one => one.Id == adopted);

            if (at >= 0)
            {
                volume.Pages[at] = new ManifestPage(page.Id, page.Name, volume.Pages[at].File);
            }
        }
    }

    /// <summary>I ".xaml" della cartella che il manifesto non conosce diventano pagine, in ordine di nome.</summary>
    private void Adopt(ManifestVolume volume, NoteArchive archive, List<string> adopted)
    {
        string folder = Path.Combine(Root, volume.Folder);

        foreach (string path in PageFiles(folder).Where(path => !_known.ContainsKey(path)).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            if (ReadContent(path, string.Empty) is not { } xaml)
            {
                continue;
            }

            string file = Path.GetFileName(path);
            ManifestPage page = new(PageIds.Fresh(), PageIds.Clean(Path.GetFileNameWithoutExtension(file)), file);
            volume.Pages.Add(page);
            archive.Pages.Add(new ArchivedPage(page.Id, page.Name, xaml, volume.Id));
            adopted.Add(page.Id);
        }
    }

    private static IEnumerable<string> PageFiles(string folder) =>
        LibraryDisk.Files(folder).Where(path =>
            Path.GetFileName(path) is var name
            && name.EndsWith(LibraryNames.PageSuffix, StringComparison.OrdinalIgnoreCase)
            && !LibraryDisk.Ignored(name)
            && name.Length > LibraryNames.PageSuffix.Length);

    private void ReadPlainInsets(string folder, NoteArchive archive)
    {
        foreach (string path in LibraryDisk.Files(Path.Combine(folder, InsetFolder)))
        {
            string name = Path.GetFileName(path);

            if (LibraryManifest.IsInsetFile(name) && !archive.Insets.ContainsKey(InsetEntry(name)) && ReadContent(path, string.Empty) is { } inset)
            {
                archive.Insets[InsetEntry(name)] = inset;
            }
        }
    }

    private void ReadData(LibraryManifest? listed, LibraryManifest effective, NoteArchive archive)
    {
        if (IsSealed)
        {
            foreach ((string entry, string file) in listed?.Data ?? [])
            {
                if ((entry == ExtrasEntry || IsBinFile(entry) || NoteArchive.DataEntryNames.Contains(entry))
                    && ReadContent(Path.Combine(Meta, file), DataBinding(entry), entry) is { } bytes)
                {
                    effective.Data[entry] = file;
                    Take(archive, entry, bytes);
                }
            }

            return;
        }

        foreach (string entry in NoteArchive.DataEntryNames)
        {
            if (ReadContent(Path.Combine(Meta, entry), string.Empty, entry) is { } bytes)
            {
                Take(archive, entry, bytes);
            }
        }

        if (ReadContent(Path.Combine(Meta, ExtrasFile), string.Empty) is { } extras)
        {
            Take(archive, ExtrasEntry, extras);
        }

        foreach (string path in LibraryDisk.Files(Path.Combine(Meta, BinFolder)))
        {
            string entry = NoteTrash.FilesFolder + Path.GetFileName(path);

            if (IsBinFile(entry) && ReadContent(path, string.Empty) is { } heavy)
            {
                archive.Extras[entry] = heavy;
            }
        }
    }

    private static void Take(NoteArchive archive, string entry, byte[] bytes)
    {
        if (IsBinFile(entry))
        {
            archive.Extras[entry] = bytes;
            return;
        }

        if (entry != ExtrasEntry)
        {
            archive.SetData(entry, bytes.AsSpan().SequenceEqual(DataStory.Nothing) ? null : bytes);
            return;
        }

        foreach ((string name, byte[] extra) in UnzipExtras(bytes))
        {
            // il segno della copia intera, che una versione di prima ha preso per una voce della nota
            if (name != NoteArchive.MarkEntry)
            {
                archive.Extras[name] = extra;
            }
        }
    }

    /// <summary>Il contenuto in chiaro di un file (aperto col lucchetto, se c'e'); null se non c'e' o non si apre.</summary>
    private byte[]? ReadContent(string path, string binding, string data = "")
    {
        if (Peek(path, binding, out LibraryHistory history) is not { } plain)
        {
            return null;
        }

        _known[path] = Look(path, SHA256.HashData(plain));

        if (data.Length > 0)
        {
            _dataHistory[data] = history;
        }

        return plain;
    }

    /// <summary>Il contenuto in chiaro di un file, senza segnarselo.</summary>
    private byte[]? Peek(string path, string binding) => Peek(path, binding, out _);

    private byte[]? Peek(string path, string binding, out LibraryHistory history)
    {
        history = new LibraryHistory();

        if (ReadFile(path) is not { } bytes || (_seal is null ? bytes : _seal.Open(binding, bytes)) is not { } plain)
        {
            return null;
        }

        if (!Paths.Equals(Path.GetDirectoryName(path), Meta))
        {
            return plain;
        }

        // un dato della nota: la sua storia sta in testa al file, il resto e' il dato
        (byte[] data, history) = DataStory.Split(plain);
        return data;
    }

    /// <summary>Un file occupato (antivirus, sincronizzazione) si riprova, finche' c'e' pazienza.</summary>
    private byte[]? ReadFile(string path)
    {
        for (int wait = 60; ; wait *= 2)
        {
            try
            {
                FileInfo info = new(path);
                return info.Exists && info.Length <= NoteArchive.MaxEntryBytes ? File.ReadAllBytes(path) : null;
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                if (_patienceMs <= 0)
                {
                    return null;
                }

                int pause = Math.Min(wait, _patienceMs);
                _patienceMs -= pause;
                Thread.Sleep(pause);
            }
        }
    }

    private static Known Look(string path, byte[] hash)
    {
        try
        {
            FileInfo info = new(path);
            return info.Exists ? new Known(hash, info.LastWriteTimeUtc, info.Length) : new Known(hash, default, -1);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return new Known(hash, default, -1);
        }
    }

    /// <summary>
    /// Qualcun altro (un altro computer attraverso la sincronizzazione, un editor) ha cambiato un
    /// file dopo l'ultima lettura o scrittura di qui? Un file toccato ma uguale non conta.
    /// </summary>
    public bool ChangedOutside()
    {
        if (_manifestHash is null)
        {
            return false;
        }

        _patienceMs = 0;

        if (Differs(ManifestPath, _manifestFile, ManifestBinding, out Known manifest))
        {
            return true;
        }

        _manifestFile = manifest;

        // e' arrivato un file che l'elenco nominava gia', o un disegno che una pagina mostrava gia'
        if (_awaited.Values.Any(coming => File.Exists(Path.Combine(Root, coming.Volume.Folder, coming.Page.File)))
            || _awaitedInsets.Any(coming => LibraryDisk.Files(coming.Folder).Any(path =>
                LibraryManifest.IsInsetFile(Path.GetFileName(path)) && !_known.ContainsKey(path) && InsetId(InsetEntry(Path.GetFileName(path))).Equals(coming.Id, StringComparison.OrdinalIgnoreCase))))
        {
            return true;
        }

        Dictionary<string, string> bindings = new(Paths);

        foreach (ManifestVolume volume in _manifest.Volumes)
        {
            foreach (ManifestPage page in volume.Pages.Where(page => !_held.ContainsKey(page.Id)))
            {
                bindings[Path.Combine(Root, volume.Folder, page.File)] = PageBinding(page.Id);
            }

            foreach ((string entry, string file) in volume.Insets)
            {
                bindings[Path.Combine(Root, volume.Folder, file)] = InsetBinding(entry);
            }
        }

        foreach ((string entry, string file) in _manifest.Data)
        {
            bindings[Path.Combine(Meta, file)] = DataBinding(entry);
        }

        if (!IsSealed)
        {
            // in chiaro anche i disegni, la mappa, il calendario: arrivano per conto loro, anche dopo l'elenco
            HashSet<string> held = new(_held.Values.Select(held => Path.Combine(Root, held.Volume.Folder, held.Page.File)), Paths);

            // la mappa, il calendario o il cestino che qui non c'era ancora
            if (NoteArchive.DataEntryNames.Append(ExtrasFile).Select(entry => Path.Combine(Meta, entry)).Any(path => !_known.ContainsKey(path) && File.Exists(path)))
            {
                return true;
            }

            foreach (string path in _known.Keys.Where(path => !held.Contains(path)))
            {
                bindings.TryAdd(path, string.Empty);
            }
        }

        foreach ((string path, string binding) in bindings)
        {
            if (_known.TryGetValue(path, out Known known))
            {
                if (Differs(path, known, binding, out Known now))
                {
                    return true;
                }

                _known[path] = now;
            }
        }

        return false;
    }

    private bool Differs(string path, Known known, string binding, out Known now)
    {
        now = Look(path, known.Hash);

        // sparito o illeggibile in questo momento: non si sa ancora, si riguarda la prossima volta
        if (now.Length < 0 || (now.Time == known.Time && now.Length == known.Length) || Peek(path, binding) is not { } plain)
        {
            now = known;
            return false;
        }

        return !SHA256.HashData(plain).AsSpan().SequenceEqual(known.Hash);
    }

    // ------------------------------------------------------------------ scrittura

    private sealed record Target(string Path, string Binding, byte[] Content, string? Previous, string Page = "", string Inset = "", string Data = "")
    {
        public byte[] Hash { get; } = SHA256.HashData(Content);
    }

    /// <summary>
    /// Scrive la nota nella cartella: solo i file cambiati, poi il manifesto, poi via quelli che
    /// non servono piu'. <paramref name="stamp"/>: il segno della copia intera appena scritta
    /// (null: resta quello di prima). Un errore del disco arriva a chi scrive; quello che era
    /// gia' scritto resta, e la volta dopo si riprende da li'.
    /// </summary>
    /// <param name="archive">La nota.</param>
    /// <param name="stamp">Il segno della copia intera appena scritta.</param>
    /// <param name="keep">Di ogni pagina che cambia si tiene la versione di prima, per questo motivo (null: come mentre si scrive).</param>
    public void Write(NoteArchive archive, string? stamp = null, VersionReason? keep = null)
    {
        ArgumentNullException.ThrowIfNull(archive);
        // prima di toccare un file: quello che non si rileggerebbe non si scrive
        archive.CheckLimits();
        archive.KeepInVolumes();
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Meta);
        LibraryDisk.Hide(Meta);

        if (Swaps(archive))
        {
            // due pagine (o due libri) si scambiano il nome: prima un nome di passaggio, col suo
            // manifesto, poi quello vero. Cosi' in nessun momento un file sta sopra a un altro
            HashSet<string> passing = [];
            Write(archive, stamp, keep, careful: true, passing);
            Write(archive, stamp, keep, careful: false, passing);
        }
        else
        {
            Write(archive, stamp, keep, careful: false, []);
        }

        if (!_swept)
        {
            _swept = true;
            _versions.Sweep(archive.Pages.Select(page => page.Id).Concat(_held.Keys).Concat(_awaited.Keys)
                .Concat(NoteTrash.Of(archive).Items.SelectMany(item => item.Pages).Select(page => page.Id)), Clock());
        }
    }

    /// <summary>Qualche pagina o libro vuole il nome che adesso ha un altro.</summary>
    private bool Swaps(NoteArchive archive)
    {
        if (IsSealed || _manifest.Volumes.Count == 0)
        {
            return false;
        }

        Dictionary<string, string> folders = new(StringComparer.OrdinalIgnoreCase);
        Dictionary<string, Dictionary<string, string>> files = new(StringComparer.Ordinal);

        foreach (ManifestVolume volume in _manifest.Volumes)
        {
            folders[volume.Folder] = volume.Id;
            files[volume.Id] = volume.Pages.DistinctBy(page => page.File, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(page => page.File, page => page.Id, StringComparer.OrdinalIgnoreCase);
        }

        foreach (ArchivedVolume volume in archive.Volumes)
        {
            string wanted = LibraryNames.Volume(volume.Name);

            if (!(_manifest.Volume(volume.Id)?.Folder is { } given && LibraryNames.Fits(given, wanted))
                && folders.TryGetValue(wanted, out string? owner) && owner != volume.Id)
            {
                return true;
            }
        }

        foreach (ArchivedPage page in archive.Pages)
        {
            string wanted = LibraryNames.Page(page.Name);
            (ManifestVolume Volume, ManifestPage Page)? before = _manifest.Page(page.Id);

            if (!(before is { } was && was.Volume.Id == page.VolumeId && LibraryNames.Fits(Path.GetFileNameWithoutExtension(was.Page.File), wanted))
                && files.GetValueOrDefault(page.VolumeId)?.TryGetValue(wanted + LibraryNames.PageSuffix, out string? owner) == true && owner != page.Id)
            {
                return true;
            }
        }

        return false;
    }

    private void Write(NoteArchive archive, string? stamp, VersionReason? keep, bool careful, HashSet<string> passing)
    {
        LibraryManifest next = new() { Stamp = stamp ?? _manifest.Stamp };
        HashSet<string> mine = [.. archive.Pages.Select(page => page.Id)];

        // qui l'hanno tolta mentre la si aspettava
        foreach (string gone in _awaited.Count == 0 ? [] : Binned(archive).Where(id => !mine.Contains(id)).ToList())
        {
            _awaited.Remove(gone);
            _patient.Remove(gone);
        }

        List<(ManifestVolume Volume, ManifestPage Page)> absent = [.. _held.Values.Concat(_awaited.Values).Where(one => !mine.Contains(one.Page.Id))];
        Dictionary<string, string> folders = PlanFolders(archive, careful, passing);
        Dictionary<string, List<string>> owners = InsetOwners(archive);
        HashSet<string> codes = new(_manifest.Codes(), StringComparer.Ordinal);
        List<Target> targets = [];

        foreach (ArchivedVolume volume in archive.Volumes)
        {
            ManifestVolume written = new(volume.Id, PageIds.Clean(volume.Name), folders[volume.Id]);
            next.Volumes.Add(written);
            string folder = Path.Combine(Root, written.Folder);
            Directory.CreateDirectory(folder);
            NameTable files = PageTable(folder);

            // il nome di un file che sta arrivando e' gia' preso
            foreach ((_, ManifestPage coming) in absent.Where(one => one.Volume.Id == volume.Id))
            {
                files.Reserve(Path.GetFileNameWithoutExtension(coming.File));
            }

            List<ArchivedPage> pages = [.. archive.Pages.Where(page => page.VolumeId == volume.Id)];
            Dictionary<string, string> chosen = new(StringComparer.Ordinal);

            // prima le pagine che erano gia' in questo libro: tengono il loro file
            foreach (ArchivedPage page in pages.OrderBy(page => _manifest.Page(page.Id)?.Volume.Id == volume.Id ? 0 : 1))
            {
                string? given = _manifest.Page(page.Id)?.Page.File;

                if (IsSealed)
                {
                    chosen[page.Id] = given ?? FreshCode(codes, folder, SealedSuffix);
                }
                else if (given is not null && (careful || !passing.Contains(page.Id)) && files.TryKeep(Path.GetFileNameWithoutExtension(given), LibraryNames.Page(page.Name)))
                {
                    chosen[page.Id] = given;
                }
            }

            if (careful)
            {
                foreach (string path in _known.Keys.Where(path => Paths.Equals(Path.GetDirectoryName(path), folder)))
                {
                    files.Reserve(Path.GetFileNameWithoutExtension(path));
                }

                passing.UnionWith(pages.Where(page => !chosen.ContainsKey(page.Id)).Select(page => page.Id));
            }

            foreach (ArchivedPage page in pages)
            {
                string file = chosen.TryGetValue(page.Id, out string? kept) ? kept : files.Take(LibraryNames.Page(page.Name)) + LibraryNames.PageSuffix;
                Target target = new(Path.Combine(folder, file), PageBinding(page.Id), page.Xaml, PreviousPath(page.Id), Page: page.Id);
                targets.Add(target);
                written.Pages.Add(new ManifestPage(page.Id, PageIds.Clean(page.Name), file, IsComing(target) ? _awaited[page.Id].Page.Awaited : null));
            }

            // le pagine che adesso non si leggono, o che stanno arrivando, restano dove sono e nel manifesto
            foreach ((_, ManifestPage page) in absent.Where(one => one.Volume.Id == volume.Id))
            {
                HashSet<string> earlier = [.. _manifest.Volume(volume.Id)?.Pages.TakeWhile(one => one.Id != page.Id).Select(one => one.Id) ?? []];
                written.Pages.Insert(written.Pages.FindLastIndex(one => earlier.Contains(one.Id)) + 1, page);
            }

            foreach ((string entry, byte[] bytes) in archive.Insets.Where(pair => LibraryManifest.IsInsetEntry(pair.Key)
                && owners.TryGetValue(pair.Key, out List<string>? owner) && owner.Contains(volume.Id)))
            {
                if (IsSealed)
                {
                    string file = _manifest.Volume(volume.Id)?.Insets.GetValueOrDefault(entry) ?? FreshCode(codes, folder, SealedSuffix);
                    written.Insets[entry] = file;
                    targets.Add(new Target(Path.Combine(folder, file), InsetBinding(entry), bytes, null, Inset: entry));
                }
                else
                {
                    targets.Add(new Target(Path.Combine(folder, InsetFolder, entry[(InsetFolder.Length + 1)..]), string.Empty, bytes, null, Inset: entry));
                }
            }
        }

        foreach (string entry in NoteArchive.DataEntryNames)
        {
            if (archive.DataOf(entry) is { } bytes)
            {
                targets.Add(DataTarget(next, entry, bytes, codes, entry) with { Data = entry });
            }
            else if (_dataHistory.TryGetValue(entry, out LibraryHistory? had) && !had.IsEmpty)
            {
                // tolto: resta il file con la sola storia, che l'altro computer distingue da uno non arrivato
                targets.Add(DataTarget(next, entry, DataStory.Nothing, codes, entry) with { Data = entry });
            }
        }

        // i contenuti pesanti del cestino, un file ciascuno: insieme passerebbero la misura di una voce
        foreach ((string entry, byte[] bytes) in archive.Extras.Where(pair => IsBinFile(pair.Key)))
        {
            targets.Add(DataTarget(next, entry, bytes, codes, entry.Replace('/', Path.DirectorySeparatorChar)));
        }

        Dictionary<string, byte[]> others = archive.Extras.Where(pair => !IsBinFile(pair.Key)).ToDictionary(StringComparer.Ordinal);

        if (others.Count > 0)
        {
            targets.Add(DataTarget(next, ExtrasEntry, ZipExtras(others), codes, ExtrasFile));
        }

        foreach (IGrouping<string, (ManifestVolume Volume, ManifestPage Page)> left in absent.GroupBy(one => one.Volume.Id).Where(left => next.Volume(left.Key) is null))
        {
            ManifestVolume volume = new(left.Key, left.First().Volume.Name, left.First().Volume.Folder);
            volume.Pages.AddRange(left.Select(one => one.Page));
            next.Volumes.Add(volume);
        }

        foreach (Target target in targets)
        {
            Move(target);
        }

        bool changed = !_manifest.Contents().AsSpan().SequenceEqual(next.Contents()) || targets.Any(target => !IsWritten(target));

        // la storia va avanti prima di scrivere: una scrittura interrotta e' comunque un cambiamento
        if (changed && !_ahead && Computer.Length > 0)
        {
            History.Bump(Computer);
            _ahead = true;
        }

        next.History = History.Copy();

        if (changed)
        {
            Remember(targets, archive, keep);
        }

        foreach (Target target in targets.Where(target => target.Data.Length > 0))
        {
            // un dato uguale a quello del file ne ha anche la storia; uno nuovo contiene tutto quello che si sapeva
            if (!IsWritten(target))
            {
                Step(target.Data);
            }
        }

        foreach (Target target in targets)
        {
            Put(target);
        }

        WriteManifest(next);
        RemoveStale(targets);
        Tidy(next);
        _manifest = next;
        Follow(_held);
        Follow(_awaited);

        if (stamp is not null)
        {
            // la copia intera sa tutto quello che sa la cartella: il prossimo cambiamento e' nuovo
            _ahead = false;
        }
    }

    /// <summary>Le pagine che restano solo nel manifesto seguono il loro libro in quello nuovo.</summary>
    private void Follow(Dictionary<string, (ManifestVolume Volume, ManifestPage Page)> pages)
    {
        foreach ((string id, (ManifestVolume volume, ManifestPage page)) in pages.ToList())
        {
            pages[id] = (_manifest.Page(id)?.Volume ?? _manifest.Volume(volume.Id) ?? volume, page);
        }
    }

    /// <summary>
    /// La cartella non si e' scritta (o non tutta) ma la copia intera si': la storia va avanti lo
    /// stesso, cosi' alla prossima apertura vale la copia.
    /// </summary>
    public void Advance(NoteArchive archive)
    {
        ArgumentNullException.ThrowIfNull(archive);

        if (Computer.Length > 0 && !_ahead)
        {
            History.Bump(Computer);
            _ahead = true;
        }

        foreach (string entry in NoteArchive.DataEntryNames)
        {
            string path = Path.Combine(Meta, IsSealed ? _manifest.Data.GetValueOrDefault(entry) ?? entry : entry);
            byte[]? now = archive.DataOf(entry);

            if (now is null ? _dataHistory.ContainsKey(entry) : !_known.TryGetValue(path, out Known known) || !SHA256.HashData(now).AsSpan().SequenceEqual(known.Hash))
            {
                Step(entry);
            }
        }
    }

    /// <summary>Un dato cambia: la sua storia contiene quella del file, quello che si era saputo, e un passo in piu'.</summary>
    private void Step(string entry)
    {
        LibraryHistory history = DataHistory(entry);

        if (Computer.Length > 0)
        {
            history.Bump(Computer);
        }

        _dataHistory[entry] = history;
    }

    /// <summary>La storia di un dato com'e' nel suo file; vuota se non ne ha una (l'ha scritto una versione di prima).</summary>
    public LibraryHistory FileHistory(string entry) => _dataHistory.GetValueOrDefault(entry)?.Copy() ?? new LibraryHistory();

    /// <summary>La storia di un dato: quella del file, e quello che nel frattempo si e' unito (i conti non tornano mai indietro).</summary>
    public LibraryHistory DataHistory(string entry)
    {
        LibraryHistory history = FileHistory(entry);
        history.Take(_learned.GetValueOrDefault(entry) ?? new LibraryHistory());
        return history;
    }

    /// <summary>Le storie di tutti i dati che ne hanno una.</summary>
    public Dictionary<string, LibraryHistory> DataHistories() =>
        NoteArchive.DataEntryNames.Select(entry => (entry, History: DataHistory(entry))).Where(pair => !pair.History.IsEmpty).ToDictionary(pair => pair.entry, pair => pair.History);

    /// <summary>Dopo un'unione con un'altra copia della nota: la storia contiene anche la sua.</summary>
    public void Learn(LibraryHistory other) => History.Take(other);

    /// <summary>Lo stesso per un dato: quello che si scrivera' contiene anche l'altro.</summary>
    public void Learn(string entry, LibraryHistory other)
    {
        LibraryHistory history = _learned.GetValueOrDefault(entry) ?? new LibraryHistory();
        history.Take(other);
        _learned[entry] = history;
    }

    /// <summary>La pagina aspetta il suo file e qui nessuno l'ha cambiata: per ora non si scrive.</summary>
    private bool IsComing(Target target) =>
        _awaited.TryGetValue(target.Page, out (ManifestVolume Volume, ManifestPage Page) coming)
        && _patient.TryGetValue(target.Page, out (byte[] Hash, DateTime Until, string Old) shown)
        && Paths.Equals(Path.Combine(Root, coming.Volume.Folder, coming.Page.File), target.Path)
        && shown.Hash.AsSpan().SequenceEqual(target.Hash) && Clock() < shown.Until;

    private bool IsWritten(Target target) => IsComing(target) ||
        _known.TryGetValue(target.Path, out Known was) && was.Hash.AsSpan().SequenceEqual(target.Hash) && File.Exists(target.Path);

    private static bool IsBinFile(string entry) => BinFile().IsMatch(entry);

    [GeneratedRegex("^cestino/[0-9a-f]{24}$")]
    private static partial Regex BinFile();

    // ------------------------------------------------------------------ versioni precedenti

    /// <summary>
    /// Le pagine che adesso si sono trovate cambiate da qualcun altro proprio mentre si scriveva
    /// sopra (la loro versione e' fra le precedenti). Chi legge l'elenco lo svuota.
    /// </summary>
    public IReadOnlyList<ListedPage> TakeOverwritten()
    {
        ListedPage[] taken = [.. _overwritten];
        _overwritten.Clear();
        return taken;
    }

    /// <summary>
    /// Prima di scrivere sopra a una pagina, com'era sul disco va fra le versioni precedenti. Un
    /// problema qui non ferma il salvataggio.
    /// </summary>
    private void Remember(List<Target> targets, NoteArchive archive, VersionReason? keep)
    {
        Dictionary<string, string> insetsOnDisk = InsetFiles();
        Dictionary<string, byte[]> nextInsets = new(StringComparer.Ordinal);

        foreach (Target target in targets.Where(target => target.Inset.Length > 0))
        {
            nextInsets.TryAdd(target.Inset, target.Hash);
        }

        HashSet<string> changedInsets = [.. insetsOnDisk.Where(pair => !(nextInsets.TryGetValue(pair.Key, out byte[]? hash)
            && _known.TryGetValue(pair.Value, out Known known) && known.Hash.AsSpan().SequenceEqual(hash))).Select(pair => pair.Key)];
        _patienceMs = 0;

        foreach (Target target in targets.Where(target => target.Page.Length > 0))
        {
            bool textSame = IsWritten(target);

            if (textSame && (changedInsets.Count == 0 || !Shows(target.Content, changedInsets)))
            {
                continue;
            }

            try
            {
                Remember(target, archive, keep, insetsOnDisk, changedInsets);
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                // disco pieno, cartella delle versioni non scrivibile: la nota si salva lo stesso
            }
        }
    }

    private void Remember(Target target, NoteArchive archive, VersionReason? keep, Dictionary<string, string> insetsOnDisk, HashSet<string> changedInsets)
    {
        if (_manifest.Page(target.Page) is not { } before || !File.Exists(target.Path) || !_known.TryGetValue(target.Path, out Known known))
        {
            return;
        }

        if (Peek(target.Path, target.Binding) is not { } old)
        {
            // un file che non si apre non si butta: resta accanto, con un nome che DuckNote salta
            if (_held.ContainsKey(target.Page))
            {
                LibraryDisk.SetAside(target.Path);
            }

            return;
        }

        bool outside = !SHA256.HashData(old).AsSpan().SequenceEqual(known.Hash);

        if (outside && SHA256.HashData(old).AsSpan().SequenceEqual(target.Hash))
        {
            _known[target.Path] = Look(target.Path, target.Hash);
            return;
        }

        Dictionary<string, byte[]> insets = new(StringComparer.Ordinal);

        foreach (string entry in Links(old).SelectMany(id => insetsOnDisk.Keys.Where(entry => InsetId(entry).Equals(id, StringComparison.OrdinalIgnoreCase))).Distinct())
        {
            if (Peek(insetsOnDisk[entry], InsetBinding(entry)) is { } bytes)
            {
                insets[entry] = bytes;
            }
        }

        HashSet<string> shown = [.. Links(target.Content)];
        // un pezzo grosso che sparisce, o una foto: si tiene anche se l'ultima versione e' di poco fa
        bool shrunk = old.Length - target.Content.Length > 600 && target.Content.Length < old.Length * 0.7;
        bool dropped = insets.Keys.Any(entry => !shown.Contains(InsetId(entry)));
        VersionReason reason = outside ? VersionReason.Outside : keep ?? VersionReason.Edited;
        DateTime when = File.GetLastWriteTimeUtc(target.Path);

        bool kept = _versions.Record(target.Page, before.Page.Name, old, when, insets, archive, reason, outside || keep is not null || shrunk || dropped, Clock());

        if (outside)
        {
            _overwritten.Add(new ListedPage(target.Page, before.Page.Name, before.Volume.Id));
        }

        if (!kept)
        {
            foreach ((string entry, byte[] bytes) in insets.Where(pair => changedInsets.Contains(pair.Key)))
            {
                _versions.KeepInset(target.Page, entry, bytes);
            }
        }
    }

    /// <summary>I riquadri che la cartella ha sul disco: voce e file.</summary>
    private Dictionary<string, string> InsetFiles()
    {
        Dictionary<string, string> files = new(StringComparer.Ordinal);

        if (IsSealed)
        {
            foreach (ManifestVolume volume in _manifest.Volumes)
            {
                foreach ((string entry, string file) in volume.Insets)
                {
                    files.TryAdd(entry, Path.Combine(Root, volume.Folder, file));
                }
            }

            return files;
        }

        foreach (string path in _known.Keys)
        {
            if (Path.GetFileName(Path.GetDirectoryName(path)) == InsetFolder && LibraryManifest.IsInsetFile(Path.GetFileName(path)))
            {
                files.TryAdd(InsetEntry(Path.GetFileName(path)), path);
            }
        }

        return files;
    }

    private static string InsetId(string entry)
    {
        string name = entry[(entry.IndexOf('/') + 1)..];
        int dot = name.IndexOf('.');
        return dot < 0 ? name : name[..dot];
    }

    private static IEnumerable<string> Links(byte[] xaml) =>
        xaml.AsSpan().IndexOf("ducknote://riquadro/"u8) < 0
            ? []
            : InsetLink().Matches(Encoding.UTF8.GetString(xaml)).Select(link => link.Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase);

    private static bool Shows(byte[] xaml, HashSet<string> entries)
    {
        HashSet<string> ids = new(entries.Select(InsetId), StringComparer.OrdinalIgnoreCase);
        return Links(xaml).Any(ids.Contains);
    }

    /// <summary>Le versioni precedenti di una pagina, dalla piu' recente.</summary>
    public IReadOnlyList<PageVersion> Versions(string page) => _versions.List(page);

    /// <summary>Una versione precedente, coi suoi riquadri; null se non c'e' piu'.</summary>
    public TrashedPage? Version(string page, string key, NoteArchive now) => _versions.Take(page, key, now);

    /// <summary>Questo testo e' gia' fra le versioni precedenti della pagina.</summary>
    public bool KnowsVersion(string page, byte[] xaml) => _versions.Knows(page, xaml);

    /// <summary>Tiene una versione che non viene dal file (quella di un altro computer, quella che si sta per sostituire).</summary>
    public void KeepVersion(string page, string name, byte[] xaml, DateTime when, IReadOnlyDictionary<string, byte[]> insets, NoteArchive now, VersionReason reason)
    {
        try
        {
            Directory.CreateDirectory(Meta);
            LibraryDisk.Hide(Meta);
            _versions.Record(page, name, xaml, when, insets, now, reason, force: true, Clock());
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Le versioni passano a un'altra cartella (si attiva o si toglie la cassaforte).</summary>
    public void CopyVersionsTo(LibraryFolder other)
    {
        ArgumentNullException.ThrowIfNull(other);
        _versions.CopyTo(other._versions);

        // i file messi da parte perche' non si aprivano se ne vanno con questa cartella: se adesso si
        // leggono, il loro testo passa fra le versioni della pagina
        foreach (ManifestVolume volume in _manifest.Volumes)
        {
            foreach (string aside in LibraryDisk.Files(Path.Combine(Root, volume.Folder)).Where(LibraryDisk.IsAside))
            {
                string file = Path.GetFileName(LibraryDisk.BeforeAside(aside));

                if (volume.Pages.Find(page => Paths.Equals(page.File, file)) is { } page && Peek(aside, PageBinding(page.Id)) is { Length: > 0 } xaml && xaml[0] == '<')
                {
                    other.KeepVersion(page.Id, page.Name, xaml, File.GetLastWriteTimeUtc(aside), new Dictionary<string, byte[]>(), new NoteArchive(), VersionReason.Outside);
                }
            }
        }
    }

    /// <summary>Le versioni in chiaro rimaste accanto a una cartella cifrata.</summary>
    public static void RemovePlainVersions(string root, Action<string> remove) =>
        new LibraryVersions(Path.Combine(root, MetaFolder), null, () => string.Empty).Remove(remove);

    /// <summary>
    /// Riscrive tutti i file, anche quelli uguali: dopo un cambio di chiave (<see cref="LibrarySeal"/>
    /// nuovo) ogni file passa alla chiave nuova. Stessi nomi, quindi niente da togliere.
    /// </summary>
    public void Rewrite(NoteArchive archive)
    {
        _known.Clear();
        _manifestHash = null;
        Write(archive);
        // e le versioni precedenti, che si aprono con la chiave vecchia e si chiudono con la nuova
        _versions.CopyTo(_versions);
    }

    /// <summary>
    /// Rilegge la cartella da capo e la confronta con la nota: solo se torna uguale (le pagine
    /// messe a mano nel frattempo a parte) si puo' togliere quello che c'era prima.
    /// </summary>
    public bool Verify(NoteArchive archive)
    {
        LibraryFolder check = new(Root, _seal);
        LibraryRead read = check.Read();

        if (read.Archive is not { } back || read.LostPages.Any(page => archive.Pages.Any(mine => mine.Id == page.Id)) || read.Held.Count > 0 || read.Unreadable)
        {
            return false;
        }

        back.Pages.RemoveAll(page => read.Adopted.Contains(page.Id));
        back.Volumes.RemoveAll(volume => back.Pages.All(page => page.VolumeId != volume.Id) && archive.Volumes.All(mine => mine.Id != volume.Id));
        return back.SameContent(Grouped(archive));
    }

    /// <summary>La nota con le pagine in ordine di libro, come la cartella le rilegge.</summary>
    public static NoteArchive Grouped(NoteArchive archive)
    {
        NoteArchive grouped = new();
        grouped.Volumes.AddRange(archive.Volumes.Select(volume => volume with { Name = PageIds.Clean(volume.Name) }));
        grouped.Pages.AddRange(archive.Volumes.SelectMany(volume => archive.Pages.Where(page => page.VolumeId == volume.Id))
            .Select(page => page with { Name = PageIds.Clean(page.Name) }));

        foreach ((string entry, byte[] bytes) in archive.Insets.Where(pair => LibraryManifest.IsInsetEntry(pair.Key)))
        {
            grouped.Insets[entry] = bytes;
        }

        foreach (string entry in NoteArchive.DataEntryNames)
        {
            grouped.SetData(entry, archive.DataOf(entry));
        }

        foreach ((string entry, byte[] bytes) in archive.Extras)
        {
            grouped.Extras[entry] = bytes;
        }

        return grouped;
    }

    /// <summary>
    /// Le cartelle dei libri. Cifrate: il codice che avevano, o uno nuovo. In chiaro: il nome del
    /// libro, tenendo quello che aveva se va ancora bene; un libro rinominato sposta la cartella.
    /// I nomi gia' presi da cartelle che DuckNote non conosce non si toccano.
    /// </summary>
    private Dictionary<string, string> PlanFolders(NoteArchive archive, bool careful, HashSet<string> passing)
    {
        Dictionary<string, string> chosen = new(StringComparer.Ordinal);

        if (IsSealed)
        {
            HashSet<string> codes = new(_manifest.Codes(), StringComparer.Ordinal);

            foreach (ArchivedVolume volume in archive.Volumes)
            {
                chosen[volume.Id] = _manifest.Volume(volume.Id)?.Folder ?? FreshCode(codes, Root, string.Empty);
            }

            return chosen;
        }

        NameTable table = new();
        // le cartelle dei libri che restano per una pagina illeggibile o in arrivo non sono libere
        HashSet<string> kept = [.. _held.Values.Concat(_awaited.Values).Select(one => one.Volume.Id).Where(id => archive.Volumes.All(mine => mine.Id != id))];
        HashSet<string> ours = new(_manifest.Volumes.Where(volume => !kept.Contains(volume.Id)).Select(volume => volume.Folder), Paths);

        foreach (ManifestVolume volume in _manifest.Volumes.Where(volume => kept.Contains(volume.Id)))
        {
            table.Reserve(volume.Folder);
        }

        foreach (string entry in LibraryDisk.Folders(Root).Concat(LibraryDisk.Files(Root)))
        {
            if (!ours.Contains(Path.GetFileName(entry)))
            {
                table.Reserve(Path.GetFileName(entry));
            }
        }

        foreach (ArchivedVolume volume in archive.Volumes)
        {
            if (_manifest.Volume(volume.Id)?.Folder is { } given && (careful || !passing.Contains(volume.Id)) && table.TryKeep(given, LibraryNames.Volume(volume.Name)))
            {
                chosen[volume.Id] = given;
            }
        }

        if (careful)
        {
            foreach (ManifestVolume volume in _manifest.Volumes)
            {
                table.Reserve(volume.Folder);
            }

            passing.UnionWith(archive.Volumes.Where(volume => !chosen.ContainsKey(volume.Id)).Select(volume => volume.Id));
        }

        foreach (ArchivedVolume volume in archive.Volumes)
        {
            if (!chosen.ContainsKey(volume.Id))
            {
                chosen[volume.Id] = table.Take(LibraryNames.Volume(volume.Name));
            }

            if (_manifest.Volume(volume.Id) is { } before && before.Folder != chosen[volume.Id])
            {
                MoveFolder(before, chosen[volume.Id]);
            }
        }

        return chosen;
    }

    /// <summary>
    /// Un libro rinominato: la cartella si sposta intera. Se non si puo' (un file aperto) le
    /// pagine si scrivono nella cartella nuova e la vecchia si svuota dopo.
    /// </summary>
    private void MoveFolder(ManifestVolume before, string folder)
    {
        string from = Path.Combine(Root, before.Folder);
        string to = Path.Combine(Root, folder);

        if (!Directory.Exists(from))
        {
            return;
        }

        bool caseOnly = string.Equals(from, to, StringComparison.OrdinalIgnoreCase);

        try
        {
            if (caseOnly)
            {
                string between = from + ".rinomina";
                Directory.Move(from, between);
                Directory.Move(between, to);
            }
            else if (!Directory.Exists(to) && !File.Exists(to))
            {
                Directory.Move(from, to);
            }
            else
            {
                return;
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return;
        }

        string prefix = from + Path.DirectorySeparatorChar;

        foreach (string path in _known.Keys.Where(path => path.StartsWith(prefix, StringComparison.Ordinal)).ToList())
        {
            Known hash = _known[path];
            _known.Remove(path);
            _known[Path.Combine(to, path[prefix.Length..])] = hash;
        }

        before.Folder = folder;
    }

    /// <summary>I nomi delle pagine in una cartella: i ".xaml" che DuckNote non conosce restano loro.</summary>
    private NameTable PageTable(string folder)
    {
        NameTable table = new();

        if (IsSealed)
        {
            return table;
        }

        foreach (string path in PageFiles(folder))
        {
            if (!_known.ContainsKey(path))
            {
                table.Reserve(Path.GetFileNameWithoutExtension(path));
            }
        }

        return table;
    }

    private string? PreviousPath(string pageId) =>
        _manifest.Page(pageId) is { } before ? Path.Combine(Root, before.Volume.Folder, before.Page.File) : null;

    private Target DataTarget(LibraryManifest next, string entry, byte[] bytes, HashSet<string> codes, string plainName)
    {
        if (!IsSealed)
        {
            return new Target(Path.Combine(Meta, plainName), string.Empty, bytes, null);
        }

        string file = _manifest.Data.GetValueOrDefault(entry) ?? FreshCode(codes, Meta, SealedSuffix);
        next.Data[entry] = file;
        return new Target(Path.Combine(Meta, file), DataBinding(entry), bytes, null);
    }

    /// <summary>
    /// I riquadri vanno nel libro delle pagine che li mostrano (in tutti, se due libri mostrano
    /// lo stesso); uno che nessuna pagina mostra va nel primo libro, per non perderlo.
    /// </summary>
    private static Dictionary<string, List<string>> InsetOwners(NoteArchive archive)
    {
        Dictionary<string, List<string>> byId = new(StringComparer.OrdinalIgnoreCase);

        foreach (string entry in archive.Insets.Keys)
        {
            string name = entry[(entry.IndexOf('/') + 1)..];
            string id = name.Contains('.') ? name[..name.IndexOf('.')] : name;

            if (!byId.TryGetValue(id, out List<string>? entries))
            {
                byId[id] = entries = [];
            }

            entries.Add(entry);
        }

        Dictionary<string, List<string>> owners = new(StringComparer.Ordinal);

        foreach (ArchivedPage page in archive.Pages)
        {
            foreach (Match link in InsetLink().Matches(Encoding.UTF8.GetString(page.Xaml)))
            {
                foreach (string entry in byId.GetValueOrDefault(link.Groups[1].Value) ?? [])
                {
                    if (!owners.TryGetValue(entry, out List<string>? volumes))
                    {
                        owners[entry] = volumes = [];
                    }

                    if (!volumes.Contains(page.VolumeId))
                    {
                        volumes.Add(page.VolumeId);
                    }
                }
            }
        }

        if (archive.Volumes.Count > 0)
        {
            foreach (string entry in archive.Insets.Keys.Where(entry => !owners.ContainsKey(entry)))
            {
                owners[entry] = [archive.Volumes[0].Id];
            }
        }

        return owners;
    }

    [GeneratedRegex("ducknote://riquadro/([A-Za-z0-9]{1,32})", RegexOptions.IgnoreCase)]
    private static partial Regex InsetLink();

    /// <summary>Una pagina rinominata o spostata in un altro libro: il file si sposta, non si riscrive.</summary>
    private void Move(Target target)
    {
        if (target.Previous is not { } from || from == target.Path || !_known.TryGetValue(from, out Known hash) || !File.Exists(from) || _held.ContainsKey(target.Page))
        {
            return;
        }

        bool caseOnly = string.Equals(from, target.Path, StringComparison.OrdinalIgnoreCase);

        if (!caseOnly && File.Exists(target.Path))
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target.Path)!);

            if (caseOnly)
            {
                string between = from + ".rinomina.tmp";
                File.Move(from, between);
                File.Move(between, target.Path);
            }
            else
            {
                File.Move(from, target.Path);
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return;
        }

        _known.Remove(from);
        _known[target.Path] = Look(target.Path, hash.Hash) is var moved && moved.Time == hash.Time ? moved : hash;
    }

    private void Put(Target target)
    {
        if (IsWritten(target))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target.Path)!);
        byte[] content = target.Data.Length > 0 && _dataHistory.TryGetValue(target.Data, out LibraryHistory? history) ? DataStory.Join(history, target.Content) : target.Content;
        LibraryDisk.WriteAtomically(target.Path, _seal is null ? content : _seal.Close(target.Binding, content));
        _known[target.Path] = Look(target.Path, target.Hash);
        _held.Remove(target.Page);
        _awaited.Remove(target.Page);
        _patient.Remove(target.Page);
    }

    private void WriteManifest(LibraryManifest next)
    {
        byte[] json = next.Write();
        byte[] hash = SHA256.HashData(json);

        if (_manifestHash is not null && _manifestHash.AsSpan().SequenceEqual(hash) && File.Exists(ManifestPath))
        {
            return;
        }

        LibraryDisk.WriteAtomically(ManifestPath, _seal is null ? json : _seal.Close(ManifestBinding, json));
        _manifestHash = hash;
        _manifestFile = Look(ManifestPath, hash);
    }

    /// <summary>Via i file che la nota non ha piu' (pagine tolte, rinominate senza spostare, riquadri tolti).</summary>
    private void RemoveStale(List<Target> targets)
    {
        // il file di prima di una pagina che aspetta quello nuovo resta: per ora il suo testo e' solo li'
        HashSet<string> live = new(targets.Select(target => target.Path).Concat(_patient.Values.Select(shown => shown.Old)), Paths);

        foreach (string path in _known.Keys.Where(path => !live.Contains(path)).ToList())
        {
            try
            {
                File.Delete(path);
                _known.Remove(path);
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                // resta da togliere: la prossima scrittura riprova
            }
        }
    }

    /// <summary>Le cartelle rimaste vuote (libri tolti o rinominati, riquadri finiti) si tolgono.</summary>
    private void Tidy(LibraryManifest next)
    {
        HashSet<string> live = new(next.Volumes.Select(volume => volume.Folder), Paths);

        foreach (ManifestVolume volume in _manifest.Volumes.Concat(next.Volumes))
        {
            string folder = Path.Combine(Root, volume.Folder);
            LibraryDisk.RemoveIfEmpty(Path.Combine(folder, InsetFolder));

            if (!live.Contains(volume.Folder))
            {
                LibraryDisk.RemoveIfEmpty(folder);
            }
        }
    }

    // ------------------------------------------------------------------ pulizie

    /// <summary>
    /// Toglie quello che questa cartella ha letto o scritto: pagine, riquadri, dati, manifesto, e
    /// le cartelle rimaste vuote. <paramref name="remove"/> decide come (in chiaro: coperto e
    /// tolto, vedi DuckNote.Core.Vault.SecureFile.Shred). I file che DuckNote non conosce restano.
    /// </summary>
    public void Remove(Action<string> remove)
    {
        ArgumentNullException.ThrowIfNull(remove);

        foreach (string path in _known.Keys.Append(ManifestPath).ToList())
        {
            foreach (string file in (string[])[path, path + ".tmp"])
            {
                if (File.Exists(file))
                {
                    remove(file);
                }
            }
        }

        foreach (ManifestVolume volume in _manifest.Volumes)
        {
            string folder = Path.Combine(Root, volume.Folder);

            foreach (string left in LibraryDisk.Files(folder).Concat(LibraryDisk.Files(Path.Combine(folder, InsetFolder))))
            {
                // le scritture a meta' e i file messi da parte li ha fatti DuckNote: in chiaro non restano
                if (left.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase) || LibraryDisk.IsAside(left))
                {
                    remove(left);
                }
            }

            LibraryDisk.RemoveIfEmpty(Path.Combine(folder, InsetFolder));
            LibraryDisk.RemoveIfEmpty(folder);
        }

        _versions.Remove(remove);
        LibraryDisk.RemoveIfEmpty(Path.Combine(Meta, BinFolder));
        LibraryDisk.RemoveIfEmpty(Meta);
        _known.Clear();
        _held.Clear();
        _awaited.Clear();
        _patient.Clear();
        _awaitedInsets.Clear();
        _manifest = new LibraryManifest();
        _manifestHash = null;
    }

    /// <summary>
    /// Cifrata: toglie i file con un codice che il manifesto non nomina piu' (una scrittura
    /// rifatta da capo dopo un manifesto che non si apriva, una scrittura interrotta).
    /// </summary>
    public void Sweep()
    {
        if (!IsSealed)
        {
            return;
        }

        HashSet<string> folders = new(_manifest.Volumes.Select(volume => volume.Folder), StringComparer.Ordinal);

        foreach (string folder in LibraryDisk.Folders(Root).Where(folder => IsCode(Path.GetFileName(folder))))
        {
            DropUnknown(folder);

            if (!folders.Contains(Path.GetFileName(folder)))
            {
                LibraryDisk.RemoveIfEmpty(folder);
            }
        }

        DropUnknown(Meta);
    }

    private void DropUnknown(string folder)
    {
        foreach (string file in LibraryDisk.Files(folder))
        {
            string name = Path.GetFileName(file);

            if ((IsCodeFile(name) || IsCodeFile(name.Replace(".tmp", string.Empty, StringComparison.Ordinal))) && !_known.ContainsKey(file))
            {
                TryDelete(file);
            }
        }
    }

    /// <summary>
    /// Toglie una cartella cifrata che non si potra' piu' aprire (la cassaforte non c'e' piu'):
    /// il manifesto e i file con un codice, nelle cartelle con un codice. Nient'altro.
    /// </summary>
    public static void RemoveSealed(string root)
    {
        foreach (string folder in LibraryDisk.Folders(root).Where(folder => IsCode(Path.GetFileName(folder))))
        {
            foreach (string file in LibraryDisk.Files(folder).Where(file => IsCodeFile(Path.GetFileName(file).Replace(".tmp", string.Empty, StringComparison.Ordinal))))
            {
                TryDelete(file);
            }

            LibraryDisk.RemoveIfEmpty(folder);
        }

        string meta = Path.Combine(root, MetaFolder);

        foreach (string file in LibraryDisk.Files(meta))
        {
            string name = Path.GetFileName(file).Replace(".tmp", string.Empty, StringComparison.Ordinal);

            if (IsCodeFile(name) || name == SealedManifest)
            {
                TryDelete(file);
            }
        }

        string versions = Path.Combine(meta, LibraryVersions.FolderName);

        foreach (string file in LibraryDisk.Files(versions).Where(file => IsCodeFile(Path.GetFileName(file).Replace(".tmp", string.Empty, StringComparison.Ordinal))))
        {
            TryDelete(file);
        }

        LibraryDisk.RemoveIfEmpty(versions);
        LibraryDisk.RemoveIfEmpty(meta);
    }

    private static void TryDelete(string file)
    {
        try
        {
            File.Delete(file);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
        }
    }

    // ------------------------------------------------------------------ nomi e codici

    private static string PageBinding(string id) => $"pagina/{id}";

    private static string InsetBinding(string entry) => $"riquadro/{entry}";

    private static string DataBinding(string entry) => $"dati/{entry}";

    private static string InsetEntry(string file) => $"{InsetFolder}/{file}";

    public static bool IsCode(string name) => Code().IsMatch(name);

    private static bool IsCodeFile(string name) =>
        name.EndsWith(SealedSuffix, StringComparison.Ordinal) && IsCode(name[..^SealedSuffix.Length]);

    [GeneratedRegex("^[0-9a-f]{16}$")]
    private static partial Regex Code();

    /// <summary>Un codice a caso che non c'e' ancora, ne' nel manifesto ne' sul disco.</summary>
    private static string FreshCode(HashSet<string> codes, string folder, string suffix)
    {
        while (true)
        {
            string name = RandomNumberGenerator.GetHexString(16, lowercase: true) + suffix;

            if (codes.Add(name) && !File.Exists(Path.Combine(folder, name)) && !Directory.Exists(Path.Combine(folder, name)))
            {
                return name;
            }
        }
    }

    // ------------------------------------------------------------------ voci sconosciute

    private static byte[] ZipExtras(Dictionary<string, byte[]> extras)
    {
        using MemoryStream stream = new();

        using (ZipArchive zip = new(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, byte[] bytes) in extras.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                ZipArchiveEntry entry = zip.CreateEntry(name, CompressionLevel.Optimal);
                entry.LastWriteTime = Pinned;
                using Stream content = entry.Open();
                content.Write(bytes);
            }
        }

        return stream.ToArray();
    }

    private static IEnumerable<(string, byte[])> UnzipExtras(byte[] bytes)
    {
        List<(string, byte[])> found = [];

        try
        {
            using MemoryStream stream = new(bytes, writable: false);
            using ZipArchive zip = new(stream, ZipArchiveMode.Read);
            long total = 0;

            foreach (ZipArchiveEntry entry in zip.Entries.Take(NoteArchive.MaxEntries))
            {
                if (entry.FullName.EndsWith('/') || entry.Length > NoteArchive.MaxEntryBytes || (total += entry.Length) > NoteArchive.MaxTotalBytes)
                {
                    continue;
                }

                using Stream content = entry.Open();
                using MemoryStream copy = new();
                content.CopyTo(copy);

                if (copy.Length <= NoteArchive.MaxEntryBytes)
                {
                    found.Add((entry.FullName, copy.ToArray()));
                }
            }
        }
        catch (Exception problem) when (problem is InvalidDataException or IOException)
        {
            // le voci rovinate si perdono: restano nella copia intera della nota
        }

        return found;
    }
}
