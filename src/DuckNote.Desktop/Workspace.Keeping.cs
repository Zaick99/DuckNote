using System.IO;
using Avalonia.Threading;
using DuckNote.Desktop.Notes;
using DuckNote.App.Vault;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Status;

namespace DuckNote.Desktop;

/// <summary>
/// Quello che tiene al sicuro la nota mentre la si usa: gli avvisi che restano sullo schermo, la
/// cartella dei libri cambiata da un altro computer con l'app aperta, la copia di recupero di una
/// chiusura andata male, le versioni precedenti delle pagine. Uguale nelle due app.
/// </summary>
public sealed partial class Workspace
{
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(4);

    private readonly List<StayingNotice> _unsaid = [];
    private Action<StayingNotice>? _staying;
    private volatile int _generation;
    private int _outsideSeen;
    private DateTime _looked;
    private bool _looking;
    private string? _leftCopy;

    /// <summary>Un avviso serio, che resta finche' non lo si chiude. Quelli nati prima che la finestra ascoltasse arrivano appena ascolta.</summary>
    public event Action<StayingNotice>? Staying
    {
        add
        {
            _staying += value;
            StayingNotice[] late = [.. _unsaid];
            _unsaid.Clear();

            foreach (StayingNotice notice in late)
            {
                value?.Invoke(notice);
            }
        }
        remove => _staying -= value;
    }

    /// <summary>L'ultimo testo scritto passa nella nota (gli editor web): prima di unirla a quella di un altro computer.</summary>
    public Func<Task>? Settling { get; set; }

    private void Warn(StayingNotice notice)
    {
        if (_staying is { } tell)
        {
            tell(notice);
            return;
        }

        _unsaid.RemoveAll(known => known.Key == notice.Key);
        _unsaid.Add(notice);
    }

    /// <summary>La nota si e' appena aperta: da qui le novita' della vecchia non contano piu', e si dice quello che non va.</summary>
    private void StartKeeping(LibraryOpened opened)
    {
        _outsideSeen = 0;

        foreach (StayingNotice notice in Disk.Notices(opened))
        {
            Warn(notice);
        }

        if (Book.Unreadable is { Count: > 0 } odd)
        {
            string names = string.Join(", ", odd.Take(4).Select(page => L.Quote(PageIds.Title(page.Name))));
            Warn(new StayingNotice("nonlette",
                odd.Count == 1 ? L.F($"{names} non si apre") : L.F($"{odd.Count} pagine non si aprono"),
                (odd.Count == 1 ? string.Empty : names + ". ") + L.T("Il contenuto è rovinato o viene da una versione più nuova. Resta tale e quale nella nota: puoi riprendere una versione precedente."),
                NoticeGoals.Versions, odd[0].Id));
        }

        OfferUnsaved();
    }

    // ------------------------------------------------------------------ un altro computer

    /// <summary>
    /// La finestra e' tornata davanti: se intanto la cartella dei libri l'ha cambiata un altro
    /// computer (o un altro programma), le sue pagine arrivano qui.
    /// </summary>
    public void CheckOutside()
    {
        if (IsLocked || IsDamaged || _looking || DateTime.UtcNow - _looked < LookEvery)
        {
            return;
        }

        _looking = true;
        _io.RunAsync(() =>
        {
            Tell(Disk.Refresh());
            return true;
        }).ContinueWith(task =>
        {
            // un errore di lettura qui non e' un problema della nota: si riguarda la prossima volta
            _ = task.Exception;
            OnUi(() =>
            {
                _looking = false;
                _looked = DateTime.UtcNow;
            });
        }, TaskScheduler.Default);
    }

    /// <summary>Dal thread delle scritture: quello che la cartella ha portato va mostrato.</summary>
    private void Tell(OutsideNews? news)
    {
        IReadOnlyList<ListedPage> over = Disk.TakeOverwritten();

        if (news is null && over.Count == 0)
        {
            return;
        }

        int generation = _generation;
        OnUi(async () =>
        {
            if (generation != _generation || IsLocked)
            {
                return;
            }

            foreach (ListedPage page in over)
            {
                Warn(new StayingNotice("sopra/" + page.Id, L.F($"«{PageIds.Title(page.Name)}» era cambiata anche altrove"),
                    L.T("Resta il testo scritto qui; l'altro è fra le sue versioni precedenti."), NoticeGoals.Versions, page.Id));
            }

            if (news is null)
            {
                return;
            }

            if (Settling is { } settle)
            {
                await settle();
            }

            if (generation == _generation && !IsLocked && !IsDamaged)
            {
                TakeIn(news);
            }
        });
    }

    private void TakeIn(OutsideNews news)
    {
        if (news.Count <= _outsideSeen)
        {
            return;
        }

        MergeResult result = LibraryMerge.Combine(news.From, Book.Snapshot(), news.Theirs);

        if (!Replace(result.Archive))
        {
            return;
        }

        _outsideSeen = news.Count;
        KeepClashes(result);
        Touch();

        // le pagine cambiate da tutte e due le parti le ha gia' messe da parte chi ha scritto: qui si dicono tutte
        List<PageClash> clashes = [.. news.Merged.Clashes, .. result.Clashes.Where(clash => news.Merged.Clashes.All(known => known.Id != clash.Id))];

        foreach (PageClash clash in clashes)
        {
            Warn(new StayingNotice("sopra/" + clash.Id, L.F($"«{PageIds.Title(clash.Name)}» era cambiata anche altrove"),
                L.T("Resta il testo scritto qui; l'altro è fra le sue versioni precedenti."), NoticeGoals.Versions, clash.Id));
        }

        if (clashes.Count == 0)
        {
            string[] names = [.. news.Merged.Added.Concat(news.Merged.Updated).Concat(news.Merged.Removed).Distinct().Take(3).Select(name => L.Quote(PageIds.Title(name)))];
            Say(names.Length == 0
                ? L.T("La nota è cambiata su un altro computer: ora è aggiornata anche qui.")
                : L.F($"Aggiornato da un altro computer: {string.Join(", ", names)}."));
        }
    }

    /// <summary>La nota con dentro altro, al posto di quella aperta: la pagina che si guarda resta quella.</summary>
    private bool Replace(NoteArchive photo)
    {
        if (Notebook.Load(photo) is not { } restored)
        {
            return false;
        }

        Book = restored;
        _lastPhoto = photo;
        _groupHosts = null;
        _noteHosts = null;
        _mapHostsOf = null;
        _agenda = null;
        NoteReplaced?.Invoke();
        GroupsChanged?.Invoke();
        CalendarChanged?.Invoke();
        SyncHosts();
        return true;
    }

    private void KeepClashes(MergeResult result)
    {
        foreach (PageClash clash in result.Clashes)
        {
            _io.RunAsync(() =>
            {
                Disk.KeepOther(clash, result.Archive);
                return true;
            });
        }
    }

    // ------------------------------------------------------------------ la copia di recupero

    private static IReadOnlyList<string> RescueCopies => AppPaths.RescueNotes;

    /// <summary>
    /// L'ultima chiusura non era riuscita a salvare e aveva lasciato una copia: se dice le stesse
    /// cose della nota non serve piu', se no si chiede. (Con la cassaforte la copia e' cifrata e la
    /// riprende lo sblocco.)
    /// </summary>
    private void OfferUnsaved()
    {
        _leftCopy = null;

        if (VaultSession.Exists)
        {
            return;
        }

        foreach (string path in RescueCopies)
        {
            if (ReadPlain(path) is not { Length: > 0 } bytes || NoteArchive.Load(bytes) is not { Pages.Count: > 0 } copy)
            {
                continue;
            }

            if (copy.Digest() == Book.Snapshot().Digest())
            {
                Forget(path);
                continue;
            }

            _leftCopy = path;
            DateTime when = File.GetLastWriteTime(path);
            Warn(new StayingNotice("recupero", L.T("C'è del testo non salvato dall'ultima volta"),
                L.F(System.Globalization.CultureInfo.CurrentCulture, $"DuckNote si era chiuso senza riuscire a scrivere la nota, e ne ha tenuto una copia ({when:g}). Riprendila: dove una pagina è diversa vale la copia, e quella di adesso va fra le versioni precedenti."),
                NoticeGoals.Rescue));
            return;
        }
    }

    /// <summary>La copia di recupero torna nella nota; il testo di adesso, dove e' diverso, va fra le versioni.</summary>
    public bool TakeRescue()
    {
        if (IsLocked || IsDamaged || _leftCopy is not { } path || ReadPlain(path) is not { } bytes || NoteArchive.Load(bytes) is not { } copy)
        {
            return false;
        }

        MergeResult result = LibraryMerge.Combine(null, copy, Book.Snapshot());

        if (!Replace(result.Archive))
        {
            return false;
        }

        KeepClashes(result);

        // la copia si toglie solo quando il suo testo e' davvero nella nota
        if (SaveNote(force: true, wait: true))
        {
            Forget(path);
            _leftCopy = null;
        }

        Say(L.T("Testo ripreso dalla copia."));
        return true;
    }

    public void DropRescue()
    {
        if (_leftCopy is { } path)
        {
            Forget(path);
            _leftCopy = null;
        }
    }

    private static void Forget(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>
    /// La nota intera da mettere in salvo quando non si e' riusciti a scriverla. Se e' il cestino a
    /// farla troppo grande, senza: meglio perdere il cestino che l'ultima modifica.
    /// </summary>
    private byte[] UnsavedNote()
    {
        NoteArchive photo = Book.Snapshot();

        try
        {
            return photo.Save();
        }
        catch (NoteTooLargeException)
        {
            photo.Trash = null;

            foreach (string file in photo.Extras.Keys.Where(name => name.StartsWith(NoteTrash.FilesFolder, StringComparison.Ordinal)).ToArray())
            {
                photo.Extras.Remove(file);
            }

            return photo.Save();
        }
    }

    // ------------------------------------------------------------------ versioni precedenti

    /// <summary>Le versioni tenute di una pagina, dalla piu' recente (si leggono dopo le scritture in coda).</summary>
    public Task<IReadOnlyList<PageVersion>> Versions(string page) => _io.RunAsync(() => Disk.Versions(page));

    public Task<TrashedPage?> Version(string page, string key) => _io.RunAsync(() => Disk.Version(page, key));

    /// <summary>
    /// Una pagina torna com'era. Quella di adesso si tiene prima fra le versioni: si puo' tornare
    /// indietro anche da qui. Con <paramref name="beside"/> quella di adesso resta e la vecchia
    /// arriva come pagina nuova, accanto.
    /// </summary>
    public async Task<bool> PutBack(string page, TrashedPage old, bool beside, DateTime when)
    {
        if (Settling is { } settle)
        {
            await settle();
        }

        if (IsLocked || IsDamaged)
        {
            return false;
        }

        NoteArchive photo = Book.Snapshot();
        int at = photo.Pages.FindIndex(known => known.Id == page);

        if (at < 0 && !beside)
        {
            return false;
        }

        ArchivedPage? now = at < 0 ? null : photo.Pages[at];
        string id = page;

        if (beside)
        {
            id = PageIds.Fresh();
            string name = L.F(System.Globalization.CultureInfo.CurrentCulture, $"{PageIds.Title(old.Name)} ({when.ToLocalTime():g})");
            photo.Pages.Insert(at + 1, new ArchivedPage(id, PageIds.Clean(name), NoteTrash.Unpack(old, photo), now?.VolumeId ?? photo.Volumes[0].Id));
        }
        else
        {
            byte[] current = now!.Xaml;
            NoteArchive before = Book.Snapshot();
            await _io.RunAsync(() =>
            {
                Disk.KeepVersion(page, now.Name, current, before);
                return true;
            });

            if (IsLocked)
            {
                return false;
            }

            NoteTrash.PutBack(old, photo);
        }

        return Reopen(photo, id);
    }

    private static void OnUi(Action work) => Dispatcher.UIThread.Post(work);
}
