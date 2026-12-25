using System.IO;
using System.Security.Cryptography;
using DuckNote.App.Storage;
using DuckNote.Core.Vault;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Status;

namespace DuckNote.App.Vault;

/// <summary>
/// Un altro computer (o un altro programma) ha scritto nella cartella mentre DuckNote era aperto.
/// </summary>
/// <param name="Theirs">La nota come sta adesso nella cartella.</param>
/// <param name="From">La nota dell'app da cui e' partita: con lei si capisce cosa ha cambiato chi.</param>
/// <param name="Merged">Cosa e' arrivato.</param>
/// <param name="Count">Il numero di questa novita', da ridare a <see cref="NoteStore.Write"/> dopo averla mostrata.</param>
public sealed record OutsideNews(NoteArchive Theirs, NoteArchive From, MergeResult Merged, int Count);

/// <summary>
/// La nota su disco, la stessa per le due app. Due posti:
/// <list type="bullet">
/// <item>la cartella dei libri (<see cref="AppPaths.Library"/>): un libro per cartella, una pagina
/// per file; con la cassaforte tutto cifrato, nomi compresi, con chiavi che stanno solo nella
/// cassaforte (<see cref="LibraryKeys"/>). Si scrive a ogni salvataggio, solo quello che cambia;</item>
/// <item>la copia intera, lo zip di sempre (note.xaml, o la sezione Note della cassaforte): ogni
/// quarto d'ora, alla chiusura e al blocco. La leggono le versioni di prima, e da li' la cartella
/// si rifa' se sparisce. Se la cartella non si scrive (Documenti non accessibile, disco pieno) la
/// copia si scrive a ogni salvataggio, come prima dei libri: la nota non si perde.</item>
/// </list>
/// Si usa dal thread delle scritture (<see cref="Write"/>) e, a scritture finite, da quello
/// dell'interfaccia (apertura, cifratura, cambio password, blocco).
/// </summary>
public sealed class NoteStore(VaultSession vault, string? root = null) : IDisposable
{
    public static readonly TimeSpan CopyEvery = TimeSpan.FromMinutes(15);

    private LibraryFolder? _folder;

    private LibraryKeys? _keys;

    private DateTime _lastCopy = DateTime.UtcNow;

    private DateTime _lastBackup = DateTime.MinValue;

    public string Root { get; } = root ?? AppPaths.Library;

    /// <summary>
    /// La cartella dei libri e' cifrata con la cassaforte di un altro computer: non si tocca (ne'
    /// scriverci ne' togliere niente) e la nota si salva intera, solo qui.
    /// </summary>
    public bool IsForeign { get; private set; }

    /// <summary>La nota com'e' nella cartella dopo l'ultima lettura o scrittura.</summary>
    private NoteArchive? _disk;

    /// <summary>L'ultima nota arrivata dall'app (o data all'app all'apertura): quella da cui parte quello che si sta scrivendo.</summary>
    private NoteArchive? _app;

    /// <summary>Quante volte la cartella e' cambiata da fuori.</summary>
    private int _outside;

    /// <summary>Le pagine il cui ultimo testo l'ha scritto questo computer: se arriva un altro testo al suo posto, questo si tiene.</summary>
    private readonly HashSet<string> _wrote = new(StringComparer.Ordinal);

    /// <summary>I punti di partenza di mappa e calendario, per quando due computer vanno avanti senza vedersi.</summary>
    private LibraryBases _bases = new();

    /// <summary>La storia di mappa, calendario, gruppi e cestino nella nota dell'app.</summary>
    private Dictionary<string, LibraryHistory> _appData = [];

    /// <summary>I dati da cui e' partito chi ha scritto nella cartella, se non aveva visto le ultime modifiche di qui.</summary>
    private readonly Dictionary<string, byte[]?> _apart = [];

    /// <summary>Perche' la cartella dei libri non si e' scritta l'ultima volta (null: si scrive).</summary>
    public Exception? TreeProblem { get; private set; }

    public bool IsSealed => _folder?.IsSealed == true;

    /// <summary>
    /// Apre la nota: dalla cartella dei libri, dalla copia intera se e' piu' nuova o la cartella
    /// manca, la prima volta dalla nota di prima (che diventa la cartella). Con la cassaforte
    /// aperta la cartella e' cifrata; con la cassaforte chiusa o danneggiata non si apre niente.
    /// </summary>
    public LibraryOpened Open()
    {
        Close();
        TreeProblem = null;
        IsForeign = false;
        _lastCopy = DateTime.UtcNow;
        bool sealedNote = VaultSession.Exists;
        byte[]? snapshot;
        DateTime? copied;

        if (sealedNote)
        {
            if (!vault.IsOpen || vault.IsDamaged)
            {
                return new LibraryOpened(null, LibraryStart.Empty, 0, 0, null);
            }

            snapshot = vault.Note;
            _keys = Keys();

            if (_keys is null)
            {
                // le chiavi dei libri non sono andate nella cassaforte: niente cartella, solo la copia
                return new LibraryOpened(NoteArchive.Load(snapshot), LibraryStart.Restored, 0, 0, TreeProblem);
            }

            copied = WrittenAt(AppPaths.Store);
            _folder = Folder(Lock(_keys));
        }
        else
        {
            snapshot = ReadPlain(AppPaths.Note);
            copied = WrittenAt(AppPaths.Note);
            _folder = Folder(null);
        }

        if (OfAnotherVault())
        {
            // la cartella e' di un altro computer, che ha la sua cassaforte: qui resta la copia intera
            IsForeign = true;
            _folder = null;
            return new LibraryOpened(NoteArchive.Load(snapshot), LibraryStart.Tree, 0, 0, null) { Foreign = true };
        }

        LibraryOpened opened = LibraryStartup.Open(_folder, snapshot, SecureFile.Shred, dropSealed: !sealedNote && !File.Exists(VaultSession.Backup), copied);
        TreeProblem = opened.WriteError;
        _disk = _app = opened.Archive;
        _wrote.Clear();
        _outside = 0;
        _bases = opened.Bases;
        _apart.Clear();
        _appData = _folder.DataHistories();

        if (opened.Arriving is { } arriving && TreeProblem is null)
        {
            // un computer nuovo, a sincronizzazione appena cominciata: quello che c'e' gia' si unisce alla nota nuova
            _disk = arriving;
            _app = new NoteArchive();
            _outside = 1;
            _appData = [];
        }

        if (_folder.IsSealed && TreeProblem is null)
        {
            // le versioni in chiaro rimaste da una cifratura interrotta
            LibraryFolder.RemovePlainVersions(Root, SecureFile.Shred);
        }

        if (opened.Archive is { } archive && TreeProblem is null && _keys is { Count: > 1 })
        {
            FinishNewKey(archive);
        }

        return opened;
    }

    /// <summary>
    /// Scrive la nota: la cartella (solo quello che e' cambiato) e, ogni quarto d'ora o se
    /// <paramref name="full"/>, la copia intera. Un errore della copia arriva a chi salva; uno
    /// della cartella no, se la copia e' andata: la nota e' sul disco (<see cref="TreeProblem"/>).
    /// </summary>
    /// <param name="photo">La nota da scrivere.</param>
    /// <param name="full">Anche la copia intera.</param>
    /// <param name="seen">Quante delle novita' arrivate da fuori (<see cref="OutsideNews.Count"/>) ci sono gia' dentro <paramref name="photo"/>.</param>
    /// <returns>
    /// Se intanto un altro computer (o un altro programma) ha scritto nella cartella, la nota con
    /// dentro anche il suo: si e' scritta quella, e l'app la deve mostrare. Null se non e'
    /// successo, che e' il caso di sempre.
    /// </returns>
    public OutsideNews? Write(NoteArchive photo, bool full = false, int seen = int.MaxValue)
    {
        bool copy = full || _folder is null || TreeProblem is not null || DateTime.UtcNow - _lastCopy >= CopyEvery;
        bool treeWritten = false;
        MergeResult? merged = null;
        NoteArchive mine = photo;

        if (_folder is not null && _disk is not null && _app is not null)
        {
            int before = _outside;

            if (TreeProblem is null)
            {
                Reread();
            }

            if (Math.Min(seen, before) < _outside)
            {
                merged = LibraryMerge.Combine(Common(), photo, _disk);
                Keep(merged);
                photo = merged.Archive;
            }
        }

        if (_folder is not null)
        {
            try
            {
                _folder.Write(photo);
                TreeProblem = null;
                treeWritten = true;
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                TreeProblem = problem;
                copy = true;
                // la copia che si scrive adesso sa piu' della cartella: alla prossima apertura vale lei
                _folder.Advance(photo);
            }
        }

        foreach (ArchivedPage page in photo.Pages.Where(page => _disk?.Pages.Find(one => one.Id == page.Id) is not { } was || !Same(was, page)))
        {
            _wrote.Add(page.Id);
        }

        _disk = photo;
        _app = mine;
        _apart.Clear();
        _appData = _folder?.DataHistories() ?? [];

        foreach (string entry in treeWritten ? NoteArchive.DataEntryNames : [])
        {
            _bases.Add(entry, _folder!.FileHistory(entry), photo.DataOf(entry));
        }

        OutsideNews? news = merged is { Brought: true } ? new OutsideNews(photo, mine, merged, _outside) : null;

        if (!copy)
        {
            return news;
        }

        byte[] note = Marked(photo, _folder);
        WriteCopy(note);
        _lastCopy = DateTime.UtcNow;

        if (treeWritten)
        {
            try
            {
                // la cartella sa che la copia sul disco e' questa: all'apertura vale la cartella
                _folder!.Write(photo, LibraryFolder.StampOf(note));
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                TreeProblem = problem;
            }
        }

        return news;
    }

    /// <summary>
    /// La cartella e' cambiata da fuori mentre DuckNote era aperto (un altro computer attraverso la
    /// sincronizzazione, un editor)? Torna la nota che contiene adesso, da unire a quella aperta;
    /// null se e' quella di prima. Non scrive niente.
    /// </summary>
    public OutsideNews? Refresh()
    {
        if (_folder is null || _disk is null || _app is null || TreeProblem is not null)
        {
            return null;
        }

        int before = _outside;
        Reread();

        if (before == _outside)
        {
            return null;
        }

        NoteArchive common = Common();
        MergeResult merged = LibraryMerge.Combine(common, _app, _disk);
        return merged.Brought ? new OutsideNews(_disk, common, merged, _outside) : null;
    }

    /// <summary>La nota da cui sono partite quella dell'app e quella della cartella.</summary>
    private NoteArchive Common() => _apart.Count == 0 ? _app! : LibraryBases.Under(_app!, _apart);

    /// <summary>Se qualcun altro ha scritto nella cartella, la rilegge: <see cref="_disk"/> diventa quella di adesso.</summary>
    private void Reread()
    {
        if (_folder is not { } known || _disk is not { } before || !known.ChangedOutside())
        {
            return;
        }

        LibraryFolder fresh = Folder(_keys is null ? null : Lock(_keys));
        LibraryRead read = fresh.Read(adopt: false, patienceMs: 800);

        if (read.Archive is not { } theirs || !read.HadManifest)
        {
            // un manifesto a meta' (una sincronizzazione in corso): si riguarda la prossima volta
            return;
        }

        // quelle che la cartella ha nel cestino le hanno tolte; ma se intanto qui si e' scritto altro, la pagina resta
        NoteTrash trash = NoteTrash.Of(theirs);
        HashSet<string> binned = [.. trash.Items.SelectMany(item => item.Pages).Select(page => page.Id)];
        List<string> back = [];
        string[] saved = [.. before.Pages.Where(page => binned.Contains(page.Id) && _wrote.Contains(page.Id)
            && !trash.Items.SelectMany(item => item.Pages).Any(gone => gone.Id == page.Id && gone.Xaml.AsSpan().SequenceEqual(page.Xaml))).Select(page => page.Id)];

        foreach (string id in saved)
        {
            trash.Release(id);
            binned.Remove(id);
        }

        if (saved.Length > 0)
        {
            trash.Into(theirs);
        }

        // le pagine che l'altro manifesto dice e che non sono ancora arrivate qui restano com'erano
        foreach (string id in read.Held.Concat(read.LostPages).Select(page => page.Id).ToList())
        {
            if (!fresh.Borrow(id, theirs, before, known) && !binned.Contains(id))
            {
                back.Add(id);
            }
        }

        // e quelle che non dice, ma il cui file e' ancora qui: chi l'ha scritto non le aveva ancora viste
        HashSet<string> said = [.. theirs.Pages.Select(page => page.Id), .. back];

        foreach (ArchivedPage page in before.Pages.Where(page => !said.Contains(page.Id) && !binned.Contains(page.Id)).ToList())
        {
            // il file non c'e' piu' e il cestino non la nomina: si toglie, ma non se l'ultimo testo e' di qui
            if (!fresh.Recall(page.Id, known, theirs, before) && (known.HasFile(page.Id) || _wrote.Contains(page.Id)))
            {
                back.Add(page.Id);
            }
        }

        LibraryStartup.Merge(theirs, before, back);

        if (theirs.Pages.Count == 0 && before.Pages.Count > 0)
        {
            return;
        }

        _apart.Clear();

        foreach (string entry in NoteArchive.DataEntryNames)
        {
            LibraryHistory there = fresh.FileHistory(entry);
            LibraryHistory here = _appData.GetValueOrDefault(entry) ?? new LibraryHistory();

            if (there.IsEmpty && theirs.DataOf(entry) is null)
            {
                // un file che manca non e' un dato tolto (quello lascia la sua storia): non e' ancora arrivato
                theirs.SetData(entry, before.DataOf(entry));
            }
            else if (there.IsEmpty ? !read.History.Covers(known.History) : !there.Covers(here))
            {
                // l'altro non aveva visto quello che qui e' cambiato: si riparte da quello che aveva visto
                _apart[entry] = _bases.For(entry, there);
            }

            fresh.Learn(entry, known.DataHistory(entry));
        }

        // una pagina scritta qui e poi altrove: vale quella arrivata, e questa resta fra le versioni
        // (l'altro puo' non averla mai vista: due file cambiati insieme, la sincronizzazione ne tiene uno)
        foreach (ArchivedPage page in before.Pages.Where(page => _wrote.Contains(page.Id)))
        {
            if (theirs.Pages.Find(one => one.Id == page.Id) is { } now && !Same(now, page))
            {
                _wrote.Remove(page.Id);

                if (!fresh.KnowsVersion(page.Id, page.Xaml))
                {
                    fresh.KeepVersion(page.Id, page.Name, page.Xaml, DateTime.UtcNow, NoteTrash.InsetsOf(before, page.Xaml), theirs, VersionReason.Outside);
                }
            }
        }

        fresh.Learn(known.History);
        _folder = fresh;
        _disk = theirs;
        _outside++;
    }

    private static bool Same(ArchivedPage one, ArchivedPage other) => one.Xaml.AsSpan().SequenceEqual(other.Xaml);

    /// <summary>Delle pagine cambiate da tutte e due le parti, quella che non resta va fra le versioni precedenti.</summary>
    private void Keep(MergeResult merged)
    {
        foreach (PageClash clash in merged.Clashes)
        {
            _folder!.KeepVersion(clash.Id, clash.Name, clash.Other, DateTime.UtcNow, clash.Insets, merged.Archive, VersionReason.OtherComputer);
        }
    }

    /// <summary>Le pagine che un altro programma aveva cambiato proprio mentre ci si scriveva sopra: la loro versione e' fra le precedenti.</summary>
    public IReadOnlyList<ListedPage> TakeOverwritten() => _folder?.TakeOverwritten() ?? [];

    // ------------------------------------------------------------------ versioni precedenti

    public IReadOnlyList<PageVersion> Versions(string page) => _folder?.Versions(page) ?? [];

    public TrashedPage? Version(string page, string key) => _folder?.Version(page, key, _disk ?? new NoteArchive());

    /// <summary>Prima di tornare a una versione precedente, quella di adesso si tiene.</summary>
    public void KeepVersion(string page, string name, byte[] xaml, NoteArchive now) =>
        _folder?.KeepVersion(page, name, xaml, DateTime.UtcNow, NoteTrash.InsetsOf(now, xaml), now, VersionReason.BeforeRestore);

    /// <summary>L'altra versione di una pagina cambiata da tutte e due le parti, quando l'unione l'ha fatta l'app.</summary>
    public void KeepOther(PageClash clash, NoteArchive now) =>
        _folder?.KeepVersion(clash.Id, clash.Name, clash.Other, DateTime.UtcNow, clash.Insets, now, VersionReason.OtherComputer);

    // ------------------------------------------------------------------ chi scrive

    /// <summary>
    /// Il codice di questo computer nella storia della cartella: a caso, tenuto accanto alla copia
    /// intera, e legato al nome del computer (chi copia i dati su un altro ne prende uno nuovo).
    /// </summary>
    private static string Computer()
    {
        string path = Path.Combine(AppPaths.Folder, "computer.id");
        string known = string.Empty;

        try
        {
            known = File.Exists(path) ? File.ReadAllText(path).Trim() : string.Empty;

            if (known.Length != 32 || !known.All(char.IsAsciiHexDigitLower))
            {
                known = RandomNumberGenerator.GetHexString(32, lowercase: true);
                AppPaths.Ensure();
                File.WriteAllText(path, known);
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // cartella dei dati non scrivibile: il codice vale per questa volta
        }

        return Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(known + "/" + Environment.MachineName)))[..12];
    }

    private LibraryFolder Folder(LibrarySeal? seal) => new(Root, seal) { Computer = _computer ??= Computer(), Clock = Clock };

    /// <summary>L'ora (UTC), che le prove possono spostare.</summary>
    public Func<DateTime> Clock { get; init; } = () => DateTime.UtcNow;

    private string? _computer;

    /// <summary>La copia intera, col segno di quello che sapeva la cartella (vedi <see cref="CopyMark"/>).</summary>
    private byte[] Marked(NoteArchive photo, LibraryFolder? folder)
    {
        if (folder is null)
        {
            return photo.Save();
        }

        photo.KeepInVolumes();
        photo.Mark = new CopyMark(folder.History, photo.Digest()) { Data = folder.DataHistories(), Bases = _bases }.Write();
        return photo.Save();
    }

    /// <summary>
    /// Il manifesto cifrato c'e' ma e' di un'altra cassaforte: senza cassaforte qui (e senza una
    /// cartella in chiaro accanto, che direbbe una decifratura interrotta), o chiuso con una
    /// chiave che questa cassaforte non ha.
    /// </summary>
    private bool OfAnotherVault()
    {
        if (!LibraryFolder.HasSealed(Root))
        {
            return false;
        }

        if (_keys is null)
        {
            return !LibraryFolder.HasPlain(Root);
        }

        return ReadPlain(Path.Combine(Root, LibraryFolder.MetaFolder, LibraryFolder.SealedManifest)) is { } manifest
            && LibraryKeys.IsSealedFile(manifest) && !_keys.Knows(manifest);
    }

    private static DateTime? WrittenAt(string path)
    {
        try
        {
            // la cassaforte delle versioni di prima aveva sempre la stessa data: non dice niente
            return File.Exists(path) && File.GetLastWriteTimeUtc(path) is var when && when.Year > 2020 ? when : null;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void WriteCopy(byte[] note)
    {
        if (VaultSession.Exists)
        {
            vault.WriteNote(note);
            return;
        }

        AppPaths.Ensure();

        // la copia di prima, rinfrescata al massimo ogni quarto d'ora
        if (DateTime.UtcNow - _lastBackup >= CopyEvery && File.Exists(AppPaths.Note))
        {
            File.Copy(AppPaths.Note, AppPaths.NoteBackup, overwrite: true);
            _lastBackup = DateTime.UtcNow;
        }

        DiskFile.WriteAtomically(AppPaths.Note, note);
    }

    /// <summary>
    /// Attiva la cifratura. Prima la cartella cifrata accanto a quella in chiaro (scritta e
    /// riletta), poi la cassaforte con dentro la copia intera e le chiavi (<paramref name="create"/>:
    /// la nota, le chiavi), poi via la cartella in chiaro, coperta file per file. Se qualcosa non
    /// va prima della cassaforte, la cartella cifrata si toglie e resta tutto in chiaro com'era.
    /// </summary>
    public void Seal(NoteArchive photo, Action<byte[], byte[]> create)
    {
        byte[] note = Marked(photo, _folder);
        LibraryKeys keys = LibraryKeys.Fresh();
        LibraryFolder sealedFolder = Folder(Lock(keys));
        Exception? treeProblem = null;

        if (IsForeign)
        {
            // la cartella e' cifrata da un altro computer: qui si cifra solo la copia intera
            byte[] section = keys.Serialise();

            try
            {
                create(note, section);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(section);
                keys.Dispose();
            }

            _lastCopy = DateTime.UtcNow;
            return;
        }

        try
        {
            sealedFolder.Learn(_folder?.History ?? new LibraryHistory());
            sealedFolder.Write(photo, LibraryFolder.StampOf(note));

            if (!sealedFolder.Verify(photo))
            {
                throw new IOException(L.T("La cartella dei libri cifrata non si rilegge uguale."));
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            sealedFolder.Remove(File.Delete);
            treeProblem = problem;

            if (LibraryFolder.HasPlain(Root))
            {
                keys.Dispose();
                throw new IOException(L.T("La cartella dei libri non si cifra: la cifratura non si attiva e resta tutto com'era."), problem);
            }
        }

        byte[] library = keys.Serialise();

        try
        {
            create(note, library);
        }
        catch
        {
            sealedFolder.Remove(File.Delete);
            keys.Dispose();
            throw;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(library);
        }

        LibraryFolder plain = _folder is { IsSealed: false } known ? known : Read(Folder(null));

        if (treeProblem is null)
        {
            plain.CopyVersionsTo(sealedFolder);
        }

        plain.Remove(SecureFile.Shred);
        _disk = _app = photo;
        _keys?.Dispose();
        _keys = keys;
        _folder = sealedFolder;
        TreeProblem = treeProblem;
        _lastCopy = DateTime.UtcNow;
    }

    /// <summary>
    /// Toglie la cifratura. Prima la cartella in chiaro (scritta e riletta), poi la cassaforte
    /// toglie se stessa lasciando la copia intera in chiaro (<see cref="VaultSession.Disable"/>),
    /// poi via la cartella cifrata. False se la cassaforte resta: la cartella in chiaro appena
    /// scritta si copre e si toglie.
    /// </summary>
    public bool Unseal(NoteArchive photo)
    {
        byte[] note = Marked(photo, _folder);

        if (IsForeign)
        {
            return vault.Disable(note);
        }

        LibraryFolder plain = Folder(null);
        Exception? treeProblem = null;

        try
        {
            plain.Learn(_folder?.History ?? new LibraryHistory());
            plain.Write(photo, LibraryFolder.StampOf(note));

            if (!plain.Verify(photo))
            {
                throw new IOException(L.T("La cartella dei libri in chiaro non si rilegge uguale."));
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // si va avanti lo stesso: la copia intera in chiaro c'e', la cartella si rifa' da li'
            plain.Remove(SecureFile.Shred);
            treeProblem = problem;
        }

        if (!vault.Disable(note))
        {
            plain.Remove(SecureFile.Shred);
            return false;
        }

        if (_folder is { IsSealed: true } sealedFolder)
        {
            if (treeProblem is null)
            {
                sealedFolder.CopyVersionsTo(plain);
            }

            sealedFolder.Remove(File.Delete);
        }

        _disk = _app = photo;

        LibraryFolder.RemoveSealed(Root);
        _keys?.Dispose();
        _keys = null;
        _folder = plain;
        TreeProblem = treeProblem;
        _lastCopy = DateTime.UtcNow;
        return true;
    }

    /// <summary>
    /// Il cambio di password cambia anche la chiave dei libri: chi aveva la vecchia password e una
    /// copia vecchia della cassaforte non apre la cartella di adesso. La chiave nuova va prima nella
    /// cassaforte accanto alla vecchia; poi ogni file passa alla nuova; poi la vecchia si toglie e
    /// <paramref name="change"/> cambia la password. Un'interruzione a meta' lascia una cartella
    /// che si apre lo stesso, e il passaggio finisce alla prossima apertura.
    /// </summary>
    public void ChangePassword(NoteArchive photo, Action change)
    {
        if (_keys is null || _folder is not { IsSealed: true } folder || TreeProblem is not null)
        {
            change();
            return;
        }

        _keys.AddFresh();

        try
        {
            SaveKeys();
        }
        catch
        {
            _keys.DropNewest();
            vault.Library = KeysSection();
            throw;
        }

        folder.Rewrite(photo);
        _keys.KeepOnlyCurrent();
        vault.Library = KeysSection();
        change();
    }

    /// <summary>Al blocco: le chiavi dei libri escono dalla memoria con la cassaforte.</summary>
    public void Close()
    {
        _keys?.Dispose();
        _keys = null;
        _folder = null;
        _disk = _app = null;
        _wrote.Clear();
        _bases = new LibraryBases();
        _apart.Clear();
        _appData = [];
    }

    public void Dispose() => Close();

    /// <summary>Cosa dire all'apertura, se c'e' qualcosa da dire oltre a "nota aperta". Le cose serie stanno in <see cref="Notices"/>.</summary>
    public string Describe(LibraryOpened opened)
    {
        string where = Shown(Root);
        List<string> said = [];

        said.Add(opened.Start switch
        {
            LibraryStart.Migrated => IsSealed
                ? L.F($"La nota ora è divisa in libri e pagine, cifrati nomi compresi, in {where}.")
                : L.F($"La nota ora è divisa in libri e pagine: un libro per cartella, una pagina per file, in {where}."),
            LibraryStart.Restored => L.F($"La cartella dei libri ({where}) non c'era o non si leggeva: rifatta dalla copia della nota."),
            _ => string.Empty
        });

        if (opened.Adopted > 0)
        {
            said.Add(opened.Adopted == 1 ? L.T("1 pagina nuova dalla cartella dei libri.") : L.F($"{opened.Adopted} pagine nuove dalla cartella dei libri."));
        }

        return string.Join(" ", said.Where(text => text.Length > 0));
    }

    /// <summary>
    /// Quello che all'apertura va detto e deve restare sullo schermo: una pagina che non si legge o
    /// che mancava, due copie della nota unite, una cartella che non si scrive.
    /// </summary>
    public IReadOnlyList<StayingNotice> Notices(LibraryOpened opened)
    {
        ArgumentNullException.ThrowIfNull(opened);
        string where = Shown(Root);
        List<StayingNotice> said = [];

        if (opened.Foreign)
        {
            said.Add(new StayingNotice("cartella", L.T("La cartella dei libri è di un altro computer"),
                L.F($"{where} è cifrata con la cassaforte di un altro computer: DuckNote non la tocca. Le tue pagine si salvano solo qui, nella copia intera."), NoticeGoals.Folder));
        }
        else if (TreeProblem is not null)
        {
            said.Add(new StayingNotice("cartella", L.T("La cartella dei libri non si scrive"),
                L.F($"{where}: la nota si salva intera sul computer, niente va perso. ") + DuckNote.Notes.Status.SaveStatus.Why(TreeProblem, autosave: true), NoticeGoals.Folder));
        }

        if (opened.Clashes.Count > 0 || opened.Start == LibraryStart.Newer || opened.DataGuessed)
        {
            string title = opened.Start == LibraryStart.Merged ? L.T("Unite due copie della nota") : L.T("La cartella dei libri era più vecchia della nota");
            string text = opened.Start == LibraryStart.Merged
                ? L.T("La cartella dei libri e la copia di questo computer erano andate avanti ognuna per conto suo: ora ci sono tutte le pagine.")
                : L.T("Vale la nota di questo computer; le pagine che aveva solo la cartella sono nel Cestino.");
            string clashes = opened.Clashes.Count switch
            {
                0 => string.Empty,
                1 => " " + L.F($"«{PageIds.Title(opened.Clashes[0].Name)}» era diversa: l'altra è fra le sue versioni precedenti."),
                _ => " " + L.F($"{Names([.. opened.Clashes.Select(page => page.Name)])} erano diverse: le altre sono fra le loro versioni precedenti.")
            };
            string guessed = opened.DataGuessed ? " " + L.T("La mappa e il calendario erano diversi: di una cosa cambiata da tutte e due le parti vale quella della cartella.") : string.Empty;
            said.Add(new StayingNotice("unione", title, text + clashes + guessed, opened.Clashes.Count > 0 ? NoticeGoals.Versions : NoticeGoals.Folder, opened.Clashes.Count > 0 ? opened.Clashes[0].Id : string.Empty));
        }

        if (opened.Waiting.Count + opened.Borrowed.Count > 0)
        {
            List<string> names = [.. opened.Waiting, .. opened.Borrowed];
            said.Add(new StayingNotice("illeggibili", names.Count == 1 ? L.F($"«{PageIds.Title(names[0])}» adesso non si legge") : L.F($"{names.Count} pagine adesso non si leggono"),
                (names.Count == 1 ? string.Empty : Names(names) + ". ")
                + (opened.Waiting.Count == 0
                    ? L.T("Il file è occupato, o non ancora scaricato dalla sincronizzazione: vedi il testo dell'ultima copia. Il file resta com'è finché non ci scrivi.")
                    : L.T("Il file c'è ma è occupato, rovinato o non ancora scaricato dalla sincronizzazione. Non è stato toccato: riapri DuckNote quando si legge.")), NoticeGoals.Folder));
        }

        if (opened.PutBack.Count > 0)
        {
            said.Add(new StayingNotice("tornate", L.F($"{opened.PutBack.Count} pagine mancavano nella cartella dei libri"),
                L.F($"{Names(opened.PutBack)}: tante insieme fanno pensare a una cartella arrivata a metà, quindi sono tornate dalla copia di questo computer."), NoticeGoals.Folder));
        }

        if (opened.Binned.Count > 0)
        {
            said.Add(new StayingNotice("tolte", opened.Binned.Count == 1 ? L.F($"«{PageIds.Title(opened.Binned[0])}» è nel Cestino") : L.F($"{opened.Binned.Count} pagine sono nel Cestino"),
                L.T("Il file non c'era più nella cartella dei libri. Se non l'hai tolto tu, riprendila dal Cestino: tasto destro su una pagina › Cestino."), NoticeGoals.Folder));
        }

        if (opened.Missing.Count > 0)
        {
            said.Add(new StayingNotice("mancanti", opened.Missing.Count == 1 ? L.F($"«{PageIds.Title(opened.Missing[0])}» non è ancora arrivata") : L.F($"{opened.Missing.Count} pagine non sono ancora arrivate"),
                (opened.Missing.Count == 1 ? string.Empty : Names(opened.Missing) + ". ")
                + L.T("L'elenco dei libri le nomina ma il file non c'è: di solito la sincronizzazione non ha finito, e compaiono da sole quando arriva. Se hai tolto tu il file e ne hai un backup, rimettilo nella cartella."), NoticeGoals.Folder));
        }

        return said;
    }

    /// <summary>I nomi delle pagine per un avviso: i primi, e quante altre.</summary>
    private static string Names(IReadOnlyList<string> names)
    {
        string first = string.Join(", ", names.Take(4).Select(name => L.Quote(PageIds.Title(name))));
        return names.Count > 4 ? L.F($"{first} e altre {names.Count - 4}") : first;
    }

    /// <summary>Il percorso come lo si dice: la cartella home abbreviata con ~ fuori da Windows.</summary>
    public static string Shown(string path)
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return !OperatingSystem.IsWindows() && home.Length > 0 && path.StartsWith(home + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            ? "~" + path[home.Length..]
            : path;
    }

    /// <summary>Le chiavi dei libri della cassaforte; se non ci sono ancora (cassaforte di prima dei libri) se ne fa una e si scrive.</summary>
    private LibraryKeys? Keys()
    {
        byte[]? section = vault.Library;

        try
        {
            if (LibraryKeys.Read(section) is { } known)
            {
                return known;
            }
        }
        finally
        {
            if (section is not null)
            {
                CryptographicOperations.ZeroMemory(section);
            }
        }

        LibraryKeys fresh = LibraryKeys.Fresh();
        _keys = fresh;

        try
        {
            SaveKeys();
            return fresh;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            TreeProblem = problem;
            vault.Library = null;
            fresh.Dispose();
            return null;
        }
        finally
        {
            _keys = null;
        }
    }

    /// <summary>Un cambio di chiave interrotto: i file con la chiave vecchia passano alla nuova, poi la vecchia si toglie.</summary>
    private void FinishNewKey(NoteArchive archive)
    {
        try
        {
            _folder!.Rewrite(archive);
            _keys!.KeepOnlyCurrent();
            SaveKeys();
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // resta a meta': la cartella si apre lo stesso, si riprova alla prossima apertura
        }
    }

    private void SaveKeys()
    {
        vault.Library = KeysSection();
        vault.Save();
    }

    private byte[]? KeysSection()
    {
        if (_keys is null)
        {
            return null;
        }

        byte[] section = _keys.Serialise();

        try
        {
            return [.. section];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(section);
        }
    }

    private static LibrarySeal Lock(LibraryKeys keys) => new(keys.Seal, keys.Open);

    private static LibraryFolder Read(LibraryFolder folder)
    {
        folder.Read();
        return folder;
    }

    private static byte[]? ReadPlain(string path)
    {
        try
        {
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
