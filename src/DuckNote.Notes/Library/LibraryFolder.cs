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
}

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

    private const string ManifestBinding = "libri";

    /// <summary>Su Linux i nomi distinguono maiuscole e minuscole; su Windows e su macOS no.</summary>
    private static readonly StringComparer Paths = OperatingSystem.IsLinux() ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;

    private static readonly DateTimeOffset Pinned = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly LibrarySeal? _seal;

    private LibraryManifest _manifest = new();

    private byte[]? _manifestHash;

    /// <summary>I file che questa cartella ha letto o scritto, con l'impronta del contenuto in chiaro.</summary>
    private readonly Dictionary<string, byte[]> _known = new(Paths);

    public LibraryFolder(string root, LibrarySeal? seal = null)
    {
        Root = Path.GetFullPath(root);
        _seal = seal;
    }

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
    public LibraryRead Read()
    {
        _manifest = new LibraryManifest();
        _manifestHash = null;
        _known.Clear();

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
        }

        NoteArchive archive = new();
        LibraryManifest effective = new() { Stamp = listed?.Stamp ?? string.Empty };
        List<string> adopted = [];
        int lost = 0;

        foreach (ManifestVolume volume in listed?.Volumes ?? [])
        {
            string folder = Path.Combine(Root, volume.Folder);

            if (!Directory.Exists(folder))
            {
                lost += volume.Pages.Count;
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
                    kept.Pages.Add(page);
                }
                else
                {
                    lost++;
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
                Adopt(kept, archive, adopted);
                ReadPlainInsets(folder, archive);
            }
        }

        if (!IsSealed)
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

        return new LibraryRead(listed is null && archive.Pages.Count == 0 ? null : archive, listed is not null, false, effective.Stamp, adopted, lost);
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
                if ((entry == ExtrasEntry || NoteArchive.DataEntryNames.Contains(entry))
                    && ReadContent(Path.Combine(Meta, file), DataBinding(entry)) is { } bytes)
                {
                    effective.Data[entry] = file;
                    Take(archive, entry, bytes);
                }
            }

            return;
        }

        foreach (string entry in NoteArchive.DataEntryNames)
        {
            if (ReadContent(Path.Combine(Meta, entry), string.Empty) is { } bytes)
            {
                archive.SetData(entry, bytes);
            }
        }

        if (ReadContent(Path.Combine(Meta, ExtrasFile), string.Empty) is { } extras)
        {
            Take(archive, ExtrasEntry, extras);
        }
    }

    private static void Take(NoteArchive archive, string entry, byte[] bytes)
    {
        if (entry != ExtrasEntry)
        {
            archive.SetData(entry, bytes);
            return;
        }

        foreach ((string name, byte[] extra) in UnzipExtras(bytes))
        {
            archive.Extras[name] = extra;
        }
    }

    /// <summary>Il contenuto in chiaro di un file (aperto col lucchetto, se c'e'); null se non c'e' o non si apre.</summary>
    private byte[]? ReadContent(string path, string binding)
    {
        if (ReadFile(path) is not { } bytes)
        {
            return null;
        }

        byte[]? plain = _seal is null ? bytes : _seal.Open(binding, bytes);

        if (plain is not null)
        {
            _known[path] = SHA256.HashData(plain);
        }

        return plain;
    }

    private static byte[]? ReadFile(string path)
    {
        try
        {
            FileInfo info = new(path);
            return info.Exists && info.Length <= NoteArchive.MaxEntryBytes ? File.ReadAllBytes(path) : null;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ scrittura

    private sealed record Target(string Path, string Binding, byte[] Content, string? Previous);

    /// <summary>
    /// Scrive la nota nella cartella: solo i file cambiati, poi il manifesto, poi via quelli che
    /// non servono piu'. <paramref name="stamp"/>: il segno della copia intera appena scritta
    /// (null: resta quello di prima). Un errore del disco arriva a chi scrive; quello che era
    /// gia' scritto resta, e la volta dopo si riprende da li'.
    /// </summary>
    public void Write(NoteArchive archive, string? stamp = null)
    {
        ArgumentNullException.ThrowIfNull(archive);
        // prima di toccare un file: quello che non si rileggerebbe non si scrive
        archive.CheckLimits();
        archive.KeepInVolumes();
        Directory.CreateDirectory(Root);
        Directory.CreateDirectory(Meta);
        LibraryDisk.Hide(Meta);

        LibraryManifest next = new() { Stamp = stamp ?? _manifest.Stamp };
        Dictionary<string, string> folders = PlanFolders(archive);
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
                else if (given is not null && files.TryKeep(Path.GetFileNameWithoutExtension(given), LibraryNames.Page(page.Name)))
                {
                    chosen[page.Id] = given;
                }
            }

            foreach (ArchivedPage page in pages)
            {
                string file = chosen.TryGetValue(page.Id, out string? kept) ? kept : files.Take(LibraryNames.Page(page.Name)) + LibraryNames.PageSuffix;
                written.Pages.Add(new ManifestPage(page.Id, PageIds.Clean(page.Name), file));
                targets.Add(new Target(Path.Combine(folder, file), PageBinding(page.Id), page.Xaml, PreviousPath(page.Id)));
            }

            foreach ((string entry, byte[] bytes) in archive.Insets.Where(pair => LibraryManifest.IsInsetEntry(pair.Key)
                && owners.TryGetValue(pair.Key, out List<string>? owner) && owner.Contains(volume.Id)))
            {
                if (IsSealed)
                {
                    string file = _manifest.Volume(volume.Id)?.Insets.GetValueOrDefault(entry) ?? FreshCode(codes, folder, SealedSuffix);
                    written.Insets[entry] = file;
                    targets.Add(new Target(Path.Combine(folder, file), InsetBinding(entry), bytes, null));
                }
                else
                {
                    targets.Add(new Target(Path.Combine(folder, InsetFolder, entry[(InsetFolder.Length + 1)..]), string.Empty, bytes, null));
                }
            }
        }

        foreach (string entry in NoteArchive.DataEntryNames)
        {
            if (archive.DataOf(entry) is { } bytes)
            {
                targets.Add(DataTarget(next, entry, bytes, codes, entry));
            }
        }

        if (archive.Extras.Count > 0)
        {
            targets.Add(DataTarget(next, ExtrasEntry, ZipExtras(archive.Extras), codes, ExtrasFile));
        }

        foreach (Target target in targets)
        {
            Move(target);
        }

        foreach (Target target in targets)
        {
            Put(target);
        }

        WriteManifest(next);
        RemoveStale(targets);
        Tidy(next);
        _manifest = next;
    }

    /// <summary>
    /// Riscrive tutti i file, anche quelli uguali: dopo un cambio di chiave (<see cref="LibrarySeal"/>
    /// nuovo) ogni file passa alla chiave nuova. Stessi nomi, quindi niente da togliere.
    /// </summary>
    public void Rewrite(NoteArchive archive)
    {
        _known.Clear();
        _manifestHash = null;
        Write(archive);
    }

    /// <summary>
    /// Rilegge la cartella da capo e la confronta con la nota: solo se torna uguale (le pagine
    /// messe a mano nel frattempo a parte) si puo' togliere quello che c'era prima.
    /// </summary>
    public bool Verify(NoteArchive archive)
    {
        LibraryFolder check = new(Root, _seal);
        LibraryRead read = check.Read();

        if (read.Archive is not { } back || read.Lost > 0 || read.Unreadable)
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
    private Dictionary<string, string> PlanFolders(NoteArchive archive)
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
        HashSet<string> ours = new(_manifest.Volumes.Select(volume => volume.Folder), Paths);

        foreach (string entry in LibraryDisk.Folders(Root).Concat(LibraryDisk.Files(Root)))
        {
            if (!ours.Contains(Path.GetFileName(entry)))
            {
                table.Reserve(Path.GetFileName(entry));
            }
        }

        foreach (ArchivedVolume volume in archive.Volumes)
        {
            if (_manifest.Volume(volume.Id)?.Folder is { } given && table.TryKeep(given, LibraryNames.Volume(volume.Name)))
            {
                chosen[volume.Id] = given;
            }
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
            byte[] hash = _known[path];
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
        if (target.Previous is not { } from || from == target.Path || !_known.TryGetValue(from, out byte[]? hash) || !File.Exists(from))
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
        _known[target.Path] = hash;
    }

    private void Put(Target target)
    {
        byte[] hash = SHA256.HashData(target.Content);

        if (_known.TryGetValue(target.Path, out byte[]? was) && was.AsSpan().SequenceEqual(hash) && File.Exists(target.Path))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(target.Path)!);
        LibraryDisk.WriteAtomically(target.Path, _seal is null ? target.Content : _seal.Close(target.Binding, target.Content));
        _known[target.Path] = hash;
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
    }

    /// <summary>Via i file che la nota non ha piu' (pagine tolte, rinominate senza spostare, riquadri tolti).</summary>
    private void RemoveStale(List<Target> targets)
    {
        HashSet<string> live = new(targets.Select(target => target.Path), Paths);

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
                if (left.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase))
                {
                    remove(left);
                }
            }

            LibraryDisk.RemoveIfEmpty(Path.Combine(folder, InsetFolder));
            LibraryDisk.RemoveIfEmpty(folder);
        }

        LibraryDisk.RemoveIfEmpty(Meta);
        _known.Clear();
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
