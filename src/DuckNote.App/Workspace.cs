using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Documents;
using System.Windows.Threading;
using DuckNote.App.Editor;
using DuckNote.App.Scanning;
using DuckNote.App.Storage;
using DuckNote.App.Vault;
using DuckNote.Notes.Calendar;
using DuckNote.Notes.Groups;
using DuckNote.Notes.Hosts;
using DuckNote.Notes.Maps;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Scanning;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Sheets;
using DuckNote.Notes.Status;

namespace DuckNote.App;

/// <summary>
/// Lo stato dell'applicazione, condiviso dalle pagine: impostazioni, nota, cassaforte, tabella
/// degli host. Le pagine mostrano e chiedono; qui si decide cosa si salva, cosa si analizza e
/// quando.
/// </summary>
public sealed partial class Workspace
{
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _fresh = new() { Interval = TimeSpan.FromMilliseconds(1600) };
    private readonly DispatcherTimer _monitor = new();
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(20) };

    /// <summary>L'orologio dei promemoria del calendario: batte ogni 20 secondi.</summary>
    private readonly DispatcherTimer _calendarTick = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly ReminderClock _reminders = new();

    /// <summary>Raggruppa gli avvisi "gli host sono cambiati": durante un'analisi ne arrivano a decine al secondo.</summary>
    private readonly DispatcherTimer _hosts = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(150) };

    /// <summary>Le scritture su disco, fuori dal thread dell'interfaccia.</summary>
    private readonly Storage.IoQueue _io = new();

    private readonly Dispatcher _ui = Dispatcher.CurrentDispatcher;

    private DateTime _lastActivity = DateTime.UtcNow;
    private bool _treeWarned;
    private bool _dirty;
    private bool _wiped;

    // le scritture della nota: l'ultima chiesta, il numero della fotografia e l'ultimo esito arrivato
    private Task<Exception?> _lastWrite = Task.FromResult<Exception?>(null);
    private long _revision;
    private long _settled;

    // le ultime modifiche cifrate, tenute al blocco quando il disco non le ha accettate
    private byte[]? _rescue;

    // le impostazioni riservate: quelle rimaste in chiaro da migrare, e le ultime scritte nel contenitore
    private string? _legacyReserved;
    private string _reservedWritten = string.Empty;

    public Workspace(AppSettings settings)
    {
        Settings = settings;

        _save.Tick += (_, _) =>
        {
            _save.Stop();
            SaveNote();
        };

        _fresh.Tick += async (_, _) =>
        {
            _fresh.Stop();

            if (IsLocked)
            {
                return;
            }

            if (Session.IsRunning)
            {
                // c'e' gia' un'analisi (quella dell'indirizzo scritto prima, o il monitoraggio):
                // i nuovi aspettano che finisca, non il giro dopo del monitoraggio. Prima si
                // perdevano: tre nomi scritti di fila, e solo il primo veniva controllato.
                _fresh.Start();
                return;
            }

            IReadOnlyList<string> waiting = Session.NeverChecked(Watched(settled: true));

            if (waiting.Count > 0)
            {
                await Scan(string.Join(',', waiting), keep: true, automatic: true);
            }
        };

        _monitor.Tick += async (_, _) =>
        {
            NextCheck = DateTime.UtcNow + _monitor.Interval;
            MonitorChanged?.Invoke();

            // tutti gli indirizzi gia' in tabella, anche l'ultimo scritto se il cursore e'
            // rimasto subito dopo: e' entrato in tabella quando la parola si e' fermata. Fuori
            // resta solo una parola ancora a meta', che in tabella non c'e'.
            if (Session.IsRunning || IsLocked || Monitored() is not { Count: > 0 } hosts)
            {
                return;
            }

            await Scan(string.Join(',', hosts), keep: true, automatic: true);
        };

        _idle.Tick += (_, _) =>
        {
            if (Vault.IsOpen && Settings.AutoLockMinutes > 0
                && (DateTime.UtcNow - _lastActivity).TotalMinutes >= Settings.AutoLockMinutes)
            {
                Lock(Settings.AutoLockMinutes == 1 ? L.T("ferma da un minuto") : L.F($"ferma da {Settings.AutoLockMinutes} minuti"));
            }
        };

        Session.Finished += (_, _) =>
        {
            Session.MarkInSheets(SheetHosts());
            Session.MarkOnMap(MapHosts());
            KeepLastScan();
            LearnCertificates();
            RaiseHosts();

            // un'analisi chiesta mentre questa girava (un gruppo appena creato): tocca a lei
            if (_waiting.Count > 0)
            {
                string next = _waiting[0];
                _waiting.RemoveAt(0);
                _ui.BeginInvoke(() => ScanSoon(next));
            }
        };

        _calendarTick.Tick += (_, _) =>
        {
            if (IsLocked || IsDamaged)
            {
                return;
            }

            IReadOnlyList<AgendaAlert> due = _reminders.Tick(Calendar, DateTime.Now);
            CalendarTick?.Invoke();

            if (due.Count > 0)
            {
                RemindersDue?.Invoke(due);
            }
        };

        Session.Rows.CollectionChanged += (_, _) => RaiseHosts();
        Session.PropertyChanged += (_, _) => RaiseHosts();

        _hosts.Tick += (_, _) =>
        {
            _hosts.Stop();
            HostsChanged?.Invoke();
        };

        // la nota ha il suo esito (Settle) e il suo indicatore; qui le altre scritture
        _io.Failed += (what, problem) =>
        {
            if (what != "nota")
            {
                _ui.BeginInvoke(() => Say(L.T("Salvataggio non riuscito: ") + DuckNote.Notes.Status.SaveStatus.Why(problem, autosave: false)));
            }
        };
    }

    /// <summary>
    /// Avvisa che gli host sono cambiati, ma non a ogni singolo risultato: il primo avviso
    /// fa partire un breve conto e tutti quelli che arrivano nel frattempo valgono come uno.
    /// </summary>
    private void RaiseHosts()
    {
        if (!_hosts.IsEnabled)
        {
            _hosts.Start();
        }
    }

    /// <summary>Il foglio aperto nell'editor: e' quello che cambia quando si tocca la nota.</summary>
    public Sheet? CurrentSheet { get; set; }

    public AppSettings Settings { get; }

    public VaultSession Vault { get; } = new();

    /// <summary>Dove sta la nota: la cartella dei libri e la copia intera (vedi <see cref="NoteStore"/>).</summary>
    public NoteStore Disk => _disk ??= new NoteStore(Vault);

    private NoteStore? _disk;

    public ScanSession Session { get; } = new();

    private SnmpReader? _snmp;

    /// <summary>Le letture chieste dalla mappa, SNMP o API (interfacce, vicini, tabelle MAC, traffico, dischi).</summary>
    public SnmpReader Snmp => _snmp ??= CreateSnmp();

    /// <summary>Gli accessi per apparato sono cambiati (le Impostazioni, lo sblocco): la mappa aggiorna il suo elenco.</summary>
    public event Action? AccessChanged;

    private SnmpReader CreateSnmp()
    {
        SnmpReader reader = new(vendors: () => Session.VendorLookup);
        // il certificato fatto da se' di una console visto la prima volta: lo si ricorda nell'accesso
        reader.CertificateSeen += (profile, host, fingerprint) => _ = DuckNote.App.Scanning.UiThread.Run(() => RememberCertificate(profile, host, fingerprint));
        return reader;
    }

    /// <summary>Gli accessi modificati nelle Impostazioni: si salvano, le letture ripartono da capo, la mappa li rilegge.</summary>
    public void AccessEdited()
    {
        Snmp.Forget();
        Settings.Save();
        AccessChanged?.Invoke();
    }

    /// <summary>Un accesso ha cambiato nome (le Impostazioni, la scheda di un apparato): la pagina della mappa, se e' aperta, lo segue.</summary>
    public event Action<string, string>? AccessRenamed;

    /// <summary>
    /// Un accesso ha cambiato nome: gli apparati delle mappe della nota che lo usavano prendono il
    /// nome nuovo, qui nel documento da salvare (la pagina della mappa, se e' aperta, fa lo stesso
    /// sul suo). Senza, sulla scheda resterebbe un accesso «che non c'è più».
    /// </summary>
    public void RenameAccess(string from, string to)
    {
        if (IsLocked || IsDamaged)
        {
            return;
        }

        (byte[]? next, int count) = NetworkMap.RenameAccess(Book.Map, from, to);

        if (count > 0 && next is not null)
        {
            Book.Map = next;
            TouchBook();
        }

        AccessRenamed?.Invoke(from.Trim(), to.Trim());
    }

    /// <summary>L'SNMP predefinito e' cambiato (versione, utente v3): la scheda della mappa sa se «SNMP v3» ha un utente.</summary>
    public event Action? SnmpDefaultChanged;

    /// <summary>Community, utente o protocolli dell'SNMP predefinito cambiati: le letture ripartono, la mappa lo sa.</summary>
    public void SnmpDefaultEdited()
    {
        Snmp.Forget();
        SnmpDefaultChanged?.Invoke();
    }

    /// <summary>
    /// Il certificato fatto da se' di una console o di un router, visto la prima volta da un accesso:
    /// si ricorda nell'accesso per quell'indirizzo, e da li' vale solo quello (come per SSH).
    /// </summary>
    private void RememberCertificate(string profile, string host, string fingerprint)
    {
        string value = DuckNote.Scan.Api.ApiCertificateCheck.Normalize(fingerprint);
        if (IsLocked || value.Length == 0 || host.Length == 0
            || DuckNote.Notes.Settings.AccessProfiles.Named(Settings.AccessProfiles, profile) is not { } access
            || access.Certificates.ContainsKey(host) || access.Certificates.Count >= DuckNote.Notes.Settings.AccessProfile.MostCertificates)
        {
            return;
        }

        access.Certificates[host] = value;
        Settings.Save();
        string pretty = DuckNote.Scan.Api.ApiCertificateCheck.Pretty(value);
        Say(L.F($"Accesso «{profile}»: ricordato il certificato di {host} ({(pretty.Length > 23 ? pretty[..23] + "…" : pretty)}). Da ora per {host} vale solo questo."));
    }

    public Book Book { get; private set; } = Book.Of(Doc.Empty());

    /// <summary>La nota e' chiusa a chiave: la cassaforte esiste ma la chiave non e' in memoria.</summary>
    public bool IsLocked { get; private set; }

    /// <summary>
    /// Si sta fotografando la nota per scriverla: i riquadri escono dal documento e ci tornano.
    /// Per WPF sono modifiche come le altre; chi ascolta il testo non deve contarle come lavoro,
    /// o ogni salvataggio ne chiederebbe un altro, per sempre.
    /// </summary>
    public bool IsSaving { get; private set; }

    /// <summary>Quando la nota e' stata scritta l'ultima volta (null finche' non succede).</summary>
    public DateTime? LastSaved { get; private set; }

    /// <summary>Il contenitore non ha superato la verifica: si mostra un avviso e non si salva nulla.</summary>
    public bool IsDamaged => Vault.IsDamaged;

    /// <summary>Dove sta il cursore nell'editor (riga e colonna): l'indirizzo che sta scrivendo non conta ancora.</summary>
    public Func<(Paragraph? Row, int Column)>? Caret { get; set; }

    public event Action<string>? Status;

    /// <summary>La nota e' appena stata scritta.</summary>
    public event Action? Saved;

    /// <summary>Nella nota c'e' qualcosa che non e' ancora su disco (la prima modifica dopo un salvataggio).</summary>
    public event Action? Unsaved;

    /// <summary>Una scrittura della nota e' partita: l'indicatore dice «Salvataggio…».</summary>
    public event Action? Saving;

    /// <summary>L'errore dell'ultima scrittura della nota, finche' una dopo non riesce (null: tutto salvato).</summary>
    public Exception? SaveProblem { get; private set; }

    /// <summary>Ci sono modifiche che aspettano di essere scritte.</summary>
    public bool HasUnsaved => _dirty;

    /// <summary>Una scrittura della nota e' partita e non e' ancora finita.</summary>
    public bool IsWriting => _revision > _settled;

    /// <summary>Le scritture della nota fallite di fila: i nuovi tentativi si diradano.</summary>
    private int _failures;

    /// <summary>
    /// Salva subito, anche senza modifiche nuove: il comando Salva (Ctrl+S, ⌘S) e il «Riprova»
    /// dello stato del salvataggio.
    /// </summary>
    public void SaveNow() => SaveNote(force: true);

    /// <summary>Gli host della tabella o il loro stato sono cambiati.</summary>
    public event Action? HostsChanged;

    /// <summary>La nota e' stata sostituita per intero (apertura, sblocco, blocco).</summary>
    public event Action? NoteReplaced;

    /// <summary>La cassaforte e' cambiata (creata, aperta, chiusa, tolta).</summary>
    public event Action? VaultChanged;

    /// <summary>Si e' chiusa a chiave: la finestra deve coprirsi.</summary>
    public event Action? Locked;

    /// <summary>Qualcuno vuole vedere la scheda di un host (dalla nota, dall'elenco host).</summary>
    public event Action<string>? HostRequested;

    /// <summary>Si chiede di portare del contenuto in nota (una tabella di risultati).</summary>
    public event Action<IReadOnlyList<string>, IReadOnlyList<IReadOnlyList<string>>>? TableToNote;

    public void RequestHost(string host) => HostRequested?.Invoke(host);

    public void SendTable(IReadOnlyList<string> header, IReadOnlyList<IReadOnlyList<string>> rows) =>
        TableToNote?.Invoke(header, rows);

    public void Say(string message) => Status?.Invoke(message);

    public void Activity() => _lastActivity = DateTime.UtcNow;

    // ------------------------------------------------------------------ nota

    public void Start()
    {
        Session.RestoreHidden(HostList.Parse(Settings.IgnoredHosts));
        IsLocked = VaultSession.Exists;

        // con la cassaforte i valori riservati stanno nel contenitore; quelli rimasti in chiaro in
        // settings.json da una versione di prima restano dove sono finche' il primo sblocco non li
        // porta dentro (togliendoli prima si perderebbero, se lo sblocco non arriva)
        if (IsLocked)
        {
            _legacyReserved = ReservedSettings.Any(Settings) ? ReservedSettings.Write(Settings) : null;
            Settings.KeepReservedOut = _legacyReserved is null;
        }

        Settings.Saved += KeepReserved;

        if (!IsLocked)
        {
            OpenNote();
        }

        StartTimers();
    }

    /// <summary>Legge la nota (dalla cassaforte se e' aperta) e l'ultima scansione.</summary>
    public void OpenNote()
    {
        _io.Drain();
        _generation++;
        _outsideSeen = 0;
        byte[]? stored = Vault.IsOpen ? Vault.Note : ReadPlain(AppPaths.Note);
        DuckNote.Notes.Library.LibraryOpened? opened = Vault.IsDamaged ? null : Disk.Open();
        bool fresh = false;
        bool retold = false;
        _treeWarned = Disk.TreeProblem is not null;

        if (Vault.IsDamaged)
        {
            Book = Book.Of(Welcome.Damaged());
            Say(L.T("Contenitore danneggiato: salvataggio sospeso."));
        }
        else if (Book.Load(opened?.Archive) is { } saved)
        {
            Book = saved;
            retold = Book.Retell();
            StartTrash(opened!.Archive);
            StartKeeping(opened!);
            string said = Disk.Describe(opened!);
            Say(said.Length > 0 ? said : Vault.IsOpen ? L.T("Nota aperta dalla cassaforte.") : L.T("Nota aperta."));
        }
        else
        {
            Book = Book.Of(Welcome.Note(), Welcome.Title);
            fresh = true;
            Say(stored is { Length: > 0 } ? L.T("La nota salvata non si legge: ne apro una nuova (la vecchia resta in note.xaml.bak).") : L.T("Nota nuova."));

            if (stored is { Length: > 0 } && !Vault.IsOpen)
            {
                TryCopy(AppPaths.Note, AppPaths.NoteBackup);
            }

            if (opened is not null)
            {
                StartKeeping(opened);
            }
        }

        if (Vault.IsOpen)
        {
            Session.RestoreHidden(HostList.Parse(Vault.Hidden));
        }

        // i gruppi e le mappe della nota nuova prima delle righe: la Ricerca al volo non torna all'avvio
        _mapHosts = null;
        _groupHosts = null;
        Session.Restore(LastScanFile.Read(Vault.IsOpen ? Vault.LastScan : ReadText(AppPaths.LastScan)), Remembered);
        _remembered = [.. Session.Rows];

        _dirty = fresh || retold || Book.NeedsRewrite;
        _noteHosts = null;
        _agenda = null;
        CurrentSheet = null;
        NoteReplaced?.Invoke();
        GroupsChanged?.Invoke();
        SyncHosts();
        LearnCertificates();

        if (_dirty)
        {
            SaveNote();
        }

        // i promemoria scattati mentre la nota era chiusa non suonano: li dice il riepilogo
        if (!IsDamaged)
        {
            _reminders.Start(DateTime.Now);
            CalendarChanged?.Invoke();
            CalendarOpened?.Invoke(Calendar.Summary(DateTime.Now));
        }
        else
        {
            _reminders.Stop();
        }
    }

    /// <summary>
    /// Il testo della pagina aperta e' cambiato: si salva fra poco, a meno che non si continui a
    /// scrivere. Per tutto il resto (una pagina nuova, un nome, la mappa, il calendario) c'e'
    /// <see cref="TouchBook"/>: la pagina aperta resta nel suo file cosi' com'e'.
    /// </summary>
    public void Touch()
    {
        CurrentSheet?.Changed();
        TouchBook();
    }

    /// <summary>
    /// Nella nota e' cambiato qualcosa che non e' il testo della pagina aperta. Segnare anche quella
    /// la riscriverebbe come la scrive questo computer, senza che nessuno l'abbia toccata: in una
    /// cartella condivisa e' una modifica in piu' per gli altri, e una versione precedente inutile.
    /// </summary>
    public void TouchBook()
    {
        if (!_dirty)
        {
            _dirty = true;
            Unsaved?.Invoke();
        }

        _noteHosts = null;
        _save.Interval = TimeSpan.FromMilliseconds(Settings.AutosaveEnabled ? Settings.AutosaveDebounceMs : 4000);

        if (Settings.AutosaveEnabled)
        {
            _save.Stop();
            _save.Start();
        }
    }
    /// <summary>
    /// Salva la nota. La fotografia dei fogli si fa qui (e solo di quelli cambiati); comprimere,
    /// cifrare e scrivere vanno nel thread delle scritture, cosi' chi scrive non si ferma mai.
    /// <paramref name="wait"/> aspetta che la scrittura sia finita e dice com'e' andata: true solo
    /// se sul disco c'e' la nota di adesso. Chi sta per chiudere o bloccare con false si ferma, o
    /// tiene una copia di recupero, invece di perdere l'ultima modifica. Senza attesa l'esito
    /// arriva dopo (<see cref="Saved"/>, <see cref="Unsaved"/>, <see cref="SaveProblem"/>).
    /// </summary>
    public bool SaveNote(bool force = false, bool wait = false, bool full = false)
    {
        if ((!_dirty && !force) || IsLocked)
        {
            return !wait || Settled();
        }

        if (Vault.IsDamaged)
        {
            // sopra un contenuto danneggiato non si scrive: la modifica resta in memoria
            SaveProblem = new InvalidOperationException(L.T("Il contenuto della cassaforte è danneggiato: la nota non si scrive."));
            Unsaved?.Invoke();
            return false;
        }

        bool sealedNote = VaultSession.Exists;

        if (sealedNote && !Vault.IsOpen)
        {
            return false;
        }

        NoteArchive photo;
        IsSaving = true;

        try
        {
            photo = Book.Snapshot();
            CollectTrash(photo);
        }
        finally
        {
            IsSaving = false;
        }
        _dirty = false;
        long revision = ++_revision;
        Saving?.Invoke();
        int seen = _outsideSeen;
        Task<Exception?> done = _io.Post("nota", () => Tell(Disk.Write(photo, full, seen)));

        _lastWrite = done;
        done.ContinueWith(task => _ui.BeginInvoke(() => Settle(revision, task.Result)), TaskScheduler.Default);
        return !wait || Settled();
    }

    /// <summary>
    /// Aspetta l'ultima scrittura della nota e dice se sul disco c'e' la nota di adesso: non se ci
    /// sono modifiche non ancora fotografate, non se la scrittura e' fallita.
    /// </summary>
    private bool Settled()
    {
        Exception? problem = _lastWrite.GetAwaiter().GetResult();
        _io.Drain();

        if (problem is not null)
        {
            _dirty = true;
        }

        return problem is null && !_dirty;
    }

    /// <summary>
    /// L'esito di una scrittura, nel thread dell'interfaccia. Un esito piu' vecchio di uno gia'
    /// arrivato non conta: una scrittura riuscita dopo una fallita contiene anche le modifiche di
    /// quella, e viceversa una fallita lascia la modifica da salvare.
    /// </summary>
    private void Settle(long revision, Exception? problem)
    {
        if (revision < _settled)
        {
            return;
        }

        _settled = revision;

        if (problem is null)
        {
            _failures = 0;
            SaveProblem = null;
            LastSaved = DateTime.Now;
            Saved?.Invoke();
            WarnTree();
            return;
        }

        _dirty = true;
        SaveProblem = problem;
        _failures++;
        Unsaved?.Invoke();

        // si riprova da sola, sempre piu' di rado (5, 10, 20, 40 secondi, poi ogni minuto): un
        // disco che torna a posto si accorge della modifica senza che si debba scrivere ancora
        if (Settings.AutosaveEnabled && !IsLocked)
        {
            _save.Stop();
            _save.Interval = TimeSpan.FromSeconds(Math.Min(60, 5 * Math.Pow(2, Math.Min(4, _failures - 1))));
            _save.Start();
        }

        // a cassaforte bloccata il messaggio giusto e' quello del blocco (la copia di recupero)
        if (!IsLocked)
        {
            Say(Unwritten(problem));
        }
    }

    /// <summary>
    /// La cartella dei libri non si scrive (la nota si', intera): lo si dice una volta, e di nuovo
    /// solo dopo che e' tornata a scriversi e si e' fermata ancora.
    /// </summary>
    private void WarnTree()
    {
        if (Disk.TreeProblem is null)
        {
            _treeWarned = false;
            return;
        }

        if (!_treeWarned && !IsLocked)
        {
            _treeWarned = true;
            Warn(new StayingNotice("cartella", L.T("La cartella dei libri non si scrive"),
                L.F($"{NoteStore.Shown(Disk.Root)}: la nota si salva intera sul computer, niente va perso. ") + SaveStatus.Why(Disk.TreeProblem, Settings.AutosaveEnabled), NoticeGoals.Folder));
        }
    }

    /// <summary>Perche' una scrittura non e' andata, detto a chi usa l'app.</summary>
    private string Unwritten(Exception problem) =>
        L.T("Salvataggio non riuscito: ") + DuckNote.Notes.Status.SaveStatus.Why(problem, Settings.AutosaveEnabled);

    /// <summary>La nota fotografata subito, a scritture finite: per cifrare, togliere la cifratura, cambiare password.</summary>
    private NoteArchive Photo()
    {
        _io.Drain();
        IsSaving = true;

        try
        {
            return Book.Snapshot();
        }
        finally
        {
            IsSaving = false;
        }
    }

    // ------------------------------------------------------------------ host della nota

    /// <summary>
    /// Gli indirizzi scritti in tutte le pagine. Quello che il cursore sta ancora scrivendo non
    /// conta, a meno che la riga non si consideri finita (<paramref name="settled"/>).
    /// </summary>
    public IReadOnlyList<string> NoteHosts(bool settled = false)
    {
        (Paragraph? writing, int caret) = settled || Caret is null ? (null, -1) : Caret();
        List<string> hosts = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach ((Paragraph? row, HostToken token) in Written())
        {
            if (caret >= 0 && ReferenceEquals(row, writing) && HostTokens.Touches(token, caret))
            {
                continue;
            }

            if (seen.Add(token.Value) && !Session.IsHidden(token.Value))
            {
                hosts.Add(token.Value);
            }
        }

        // gli apparati della mappa si controllano come gli indirizzi scritti
        foreach (string host in MapHosts())
        {
            if (seen.Add(host) && !Session.IsHidden(host))
            {
                hosts.Add(host);
            }
        }

        return hosts;
    }

    /// <summary>Gli indirizzi scritti nei fogli (non quelli delle mappe), senza quelli messi da parte: il gruppo «Nota».</summary>
    public IReadOnlyList<string> SheetHosts() =>
        [.. Written().Select(pair => pair.Token.Value).Where(host => !Session.IsHidden(host)).Distinct(StringComparer.OrdinalIgnoreCase)];

    private IReadOnlyList<string>? _mapHosts;

    /// <summary>Gli indirizzi degli apparati della mappa (letti una volta per modifica della mappa).</summary>
    private IReadOnlyList<string> MapHosts() => _mapHosts ??= NetworkMap.Hosts(Book.Map);

    /// <summary>Come compare l'host su una mappa della nota (l'indirizzo dell'apparato), o null se non c'e'.</summary>
    public string? MapHostOf(HostRow row)
    {
        if (IsLocked || Book.Map is null)
        {
            return null;
        }

        HashSet<string> names = new(row.Names(), StringComparer.OrdinalIgnoreCase);
        return MapHosts().FirstOrDefault(names.Contains);
    }

    /// <summary>
    /// Le mappe della rete sono cambiate nella loro pagina: si tengono (se sono davvero un
    /// documento di mappe) e si salvano fra poco, come un foglio, dentro la nota e quindi nella
    /// cassaforte. Gli indirizzi degli apparati entrano fra quelli che DuckNote controlla.
    /// </summary>
    public void UpdateMap(string json)
    {
        if (IsLocked || IsDamaged || NetworkMap.Clean(json) is not { } clean)
        {
            return;
        }

        byte[]? next = NetworkMap.IsBlank(clean) ? null : clean;

        if (Book.Map is { } current ? next is not null && current.AsSpan().SequenceEqual(next) : next is null)
        {
            return;
        }

        Book.Map = next;
        _mapHosts = null;
        TouchBook();
        SyncHosts(settled: true);
    }

    /// <summary>Le mappe della nota per la pagina della mappa (null: la nota non ne ha).</summary>
    public string? MapJson => Book.Map is { Length: > 0 } map ? System.Text.Encoding.UTF8.GetString(map) : null;

    private List<(Paragraph? Row, HostToken Token)>? _noteHosts;

    /// <summary>
    /// Quanti indirizzi c'erano l'ultima volta che si e' letta la nota. Per mostrare un numero
    /// (scheda del monitoraggio) senza rileggere tutto mentre si scrive.
    /// </summary>
    public int NoteHostCount { get; private set; }

    /// <summary>
    /// Gli indirizzi scritti nei fogli (non in quelli coi controlli sospesi), con la riga in cui stanno. Leggere l'intera nota
    /// costa: lo si fa una volta per modifica (<see cref="Touch"/> butta via il risultato), non
    /// a ogni domanda, e le domande sono tante (barra, contatori, tabella, monitoraggio).
    /// </summary>
    private List<(Paragraph? Row, HostToken Token)> Written()
    {
        if (_noteHosts is { } kept)
        {
            return kept;
        }

        // ogni foglio tiene i suoi finche' non cambia: scrivendo si rilegge solo quello aperto
        List<(Paragraph? Row, HostToken Token)> found = [.. Book.Sheets.Where(sheet => !IsQuiet(sheet.Id)).SelectMany(sheet => sheet.Hosts)];

        NoteHostCount = found.Select(pair => pair.Token.Value).Concat(MapHosts()).Distinct(StringComparer.OrdinalIgnoreCase).Count(host => !Session.IsHidden(host));

        return _noteHosts = found;
    }

    /// <summary>
    /// Allinea la tabella alla nota. Per aggiungere una riga si aspetta la parola finita; per
    /// toglierla no: quel che e' scritto e' scritto, anche col cursore addosso.
    /// </summary>
    public void SyncHosts(bool settled = false)
    {
        IReadOnlyList<string> written = Watched(settled: true);
        Session.Prune(written, Groups.InAny);

        if (Session.EnsurePending(settled ? written : Watched()).Count > 0)
        {
            // un indirizzo appena scritto si controlla da solo, appena si smette di scrivere
            _fresh.Stop();
            _fresh.Start();
        }

        Session.MarkWritten(NoteHosts());
        Session.MarkInSheets(SheetHosts());
        Session.MarkOnMap(MapHosts());

        // trovato con una scansione e aggiunto dopo alla nota, o a un gruppo: da adesso si ricorda,
        // senza aspettare la prossima scansione
        if (Session.Rows.Any(row => row.IsChecked && !_remembered.Contains(row) && Remembered(row)))
        {
            KeepLastScan();
        }

        RaiseHosts();
    }

    // ------------------------------------------------------------------ gruppi di scansione

    private GroupHosts? _groupHosts;

    /// <summary>I gruppi di scansione della nota (oltre a "Nota", che c'e' sempre).</summary>
    public GroupHosts Groups => _groupHosts ??= new GroupHosts(ScanGroups.Read(Book.Groups));

    /// <summary>I gruppi sono cambiati (creati, modificati, tolti, o un'altra nota).</summary>
    public event Action? GroupsChanged;

    /// <summary>Il monitoraggio della Nota e della Ricerca, scritto nella nota coi gruppi.</summary>
    public ScanGroupFlags GroupFlags => ScanGroups.ReadFlags(Book.Groups);

    /// <summary>Il monitoraggio e' cambiato (un interruttore dei gruppi, o quello di tutto).</summary>
    public event Action? MonitorChanged;

    /// <summary>I gruppi nuovi, nella nota (e quindi nella cassaforte): si salvano fra poco.</summary>
    public void SaveGroups(IReadOnlyList<ScanGroup> groups) => SaveGroups(groups, GroupFlags);

    /// <summary>I gruppi e il monitoraggio di Nota e Ricerca, nella nota.</summary>
    public void SaveGroups(IReadOnlyList<ScanGroup> groups, ScanGroupFlags flags) => SaveGroups(groups, flags, QuietPages());

    private void SaveGroups(IReadOnlyList<ScanGroup> groups, ScanGroupFlags flags, IReadOnlySet<string> quiet)
    {
        if (IsLocked || IsDamaged)
        {
            return;
        }

        Book.Groups = ScanGroups.Write(groups, flags, quiet);
        _groupHosts = null;
        TouchBook();
        SyncHosts(settled: true);
        GroupsChanged?.Invoke();
    }

    private byte[]? _quietOf;
    private IReadOnlySet<string>? _quiet;

    /// <summary>I fogli coi controlli di rete sospesi (letti una volta per versione dei gruppi).</summary>
    private IReadOnlySet<string> QuietPages()
    {
        if (_quiet is null || !ReferenceEquals(_quietOf, Book.Groups))
        {
            _quiet = ScanGroups.ReadQuiet(Book.Groups);
            _quietOf = Book.Groups;
        }

        return _quiet;
    }

    /// <summary>I controlli di rete di un foglio sono sospesi: DuckNote non contatta da solo i suoi indirizzi.</summary>
    public bool IsQuiet(string pageId) => QuietPages().Contains(pageId);

    /// <summary>
    /// Sospende o riprende i controlli di rete di alcuni fogli. Un indirizzo scritto anche in un
    /// altro foglio, sulla mappa o in un gruppo continua a essere controllato per quello.
    /// </summary>
    public void SetQuiet(IEnumerable<string> pageIds, bool quiet)
    {
        if (IsLocked || IsDamaged)
        {
            return;
        }

        HashSet<string> next = new(QuietPages(), StringComparer.Ordinal);

        if (quiet)
        {
            next.UnionWith(pageIds);
        }
        else
        {
            next.ExceptWith(pageIds);
        }

        if (next.SetEquals(QuietPages()))
        {
            return;
        }

        // un foglio tolto resta nell'elenco: se torna dal cestino, torna sospeso
        SaveGroups([.. Groups.All], GroupFlags, next);
    }

    /// <summary>
    /// L'interruttore di un gruppo del pannello di Rete: Tutti accende o spegne il monitoraggio
    /// intero (un'impostazione dell'app), Nota e Ricerca si scrivono nella nota, un gruppo proprio
    /// cambia il suo "Monitora".
    /// </summary>
    public void SetMonitor(string id, bool on)
    {
        if (IsLocked || IsDamaged)
        {
            return;
        }

        switch (id)
        {
            case GroupViews.All:
                // acceso da Rete: e' una scelta di monitorare, il modo di lavorare la segue
                if (on && !AutomaticAllowed)
                {
                    SetWorkMode(WorkModes.Monitor);
                    break;
                }

                Settings.MonitorEnabled = on;
                Settings.Save();
                StartTimers();
                break;
            case ScanGroups.Note:
                SaveGroups([.. Groups.All], GroupFlags with { NoteMonitor = on });
                break;
            case GroupViews.Found:
                SaveGroups([.. Groups.All], GroupFlags with { FoundMonitor = on });
                break;
            default:
                if (Groups.Find(id) is not { } changed)
                {
                    return;
                }

                SaveGroups([.. Groups.All.Select(group => group.Id == id ? group with { Monitor = on } : group)]);

                // acceso: i suoi host tornano in Tutti e sulla mappa, e si analizzano subito
                if (on && changed.Targets.Count > 0)
                {
                    ScanSoon(changed.Expression);
                }

                break;
        }

        MonitorChanged?.Invoke();
    }

    /// <summary>
    /// Gli indirizzi che stanno in tabella anche senza un'analisi e si controllano da soli: quelli
    /// della nota (fogli e mappa) e quelli singoli dei gruppi col monitoraggio acceso.
    /// </summary>
    public IReadOnlyList<string> Watched(bool settled = false)
    {
        IReadOnlyList<string> note = NoteHosts(settled);
        HashSet<string> seen = new(note, StringComparer.OrdinalIgnoreCase);
        return [.. note, .. Groups.WatchedSingles().Where(host => !Session.IsHidden(host) && seen.Add(host))];
    }

    /// <summary>Quello che il monitoraggio controlla: gli indirizzi tenuti in tabella e gli host gia' trovati nelle reti dei gruppi monitorati.</summary>
    public IReadOnlyList<string> Monitored()
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        ScanGroupFlags flags = GroupFlags;
        IEnumerable<string> note = flags.NoteMonitor ? NoteHosts(settled: true).Where(host => !Session.IsHidden(host)) : [];
        IEnumerable<string> found = flags.FoundMonitor
            ? Session.Rows.Where(row => GroupViews.Passing(row, Groups) && row.Address.Length > 0 && !Session.IsHidden(row.Address)).Select(row => row.Address)
            : [];
        return [.. note.Concat(Groups.WatchedSingles().Where(host => !Session.IsHidden(host)))
            .Where(host => Session.Find(host) is not null)
            .Concat(Groups.MonitoredRows(Session.Rows).Where(host => !Session.IsHidden(host)))
            .Concat(found)
            .Where(seen.Add)];
    }

    /// <summary>Quanti host controlla il monitoraggio (per la scheda in fondo alla sidebar).</summary>
    public int MonitoredCount => Monitored().Count;

    /// <summary>Quando parte il prossimo giro del monitoraggio (UTC); null a monitoraggio fermo.</summary>
    public DateTime? NextCheck { get; private set; }

    /// <summary>Quello che controlla «Controlla adesso» nel riquadro del monitoraggio: i suoi host e quelli scritti nella nota.</summary>
    public IReadOnlyList<string> Reachable() => IsLocked ? [] : [.. Monitored().Concat(NoteHosts(settled: true).Where(host => !Session.IsHidden(host))).Distinct(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Un giro adesso, chiesto dal riquadro; il prossimo riparte da qui.</summary>
    public async Task CheckNow()
    {
        IReadOnlyList<string> hosts = Reachable();

        if (hosts.Count == 0 || Session.IsRunning)
        {
            return;
        }

        StartTimers();
        await Scan(string.Join(',', hosts), keep: true);
    }

    /// <summary>Ogni quanto si controlla, scelto dal riquadro: vale subito.</summary>
    public void SetPace(int seconds)
    {
        Settings.MonitorIntervalSec = Math.Clamp(seconds, 10, 86400);
        Settings.Save();
        StartTimers();
    }

    // ------------------------------------------------------------------ calendario

    private Agenda? _agenda;

    /// <summary>Il calendario della nota: le voci e i certificati visti dalle analisi.</summary>
    public Agenda Calendar => _agenda ??= Agenda.Read(Book.Calendar);

    /// <summary>Il calendario e' cambiato (una voce, un certificato, un'altra nota).</summary>
    public event Action? CalendarChanged;

    // ------------------------------------------------------------------ cestino

    /// <summary>
    /// La nota com'era all'ultimo salvataggio (o all'apertura): a ogni salvataggio i fogli che
    /// c'erano e non ci sono piu' entrano nel cestino. Al blocco se ne va con la nota.
    /// </summary>
    private NoteArchive? _lastPhoto;

    /// <summary>Qualcosa e' entrato nel cestino (le voci appena entrate, prima la piu' recente).</summary>
    public event Action<IReadOnlyList<TrashedItem>>? Trashed;

    /// <summary>Dei fogli sono entrati nella nota (tornati dal cestino, importati): e' stata riaperta con loro, e si mostra il primo.</summary>
    public event Action<string>? SheetsArrived;

    /// <summary>Quello che c'e' nel cestino, prima il piu' recente (vuoto a nota bloccata).</summary>
    public IReadOnlyList<TrashedItem> TrashItems => IsLocked || IsDamaged ? [] : ReadTrash().Items;

    private NoteTrash ReadTrash() => NoteTrash.Read(Book.Trash, Book.Extras);

    private void WriteTrash(NoteTrash trash) => Book.Trash = trash.Write(Book.Extras);

    /// <summary>La foto appena fatta per il salvataggio: quello che manca rispetto a prima va nel cestino.</summary>
    private void CollectTrash(NoteArchive photo)
    {
        if (!NoteTrash.Misses(_lastPhoto, photo))
        {
            _lastPhoto = photo;
            return;
        }

        NoteTrash trash = ReadTrash();
        int added = trash.Collect(_lastPhoto, photo, DateTime.UtcNow);
        _lastPhoto = photo;
        WriteTrash(trash);
        trash.Into(photo);

        if (added > 0)
        {
            Trashed?.Invoke([.. trash.Items.Take(added)]);
        }

        foreach (TrashedItem item in trash.TooHeavy)
        {
            Warn(new StayingNotice("cestino/" + item.Id, L.F($"«{PageIds.Title(item.Name)}» non è nel Cestino"),
                L.T("Pesa più di tutto lo spazio del Cestino, quindi non si è potuto tenere.")));
        }
    }

    /// <summary>All'apertura: la foto di partenza, e via dal cestino quello che ha piu' di 30 giorni.</summary>
    private void StartTrash(NoteArchive? opened)
    {
        _lastPhoto = opened;

        if (Book.Trash is null)
        {
            return;
        }

        NoteTrash trash = ReadTrash();
        int before = trash.Items.Count;
        trash.Trim(DateTime.UtcNow);

        if (trash.Items.Count != before)
        {
            WriteTrash(trash);
            _dirty = true;
        }
    }

    /// <summary>
    /// Rimette una voce del cestino nella nota, come copia, e riapre la nota con lei (la
    /// cronologia di Annulla dei fogli riparte). Torna false se non si puo'.
    /// </summary>
    public bool RestoreFromTrash(string id)
    {
        if (IsLocked || IsDamaged)
        {
            return false;
        }

        NoteArchive photo = Book.Snapshot();
        NoteTrash trash = ReadTrash();
        IReadOnlyList<string> back = trash.Restore(id, photo);

        if (back.Count == 0)
        {
            return false;
        }

        trash.Into(photo);

        return Reopen(photo, back[0]);
    }

    /// <summary>
    /// Mette nella nota i fogli di un'importazione, come si sono scelti nell'anteprima, e riapre la
    /// nota con loro. Chi chiama ha gia' salvato. Falso se non e' entrato niente.
    /// </summary>
    /// <exception cref="NoteTooLargeException">La nota non entrerebbe piu' nei suoi limiti: resta com'era.</exception>
    public bool Import(ImportPlan plan)
    {
        if (IsLocked || IsDamaged)
        {
            return false;
        }

        NoteArchive photo = Book.Snapshot();
        IReadOnlyList<string> added = plan.Into(photo);

        if (added.Count == 0)
        {
            return false;
        }

        photo.CheckLimits();
        return Reopen(photo, added[0]);
    }

    /// <summary>La nota con dei fogli in piu' (dal cestino, importati): si riapre con loro e si mostra il primo.</summary>
    private bool Reopen(NoteArchive photo, string first)
    {
        if (Book.Load(photo) is not { } restored)
        {
            return false;
        }

        Book = restored;
        _lastPhoto = photo;
        _groupHosts = null;
        _noteHosts = null;
        _mapHosts = null;
        TouchBook();
        NoteReplaced?.Invoke();
        SheetsArrived?.Invoke(first);
        return true;
    }

    /// <summary>Via per sempre una voce del cestino (o tutto, con null).</summary>
    public void DropFromTrash(string? id)
    {
        if (IsLocked || IsDamaged)
        {
            return;
        }

        NoteTrash trash = ReadTrash();

        if (id is null)
        {
            trash.Items.Clear();
        }
        else if (!trash.Remove(id))
        {
            return;
        }

        WriteTrash(trash);
        TouchBook();
    }

    /// <summary>La nota si e' aperta: il riepilogo del calendario (anche vuoto).</summary>
    public event Action<AgendaSummary>? CalendarOpened;

    /// <summary>Sono scattati dei promemoria.</summary>
    public event Action<IReadOnlyList<AgendaAlert>>? RemindersDue;

    /// <summary>Un battito dell'orologio del calendario: il numero nella barra laterale cambia anche a mezzanotte.</summary>
    public event Action? CalendarTick;

    /// <summary>Un cambiamento dalla pagina del calendario: si applica e si salva fra poco.</summary>
    public bool ChangeCalendar(JsonObject change)
    {
        if (IsLocked || IsDamaged || !Calendar.Apply(change))
        {
            return false;
        }

        SaveCalendar();
        return true;
    }

    /// <summary>"Fatto" da un avviso: quella volta non suona piu'.</summary>
    public bool MarkDone(Occurrence occurrence)
    {
        if (IsLocked || IsDamaged || !Calendar.SetDone(occurrence.Item.Id, occurrence.Date, true))
        {
            return false;
        }

        SaveCalendar();
        return true;
    }

    /// <summary>La volta di un avviso (id@giorno) non ne ha piu' bisogno: fatta, tolta, o la voce non c'e' piu'.</summary>
    public bool IsSettled(string occurrenceKey) => !IsLocked && !IsDamaged && Calendar.IsSettled(occurrenceKey);

    /// <summary>"Rimanda" da un avviso: il promemoria torna a <paramref name="until"/>.</summary>
    public void Snooze(Occurrence occurrence, DateTime until) => _reminders.Snooze(occurrence, until);

    private void SaveCalendar()
    {
        Book.Calendar = Calendar.Write();
        TouchBook();
        CalendarChanged?.Invoke();
    }

    // ------------------------------------------------------------------ preferiti e recenti

    private DateTime _shelfSaved = DateTime.MinValue;

    /// <summary>Preferiti o recenti cambiati: la barra laterale li ridisegna.</summary>
    public event Action? ShelfChanged;

    /// <summary>Il foglio con cui si riparte: l'ultimo che si guardava, o il primo della nota.</summary>
    public Sheet? LastSheet =>
        Book.ById(DuckNote.Notes.Outline.SheetShelf.Last(Settings.RecentSheets, id => Book.ById(id) is not null)) ?? Book.Sheets.FirstOrDefault();

    /// <summary>Un foglio aperto: in testa ai recenti (sul disco al piu' ogni 30 secondi).</summary>
    public void VisitSheet(string id)
    {
        if (IsLocked || !DuckNote.Notes.Outline.SheetShelf.Visit(Settings.RecentSheets, id))
        {
            return;
        }

        if (DateTime.UtcNow - _shelfSaved > TimeSpan.FromSeconds(30))
        {
            _shelfSaved = DateTime.UtcNow;
            _ = Settings.SaveAside();
        }

        ShelfChanged?.Invoke();
    }

    /// <summary>Fissa o toglie un foglio dai preferiti. Torna true se adesso e' fra i preferiti.</summary>
    public bool ToggleFavorite(string id)
    {
        bool on = DuckNote.Notes.Outline.SheetShelf.Toggle(Settings.FavoriteSheets, id);
        _ = Settings.SaveAside();
        ShelfChanged?.Invoke();
        return on;
    }

    public bool IsFavorite(string id) => Settings.FavoriteSheets.Contains(id);

    /// <summary>I preferiti che ci sono ancora e gli ultimi aperti (non preferiti, non quello aperto).</summary>
    public (IReadOnlyList<Sheet> Favorites, IReadOnlyList<Sheet> Recent) Shelf()
    {
        if (IsLocked)
        {
            return ([], []);
        }

        (IReadOnlyList<string> pinned, IReadOnlyList<string> last) = DuckNote.Notes.Outline.SheetShelf.Shown(
            Settings.FavoriteSheets, Settings.RecentSheets, id => Book.ById(id) is not null, CurrentSheet?.Id);
        return ([.. pinned.Select(Book.ById).OfType<Sheet>()], [.. last.Select(Book.ById).OfType<Sheet>()]);
    }

    // ------------------------------------------------------------------ riepilogo

    /// <summary>
    /// Il riepilogo facoltativo (vedi <see cref="Digest"/>): dal calendario e dallo stato che Rete
    /// conosce gia', senza controlli nuovi; gli host no in «Solo appunti». Vuoto a nota chiusa.
    /// </summary>
    public List<DigestRow> DigestRows()
    {
        if (IsLocked)
        {
            return [];
        }

        HashSet<string> seen = new(Settings.DigestSeen, StringComparer.Ordinal);
        string today = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        IEnumerable<DigestHost> hosts = Session.Rows.Select(row => new DigestHost(row.Shown, row.Label, row.Rank, row.LastSeen));
        return Digest.Build(Calendar, hosts, DateTime.Now, Settings.WorkMode != WorkModes.Notes,
            key => seen.Contains(Digest.Mark(key)),
            key => Settings.DigestLater.TryGetValue(Digest.Mark(key), out string? until) && string.CompareOrdinal(until, today) > 0);
    }

    /// <summary>Le righe viste: la prossima volta ci sono ancora (se vale ancora), ma non come nuove.</summary>
    public void DigestRead(IEnumerable<DigestRow> rows)
    {
        List<string> marks = [.. rows.Where(row => row.Fresh).Select(row => Digest.Mark(row.Key))];

        if (marks.Count == 0 || IsLocked)
        {
            return;
        }

        Settings.DigestSeen.AddRange(marks.Where(mark => !Settings.DigestSeen.Contains(mark)));

        if (Settings.DigestSeen.Count > 600)
        {
            Settings.DigestSeen.RemoveRange(0, Settings.DigestSeen.Count - 600);
        }

        _ = Settings.SaveAside();
    }

    /// <summary>«Rimanda»: la riga non si vede fino a domani.</summary>
    public void DigestLater(DigestRow row)
    {
        if (IsLocked)
        {
            return;
        }

        Settings.DigestLater[Digest.Mark(row.Key)] = DateTime.Now.AddDays(1).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        Settings.Save();
    }

    // ------------------------------------------------------------------ palette dei comandi

    /// <summary>
    /// L'indice della palette (Ctrl/⌘+P), in memoria: i comandi dati, i fogli col loro testo, gli
    /// apparati e le mappe, le voci del calendario (e le scadenze dei certificati) con il giorno
    /// in cui servono, gli host di Rete. Vuoto a nota chiusa; chi lo usa lo butta alla chiusura.
    /// </summary>
    public DuckNote.Notes.Search.PaletteIndex PaletteFor(IEnumerable<DuckNote.Notes.Search.PaletteEntry> commands)
    {
        DuckNote.Notes.Search.PaletteIndex index = new();

        if (IsLocked)
        {
            return index;
        }

        foreach (DuckNote.Notes.Search.PaletteEntry command in commands)
        {
            index.Add(command);
        }

        foreach (Sheet sheet in Book.Sheets)
        {
            index.Add(new(DuckNote.Notes.Search.PaletteKind.Sheet, sheet.Title, Book.VolumeById(sheet.VolumeId)?.Title ?? string.Empty, sheet.Text, sheet.Id));
        }

        foreach (Dictionary<string, string> device in NetworkMap.DeviceList(Book.Map))
        {
            string name = device["name"].Length > 0 ? device["name"] : device["host"];
            string detail = string.Join(" · ", new[] { device["name"].Length > 0 ? device["host"] : string.Empty, device["mapName"] }.Where(part => part.Length > 0));
            index.Add(new(DuckNote.Notes.Search.PaletteKind.Device, name.Length > 0 ? name : L.T("Apparato senza nome"), detail, string.Empty, device["node"], device["map"]));
        }

        foreach ((string id, string name, int devices) in NetworkMap.Maps(Book.Map))
        {
            index.Add(new(DuckNote.Notes.Search.PaletteKind.Map, name.Length > 0 ? name : L.T("Mappa"), devices == 1 ? L.T("1 apparato") : L.F($"{devices} apparati"), string.Empty, id));
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Now);

        foreach (AgendaItem item in Calendar.Items)
        {
            DateOnly day = Intervention.Pending(item, today) is { } open && open >= today.AddDays(-30)
                ? open
                : Agenda.Next(item, today);
            index.Add(new(DuckNote.Notes.Search.PaletteKind.Item, item.Title.Length > 0 ? item.Title : L.T("Senza titolo"),
                $"{AgendaKinds.Label(item.Kind)} · {day.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}", item.Notes, item.Id, Agenda.Iso(day)));
        }

        foreach (CertificateSeen seen in Calendar.Certificates)
        {
            index.Add(new(DuckNote.Notes.Search.PaletteKind.Item, L.F($"Scade il certificato di {seen.Host}"),
                L.F($"Scadenza · {seen.Expires.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}"), seen.Subject, Agenda.CertificatePrefix + seen.Host, Agenda.Iso(seen.Expires)));
        }

        foreach (DuckNote.App.Scanning.HostRow row in Session.Rows)
        {
            string state = row.IsUp ? L.T("attivo") : row.IsDown ? L.T("spento") : L.T("da controllare");
            string detail = string.Join(" · ", new[] { row.Label != row.Shown ? row.Label : string.Empty, row.Vendor, state }.Where(part => part.Length > 0));
            index.Add(new(DuckNote.Notes.Search.PaletteKind.Host, row.Shown, detail, string.Empty, row.Shown));
        }

        return index;
    }

    // ------------------------------------------------------------------ attivita' dalle righe

    /// <summary>
    /// «Crea attività da questa riga»: una voce «Da fare» nel giorno dato, col testo della riga,
    /// legata al foglio; la riga la indichera' col collegamento ducknote://attivita/id. Null a
    /// nota chiusa o rovinata, o se il foglio non c'e'.
    /// </summary>
    public AgendaItem? AddRowTask(string sheetId, string text, DateOnly day)
    {
        if (IsLocked || IsDamaged || Book.ById(sheetId) is null)
        {
            return null;
        }

        AgendaItem item = Intervention.RowTask(text, sheetId, day);
        Calendar.Items.Add(item);
        SaveCalendar();
        return item;
    }

    /// <summary>Le attivita' nate dalle righe di un foglio.</summary>
    public IReadOnlyList<AgendaItem> RowTasks(string sheetId) =>
        IsLocked ? [] : [.. Calendar.Items.Where(item => item.Row && item.Sheet == sheetId)];

    /// <summary>Una voce del calendario per id (null a nota chiusa o se non c'e').</summary>
    public AgendaItem? TaskById(string id) => IsLocked ? null : Calendar.Find(id);

    // ------------------------------------------------------------------ interventi

    /// <summary>
    /// «Apri intervento» (dalla mappa, da Rete, da una voce del calendario): un foglio da modello
    /// nel libro «Interventi» e, se non nasce da una voce, una voce «Da fare» di oggi legata
    /// all'apparato o all'host; la voce tiene il foglio per id. Se la voce ha gia' il suo foglio,
    /// torna quello. Null a nota chiusa o rovinata. <paramref name="fresh"/> dice se il foglio e' nuovo.
    /// </summary>
    public Sheet? OpenIntervention(AgendaLink? link, string? itemId, out bool fresh)
    {
        fresh = false;

        if (IsLocked || IsDamaged)
        {
            return null;
        }

        AgendaItem? item = itemId is { Length: > 0 } ? Calendar.Find(itemId) : null;

        if (item is { Sheet.Length: > 0 } && Book.ById(item.Sheet) is { } open)
        {
            return open;
        }

        AgendaLink? linked = Intervention.Current(item?.Link ?? link, NetworkMap.DeviceList(Book.Map));
        DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        string subject = Intervention.Subject(linked, item?.Title ?? string.Empty);
        SheetDoc template = Intervention.Template(subject, linked, today, item?.Title ?? string.Empty, item?.Notes ?? string.Empty);
        Sheet sheet = Book.Insert(Intervention.VolumeName, Doc.FromXaml(SheetXaml.Write(template)) ?? Doc.Empty(), Intervention.SheetName(subject, today));

        if (item is null)
        {
            item = new AgendaItem
            {
                Id = Agenda.NewId(),
                Kind = AgendaKinds.Todo,
                Title = Intervention.ItemTitle(subject),
                Date = today,
                Link = linked
            };
            Calendar.Items.Add(item);
        }

        item.Sheet = sheet.Id;
        fresh = true;
        SaveCalendar();
        SaveNote();
        return sheet;
    }

    /// <summary>La voce di un foglio d'intervento e il suo apparato col nome di adesso; null se il foglio non e' un intervento.</summary>
    public (AgendaItem Item, AgendaLink? Link, bool Gone)? InterventionOf(string sheetId)
    {
        if (IsLocked || Intervention.Of(Calendar, sheetId) is not { } item)
        {
            return null;
        }

        List<Dictionary<string, string>> devices = NetworkMap.DeviceList(Book.Map);
        AgendaLink? link = Intervention.Current(item.Link, devices);
        return (item, link, link is not null && !Intervention.Exists(link, devices));
    }

    /// <summary>«Concludi»: la volta da fare della voce del foglio diventa fatta. Torna il giorno, o null.</summary>
    public DateOnly? ConcludeIntervention(string sheetId)
    {
        if (IsLocked || IsDamaged || Intervention.Of(Calendar, sheetId) is not { } item
            || Intervention.Pending(item, DateOnly.FromDateTime(DateTime.Now)) is not { } day
            || !Calendar.SetDone(item.Id, day, true))
        {
            return null;
        }

        SaveCalendar();
        return day;
    }

    /// <summary>Gli interventi legati agli apparati, per la scheda dell'apparato sulla mappa.</summary>
    public List<Dictionary<string, object>> InterventionList()
    {
        List<Dictionary<string, object>> list = [];

        if (IsLocked)
        {
            return list;
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Now);

        foreach (AgendaItem item in Calendar.Items)
        {
            if (item is { Sheet.Length: > 0, Row: false, Link.Kind: AgendaLink.NodeKind } && Book.ById(item.Sheet) is { } sheet)
            {
                list.Add(new Dictionary<string, object>
                {
                    ["map"] = item.Link.Map,
                    ["node"] = item.Link.Node,
                    ["sheet"] = sheet.Id,
                    ["name"] = sheet.Title,
                    ["date"] = Agenda.Iso(item.Date),
                    ["done"] = Intervention.Pending(item, today) is null
                });
            }
        }

        return list;
    }

    /// <summary>I nomi di adesso dei fogli degli interventi, per id (per il calendario).</summary>
    public Dictionary<string, string> InterventionSheets()
    {
        Dictionary<string, string> names = new(StringComparer.Ordinal);

        if (IsLocked)
        {
            return names;
        }

        foreach (AgendaItem item in Calendar.Items)
        {
            if (item.Sheet.Length > 0 && Book.ById(item.Sheet) is { } sheet)
            {
                names[item.Sheet] = sheet.Title;
            }
        }

        return names;
    }

    /// <summary>
    /// I certificati che le analisi hanno visto entrano nel calendario come scadenze: quelli che
    /// scadono da qui a tre anni (o sono scaduti da meno di un mese), uno per host.
    /// </summary>
    private void LearnCertificates()
    {
        if (IsLocked || IsDamaged)
        {
            return;
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Now);
        List<CertificateSeen> seen = [];

        foreach (HostRow row in Session.Rows)
        {
            // un host della Ricerca e' di passaggio: non lascia scadenze nella nota
            if (row.Shown.Length == 0 || GroupViews.Passing(row, Groups) || Agenda.Day(row.TlsExpiry) is not { } expires || expires < today.AddDays(-30) || expires > today.AddYears(3))
            {
                continue;
            }

            string name = row.Hostname.Equals(row.Shown, StringComparison.OrdinalIgnoreCase) ? string.Empty : row.Hostname;
            seen.Add(new CertificateSeen(row.Shown, expires, row.TlsSubject, row.TlsIssuer, name));
        }

        if (seen.Count > 0 && Calendar.Learn(seen))
        {
            SaveCalendar();
        }
    }

    // ------------------------------------------------------------------ analisi in coda

    /// <summary>Le analisi chieste mentre un'altra era in corso: partono appena finisce, una per volta.</summary>
    private readonly List<string> _waiting = [];

    /// <summary>
    /// Analizza adesso, o appena finisce l'analisi in corso (il monitoraggio, un'altra): la prima
    /// analisi di un gruppo appena creato, cambiato o acceso col suo interruttore.
    /// </summary>
    public void ScanSoon(string targets)
    {
        if (string.IsNullOrWhiteSpace(targets) || IsLocked || IsDamaged)
        {
            return;
        }

        if (Session.IsRunning)
        {
            if (!_waiting.Contains(targets, StringComparer.OrdinalIgnoreCase))
            {
                _waiting.Add(targets);
            }

            return;
        }

        _ = Scan(targets, keep: true);
    }

    /// <summary>"Analizza" su un gruppo: tutte le sue reti, i suoi intervalli e i suoi indirizzi; quello che c'era resta.</summary>
    public async Task ScanGroup(string id)
    {
        if (id == ScanGroups.Note)
        {
            await ScanNote();
            return;
        }

        if (id == GroupViews.Mapped)
        {
            await ScanMap();
            return;
        }

        if (Groups.Find(id) is not { } group || group.Targets.Count == 0)
        {
            Say(L.T("Il gruppo non ha bersagli: aggiungili con Modifica."));
            return;
        }

        await Scan(group.Expression, keep: true);
    }

    /// <summary>Lo stato di un indirizzo: true raggiungibile, false spento, null mai provato.</summary>
    public bool? StateOf(string host) => Session.Find(host) is { NeedsCheck: false } row ? row.IsUp : null;

    /// <summary>
    /// L'ultima analisi l'ha fatta partire DuckNote da solo (monitoraggio, indirizzi appena
    /// scritti) e non chi la usa: la fine non merita una notifica.
    /// </summary>
    public bool ScanIsAutomatic { get; private set; }


    /// <summary>Il modo di lavorare lascia che DuckNote contatti da solo gli indirizzi della nota.</summary>
    public bool AutomaticAllowed => WorkModes.AllowsAutomatic(Settings.WorkMode);

    /// <summary>Gli indirizzi scritti si controllano da soli, senza chiederlo.</summary>
    public bool ChecksByItself => Settings.MonitorEnabled && AutomaticAllowed;

    /// <summary>Il modo di lavorare e' cambiato: i controlli automatici partono o si fermano.</summary>
    public event Action? WorkModeChanged;

    /// <summary>
    /// Sceglie come si lavora: con il monitoraggio gli host si controllano da soli; con i controlli a
    /// mano o solo appunti niente parte da solo (anche il monitoraggio si spegne).
    /// </summary>
    public void SetWorkMode(string mode)
    {
        Settings.WorkMode = WorkModes.Clean(mode);
        Settings.WorkModeChosen = true;
        Settings.MonitorEnabled = Settings.WorkMode == WorkModes.Monitor;
        Settings.Save();
        StartTimers();
        WorkModeChanged?.Invoke();
    }

    public async Task Scan(string targets, bool keep, bool automatic = false, bool force = false)
    {
        // con i controlli a mano (o solo appunti) DuckNote non contatta niente da solo
        if (automatic && !AutomaticAllowed)
        {
            return;
        }

        ScanIsAutomatic = automatic;
        await Session.RunAsync(targets, Settings.ToScanOptions(), keep, force, Groups.InAny);
        SyncHosts();
    }

    public async Task ScanRange(string range)
    {
        Settings.LastRange = range;
        Settings.Save();
        await Scan(range, keep: false);
        ExplainFound();
    }

    /// <summary>
    /// La prima volta che un'analisi trova host fuori dalla nota e dai gruppi: restano finche'
    /// DuckNote e' aperto, a meno di chiedergli di ricordarli.
    /// </summary>
    private void ExplainFound()
    {
        if (Settings.KeepFound || Settings.FoundExplained || !Session.Rows.Any(row => row.IsUp && GroupViews.Passing(row, Groups)))
        {
            return;
        }

        Settings.FoundExplained = true;
        Settings.Save();
        Warn(new StayingNotice("trovati", L.T("Questi host restano finché DuckNote è aperto"),
            L.T("Vuoi ritrovarli anche la prossima volta, con quando si sono visti l'ultima? Si cambia dal gruppo Ricerca o in Impostazioni › Scansione."),
            NoticeGoals.KeepFound));
    }

    /// <summary>Le reti di cui DuckNote sa qualcosa: intervalli, gruppi, zone delle mappe e reti degli host conosciuti.</summary>
    public IReadOnlyList<string> AddressNetworks() => IsLocked ? [] : AddressPlan.Networks(
        [Settings.LastRange, .. Groups.All.SelectMany(group => group.Targets), .. NetworkMap.Networks(Book.Map)],
        Session.Rows.Select(row => row.IP));

    /// <summary>
    /// Gli indirizzi di una rete, uno per uno: scritto (nella nota, su una mappa, da solo in un
    /// gruppo, o messo da parte), visto rispondere, o libero.
    /// </summary>
    public AddressPlan? AddressesOf(string network) => IsLocked ? null : AddressPlan.Of(network,
    [
        .. Session.Rows.Select(row => new KnownAddress(row.IP, row.IsUp ? true : row.IsDown ? false : null,
            row.FromNote || row.InSheets || row.OnMap, row.IsUp || row.LastSeen.Length > 0, row.Label)),
        .. Groups.All.SelectMany(group => group.Targets).Concat(Session.Hidden).Select(host => new KnownAddress(host, null, true, false))
    ]);

    /// <summary>Gli host trovati al volo si ricordano (o no) fra un avvio e l'altro.</summary>
    public void SetKeepFound(bool on)
    {
        Settings.KeepFound = on;
        Settings.FoundExplained = true;
        Settings.Save();
        KeepLastScan();
        Say(on ? L.T("Gli host trovati restano anche alla prossima apertura.") : L.T("Gli host trovati restano finché DuckNote è aperto."));
        RaiseHosts();
    }

    public async Task ScanNote()
    {
        IReadOnlyList<string> hosts = NoteHosts();

        // "Host della nota": nell'elenco restano solo loro, gli altri trovati per intervallo escono
        if (!Session.IsRunning && Session.KeepOnlyNote(Groups.InAny) > 0)
        {
            RaiseHosts();
        }

        if (hosts.Count == 0)
        {
            Say(L.T("Nella nota non ci sono indirizzi da analizzare."));
            return;
        }

        await Scan(string.Join(',', hosts), keep: true);
    }

    /// <summary>"Controlla la mappa": gli indirizzi degli apparati delle mappe, adesso; il resto della tabella resta.</summary>
    public async Task ScanMap()
    {
        string[] hosts = [.. MapHosts().Where(host => !Session.IsHidden(host))];

        if (hosts.Length == 0)
        {
            Say(L.T("Sulle mappe della nota non ci sono apparati con un indirizzo."));
            return;
        }

        await Scan(string.Join(',', hosts), keep: true);
    }

    /// <summary>
    /// "Svuota" sulla Ricerca: gli host trovati al volo escono dalla tabella (non stavano nella
    /// nota ne' in un gruppo, quindi non si perde niente di scritto). Torna quanti.
    /// </summary>
    public int ClearFound()
    {
        if (Session.IsRunning)
        {
            return 0;
        }

        int dropped = Session.DropWhere(row => GroupViews.Passing(row, Groups));
        Say(dropped switch
        {
            0 => L.T("La ricerca è già vuota."),
            1 => L.T("Ricerca svuotata: 1 host tolto dalla tabella."),
            _ => L.F(System.Globalization.CultureInfo.CurrentCulture, $"Ricerca svuotata: {dropped} host tolti dalla tabella.")
        });
        RaiseHosts();
        return dropped;
    }

    /// <summary>
    /// Accende da lontano (Wake-on-LAN): il pacchetto magico al MAC, sulle reti locali; fra un
    /// poco un controllo dell'indirizzo, se c'e', dice se si e' acceso.
    /// </summary>
    public async Task Wake(string mac, string host, string name)
    {
        string who = name.Length > 0 ? name : host.Length > 0 ? host : mac;
        int sent = await DuckNote.Scan.WakeOnLan.SendAsync(mac, host);
        Say(sent > 0
            ? L.F($"Pacchetto di accensione mandato a {who}: se ha il Wake-on-LAN attivo, si accende fra poco.")
            : L.F($"Il pacchetto di accensione per {who} non è partito: nessuna rete locale disponibile."));

        if (sent > 0 && host.Length > 0 && !IsLocked)
        {
            // il tempo di avviarsi; poi lo si controlla (anche se non e' nella nota: finisce nella Ricerca)
            await Task.Delay(TimeSpan.FromSeconds(45));
            ScanSoon(host);
        }
    }

    public Task Analyse(string host) => Analyse([host]);

    public async Task Analyse(IEnumerable<string> hosts)
    {
        string[] all = [.. hosts];

        if (all.Count(Session.Show) > 0)
        {
            KeepHidden();
        }

        // un controllo chiesto a mano non lega l'host alla nota: uno trovato al volo resta nella Ricerca
        Session.EnsurePending(all, bind: false);
        await Scan(string.Join(',', all), keep: true, force: true);
    }

    public void Hide(string host)
    {
        if (Session.Hide(host))
        {
            KeepHidden();
            Say(Session.Message);
            RaiseHosts();
        }
    }

    public void Show(string host)
    {
        if (Session.Show(host))
        {
            KeepHidden();
            Say(Session.Message);
            SyncHosts();
        }
    }

    private void KeepHidden()
    {
        string list = HostList.Write(Session.Hidden);

        if (Vault.IsOpen)
        {
            _io.Post("da parte", () =>
            {
                Vault.Hidden = list;
                Vault.Save();
            });

            if (Settings.IgnoredHosts.Length > 0)
            {
                Settings.IgnoredHosts = string.Empty;
                Settings.Save();
            }

            return;
        }

        Settings.IgnoredHosts = list;
        Settings.Save();
    }

    /// <summary>Le righe che erano nell'ultima scansione salvata.</summary>
    private HashSet<HostRow> _remembered = [];

    /// <summary>
    /// Se un host si ritrova al prossimo avvio: quelli della nota e dei gruppi si'; la Ricerca e' di
    /// passaggio, e si ricorda solo se lo si e' chiesto.
    /// </summary>
    private bool Remembered(HostRow row) => Settings.KeepFound || !GroupViews.Passing(row, Groups);

    private void KeepLastScan()
    {
        // i dati si leggono qui, la scrittura (e la cifratura di tutto il contenitore) altrove
        List<IReadOnlyDictionary<string, string>> records = [.. Session.Records(Remembered)];
        _remembered = [.. Session.Rows.Where(Remembered)];
        bool open = Vault.IsOpen;

        if (!open && VaultSession.Exists)
        {
            return;
        }

        _io.Post("scansione", () =>
        {
            string json = LastScanFile.Write(records);

            if (open)
            {
                Vault.LastScan = json;
                Vault.Save();
                return;
            }

            try
            {
                AppPaths.Ensure();
                File.WriteAllText(AppPaths.LastScan, json);
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                // l'ultima scansione e' una comodita': se non si scrive, si rifa'
            }
        });
    }

    // ------------------------------------------------------------------ cassaforte
    /// <summary>
    /// Attiva la cifratura: la nota (salvata prima, e solo se il salvataggio riesce) va nella
    /// cassaforte con l'ultima scansione, gli host da parte e le impostazioni riservate. La
    /// sessione resta aperta: si continua a scrivere. Se qualcosa non va l'errore arriva a chi
    /// ha chiesto e la nota resta in chiaro com'era.
    /// </summary>
    public void Encrypt(byte[] key, DuckNote.Core.Crypto.KdfParameters kdf, byte[] salt)
    {
        if (!SaveNote(wait: true))
        {
            throw new IOException(L.T("La nota non si è potuta salvare: la cifratura non si attiva finché il salvataggio non riesce."));
        }

        // prima la cartella dei libri cifrata, poi la cassaforte con le sue chiavi, poi via quella in chiaro
        Disk.Seal(Photo(), (note, library) =>
            Vault.Create(key, kdf, salt, note, LastScanFile.Write(Session.Records(Remembered)), HostList.Write(Session.Hidden), ReservedSettings.Take(Settings), library));
        Settings.IgnoredHosts = string.Empty;
        Settings.SecurityPrompted = true;
        Settings.Save();
        _dirty = false;
        IsLocked = false;
        VaultChanged?.Invoke();
    }

    public UnlockResult Unlock(byte[] key)
    {
        _io.Drain();

        UnlockResult result = Vault.Unlock(key, _rescue);

        if (result == UnlockResult.WrongPassword)
        {
            return result;
        }

        if (result == UnlockResult.Damaged)
        {
            // un contenuto danneggiato non si apre (sarebbe una nota vuota sopra a quella vera, da
            // non salvare mai): la schermata di sblocco propone la copia di sicurezza
            Vault.Lock();
            return result;
        }

        Reopen(result == UnlockResult.Recovered);
        return result;
    }

    /// <summary>
    /// Il contenuto era danneggiato: la copia di sicurezza prende il suo posto (vedi
    /// <see cref="VaultSession.RestoreBackup"/>) e la nota si apre. False se la copia non va.
    /// </summary>
    public bool RestoreBackup(byte[] keyForBackup)
    {
        _io.Drain();

        if (!Vault.RestoreBackup(keyForBackup))
        {
            return false;
        }

        Reopen(recovered: false);
        Say(L.T("Ripristinata la copia di sicurezza. Il contenitore danneggiato resta accanto, come store.bin.danneggiato."));
        return true;
    }

    private void Reopen(bool recovered)
    {
        if (recovered)
        {
            _rescue = null;
        }

        TakeReserved();
        IsLocked = false;
        LockNotice = string.Empty;
        LockWarns = false;
        _lastActivity = DateTime.UtcNow;
        OpenNote();
        StartTimers();
        VaultChanged?.Invoke();

        if (recovered)
        {
            // il contenuto ripreso va subito sul disco (e l'indicatore dice quando)
            _dirty = true;
            SaveNote();
            Say(L.T("Ripresa l'ultima modifica, che al blocco non si era potuta salvare."));
        }
    }

    /// <summary>
    /// Allo sblocco: i valori riservati (ultimo intervallo, community SNMP, DNS) tornano in memoria
    /// dal contenitore. Se il contenitore non li ha ancora e settings.json si', vengono da una
    /// versione di prima: passano nel contenitore, e solo dopo che e' scritto settings.json li perde.
    /// </summary>
    private void TakeReserved()
    {
        string reserved = Vault.Reserved;

        if (reserved.Length == 0 && _legacyReserved is { Length: > 0 } legacy)
        {
            Exception? problem = _io.Post("riservate", () =>
            {
                Vault.Reserved = legacy;
                Vault.Save();
            }).GetAwaiter().GetResult();

            if (problem is not null)
            {
                Say(L.T("Le impostazioni riservate restano in settings.json: la cassaforte non si è potuta scrivere."));
                return;
            }

            reserved = legacy;
            _legacyReserved = null;
        }

        ReservedSettings.Read(Settings, reserved);
        _reservedWritten = ReservedSettings.Write(Settings);
        Settings.KeepReservedOut = true;
        Settings.Save();
        // gli accessi per apparato sono tornati dalla cassaforte: la mappa li rilegge
        AccessChanged?.Invoke();
    }

    /// <summary>
    /// Dopo ogni salvataggio delle impostazioni: con la cassaforte aperta i valori riservati
    /// cambiati vanno nel contenitore (settings.json li ha appena scritti vuoti).
    /// </summary>
    private void KeepReserved()
    {
        if (!Vault.IsOpen || !Settings.KeepReservedOut)
        {
            return;
        }

        string json = ReservedSettings.Write(Settings);

        if (json == _reservedWritten)
        {
            return;
        }

        _reservedWritten = json;
        _io.Post("riservate", () =>
        {
            Vault.Reserved = json;
            Vault.Save();
        });
    }

    /// <summary>
    /// Dopo uno sblocco: un contenitore ancora nel formato 2 (la derivazione storica) passa al 3
    /// (Argon2id RFC 9106), con gli stessi costi. La chiave nuova si ricava in un thread a parte,
    /// la scrittura e la verifica vanno in coda alle altre scritture: la nota e' gia' aperta e si
    /// puo' scrivere. Le due copie della password servono a ricavare la chiave nuova e, dopo la
    /// scrittura, a ricavarla di nuovo dal file riletto; si cancellano in ogni caso.
    /// </summary>
    public async Task UpgradeVaultAsync(byte[] password, byte[] check)
    {
        try
        {
            if (!Vault.NeedsUpgrade || Vault.Kdf is not { } current)
            {
                return;
            }

            DuckNote.Core.Crypto.KdfParameters kdf = current.Upgraded();
            byte[] salt = VaultSession.FreshSalt();
            byte[] key = await Task.Run(() => DuckNote.Core.Crypto.KeyDerivation.DeriveKeyEncryptionKey(password, salt, kdf));
            DuckNote.Core.Vault.VaultUpgradeResult result;

            try
            {
                result = await _io.RunAsync(() => Vault.IsOpen
                    ? Vault.Upgrade(key, kdf, salt, header => DuckNote.Core.Crypto.KeyDerivation.DeriveKeyEncryptionKey(check, header.Salt, header.Kdf))
                    : new DuckNote.Core.Vault.VaultUpgradeResult(DuckNote.Core.Vault.VaultUpgradeOutcome.RolledBack, L.T("La cassaforte si è chiusa prima.")));
            }
            finally
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            }

            Say(result.Outcome switch
            {
                DuckNote.Core.Vault.VaultUpgradeOutcome.Upgraded =>
                    L.T("Cassaforte aggiornata al formato 3 (Argon2id standard). La copia del formato precedente resta in store.bin.v2."),
                DuckNote.Core.Vault.VaultUpgradeOutcome.RolledBack =>
                    L.F($"Aggiornamento della cassaforte rimandato: {result.Problem} La cassaforte resta com'era; si riprova al prossimo sblocco."),
                _ => result.Problem ?? string.Empty
            });
            VaultChanged?.Invoke();
        }
        catch (OutOfMemoryException)
        {
            Say(L.T("Aggiornamento della cassaforte rimandato: memoria insufficiente. La cassaforte resta com'era."));
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(password);
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(check);
        }
    }
    /// <summary>
    /// Chiude a chiave: la nota si salva e i dati spariscono subito dallo schermo e dalla memoria.
    /// Se il salvataggio non riesce (disco pieno, cartella non scrivibile) il blocco avviene lo
    /// stesso, ma le ultime modifiche restano in una copia di recupero cifrata (in memoria e, se si
    /// puo', su disco): si apre solo con la password e torna da sola allo sblocco.
    /// </summary>
    public void Lock(string reason)
    {
        if (!Vault.IsOpen)
        {
            return;
        }

        bool saved = SaveNote(wait: true, full: true);
        string? kept = null;

        if (!saved && Vault.SealedImage() is { } image)
        {
            _rescue = image;
            kept = VaultSession.KeepRescue(image);
        }

        Session.Stop();
        StopTimers();
        _io.Drain();
        Vault.Lock();
        // le chiavi dei libri escono dalla memoria con la cassaforte
        Disk.Close();
        // i valori riservati escono dalla memoria con la cassaforte
        ReservedSettings.Clear(Settings);
        _reservedWritten = string.Empty;

        Book.Forget();
        _lastPhoto = null;
        Snmp.Forget();
        Book = Book.Of(Doc.Empty());
        Session.Clear();
        _remembered = [];
        IsLocked = true;
        _noteHosts = null;
        _mapHosts = null;
        _groupHosts = null;
        _agenda = null;
        _reminders.Stop();
        CurrentSheet = null;

        NoteReplaced?.Invoke();
        VaultChanged?.Invoke();
        string when = L.Clock(DateTime.Now);
        LockWarns = !saved;
        LockNotice = saved
            ? L.F($"Bloccata alle {when} ({reason}), con tutto salvato.")
            : L.F($"Bloccata alle {when} ({reason}). L'ultima modifica non si è potuta salvare: è in una copia di recupero cifrata{(kept is null ? L.T(" in memoria") : string.Empty)} e torna quando la apri.");
        Say(LockNotice);
        Locked?.Invoke();
    }

    /// <summary>
    /// Perche' la nota e' bloccata e che cosa aspetta allo sblocco (una modifica non salvata):
    /// la schermata di sblocco lo mostra. Vuoto all'avvio.
    /// </summary>
    public string LockNotice { get; private set; } = string.Empty;

    /// <summary>L'avviso della schermata di blocco parla di una modifica rimasta da parte.</summary>
    public bool LockWarns { get; private set; }
    /// <summary>
    /// Toglie la cifratura: la nota torna in chiaro (scritta, riletta e confrontata) e solo allora
    /// il contenitore si distrugge. Se la nota non si salva prima, non si toglie niente.
    /// </summary>
    public bool Decrypt()
    {
        if (!SaveNote(force: true, wait: true))
        {
            return false;
        }

        string reserved = Vault.Reserved;

        if (!Disk.Unseal(Photo()))
        {
            return false;
        }

        ReservedSettings.Give(Settings, reserved);
        Settings.IgnoredHosts = HostList.Write(Session.Hidden);
        Settings.Save();
        KeepLastScan();
        VaultChanged?.Invoke();

        return true;
    }
    /// <summary>
    /// Cambia la password: nuova chiave dei dati, copia di sicurezza riscritta con la nuova, copia
    /// del formato 2 e copie di recupero tolte. Se non riesce resta la password di prima e l'errore
    /// arriva a chi ha chiesto.
    /// </summary>
    public void ChangePassword(byte[] key, DuckNote.Core.Crypto.KdfParameters kdf, byte[] salt)
    {
        // anche la chiave dei libri cambia: ogni file della cartella passa alla nuova
        Disk.ChangePassword(Photo(), () => Vault.ChangePassword(key, kdf, salt));
        VaultChanged?.Invoke();
    }

    // ------------------------------------------------------------------ orologi

    public void StartTimers()
    {
        _monitor.Stop();
        _monitor.Interval = TimeSpan.FromSeconds(Math.Max(10, Settings.MonitorIntervalSec));

        NextCheck = null;

        if (Settings.MonitorEnabled && AutomaticAllowed && !IsLocked)
        {
            _monitor.Start();
            NextCheck = DateTime.UtcNow + _monitor.Interval;
        }

        MonitorChanged?.Invoke();

        _idle.Stop();

        if (Settings.AutoLockMinutes > 0)
        {
            _idle.Start();
        }

        _calendarTick.Start();
    }

    public void StopTimers()
    {
        _save.Stop();
        _fresh.Stop();
        _monitor.Stop();
        _idle.Stop();
        _calendarTick.Stop();
    }

    /// <summary>Cancella ogni dato: da qui in poi niente si salva piu', nemmeno alla chiusura.</summary>
    public void Wipe()
    {
        _wiped = true;
        _reminders.Forget();
        StopTimers();
        Session.Stop();
        _io.Drain();
        Vault.Dispose();
        Storage.AppWipe.Remove();
    }
    /// <summary>
    /// Prima di chiudere: salva e dice se sul disco c'e' la nota di adesso. Con false chi chiude
    /// puo' chiedere se riprovare; se si chiude lo stesso, <see cref="Shutdown"/> tiene la copia di recupero.
    /// </summary>
    public bool SaveBeforeClosing() => _wiped || SaveNote(wait: true);

    /// <summary>
    /// La chiusura: salva, e se non riesce tiene una copia di recupero (cifrata con la cassaforte,
    /// in chiaro senza). Torna false se l'ultima modifica non e' finita nella nota.
    /// </summary>
    public bool Shutdown()
    {
        if (_wiped)
        {
            return true;
        }

        StopTimers();
        Session.Stop();
        // alla chiusura anche la copia intera, quella che leggono le versioni di prima
        bool saved = SaveNote(force: !IsLocked && !Vault.IsDamaged, wait: true, full: true);

        if (!saved)
        {
            KeepUnsaved();
        }

        _io.Drain();
        Disk.Dispose();
        Vault.Dispose();
        Settings.Save();
        return saved;
    }

    /// <summary>Dove sta la copia di recupero lasciata alla chiusura (null se non c'e' o se e' andata bene).</summary>
    public string? UnsavedCopy { get; private set; }

    /// <summary>
    /// L'ultima modifica che non e' finita nella nota: con la cassaforte aperta in una copia cifrata
    /// (si riprende da sola allo sblocco), senza cassaforte in una copia della nota accanto
    /// all'originale o nella cartella temporanea.
    /// </summary>
    private void KeepUnsaved()
    {
        if (Vault.IsOpen)
        {
            if (Vault.SealedImage() is { } image)
            {
                UnsavedCopy = VaultSession.KeepRescue(image);
            }

            return;
        }

        if (VaultSession.Exists)
        {
            return;
        }

        try
        {
            byte[] note = UnsavedNote();

            foreach (string path in RescueCopies)
            {
                try
                {
                    DiskFile.WriteAtomically(path, note);
                    UnsavedCopy = path;
                    return;
                }
                catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception problem) when (problem is IOException or InvalidOperationException)
        {
        }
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

    private static string ReadText(string path) =>
        ReadPlain(path) is { } bytes ? System.Text.Encoding.UTF8.GetString(bytes) : string.Empty;

    private static void TryCopy(string from, string to)
    {
        try
        {
            File.Copy(from, to, overwrite: true);
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            // niente copia: la nota nuova non sovrascrive comunque nulla finche' non si scrive
        }
    }
}
