using System.Globalization;
using System.Net;
using DuckNote.App.Ui;
using DuckNote.Notes.Scanning;
using DuckNote.Scan;

namespace DuckNote.App.Scanning;

/// <summary>
/// Una riga della tabella degli host. Nasce da un indirizzo scritto nella nota (in attesa di
/// essere controllato) o da una scansione, e si aggiorna a ogni nuovo esito.
/// </summary>
public sealed partial class HostRow : Observable
{
    /// <summary>Mai controllato: sotto questo rango c'e' un esito vero.</summary>
    public const int NeverChecked = 4;

    public string IP { get; private set; } = string.Empty;

    /// <summary>L'indirizzo come e' scritto nella nota (un nome, magari): vuoto per le righe da intervallo.</summary>
    public string NoteKey { get; private set; } = string.Empty;

    public long SortKey { get; private set; } = long.MaxValue;
    public string Status { get; private set; } = L.T("mai controllato");
    public int Rank { get; private set; } = NeverChecked;
    public string Hostname { get; private set; } = string.Empty;
    public string NetBiosName { get; private set; } = string.Empty;
    public string MdnsName { get; private set; } = string.Empty;
    public string Workgroup { get; private set; } = string.Empty;
    public string Domain { get; private set; } = string.Empty;
    public string Mac { get; private set; } = string.Empty;
    public string Vendor { get; private set; } = string.Empty;
    public string RoundTrip { get; private set; } = string.Empty;
    public double AverageMs { get; private set; } = double.MaxValue;
    public string Loss { get; private set; } = string.Empty;
    public string Ttl { get; private set; } = string.Empty;
    public string Os { get; private set; } = string.Empty;
    /// <summary>Il tipo di apparato, con la parola con cui e' scritto nelle scansioni (DeviceIdentity).</summary>
    public string DeviceType { get; private set; } = string.Empty;

    /// <summary>Il tipo di apparato come si legge, nella lingua scelta.</summary>
    public string Kind => L.T(DeviceType);
    /// <summary>Il modello, quando l'apparato lo dice (mDNS, WMI, la stampante).</summary>
    public string Model { get; private set; } = string.Empty;
    /// <summary>Da che cosa si e' riconosciuto sistema e tipo ("TTL 64 · porta 62078 · MAC Apple").</summary>
    public string Evidence { get; private set; } = string.Empty;
    /// <summary>I servizi annunciati con mDNS.</summary>
    public string MdnsServices { get; private set; } = string.Empty;
    public string OpenPorts { get; private set; } = string.Empty;
    public int PortCount { get; private set; }
    public string Services { get; private set; } = string.Empty;
    public string HttpTitle { get; private set; } = string.Empty;
    public string HttpServer { get; private set; } = string.Empty;
    public string TlsSubject { get; private set; } = string.Empty;
    public string TlsIssuer { get; private set; } = string.Empty;
    public string TlsExpiry { get; private set; } = string.Empty;
    public string SshBanner { get; private set; } = string.Empty;
    public string FtpBanner { get; private set; } = string.Empty;
    public string SmtpBanner { get; private set; } = string.Empty;
    public string RdpInfo { get; private set; } = string.Empty;
    public string SnmpName { get; private set; } = string.Empty;
    public string SnmpDescr { get; private set; } = string.Empty;
    public string SnmpLocation { get; private set; } = string.Empty;
    public string SnmpContact { get; private set; } = string.Empty;
    public string SnmpUptime { get; private set; } = string.Empty;
    public string UpnpDevice { get; private set; } = string.Empty;
    public string UpnpServer { get; private set; } = string.Empty;
    public string Shares { get; private set; } = string.Empty;
    public string LoggedUser { get; private set; } = string.Empty;
    public string WmiOs { get; private set; } = string.Empty;
    public string WmiModel { get; private set; } = string.Empty;
    public string WmiSerial { get; private set; } = string.Empty;
    public string WmiUptime { get; private set; } = string.Empty;
    public string WmiCpu { get; private set; } = string.Empty;
    public string WmiRam { get; private set; } = string.Empty;
    public string WmiDisks { get; private set; } = string.Empty;
    public string Findings { get; private set; } = string.Empty;
    public string LastSeen { get; private set; } = string.Empty;

    /// <summary>I cambi di stato, della scheda di rete e dell'indirizzo (vedi HostStory).</summary>
    public string History { get; private set; } = string.Empty;

    /// <summary>
    /// Lo stato e' quello dell'ultima volta che DuckNote era aperto, non di adesso: finche' non lo
    /// si ricontrolla la tabella lo mostra spento di colore, con l'ora in cui si e' visto.
    /// </summary>
    public bool IsStale { get; private set; }

    /// <summary>Quanto si vede il pallino: a meta' finche' lo stato e' quello di ieri.</summary>
    public double Presence => IsStale ? 0.4 : 1;
    public int ScanMs { get; private set; }

    /// <summary>Come la tabella lo chiama: com'e' scritto nella nota, se viene da li', altrimenti l'indirizzo.</summary>
    public string Shown => NoteKey.Length > 0 ? NoteKey : IP;

    private bool _written = true;

    /// <summary>
    /// Scritto nella nota (nei fogli o sulla mappa). Falso per gli indirizzi che stanno in
    /// tabella solo perche' un gruppo col monitoraggio acceso li tiene d'occhio.
    /// </summary>
    public bool Written
    {
        get => _written;
        set
        {
            if (_written != value)
            {
                _written = value;
                RaiseAll();
            }
        }
    }

    public bool FromNote => NoteKey.Length > 0 && _written;

    private bool _onMap;

    /// <summary>Un apparato di una mappa della nota ha uno dei nomi dell'host: sta nel gruppo «Mappa».</summary>
    public bool OnMap
    {
        get => _onMap;
        set
        {
            if (_onMap != value)
            {
                _onMap = value;
                RaiseAll();
            }
        }
    }

    private bool _inSheets;

    /// <summary>
    /// Uno dei nomi dell'host e' scritto in un foglio della nota (non solo su una mappa): sta nel
    /// gruppo «Nota» e ha la matita in tabella.
    /// </summary>
    public bool InSheets
    {
        get => _inSheets;
        set
        {
            if (_inSheets != value)
            {
                _inSheets = value;
                RaiseAll();
            }
        }
    }

    /// <summary>La risposta in tabella: solo la media ("0.5 ms"); minimo e massimo stanno nella scheda.</summary>
    public string RoundTripShort => RoundTrip.Split('(')[0].Trim();

    /// <summary>
    /// La colonna Risposta: i millisecondi; per chi e' spento da quanto lo e'; per uno stato di una
    /// volta prima, quando si e' visto.
    /// </summary>
    public string Answer
    {
        get
        {
            DateTime now = DateTime.Now;

            if (IsStale)
            {
                return LastSeenAt is { } seen ? L.F($"visto {HostStory.Day(seen, now)}") : string.Empty;
            }

            return IsDown && HostStory.Since(History, up: false) is { } since ? L.F($"spento da {HostStory.Span(now - since)}") : RoundTripShort;
        }
    }

    private DateTime? LastSeenAt =>
        DateTime.TryParseExact(LastSeen, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime when) ? when : null;

    /// <summary>L'ultima volta attivo, come si legge.</summary>
    public string LastSeenText => LastSeenAt is { } when ? HostStory.Moment(when, DateTime.Now) : LastSeen;

    /// <summary>La colonna Indirizzo: sempre l'IP; finche' non si conosce, com'e' scritto nella nota.</summary>
    public string Address => IP.Length > 0 ? IP : NoteKey;

    /// <summary>
    /// La colonna Nome: quello trovato (DNS, NetBIOS, mDNS); se manca e nella nota l'host e'
    /// scritto per nome, quel nome.
    /// </summary>
    public string Label => Name.Length > 0 ? Name
        : NoteKey.Length > 0 && !System.Net.IPAddress.TryParse(NoteKey, out _) ? NoteKey : string.Empty;


    public bool IsUp => Rank <= 1;

    /// <summary>Spento: ha risposto "non raggiungibile". Un controllo andato in errore non dice spento.</summary>
    public bool IsDown => Rank == 2;

    /// <summary>Da verificare: mai controllato, o il controllo e' andato in errore (pallino arancione).</summary>
    public bool NeedsCheck => Rank >= 3;

    public bool IsChecked => Rank < NeverChecked;

    /// <summary>Il nome da mostrare: quello DNS, poi NetBIOS, poi mDNS.</summary>
    public string Name => First(Hostname, NetBiosName, MdnsName) ?? string.Empty;

    /// <summary>
    /// Il token del colore dello stato (pallino, chip): verde risponde (anche col ping filtrato),
    /// rosso spento, arancio da verificare (mai provato, o la prova e' andata in errore).
    /// </summary>
    public string Tone => Rank switch
    {
        0 or 1 => "Green",
        2 => "Red",
        _ => "Orange"
    };

    /// <summary>
    /// La forma dello stato, oltre al colore: pallino pieno attivo, croce spento, triangolo da
    /// verificare. Si riconosce anche senza distinguere i colori.
    /// </summary>
    public string Mark => Rank switch
    {
        0 or 1 => "dot",
        2 => "close",
        _ => "warning"
    };

    /// <summary>Lo stesso segno come glifo del font di Windows (Segoe Fluent/MDL2).</summary>
    public string MarkGlyph => Rank switch
    {
        0 or 1 => "\uE91F",
        2 => "\uE711",
        _ => "\uE7BA"
    };

    public string Chip => Rank switch
    {
        0 or 1 => "ChipGreen",
        2 => "ChipRed",
        _ => "ChipOrange"
    };

    /// <summary>Il pallino in parole, per il tooltip.</summary>
    public string ToneText => (Rank switch
    {
        0 or 1 => "Online",
        2 => "Offline",
        _ => L.T("Da verificare")
    }) + (IsStale ? " · " + L.T("all'ultimo controllo, prima di questa apertura") : string.Empty);

    /// <summary>Lo stato per la scheda: di un host non ancora ricontrollato dice che e' quello dell'altra volta.</summary>
    public string StatusShown => IsStale ? $"{Status} · {L.T("all'ultimo controllo")}" : Status;

    /// <summary>Lega una riga trovata per intervallo all'indirizzo scritto nella nota.</summary>
    public void Bind(string written)
    {
        NoteKey = written;
        RaiseAll();
    }

    /// <summary>Scioglie il legame: la riga resta come se l'avesse trovata un'analisi per intervallo.</summary>
    public void Unbind()
    {
        NoteKey = string.Empty;
        _written = true;
        RaiseAll();
    }

    /// <param name="bound">false: una riga per un controllo chiesto a mano (Ricontrolla, Analizza),
    /// non legata alla nota: se l'indirizzo e' scritto da qualche parte la lega SyncHosts.</param>
    public static HostRow Pending(string written, bool bound = true) => new()
    {
        IP = written,
        NoteKey = bound ? written : string.Empty,
        SortKey = Sortable(written)
    };

    /// <summary>
    /// Il legame con la nota (NoteKey) non lo tocca: lo ha chi e' nato da un indirizzo scritto, e
    /// una riga nata da un intervallo non ce l'ha mai, cosi' resta anche quando la nota cambia.
    /// </summary>
    public void Apply(HostScanResult result)
    {
        IsStale = false;
        // l'indirizzo conta solo per chi e' scritto per nome: gli altri sono il loro indirizzo
        bool named = NoteKey.Length > 0 && !System.Net.IPAddress.TryParse(NoteKey, out _);
        History = HostStory.Add(History, DateTime.Now, StateOf(result), result.Mac, named ? result.Address : string.Empty);
        IP = result.Address;
        SortKey = Sortable(result.Address);
        Status = result.StatusText;
        Rank = (int)result.Status;
        Hostname = result.Hostname;
        NetBiosName = result.NetBiosName;
        MdnsName = result.MdnsName;
        Workgroup = result.Workgroup;
        Domain = result.Domain;
        Mac = result.Mac;
        Vendor = result.Vendor;
        RoundTrip = result.RoundTrip;
        AverageMs = result.IsAlive ? result.AverageMs : double.MaxValue;
        Loss = result.Loss;
        Ttl = result.Ttl;
        Os = result.OperatingSystem;
        DeviceType = result.DeviceType;
        Model = result.Model;
        Evidence = result.Evidence;
        MdnsServices = result.MdnsServices;
        OpenPorts = string.Join(", ", result.OpenPorts);
        PortCount = result.OpenPorts.Count;
        Services = result.Services;
        HttpTitle = result.HttpTitle;
        HttpServer = result.HttpServer;
        TlsSubject = result.TlsSubject;
        TlsIssuer = result.TlsIssuer;
        TlsExpiry = result.TlsExpiry;
        SshBanner = result.SshBanner;
        FtpBanner = result.FtpBanner;
        SmtpBanner = result.SmtpBanner;
        RdpInfo = result.RdpInfo;
        SnmpName = result.SnmpName;
        SnmpDescr = result.SnmpDescription;
        SnmpLocation = result.SnmpLocation;
        SnmpContact = result.SnmpContact;
        SnmpUptime = result.SnmpUptime;
        UpnpDevice = result.UpnpDevice;
        UpnpServer = result.UpnpServer;
        Shares = result.Shares;
        LoggedUser = result.LoggedUser;
        WmiOs = result.WmiOs;
        WmiModel = result.WmiModel;
        WmiSerial = result.WmiSerial;
        WmiUptime = result.WmiUptime;
        WmiCpu = result.WmiCpu;
        WmiRam = result.WmiRam;
        WmiDisks = result.WmiDisks;
        Findings = result.Findings;
        ScanMs = result.ElapsedMs;

        if (result.IsAlive)
        {
            LastSeen = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }

        RaiseAll();
    }

    /// <summary>
    /// Un controllo leggero (solo ping): cambiano stato e tempi, tutto il resto raccolto prima
    /// resta com'era.
    /// </summary>
    public void Refresh(HostScanResult result)
    {
        IsStale = false;
        History = HostStory.Add(History, DateTime.Now, StateOf(result));
        Status = result.StatusText;
        Rank = (int)result.Status;
        Loss = result.Loss;

        if (result.IsAlive)
        {
            RoundTrip = result.RoundTrip;
            AverageMs = result.AverageMs;
            Ttl = result.Ttl.Length > 0 ? result.Ttl : Ttl;
            LastSeen = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
        }
        else
        {
            // spento: la latenza di quando rispondeva non vale piu' (nella colonna sembrerebbe acceso)
            AverageMs = double.MaxValue;
            RoundTrip = string.Empty;
        }

        RaiseAll();
    }

    /// <summary>Acceso, spento, o non si sa (il controllo non e' partito).</summary>
    private static bool? StateOf(HostScanResult result) =>
        result.IsAlive ? true : result.Status == HostStatus.Unreachable ? false : null;

    /// <summary>Tutti i nomi con cui la nota o la tabella possono chiamare questo host.</summary>
    public IEnumerable<string> Names() =>
        ((string[])[IP, NoteKey, Hostname]).Where(name => name.Length > 0);

    /// <summary>I campi per il filtro della tabella (vedi HostQuery).</summary>
    public IReadOnlyDictionary<string, string> Facts() => new Dictionary<string, string>
    {
        ["ip"] = IP,
        ["nome"] = string.Join(' ', NoteKey, Hostname, NetBiosName, MdnsName),
        ["mac"] = Mac,
        ["porte"] = OpenPorts,
        ["os"] = string.Join(' ', Os, WmiOs),
        ["tipo"] = string.Join(' ', DeviceType, L.Code == L.Italian ? string.Empty : Kind, Model),
        ["produttore"] = Vendor,
        ["gruppo"] = string.Join(' ', Workgroup, Domain),
        ["web"] = string.Join(' ', HttpTitle, HttpServer, TlsSubject),
        ["nota"] = Findings,
        ["stato"] = string.Join(' ', Status, ToneText, IsUp ? "up" : IsDown ? "down" : string.Empty)
    };

    // ----------------------------------------------------------- nella nota

    /// <summary>
    /// Questi host come tabella per la nota: l'indirizzo e quello che se ne sa. Una colonna vuota
    /// per tutti (il nome, quasi sempre, in una rete senza DNS) non si scrive.
    /// </summary>
    public static (IReadOnlyList<string> Header, IReadOnlyList<IReadOnlyList<string>> Rows) ForNote(IEnumerable<HostRow> hosts)
    {
        List<HostRow> chosen = [.. hosts];
        (string Title, Func<HostRow, string> Value)[] columns =
        [
            (L.T("Indirizzo"), row => row.IP.Length > 0 ? row.IP : row.NoteKey),
            (L.T("Nome"), row => row.Name),
            (L.T("Tipo"), row => row.Kind),
            (L.T("Stato"), row => row.Status),
            (L.T("Sistema"), row => row.Os),
            (L.T("Porte aperte"), row => row.OpenPorts)
        ];
        (string Title, Func<HostRow, string> Value)[] written = [.. columns.Where((column, place) => place == 0 || chosen.Any(row => column.Value(row).Length > 0))];
        return ([.. written.Select(column => column.Title)], [.. chosen.Select(row => (IReadOnlyList<string>)[.. written.Select(column => column.Value(row))])]);
    }

    // ----------------------------------------------------------- ultima scansione

    private static readonly string[] Stored =
    [
        nameof(IP), nameof(NoteKey), nameof(Status), nameof(Rank), nameof(Hostname), nameof(NetBiosName),
        nameof(MdnsName), nameof(Workgroup), nameof(Domain), nameof(Mac), nameof(Vendor), nameof(RoundTrip),
        nameof(Loss), nameof(Ttl), nameof(Os), nameof(DeviceType), nameof(Model), nameof(Evidence), nameof(MdnsServices),
        nameof(OpenPorts), nameof(Services),
        nameof(HttpTitle), nameof(HttpServer), nameof(TlsSubject), nameof(TlsIssuer), nameof(TlsExpiry),
        nameof(SshBanner), nameof(FtpBanner), nameof(SmtpBanner), nameof(RdpInfo), nameof(SnmpName),
        nameof(SnmpDescr), nameof(SnmpLocation), nameof(SnmpContact), nameof(SnmpUptime), nameof(UpnpDevice),
        nameof(UpnpServer), nameof(Shares), nameof(LoggedUser), nameof(WmiOs), nameof(WmiModel), nameof(WmiSerial),
        nameof(WmiUptime), nameof(WmiCpu), nameof(WmiRam), nameof(WmiDisks), nameof(Findings), nameof(LastSeen),
        nameof(History)
    ];

    public IReadOnlyDictionary<string, string> ToRecord()
    {
        Dictionary<string, string> record = [];

        foreach (string field in Stored)
        {
            object? value = typeof(HostRow).GetProperty(field)!.GetValue(this);
            record[field] = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        }

        return record;
    }

    public static HostRow FromRecord(IReadOnlyDictionary<string, string> record)
    {
        HostRow row = new();

        foreach (string field in Stored)
        {
            if (!record.TryGetValue(field, out string? value))
            {
                continue;
            }

            System.Reflection.PropertyInfo property = typeof(HostRow).GetProperty(field)!;
            property.SetValue(row, property.PropertyType == typeof(int)
                ? int.TryParse(value, CultureInfo.InvariantCulture, out int number) ? number : NeverChecked
                : value);
        }

        // lo stato si riscrive dal suo numero: la scansione puo' essere di quando la lingua era un'altra
        row.Status = row.Rank == NeverChecked ? L.T("mai controllato") : HostStatusText.Describe((HostStatus)row.Rank);
        row.Vendor = OuiVendorLookup.InTodaysLanguage(row.Vendor);
        row.IsStale = row.Rank != NeverChecked;
        row.SortKey = Sortable(row.IP);
        row.PortCount = row.OpenPorts.Split(',', StringSplitOptions.RemoveEmptyEntries).Length;
        row.AverageMs = double.TryParse(new string([.. row.RoundTrip.TakeWhile(c => char.IsDigit(c) || c == '.')]),
            CultureInfo.InvariantCulture, out double ms) ? ms : double.MaxValue;

        return row;
    }

    public static long Sortable(string address)
    {
        if (!IPAddress.TryParse(address, out IPAddress? parsed))
        {
            return long.MaxValue;
        }

        byte[] octets = parsed.GetAddressBytes();

        return octets.Length != 4
            ? long.MaxValue - 1
            : ((long)octets[0] << 24) | ((long)octets[1] << 16) | ((long)octets[2] << 8) | octets[3];
    }

    private static string? First(params string[] candidates) => candidates.FirstOrDefault(value => value.Length > 0);
}
