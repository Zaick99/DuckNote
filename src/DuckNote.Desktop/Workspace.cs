using Avalonia.Threading;
using DuckNote.App.Scanning;
using DuckNote.App.Storage;
using DuckNote.App.Vault;
using System.Text.Json.Nodes;
using DuckNote.Desktop.Notes;
using DuckNote.Notes.Calendar;
using DuckNote.Notes.Groups;
using DuckNote.Notes.Hosts;
using DuckNote.Notes.Maps;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Scanning;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Sheets;

namespace DuckNote.Desktop;

/// <summary>
/// Lo stato dell'applicazione, condiviso dalle pagine: impostazioni, nota, cassaforte, tabella
/// degli host. Le pagine mostrano e chiedono; qui si decide cosa si salva, cosa si analizza e
/// quando. E' il Workspace della versione WPF, con la nota fatta di <see cref="SheetDoc"/>
/// invece che di FlowDocument: stesso file, stessa cassaforte, stesse regole.
/// </summary>
public sealed class Workspace
{
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly DispatcherTimer _fresh = new() { Interval = TimeSpan.FromMilliseconds(1600) };
    private readonly DispatcherTimer _monitor = new();
    private readonly DispatcherTimer _idle = new() { Interval = TimeSpan.FromSeconds(20) };

    /// <summary>L'orologio dei promemoria del calendario: batte ogni 20 secondi.</summary>
    private readonly DispatcherTimer _calendarTick = new() { Interval = TimeSpan.FromSeconds(20) };
    private readonly ReminderClock _reminders = new();

    /// <summary>Raggruppa gli avvisi "gli host sono cambiati": durante un'analisi ne arrivano a decine al secondo.</summary>
    private readonly DispatcherTimer _hosts = new() { Interval = TimeSpan.FromMilliseconds(150) };

    /// <summary>Le scritture su disco, fuori dal thread dell'interfaccia.</summary>
    private readonly IoQueue _io = new();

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
                // i nuovi aspettano che finisca, non il giro dopo del monitoraggio
                _fresh.Start();
                return;
            }

            IReadOnlyList<string> waiting = Session.NeverChecked(Watched());

            if (waiting.Count > 0)
            {
                await Scan(string.Join(',', waiting), keep: true, automatic: true);
            }
        };

        _monitor.Tick += async (_, _) =>
        {
            // gli indirizzi gia' in tabella: non la parola che si sta ancora scrivendo; con loro
            // gli host dei gruppi col monitoraggio acceso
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
                string reason = $"ferma da {Settings.AutoLockMinutes} minuti";

                if (LockRequested is { } ask)
                {
                    _idle.Stop();
                    ask(reason);
                }
                else
                {
                    Lock(reason);
                }
            }
        };

        Session.Finished += _ =>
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
                Dispatcher.UIThread.Post(() => ScanSoon(next));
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
                Dispatcher.UIThread.Post(() => Say("Salvataggio non riuscito: " + DuckNote.Notes.Status.SaveStatus.Why(problem, autosave: false)));
            }
        };
    }

    private void RaiseHosts()
    {
        if (!_hosts.IsEnabled)
        {
            _hosts.Start();
        }
    }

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
            Touch();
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
        Say($"Accesso «{profile}»: ricordato il certificato di {host} ({(pretty.Length > 23 ? pretty[..23] + "…" : pretty)}). Da ora per {host} vale solo questo.");
    }

    public Notebook Book { get; private set; } = Notebook.Of(SheetDoc.Blank());

    /// <summary>Il foglio aperto nell'editor.</summary>
    public Sheet? CurrentSheet { get; set; }

    /// <summary>La nota e' chiusa a chiave: la cassaforte esiste ma la chiave non e' in memoria.</summary>
    public bool IsLocked { get; private set; }

    /// <summary>Quando la nota e' stata scritta l'ultima volta (null finche' non succede).</summary>
    public DateTime? LastSaved { get; private set; }

    /// <summary>Il contenitore non ha superato la verifica: si mostra un avviso e non si salva nulla.</summary>
    public bool IsDamaged => Vault.IsDamaged;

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

    public event Action<string>? Status;

    /// <summary>La nota e' appena stata scritta.</summary>
    public event Action? Saved;

    /// <summary>Nella nota c'e' qualcosa che non e' ancora su disco.</summary>
    public event Action? Unsaved;

    /// <summary>Una scrittura della nota e' partita: l'indicatore dice «Salvataggio…».</summary>
    public event Action? Saving;

    /// <summary>L'errore dell'ultima scrittura della nota, finche' una dopo non riesce (null: tutto salvato).</summary>
    public Exception? SaveProblem { get; private set; }

    /// <summary>Gli host della tabella o il loro stato sono cambiati.</summary>
    public event Action? HostsChanged;

    /// <summary>La nota e' stata sostituita per intero (apertura, sblocco, blocco).</summary>
    public event Action? NoteReplaced;

    /// <summary>La cassaforte e' cambiata (creata, aperta, chiusa, tolta).</summary>
    public event Action? VaultChanged;

    /// <summary>Si e' chiusa a chiave: la finestra deve coprirsi.</summary>
    public event Action? Locked;

    /// <summary>
    /// E' ora del blocco automatico: chi ha un editor web prima ne prende il testo, poi chiama
    /// <see cref="Lock"/>. Senza nessuno in ascolto il blocco avviene subito.
    /// </summary>
    public event Action<string>? LockRequested;

    /// <summary>Qualcuno vuole vedere la scheda di un host.</summary>
    public event Action<string>? HostRequested;

    /// <summary>Si chiede di portare una tabella di risultati nella nota.</summary>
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
        byte[]? stored = Vault.IsOpen ? Vault.Note : ReadPlain(AppPaths.Note);
        DuckNote.Notes.Library.LibraryOpened? opened = Vault.IsDamaged ? null : Disk.Open();
        bool fresh = false;
        _treeWarned = Disk.TreeProblem is not null;

        if (Vault.IsDamaged)
        {
            Book = Notebook.Of(Welcome.Damaged());
            Say("Contenitore danneggiato: salvataggio sospeso.");
        }
        else if (Notebook.Load(opened?.Archive) is { } saved)
        {
            Book = saved;
            StartTrash(opened!.Archive);
            string said = Disk.Describe(opened!);
            Say(said.Length > 0 ? said : Vault.IsOpen ? "Nota aperta dalla cassaforte." : "Nota aperta.");
        }
        else
        {
            Book = Notebook.Of(Welcome.Note());
            fresh = true;
            Say(stored is { Length: > 0 } ? "La nota salvata non si legge: ne apro una nuova (la vecchia resta in note.xaml.bak)." : "Nota nuova.");

            if (stored is { Length: > 0 } && !Vault.IsOpen)
            {
                TryCopy(AppPaths.Note, AppPaths.NoteBackup);
            }
        }

        if (Vault.IsOpen)
        {
            Session.RestoreHidden(HostList.Parse(Vault.Hidden));
        }

        // i gruppi della nota nuova prima delle righe: la Ricerca al volo non torna all'avvio
        _groupHosts = null;
        Session.Restore(LastScanFile.Read(Vault.IsOpen ? Vault.LastScan : ReadText(AppPaths.LastScan)), row => !GroupViews.Passing(row, Groups));

        _dirty = fresh || Book.NeedsRewrite;
        _noteHosts = null;
        _sheetHosts = null;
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
        Touch();
        SyncHosts();
    }

    /// <summary>Le mappe della nota per la pagina della mappa (null: la nota non ne ha).</summary>
    public string? MapJson => Book.Map is { Length: > 0 } map ? System.Text.Encoding.UTF8.GetString(map) : null;

    // gli indirizzi degli apparati delle mappe, letti di nuovo solo quando le mappe cambiano
    private byte[]? _mapHostsOf;
    private IReadOnlyList<string> _mapHosts = [];

    /// <summary>Gli indirizzi degli apparati delle mappe della nota (letti una volta per versione delle mappe).</summary>
    private IReadOnlyList<string> MapHosts()
    {
        if (Book.Map is null)
        {
            return [];
        }

        if (!ReferenceEquals(_mapHostsOf, Book.Map))
        {
            _mapHosts = NetworkMap.Hosts(Book.Map);
            _mapHostsOf = Book.Map;
        }

        return _mapHosts;
    }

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

    /// <summary>Il foglio e' cambiato nell'editor: si tiene il documento nuovo e si salva fra poco.</summary>
    public void Update(Sheet sheet, SheetDoc doc)
    {
        sheet.Replace(doc);
        Touch();
    }

    /// <summary>Qualcosa nella nota e' cambiato: si salva fra poco, a meno che non si continui a scrivere.</summary>
    public void Touch()
    {
        if (!_dirty)
        {
            _dirty = true;
            Unsaved?.Invoke();
        }

        _noteHosts = null;
        _sheetHosts = null;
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
            SaveProblem = new InvalidOperationException("Il contenuto della cassaforte è danneggiato: la nota non si scrive.");
            Unsaved?.Invoke();
            return false;
        }

        bool sealedNote = VaultSession.Exists;

        if (sealedNote && !Vault.IsOpen)
        {
            return false;
        }

        NoteArchive photo = Book.Snapshot();
        CollectTrash(photo);
        _dirty = false;
        long revision = ++_revision;
        Saving?.Invoke();
        Task<Exception?> done = _io.Post("nota", () => Disk.Write(photo, full));

        _lastWrite = done;
        done.ContinueWith(task => Dispatcher.UIThread.Post(() => Settle(revision, task.Result)), TaskScheduler.Default);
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
            Say($"La cartella dei libri ({NoteStore.Shown(Disk.Root)}) non si scrive: la nota è salvata intera, come prima dei libri. "
                + DuckNote.Notes.Status.SaveStatus.Why(Disk.TreeProblem, Settings.AutosaveEnabled));
        }
    }

    /// <summary>Perche' una scrittura non e' andata, detto a chi usa l'app.</summary>
    private string Unwritten(Exception problem) =>
        "Salvataggio non riuscito: " + DuckNote.Notes.Status.SaveStatus.Why(problem, Settings.AutosaveEnabled);

    /// <summary>La nota fotografata subito, a scritture finite: per cifrare, togliere la cifratura, cambiare password.</summary>
    private NoteArchive Photo()
    {
        _io.Drain();
        return Book.Snapshot();
    }

    // ------------------------------------------------------------------ host della nota

    private List<string>? _noteHosts;
    private List<string>? _sheetHosts;

    /// <summary>Gli indirizzi scritti nei fogli (non quelli delle mappe), senza quelli messi da parte: il gruppo «Nota».</summary>
    public IReadOnlyList<string> SheetHosts()
    {
        _sheetHosts ??= Sheets();
        return [.. _sheetHosts.Where(host => !Session.IsHidden(host))];
    }

    /// <summary>Gli indirizzi scritti in tutti i fogli (non nel codice) e quelli degli apparati della mappa, senza quelli messi da parte.</summary>
    public IReadOnlyList<string> NoteHosts()
    {
        _noteHosts ??= Written();
        return [.. _noteHosts.Where(host => !Session.IsHidden(host))];
    }

    /// <summary>Quanti indirizzi ci sono nella nota (per la scheda del monitoraggio).</summary>
    public int NoteHostCount => NoteHosts().Count;

    private List<string> Written()
    {
        _sheetHosts ??= Sheets();
        List<string> hosts = [.. _sheetHosts];
        HashSet<string> seen = new(hosts, StringComparer.OrdinalIgnoreCase);

        // gli apparati della mappa si controllano come gli indirizzi scritti
        foreach (string host in MapHosts())
        {
            if (seen.Add(host))
            {
                hosts.Add(host);
            }
        }

        return hosts;
    }

    /// <summary>Gli indirizzi scritti nei fogli (non nel codice), una volta ciascuno, nell'ordine in cui stanno.</summary>
    private List<string> Sheets()
    {
        List<string> hosts = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        foreach (Sheet sheet in Book.Sheets)
        {
            foreach (SheetLine line in sheet.Doc.Lines())
            {
                if (line.Kind == LineKind.Code)
                {
                    continue;
                }

                foreach (string row in line.Text.Split('\n'))
                {
                    foreach (HostToken token in HostTokens.Find(row))
                    {
                        if (seen.Add(token.Value))
                        {
                            hosts.Add(token.Value);
                        }
                    }
                }
            }
        }

        return hosts;
    }

    /// <summary>
    /// Allinea la tabella alla nota: i nuovi indirizzi si controllano appena ci si ferma. Quello
    /// che si sta ancora scrivendo (<paramref name="typing"/>) aspetta: "nb.zaick" sulla strada
    /// di "nb.zaick.net" non e' un host. Per togliere una riga invece non si aspetta.
    /// </summary>
    public void SyncHosts(string? typing = null)
    {
        IReadOnlyList<string> written = Watched();
        Session.Prune(written, Groups.InAny);

        IEnumerable<string> settled = typing is null
            ? written
            : written.Where(host => !host.Equals(typing, StringComparison.OrdinalIgnoreCase));

        if (Session.EnsurePending(settled).Count > 0)
        {
            _fresh.Stop();
            _fresh.Start();
        }

        Session.MarkWritten(NoteHosts());
        Session.MarkInSheets(SheetHosts());
        Session.MarkOnMap(MapHosts());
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
    public void SaveGroups(IReadOnlyList<ScanGroup> groups, ScanGroupFlags flags)
    {
        if (IsLocked || IsDamaged)
        {
            return;
        }

        Book.Groups = ScanGroups.Write(groups, flags);
        _groupHosts = null;
        Touch();
        SyncHosts();
        GroupsChanged?.Invoke();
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
    public IReadOnlyList<string> Watched()
    {
        IReadOnlyList<string> note = NoteHosts();
        HashSet<string> seen = new(note, StringComparer.OrdinalIgnoreCase);
        return [.. note, .. Groups.WatchedSingles().Where(host => !Session.IsHidden(host) && seen.Add(host))];
    }

    /// <summary>Quello che il monitoraggio controlla: gli indirizzi tenuti in tabella e gli host gia' trovati nelle reti dei gruppi monitorati.</summary>
    public IReadOnlyList<string> Monitored()
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        ScanGroupFlags flags = GroupFlags;
        IEnumerable<string> note = flags.NoteMonitor ? NoteHosts().Where(host => !Session.IsHidden(host)) : [];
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
            Say("Il gruppo non ha bersagli: aggiungili con Modifica.");
            return;
        }

        await Scan(group.Expression, keep: true);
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

    /// <summary>Un foglio e' tornato dal cestino: la nota e' stata riaperta con lui, e lo si mostra.</summary>
    public event Action<string>? TrashRestored;

    /// <summary>Quello che c'e' nel cestino, prima il piu' recente (vuoto a nota bloccata).</summary>
    public IReadOnlyList<TrashedItem> TrashItems => IsLocked || IsDamaged ? [] : NoteTrash.Read(Book.Trash).Items;

    /// <summary>La foto appena fatta per il salvataggio: quello che manca rispetto a prima va nel cestino.</summary>
    private void CollectTrash(NoteArchive photo)
    {
        NoteTrash trash = NoteTrash.Read(Book.Trash);
        int added = trash.Collect(_lastPhoto, photo, DateTime.UtcNow);
        _lastPhoto = photo;

        if (added == 0)
        {
            return;
        }

        Book.Trash = trash.Write();
        photo.Trash = Book.Trash;
        Trashed?.Invoke([.. trash.Items.Take(added)]);
    }

    /// <summary>All'apertura: la foto di partenza, e via dal cestino quello che ha piu' di 30 giorni.</summary>
    private void StartTrash(NoteArchive? opened)
    {
        _lastPhoto = opened;

        if (Book.Trash is null)
        {
            return;
        }

        NoteTrash trash = NoteTrash.Read(Book.Trash);
        int before = trash.Items.Count;
        trash.Trim(DateTime.UtcNow);

        if (trash.Items.Count != before)
        {
            Book.Trash = trash.Write();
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
        NoteTrash trash = NoteTrash.Read(Book.Trash);
        IReadOnlyList<string> back = trash.Restore(id, photo);

        if (back.Count == 0)
        {
            return false;
        }

        photo.Trash = trash.Write();

        if (Notebook.Load(photo) is not { } restored)
        {
            return false;
        }

        Book = restored;
        _lastPhoto = photo;
        _noteHosts = null;
        _mapHostsOf = null;
        Touch();
        NoteReplaced?.Invoke();
        TrashRestored?.Invoke(back[0]);
        return true;
    }

    /// <summary>Via per sempre una voce del cestino (o tutto, con null).</summary>
    public void DropFromTrash(string? id)
    {
        if (IsLocked || IsDamaged)
        {
            return;
        }

        NoteTrash trash = NoteTrash.Read(Book.Trash);

        if (id is null)
        {
            trash.Items.Clear();
        }
        else if (!trash.Remove(id))
        {
            return;
        }

        Book.Trash = trash.Write();
        Touch();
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
        Touch();
        CalendarChanged?.Invoke();
    }

    // ------------------------------------------------------------------ preferiti e recenti

    private DateTime _shelfSaved = DateTime.MinValue;

    /// <summary>Preferiti o recenti cambiati: la barra laterale li ridisegna.</summary>
    public event Action? ShelfChanged;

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
            index.Add(new(DuckNote.Notes.Search.PaletteKind.Device, name.Length > 0 ? name : "Apparato senza nome", detail, string.Empty, device["node"], device["map"]));
        }

        foreach ((string id, string name, int devices) in NetworkMap.Maps(Book.Map))
        {
            index.Add(new(DuckNote.Notes.Search.PaletteKind.Map, name.Length > 0 ? name : "Mappa", devices == 1 ? "1 apparato" : $"{devices} apparati", string.Empty, id));
        }

        DateOnly today = DateOnly.FromDateTime(DateTime.Now);

        foreach (AgendaItem item in Calendar.Items)
        {
            DateOnly day = Intervention.Pending(item, today) is { } open && open >= today.AddDays(-30)
                ? open
                : Agenda.Dates(item, today, today.AddYears(2)).Cast<DateOnly?>().FirstOrDefault() ?? item.Date;
            index.Add(new(DuckNote.Notes.Search.PaletteKind.Item, item.Title.Length > 0 ? item.Title : "Senza titolo",
                $"{AgendaKinds.Label(item.Kind)} · {day.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}", item.Notes, item.Id, Agenda.Iso(day)));
        }

        foreach (CertificateSeen seen in Calendar.Certificates)
        {
            index.Add(new(DuckNote.Notes.Search.PaletteKind.Item, $"Scade il certificato di {seen.Host}",
                $"Scadenza · {seen.Expires.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}", seen.Subject, Agenda.CertificatePrefix + seen.Host, Agenda.Iso(seen.Expires)));
        }

        foreach (DuckNote.App.Scanning.HostRow row in Session.Rows)
        {
            string state = row.IsUp ? "attivo" : row.IsDown ? "spento" : "da controllare";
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
        Sheet sheet = Book.Insert(Intervention.VolumeName, template, Intervention.SheetName(subject, today));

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

    /// <summary>Lo stato di un indirizzo: true raggiungibile, false spento, null mai provato.</summary>
    public bool? StateOf(string host) => Session.Find(host) is { NeedsCheck: false } row ? row.IsUp : null;

    /// <summary>Lo stato di tutti gli indirizzi della nota, come lo vuole l'editor: up, down, unknown.</summary>
    public Dictionary<string, string> HostStates()
    {
        Dictionary<string, string> states = new(StringComparer.OrdinalIgnoreCase);

        foreach (string host in Written())
        {
            states[host.ToLowerInvariant()] = StateOf(host) switch
            {
                true => "up",
                false => "down",
                _ => "unknown"
            };
        }

        return states;
    }

    /// <summary>L'ultima analisi l'ha fatta partire DuckNote da solo: la fine non merita una notifica.</summary>
    public bool ScanIsAutomatic { get; private set; }


    /// <summary>Il modo di lavorare lascia che DuckNote contatti da solo gli indirizzi della nota.</summary>
    public bool AutomaticAllowed => WorkModes.AllowsAutomatic(Settings.WorkMode);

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
    }

    /// <summary>Un intervallo scritto nella pagina Rete: si ricorda per la prossima volta.</summary>
    public async Task ScanRange(string range)
    {
        Settings.LastRange = range;
        Settings.Save();
        await Scan(range, keep: false);
    }

    /// <summary>"Host della nota": nell'elenco restano solo loro, e si controllano adesso.</summary>
    public async Task ScanNote()
    {
        IReadOnlyList<string> hosts = NoteHosts();

        if (!Session.IsRunning && Session.KeepOnlyNote(Groups.InAny) > 0)
        {
            RaiseHosts();
        }

        if (hosts.Count == 0)
        {
            Say("Nella nota non ci sono indirizzi da analizzare.");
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
            Say("Sulle mappe della nota non ci sono apparati con un indirizzo.");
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
            0 => "La ricerca è già vuota.",
            1 => "Ricerca svuotata: 1 host tolto dalla tabella.",
            _ => string.Create(System.Globalization.CultureInfo.CurrentCulture, $"Ricerca svuotata: {dropped} host tolti dalla tabella.")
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
            ? $"Pacchetto di accensione mandato a {who}: se ha il Wake-on-LAN attivo, si accende fra poco."
            : $"Il pacchetto di accensione per {who} non è partito: nessuna rete locale disponibile.");

        if (sent > 0 && host.Length > 0 && !IsLocked)
        {
            // il tempo di avviarsi; poi lo si controlla (anche se non e' nella nota: finisce nella Ricerca)
            await Task.Delay(TimeSpan.FromSeconds(45));
            ScanSoon(host);
        }
    }

    public async Task Analyse(string host)
    {
        if (Session.Show(host))
        {
            KeepHidden();
        }

        // un controllo chiesto a mano non lega l'host alla nota: uno trovato al volo resta nella Ricerca
        Session.EnsurePending([host], bind: false);
        await Scan(host, keep: true, force: true);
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

    private void KeepLastScan()
    {
        // la Ricerca e' di passaggio: quello che si trova al volo non si ricorda
        List<IReadOnlyDictionary<string, string>> records = [.. Session.Records(row => !GroupViews.Passing(row, Groups))];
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
            throw new IOException("La nota non si è potuta salvare: la cifratura non si attiva finché il salvataggio non riesce.");
        }

        // prima la cartella dei libri cifrata, poi la cassaforte con le sue chiavi, poi via quella in chiaro
        Disk.Seal(Photo(), (note, library) =>
            Vault.Create(key, kdf, salt, note, LastScanFile.Write(Session.Records()), HostList.Write(Session.Hidden), ReservedSettings.Take(Settings), library));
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
        Say("Ripristinata la copia di sicurezza. Il contenitore danneggiato resta accanto, come store.bin.danneggiato.");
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
        _lastActivity = DateTime.UtcNow;
        OpenNote();
        StartTimers();
        VaultChanged?.Invoke();

        if (recovered)
        {
            // il contenuto ripreso va subito sul disco (e l'indicatore dice quando)
            _dirty = true;
            SaveNote();
            Say("Ripresa l'ultima modifica, che al blocco non si era potuta salvare.");
        }
    }

    private bool _exportExplained;

    /// <summary>
    /// Prima di un'esportazione con la cassaforte: la prima volta nella sessione si spiega che il
    /// file sara' una copia in chiaro fuori dal contenitore (il pannello di salvataggio del Mac
    /// spesso non mostra il titolo). Torna false se chi esporta ci ripensa.
    /// </summary>
    public async Task<bool> ConfirmPlainExport(Avalonia.Controls.Window? owner)
    {
        if (!VaultSession.Exists || _exportExplained || owner is null)
        {
            return true;
        }

        if (!await Views.Message.Ask(owner, "Esportare una copia in chiaro?", DuckNote.Notes.Settings.ExportNotice.Explain, "Scegli dove salvarla"))
        {
            return false;
        }

        _exportExplained = true;
        return true;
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
                Say("Le impostazioni riservate restano in settings.json: la cassaforte non si è potuta scrivere.");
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
                    : new DuckNote.Core.Vault.VaultUpgradeResult(DuckNote.Core.Vault.VaultUpgradeOutcome.RolledBack, "La cassaforte si è chiusa prima."));
            }
            finally
            {
                System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
            }

            Say(result.Outcome switch
            {
                DuckNote.Core.Vault.VaultUpgradeOutcome.Upgraded =>
                    "Cassaforte aggiornata al formato 3 (Argon2id standard). La copia del formato precedente resta in store.bin.v2.",
                DuckNote.Core.Vault.VaultUpgradeOutcome.RolledBack =>
                    $"Aggiornamento della cassaforte rimandato: {result.Problem} La cassaforte resta com'era; si riprova al prossimo sblocco.",
                _ => result.Problem ?? string.Empty
            });
            VaultChanged?.Invoke();
        }
        catch (OutOfMemoryException)
        {
            Say("Aggiornamento della cassaforte rimandato: memoria insufficiente. La cassaforte resta com'era.");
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
        Book = Notebook.Of(SheetDoc.Blank());
        Session.Clear();
        IsLocked = true;
        _noteHosts = null;
        _sheetHosts = null;
        _groupHosts = null;
        _agenda = null;
        _reminders.Stop();
        CurrentSheet = null;

        NoteReplaced?.Invoke();
        VaultChanged?.Invoke();
        string when = DateTime.Now.ToString("HH.mm", System.Globalization.CultureInfo.InvariantCulture);
        LockNotice = saved
            ? $"Bloccata alle {when} ({reason}), con tutto salvato."
            : $"Bloccata alle {when} ({reason}). L'ultima modifica non si è potuta salvare: è in una copia di recupero cifrata{(kept is null ? " in memoria" : string.Empty)} e torna quando la apri.";
        Say(LockNotice);
        Locked?.Invoke();
    }

    /// <summary>
    /// Perche' la nota e' bloccata e che cosa aspetta allo sblocco (una modifica non salvata):
    /// la schermata di sblocco lo mostra. Vuoto all'avvio.
    /// </summary>
    public string LockNotice { get; private set; } = string.Empty;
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

        if (Settings.MonitorEnabled && AutomaticAllowed && !IsLocked)
        {
            _monitor.Start();
        }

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
        AppWipe.Remove();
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
            byte[] note = Book.Snapshot().Save();

            foreach (string path in (string[])[AppPaths.Note + ".recupero", Path.Combine(Path.GetTempPath(), "DuckNote-recupero.dn")])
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
