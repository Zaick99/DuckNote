using System.Text.Json;
using System.Text.Json.Serialization;
using DuckNote.Scan;
using DuckNote.Scan.Snmp;

namespace DuckNote.Notes.Settings;

/// <summary>
/// Le impostazioni, in settings.json. I nomi delle proprieta' sono il formato del file: chi
/// ha gia' un settings.json lo ritrova com'era. Resta in chiaro anche con la cifratura,
/// perche' la finestra si costruisce da qui prima che esista una chiave.
/// </summary>
public sealed class AppSettings
{
    public string Theme { get; set; } = "light";
    public bool FollowSystemTheme { get; set; } = true;

    /// <summary>La lingua dell'interfaccia: "en" (com'e' all'inizio) o "it". Vale dall'avvio dopo.</summary>
    public string Language { get; set; } = L.English;

    /// <summary>L'italiano e' gia' stato proposto a chi ha il computer in italiano (<see cref="FirstSteps"/>).</summary>
    public bool LanguageAsked { get; set; }

    public bool AutosaveEnabled { get; set; } = true;
    public int AutosaveDebounceMs { get; set; } = 1200;
    public int FormatDebounceMs { get; set; } = 350;
    public int HostDebounceMs { get; set; } = 5000;

    /// <summary>
    /// Invio in un elenco o in un blocco di codice: spento chiude con una riga pulita (e
    /// Maiusc+Invio continua), acceso apre la voce o la riga dopo, come negli altri editor.
    /// </summary>
    public bool EnterContinues { get; set; }

    /// <summary>Come si continua un elenco e' gia' stato spiegato: si dice una volta sola.</summary>
    public bool EnterExplained { get; set; }

    public bool MonitorEnabled { get; set; } = true;
    public int MonitorIntervalSec { get; set; } = 60;

    /// <summary>
    /// Come si lavora (vedi <see cref="WorkModes"/>): chi aggiorna da una versione di prima resta
    /// nel monitoraggio che aveva; una nota nuova parte coi controlli a mano finche' non si sceglie.
    /// </summary>
    public string WorkMode { get; set; } = WorkModes.Monitor;

    /// <summary>La scelta del modo di lavorare e' stata fatta (al primo avvio o nelle Impostazioni).</summary>
    public bool WorkModeChosen { get; set; }

    public int MaxThreads { get; set; } = 256;
    public int MaxSockets { get; set; } = 900;
    public int PingCount { get; set; } = 2;
    public int PingTimeoutMs { get; set; } = 800;
    public int PortTimeoutMs { get; set; } = 500;
    public bool ScanDeadHosts { get; set; } = true;

    /// <summary>
    /// Prima di segnare spento un host che non risponde al ping, DuckNote bussa alle porte comuni
    /// e a quelle che aveva aperte: chi risponde, anche solo rifiutando, e' acceso. Vale per
    /// l'analisi, il controllo e il monitoraggio.
    /// </summary>
    public bool CheckPortsWhenOffline { get; set; } = true;

    public bool ResolveDns { get; set; } = true;
    public string DnsServer { get; set; } = string.Empty;
    public bool ProbeNetBios { get; set; } = true;
    public bool ProbeMdns { get; set; } = true;
    public bool ProbeSsdp { get; set; } = true;
    public bool ProbeSnmp { get; set; } = true;
    public string SnmpCommunity { get; set; } = "public";

    /// <summary>"2c": la community (v1 e v2c); "3": l'utente SNMPv3; "3+2c": v3 e, se l'apparato non lo parla, la community.</summary>
    public string SnmpVersion { get; set; } = "2c";

    public string SnmpUser { get; set; } = string.Empty;

    /// <summary>"auto", "none", "md5", "sha", "sha224", "sha256", "sha384", "sha512".</summary>
    public string SnmpAuthProtocol { get; set; } = "auto";

    public string SnmpAuthPassword { get; set; } = string.Empty;

    /// <summary>"auto", "none", "des", "aes", "aes192", "aes256", "aes192c", "aes256c".</summary>
    public string SnmpPrivProtocol { get; set; } = "auto";

    /// <summary>Vuota: la stessa dell'autenticazione (UniFi ne chiede una sola).</summary>
    public string SnmpPrivPassword { get; set; } = string.Empty;

    public string SnmpContext { get; set; } = string.Empty;

    /// <summary>
    /// Gli accessi per apparato (SNMP v1, v2c, v3 o l'API UniFi e MikroTik), con un nome: la mappa
    /// tiene solo quello. Valori riservati: con la cassaforte stanno nel contenitore.
    /// </summary>
    public List<AccessProfile> AccessProfiles { get; set; } = [];

    public bool ProbeBanners { get; set; } = true;
    public bool ProbeShares { get; set; }
    public bool ProbeWmi { get; set; }

    public string Ports { get; set; } =
        "21,22,23,25,53,80,110,135,139,143,443,445,465,554,587,631,993,995,1433,1723,3000,3306," +
        "3389,5000,5060,5432,5900,5985,5986,6379,8000,8006,8080,8443,8888,9100,32400";

    public string LastRange { get; set; } = string.Empty;

    /// <summary>
    /// Gli host trovati al volo (la Ricerca) restano anche alla prossima apertura, con quando si
    /// sono visti l'ultima volta. Spento, restano finche' DuckNote e' aperto.
    /// </summary>
    public bool KeepFound { get; set; }

    /// <summary>Che la Ricerca e' di passaggio, e come tenerla, si e' gia' detto: una volta sola.</summary>
    public bool FoundExplained { get; set; }
    public string IgnoredHosts { get; set; } = string.Empty;

    public int SidebarWidth { get; set; } = 232;

    /// <summary>
    /// I libri, le pagine e i titoli chiusi nella barra laterale (le chiavi di
    /// <see cref="Outline.OutlineTree"/>, fatte solo di identificativi): al riavvio si ritrovano chiusi.
    /// </summary>
    public List<string> ClosedOutline { get; set; } = [];

    /// <summary>I fogli fissati in cima alla barra laterale (id), nell'ordine in cui si fissano.</summary>
    public List<string> FavoriteSheets { get; set; } = [];

    /// <summary>Gli ultimi fogli aperti (id), dal piu' recente.</summary>
    public List<string> RecentSheets { get; set; } = [];

    /// <summary>
    /// Le righe del riepilogo gia' lette (impronte, vedi <see cref="Calendar.Digest.Mark"/>: niente
    /// nomi di host o titoli in chiaro): restano, ma non piu' come nuove.
    /// </summary>
    public List<string> DigestSeen { get; set; } = [];

    /// <summary>Le righe del riepilogo rimandate (impronta -> fino a quel giorno, yyyy-MM-dd).</summary>
    public Dictionary<string, string> DigestLater { get; set; } = [];

    /// <summary>La barra laterale e' nascosta: tutta la finestra e' del foglio (F9 la riporta).</summary>
    public bool SidebarHidden { get; set; }
    public int InspectorWidth { get; set; } = 330;

    /// <summary>Il calendario per mese ("month") o per settimana con le ore ("week").</summary>
    public string CalendarView { get; set; } = "month";

    /// <summary>
    /// Le festivita' nel calendario: la sigla del paese ("IT"), "none" per non averle, vuoto finche'
    /// nessuno sceglie (vale il paese del computer).
    /// </summary>
    public string CalendarHolidays { get; set; } = string.Empty;
    public int WindowWidth { get; set; } = 1240;
    public int WindowHeight { get; set; } = 800;

    /// <summary>L'angolo della finestra quando non e' ingrandita (null: al centro dello schermo).</summary>
    public int? WindowLeft { get; set; }
    public int? WindowTop { get; set; }

    /// <summary>Com'era alla chiusura: normal, maximized o fullscreen (vedi <see cref="WindowPlace"/>).</summary>
    public string WindowState { get; set; } = WindowPlace.Normal;

    public bool DuckBackground { get; set; } = true;
    public int DuckCount { get; set; } = 22;
    public int DuckOpacity { get; set; } = 4;

    public int EditorZoom { get; set; } = 100;
    public bool ShowLineHighlight { get; set; } = true;

    public bool SecurityPrompted { get; set; }

    /// <summary>All'avvio si chiede a GitHub se c'e' una versione nuova, e la si prepara.</summary>
    public bool CheckUpdates { get; set; } = true;
    public int AutoLockMinutes { get; set; } = 15;

    private static readonly JsonSerializerOptions Format = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    /// <summary>
    /// C'e' la cassaforte: i valori riservati (<see cref="ReservedSettings"/>) non si scrivono in
    /// settings.json, che e' in chiaro. Stanno nel contenitore.
    /// </summary>
    [JsonIgnore]
    public bool KeepReservedOut { get; set; }

    /// <summary>Dopo ogni salvataggio riuscito: chi tiene i valori riservati altrove li aggiorna li'.</summary>
    public event Action? Saved;

    /// <summary>Preferenza di tema per ThemeManager: system, light o dark.</summary>
    [JsonIgnore]
    public string ThemePreference => FollowSystemTheme ? "system" : Theme == "dark" ? "dark" : "light";

    public static AppSettings Load(string? path = null)
    {
        path ??= AppPaths.Settings;

        try
        {
            // la prima volta in assoluto niente parte da solo verso la rete: prima si sceglie
            AppSettings loaded = File.Exists(path)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(path)) ?? new AppSettings()
                : new AppSettings { WorkMode = WorkModes.Manual, MonitorEnabled = false };

            loaded.OpenSecrets();
            return loaded.Sane();
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return new AppSettings();
        }
    }

    /// <summary>
    /// I segreti sigillati che su questo computer non si riaprono (settings.json arrivato da un
    /// altro computer, il portachiavi negato): restano vuoti qui, e sul disco si riscrivono com'erano.
    /// </summary>
    [JsonIgnore]
    public Dictionary<string, string> SealedLeftovers { get; } = new(StringComparer.Ordinal);

    /// <summary>Qualche password o chiave degli accessi non si riapre su questo computer: va riscritta.</summary>
    [JsonIgnore]
    public bool SecretsUnreadable => SealedLeftovers.Count > 0;

    /// <summary>Le password e le chiavi delle impostazioni, ognuna con il suo nome, da leggere e da scrivere.</summary>
    private IEnumerable<(string Key, Func<string> Get, Action<string> Set)> Secrets()
    {
        yield return ("SnmpCommunity", () => SnmpCommunity, value => SnmpCommunity = value);
        yield return ("SnmpAuthPassword", () => SnmpAuthPassword, value => SnmpAuthPassword = value);
        yield return ("SnmpPrivPassword", () => SnmpPrivPassword, value => SnmpPrivPassword = value);

        foreach (AccessProfile profile in AccessProfiles)
        {
            string at = "profile:" + profile.Name + ":";
            yield return (at + "Community", () => profile.Community, value => profile.Community = value);
            yield return (at + "AuthPassword", () => profile.AuthPassword, value => profile.AuthPassword = value);
            yield return (at + "PrivPassword", () => profile.PrivPassword, value => profile.PrivPassword = value);
            yield return (at + "ApiKey", () => profile.ApiKey, value => profile.ApiKey = value);
            yield return (at + "ApiPassword", () => profile.ApiPassword, value => profile.ApiPassword = value);
        }
    }

    /// <summary>Appena letto: i segreti sigillati si riaprono; quelli che non si riaprono restano da parte.</summary>
    private void OpenSecrets()
    {
        foreach ((string key, Func<string> get, Action<string> set) in Secrets().ToList())
        {
            string value = get();

            if (!SecretSeal.IsSealed(value))
            {
                continue;
            }

            if (SecretSeal.Unseal(value) is { } open)
            {
                set(open);
            }
            else
            {
                SealedLeftovers[key] = value;
                set(string.Empty);
            }
        }
    }

    /// <summary>Prima di scrivere: ogni segreto sigillato; uno che qui non si riapriva torna com'era.</summary>
    private void SealSecrets(IReadOnlyDictionary<string, string> leftovers)
    {
        foreach ((string key, Func<string> get, Action<string> set) in Secrets().ToList())
        {
            string value = get();

            // la community di fabbrica non e' un segreto: sigillata, su un altro computer
            // risulterebbe una password da riscrivere
            if (value == "public" && key.EndsWith("Community", StringComparison.Ordinal))
            {
                continue;
            }

            set(value.Length == 0 && leftovers.TryGetValue(key, out string? kept) ? kept : SecretSeal.Seal(value));
        }
    }

    private static readonly Lock Writing = new();
    private long _asked;
    private long _written;

    /// <summary>
    /// Scritto accanto e poi spostato: un'interruzione a meta' lascia il file di prima, non uno
    /// troncato che alla prossima lettura riporterebbe tutto ai valori di fabbrica.
    /// </summary>
    public bool Save(string? path = null)
    {
        if (!Write(path ?? AppPaths.Settings, Photograph(), ++_asked))
        {
            return false;
        }

        Saved?.Invoke();
        return true;
    }

    /// <summary>
    /// Salva senza far aspettare chi chiama: i valori si fotografano adesso, il file si scrive in un
    /// altro thread. Per quello che cambia mentre qualcosa si muove (un ramo che si apre, un foglio
    /// aperto, lo zoom): un disco lento non ferma l'animazione. Un salvataggio partito prima non
    /// scrive mai sopra a uno partito dopo.
    /// </summary>
    public Task SaveAside(string? path = null)
    {
        string where = path ?? AppPaths.Settings;
        string text = Photograph();
        long turn = ++_asked;
        Saved?.Invoke();
        return Task.Run(() => Write(where, text, turn));
    }

    private string Photograph()
    {
        AppSettings written = (AppSettings)MemberwiseClone();

        if (KeepReservedOut)
        {
            // anche il .tmp, che passa dal disco, nasce senza i valori riservati
            ReservedSettings.Clear(written);
        }
        else
        {
            // senza la cassaforte le password e le chiavi vanno sul disco sigillate
            written.AccessProfiles = [.. AccessProfiles.Select(profile => profile.Copy())];
            written.SealSecrets(SealedLeftovers);
        }

        return JsonSerializer.Serialize(written, Format);
    }

    private bool Write(string path, string text, long turn)
    {
        try
        {
            lock (Writing)
            {
                if (turn < _written)
                {
                    return true;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                string temp = path + ".tmp";
                File.WriteAllText(temp, text);
                File.Move(temp, path, overwrite: true);
                _written = turn;
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Le impostazioni di uno spazio nuovo: come la prima volta (nessun controllo da solo), ma con
    /// la lingua e il tema che si stanno usando. Quello che c'e' gia' non si tocca.
    /// </summary>
    public bool Seed(string folder)
    {
        string path = Path.Combine(folder, "settings.json");
        return File.Exists(path) || new AppSettings
        {
            WorkMode = WorkModes.Manual,
            MonitorEnabled = false,
            Language = Language,
            Theme = Theme,
            FollowSystemTheme = FollowSystemTheme
        }.Save(path);
    }

    /// <summary>Un settings.json scritto a mano non puo' rompere niente: ogni numero torna nel suo intervallo.</summary>
    public AppSettings Sane()
    {
        Theme = Theme == "dark" ? "dark" : "light";
        Language = L.Known(Language);
        WorkMode = WorkModes.Clean(WorkMode);
        // «controlli manuali» col monitoraggio acceso non vuol dire niente: vale come si lavora, e un
        // altro interruttore delle Impostazioni non deve far partire i controlli da soli
        MonitorEnabled &= WorkModes.AllowsAutomatic(WorkMode);
        AutosaveDebounceMs = Math.Clamp(AutosaveDebounceMs, 200, 60000);
        MonitorIntervalSec = Math.Clamp(MonitorIntervalSec, 10, 86400);
        MaxThreads = Math.Clamp(MaxThreads, 1, 1024);
        MaxSockets = Math.Clamp(MaxSockets, 16, 4096);
        PingCount = Math.Clamp(PingCount, 1, 10);
        PingTimeoutMs = Math.Clamp(PingTimeoutMs, 100, 10000);
        PortTimeoutMs = Math.Clamp(PortTimeoutMs, 50, 10000);
        DuckCount = Math.Clamp(DuckCount, 0, 200);
        DuckOpacity = Math.Clamp(DuckOpacity, 0, 100);
        EditorZoom = Math.Clamp(EditorZoom, 50, 300);
        AutoLockMinutes = Math.Clamp(AutoLockMinutes, 0, 1440);
        SidebarWidth = Math.Clamp(SidebarWidth, 170, 600);
        InspectorWidth = Math.Clamp(InspectorWidth, 260, 700);
        WindowWidth = Math.Clamp(WindowWidth, 980, 15360);
        WindowHeight = Math.Clamp(WindowHeight, 640, 8640);
        WindowState = WindowPlace.Clean(WindowState);
        DnsServer ??= string.Empty;
        SnmpCommunity ??= "public";
        SnmpVersion = SnmpVersion is "3" or "3+2c" ? SnmpVersion : "2c";
        SnmpUser ??= string.Empty;
        SnmpAuthProtocol = SnmpCredentials.Name(SnmpCredentials.ParseAuth(SnmpAuthProtocol));
        SnmpAuthPassword ??= string.Empty;
        SnmpPrivProtocol = SnmpCredentials.Name(SnmpCredentials.ParsePriv(SnmpPrivProtocol));
        SnmpPrivPassword ??= string.Empty;
        SnmpContext ??= string.Empty;
        AccessProfiles = SaneProfiles(AccessProfiles);
        Ports ??= string.Empty;
        LastRange ??= string.Empty;
        IgnoredHosts ??= string.Empty;
        ClosedOutline = [.. (ClosedOutline ?? []).OfType<string>().Where(key => key.Length is > 2 and <= 80).Distinct(StringComparer.Ordinal).Take(Outline.OutlineTree.MostClosed)];
        FavoriteSheets = [.. (FavoriteSheets ?? []).OfType<string>().Where(Notebook.PageIds.IsValid).Distinct(StringComparer.Ordinal).Take(Outline.SheetShelf.MostFavorites)];
        RecentSheets = [.. (RecentSheets ?? []).OfType<string>().Where(Notebook.PageIds.IsValid).Distinct(StringComparer.Ordinal).Take(Outline.SheetShelf.MostRecent)];
        DigestSeen = [.. (DigestSeen ?? []).OfType<string>().Where(mark => mark.Length == 24 && mark.All(char.IsAsciiHexDigitLower)).Distinct(StringComparer.Ordinal).TakeLast(600)];
        string todayIso = DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        DigestLater = (DigestLater ?? []).Where(pair => pair.Key.Length == 24 && pair.Key.All(char.IsAsciiHexDigitLower) && pair.Value is { Length: 10 } && string.CompareOrdinal(pair.Value, todayIso) > 0)
            .Take(300).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);

        return this;
    }

    /// <summary>Gli accessi senza buchi: niente righe vuote, niente nomi ripetuti, al massimo <see cref="Settings.AccessProfiles.Most"/>.</summary>
    public static List<AccessProfile> SaneProfiles(IEnumerable<AccessProfile?>? profiles)
    {
        List<AccessProfile> list = [];
        foreach (AccessProfile? one in profiles ?? [])
        {
            if (one is null || list.Count >= Settings.AccessProfiles.Most)
            {
                continue;
            }

            one.Sane();
            if (one.Name.Length > 0 && !list.Any(known => string.Equals(known.Name, one.Name, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(one);
            }
        }

        return list;
    }

    public IReadOnlyList<int> PortList()
    {
        List<int> ports = [];

        foreach (string piece in Ports.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            if (int.TryParse(piece.Trim(), out int port) && port is > 0 and <= 65535 && !ports.Contains(port))
            {
                ports.Add(port);
            }
        }

        return ports.Count > 0 ? ports : ScanOptions.DefaultPorts;
    }

    /// <summary>Come presentarsi agli agenti SNMP: la community, o l'utente v3 (con la community di riserva in "3+2c").</summary>
    public SnmpCredentials ToSnmpCredentials() => new()
    {
        Version = SnmpVersion is "3" or "3+2c" && !string.IsNullOrWhiteSpace(SnmpUser) ? 3 : 2,
        Community = string.IsNullOrWhiteSpace(SnmpCommunity) ? SnmpCredentials.DefaultCommunity : SnmpCommunity.Trim(),
        User = (SnmpUser ?? string.Empty).Trim(),
        Auth = SnmpCredentials.ParseAuth(SnmpAuthProtocol),
        AuthPassword = SnmpAuthPassword ?? string.Empty,
        Priv = SnmpCredentials.ParsePriv(SnmpPrivProtocol),
        PrivPassword = SnmpPrivPassword ?? string.Empty,
        Context = (SnmpContext ?? string.Empty).Trim(),
        Fallback = SnmpVersion == "3+2c"
    };

    public ScanOptions ToScanOptions() => new()
    {
        Concurrency = MaxThreads,
        Sockets = MaxSockets,
        PingCount = PingCount,
        PingTimeout = TimeSpan.FromMilliseconds(PingTimeoutMs),
        PortTimeout = TimeSpan.FromMilliseconds(PortTimeoutMs),
        Ports = PortList(),
        ScanDeadHosts = ScanDeadHosts,
        ProbePortsWhenSilent = CheckPortsWhenOffline,
        ResolveDns = ResolveDns,
        DnsServer = DnsServer,
        ProbeNetBios = ProbeNetBios,
        ProbeMdns = ProbeMdns,
        ProbeSsdp = ProbeSsdp,
        ProbeSnmp = ProbeSnmp,
        SnmpCommunity = SnmpCommunity,
        SnmpV3 = ToSnmpCredentials() is { IsV3: true } v3 ? v3 : null,
        ProbeBanners = ProbeBanners,
        ProbeShares = ProbeShares,
        ProbeWmi = ProbeWmi
    };
}
