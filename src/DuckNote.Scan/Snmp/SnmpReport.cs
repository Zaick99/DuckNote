namespace DuckNote.Scan.Snmp;

/// <summary>
/// Un'interfaccia dell'apparato (IF-MIB): nome, tipo, velocita', stato e i byte passati di qua e
/// di la'. I bit al secondo ci sono quando la lettura ha due campioni dei contatori: quello di
/// prima (fino a qualche minuto fa) o uno preso pochi secondi dopo.
/// </summary>
public sealed record SnmpInterface(
    int Index,
    string Name,
    string Description,
    string Alias,
    int Type,
    long SpeedMbps,
    string Mac,
    int Status,
    ulong? InOctets,
    ulong? OutOctets,
    bool Wide)
{
    /// <summary>ifOperStatus: 1 su, 2 giu', il resto (test, dormiente, assente...) non e' "su".</summary>
    public bool IsUp => Status == 1;

    /// <summary>I bit al secondo entrati nell'interfaccia (dall'altro capo verso l'apparato).</summary>
    public double? InBps { get; init; }

    /// <summary>I bit al secondo usciti dall'interfaccia (dall'apparato verso l'altro capo).</summary>
    public double? OutBps { get; init; }

    /// <summary>ifAdminStatus: 1 accesa, 2 spenta da chi gestisce l'apparato (disattivata), 3 in prova; 0 se non si sa.</summary>
    public int Admin { get; init; }

    /// <summary>La porta e' spenta da chi gestisce l'apparato (ifAdminStatus down): non e' un cavo staccato.</summary>
    public bool IsDisabled => Admin == 2;

    /// <summary>Da quanto la porta e' nello stato che ha (sysUpTime meno ifLastChange); null se non si sa.</summary>
    public TimeSpan? Since { get; init; }

    /// <summary>Gli errori in entrata contati dall'apparato da quando i contatori sono partiti (ifInErrors); null se non li dice.</summary>
    public ulong? InErrors { get; init; }

    /// <summary>Gli errori in uscita contati dall'apparato (ifOutErrors); null se non li dice.</summary>
    public ulong? OutErrors { get; init; }

    /// <summary>Gli errori in entrata nuovi fra le due letture dei contatori (la finestra del traffico); null se non si sa.</summary>
    public ulong? NewInErrors { get; init; }

    /// <summary>Gli errori in uscita nuovi fra le due letture dei contatori; null se non si sa.</summary>
    public ulong? NewOutErrors { get; init; }

    /// <summary>Il duplex negoziato (EtherLike-MIB, API): "full", "half"; vuoto se non si sa.</summary>
    public string Duplex { get; init; } = string.Empty;

    /// <summary>I pacchetti in entrata scartati dall'apparato (ifInDiscards: code piene, VLAN sbagliate); null se non li dice.</summary>
    public ulong? InDiscards { get; init; }

    /// <summary>I pacchetti in uscita scartati (ifOutDiscards: la porta non ce la fa, di solito congestione); null se non li dice.</summary>
    public ulong? OutDiscards { get; init; }

    /// <summary>Gli scarti in entrata nuovi nella finestra degli errori; null se non si sa.</summary>
    public ulong? NewInDiscards { get; init; }

    /// <summary>Gli scarti in uscita nuovi nella finestra degli errori; null se non si sa.</summary>
    public ulong? NewOutDiscards { get; init; }

    /// <summary>Quando la porta ha cambiato stato l'ultima volta, dall'avvio dell'agente (ifLastChange); null se non si sa.</summary>
    public TimeSpan? LastChange { get; init; }

    /// <summary>
    /// Dalla lettura di prima la porta e' caduta e tornata com'era (o il contrario): lo stato e'
    /// lo stesso, ma ifLastChange si e' spostato. Un cavo o un apparato che va e viene.
    /// </summary>
    public bool Flapped { get; init; }

    /// <summary>Quante volte la porta e' caduta da quando l'apparato e' partito (RouterOS "link-downs"); null se non lo dice.</summary>
    public long? LinkDowns { get; init; }

    /// <summary>Il PoE della porta: "on" (da' corrente), "searching" (aspetta un apparato), "off", "fault", "test"; vuoto se non si sa.</summary>
    public string Poe { get; init; } = string.Empty;

    /// <summary>I watt che la porta da' in PoE, se l'apparato lo dice.</summary>
    public double? PoeWatts { get; init; }

    /// <summary>Lo stato Spanning Tree: "forwarding", "blocking", "listening", "learning", "disabled", "broken"; vuoto se non si sa.</summary>
    public string Stp { get; init; } = string.Empty;

    /// <summary>
    /// La velocita' piu' alta che la porta regge, in Mbit/s; 0 se non si sa. Dal nome
    /// (GigabitEthernet, Te, Fa, ge-...), da quello che sa negoziare (MAU-MIB) o dall'API
    /// (UniFi). Una porta da 1 Gbit/s collegata a 100 e' quasi sempre un cavo con una coppia rotta.
    /// </summary>
    public long MaxSpeedMbps { get; init; }

    /// <summary>La velocita' piu' alta che offre l'apparato dall'altra parte del cavo quando negozia (MAU-MIB), in Mbit/s; 0 se non si sa.</summary>
    public long PeerMaxSpeedMbps { get; init; }

    /// <summary>
    /// La velocita' a cui chi gestisce l'apparato ha fermato la porta (velocita' fissa, o annunciata
    /// solo fin li'), in Mbit/s; 0 se non si sa o se la porta negozia tutto quello che sa fare.
    /// </summary>
    public long LimitMbps { get; init; }
}

/// <summary>
/// Un apparato visto da una porta, come lo racconta LLDP o CDP: il nome con cui si presenta, il
/// suo chassis (spesso un MAC), l'indirizzo di gestione e la porta da cui parla.
/// </summary>
public sealed record SnmpNeighbor(
    int IfIndex,
    string LocalPort,
    string Protocol,
    string Name,
    string Mac,
    string Address,
    string Port,
    string Description)
{
    /// <summary>Cosa dice di essere (LLDP, CDP): "bridge", "router", "ap", "phone", "station"...</summary>
    public IReadOnlyList<string> Capabilities { get; init; } = [];

    /// <summary>Marca, modello, seriale e firmware, se li manda (LLDP-MED: i telefoni, gli access point).</summary>
    public string Vendor { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public string Serial { get; init; } = string.Empty;

    public string Firmware { get; init; } = string.Empty;
}

/// <summary>
/// Una presa del pannello frontale: l'interfaccia, il tipo (rame "rj45" o gabbia "sfp"), il
/// posto fra quelle del suo tipo (da 1) e, se si sa, il nome stampato sull'apparato ("WAN",
/// "SFP+ LAN") e il ruolo ("wan", "lan").
/// </summary>
public sealed record SnmpPort(int IfIndex, string Kind, int Number, string Label, string Role = "")
{
    /// <summary>PoE della presa, quando l'apparato lo dice (API UniFi): "af", "at", "bt"; vuoto se non c'e'.</summary>
    public string Poe { get; init; } = string.Empty;

    /// <summary>La presa sta dando corrente adesso.</summary>
    public bool Powered { get; init; }
}

/// <summary>Una VLAN dell'apparato: il numero e il nome.</summary>
public sealed record SnmpVlan(int Id, string Name);

/// <summary>Le VLAN di una porta: quella senza etichetta (PVID, accesso) e quelle con l'etichetta (trunk).</summary>
public sealed record SnmpPortVlan(int IfIndex, int Untagged, IReadOnlyList<int> Tagged);

/// <summary>
/// Un UPS: marca, modello, firmware, VA, batteria (carica in % e minuti di autonomia, -1 se non
/// si sa), se sta andando a batteria e il carico in %. Il resto quando l'UPS lo dice: lo stato
/// della batteria, da dove arriva la corrente in uscita, temperatura, tensioni, potenza, da
/// quanto va a batteria, l'ultima prova e gli allarmi accesi.
/// </summary>
public sealed record SnmpUps(string Vendor, string Model, string Firmware, int VoltAmps, int Charge, int Minutes, bool OnBattery, int Load)
{
    /// <summary>La batteria: "ok", "low" (scarica), "depleted" (esaurita), "fault" (guasta), "absent" (manca); vuoto se non si sa.</summary>
    public string Battery { get; init; } = string.Empty;

    /// <summary>La batteria e' da sostituire: lo dice l'UPS (APC) o il suo allarme (UPS-MIB).</summary>
    public bool Replace { get; init; }

    /// <summary>Da dove arriva la corrente in uscita: "line", "battery", "bypass", "boost", "trim", "eco", "test", "off"; vuoto se non si sa.</summary>
    public string Source { get; init; } = string.Empty;

    /// <summary>La temperatura della batteria in gradi; -1 se non la dice.</summary>
    public int Celsius { get; init; } = -1;

    /// <summary>La tensione in ingresso, in volt; -1 se non la dice.</summary>
    public int InputVolts { get; init; } = -1;

    /// <summary>La tensione in uscita, in volt; -1 se non la dice.</summary>
    public int OutputVolts { get; init; } = -1;

    /// <summary>La potenza in uscita, in watt; -1 se non la dice.</summary>
    public int Watts { get; init; } = -1;

    /// <summary>Da quanti secondi va a batteria (0 se va a rete); -1 se non lo dice.</summary>
    public int SecondsOnBattery { get; init; } = -1;

    /// <summary>L'ultima prova della batteria: "pass", "warning", "failed", "running"; vuoto se non si sa o non ne ha fatte.</summary>
    public string Test { get; init; } = string.Empty;

    /// <summary>Gli allarmi accesi (UPS-MIB), detti in italiano ("Sovraccarico", "Ventola guasta").</summary>
    public IReadOnlyList<string> Alarms { get; init; } = [];
}

/// <summary>
/// Un disco di un NAS (o di un server): l'alloggiamento (da 1), il modello, lo stato com'e' da
/// leggere ("ok", "warning", "failed", "empty"), il tipo ("hdd", "ssd", "nvme"), la capacita' in
/// byte (0 se l'apparato non la dice) e la temperatura in gradi (0 se non la dice).
/// </summary>
public sealed record SnmpDisk(int Slot, string Name, string Model, string State, string Kind, long Bytes, int Celsius)
{
    /// <summary>Lo stato come lo scrive l'apparato ("Normal", "GOOD", "Crashed"), per la scheda.</summary>
    public string Detail { get; init; } = string.Empty;

    /// <summary>La salute che il NAS stima dai dati SMART: "ok", "warning", "critical", "failing"; vuoto se non la dice.</summary>
    public string Health { get; init; } = string.Empty;

    /// <summary>I settori danneggiati (riallocati) che il disco ha contato; null se non lo dice.</summary>
    public long? BadSectors { get; init; }

    /// <summary>I settori danneggiati nuovi dalla lettura di prima: un disco che peggiora.</summary>
    public long? NewBadSectors { get; init; }

    /// <summary>Le volte che il NAS ha dovuto riprovare a parlare col disco (cavo, connettore, alimentazione); null se non lo dice.</summary>
    public long? Retries { get; init; }

    /// <summary>I nuovi tentativi dalla lettura di prima.</summary>
    public long? NewRetries { get; init; }

    /// <summary>La vita residua stimata di un SSD in %; null se non la dice.</summary>
    public int? Life { get; init; }

    /// <summary>A cosa serve il disco: "data", "spare" (di riserva), "cache"; vuoto se non si sa.</summary>
    public string Role { get; init; } = string.Empty;
}

/// <summary>Un volume (o un gruppo RAID, uno storage pool): il nome, il livello se si sa ("RAID 5", "SHR"), lo stato, quanto e' grande e quanto e' libero.</summary>
public sealed record SnmpVolume(string Name, string Level, string State, long Bytes, long FreeBytes)
{
    public string Detail { get; init; } = string.Empty;
}

/// <summary>
/// Un sensore dell'apparato. Kind: "temperature", "fan", "power" (un alimentatore), "voltage",
/// "current", "watts" (una potenza misurata), "system". Value nell'unita' di Unit ("°C", "rpm",
/// "V", "A", "W"); null se il sensore dice solo lo stato. State: "ok", "warning", "critical",
/// "failed", "absent"; vuoto se l'apparato non lo dice. High: la soglia che l'apparato dice per
/// quel sensore, se la dice.
/// </summary>
public sealed record SnmpSensor(string Kind, string Name, double? Value, string Unit, string State)
{
    public double? High { get; init; }
}

/// <summary>Il PoE dell'apparato: quanti watt puo' dare in tutto, quanti ne sta dando, lo stato ("on", "off", "faulty").</summary>
public sealed record SnmpPoe(double BudgetWatts, double UsedWatts, string State);

/// <summary>
/// La salute dell'apparato: processore e memoria in % (null se non li dice), i sensori
/// (temperature, ventole, alimentatori), il PoE e lo Spanning Tree: quante volte e' cambiata la
/// topologia, quante dalla lettura di prima, da quanto e' ferma.
/// </summary>
public sealed record SnmpHealth
{
    public int? Cpu { get; init; }

    public int? Memory { get; init; }

    /// <summary>La memoria in tutto, in byte; 0 se non si sa.</summary>
    public long MemoryBytes { get; init; }

    public IReadOnlyList<SnmpSensor> Sensors { get; init; } = [];

    public SnmpPoe? Poe { get; init; }

    public long? TopologyChanges { get; init; }

    public long? NewTopologyChanges { get; init; }

    public TimeSpan? SinceTopologyChange { get; init; }

    public bool IsEmpty => Cpu is null && Memory is null && Sensors.Count == 0 && Poe is null && TopologyChanges is null;
}

/// <summary>
/// Un controllo della linea che il gateway fa da se' (UniFi: un ping o una domanda DNS verso un
/// indirizzo di Internet): verso cosa, di che tipo, la disponibilita' in % e la latenza media in
/// millisecondi (null se non le dice).
/// </summary>
public sealed record SnmpWanCheck(string Target, string Type, double? Availability, int? LatencyMs);

/// <summary>
/// Una linea Internet del gateway (UniFi: WAN, WAN2): la porta (0 se non si sa), se e' su, se porta
/// Internet adesso, la disponibilita' in % sul periodo, da quanto e' giu', la latenza media, le
/// cadute, i controlli in allarme e tutti i controlli, lo stato che ne da' la console ("ok",
/// "warning", "error"), il fornitore e gli avvisi recenti della console (perdita di pacchetti,
/// latenza alta, linea caduta).
/// </summary>
public sealed record SnmpWan(string Name, int Port)
{
    public bool? Up { get; init; }

    /// <summary>La linea che porta Internet adesso (le altre sono di riserva).</summary>
    public bool Active { get; init; }

    public double? Availability { get; init; }

    /// <summary>Su quanti secondi e' calcolata la disponibilita' (UniFi: di solito un giorno).</summary>
    public long PeriodSeconds { get; init; }

    /// <summary>Da quanti secondi la linea e' giu' (quando la console lo dice).</summary>
    public long? DownSeconds { get; init; }

    public int? LatencyMs { get; init; }

    /// <summary>Le volte che Internet e' caduto nel periodo della console.</summary>
    public long? Drops { get; init; }

    public IReadOnlyList<SnmpWanCheck> Alerting { get; init; } = [];

    public IReadOnlyList<SnmpWanCheck> Checks { get; init; } = [];

    public string Status { get; init; } = string.Empty;

    public string Isp { get; init; } = string.Empty;

    /// <summary>Gli avvisi recenti della console: perdita di pacchetti, latenza alta, linea caduta.</summary>
    public int PacketLoss { get; init; }

    public int HighLatency { get; init; }

    public int Outages { get; init; }
}

/// <summary>Un MAC imparato dallo switch su una porta (tabella di inoltro, BRIDGE-MIB o Q-BRIDGE-MIB).</summary>
public sealed record SnmpMacEntry(string Mac, int IfIndex, int Vlan);

/// <summary>Una riga della tabella ARP dell'apparato: quale MAC ha un indirizzo.</summary>
public sealed record SnmpArpEntry(string Ip, string Mac, int IfIndex);

/// <summary>
/// Quello che una lettura SNMP ha trovato su un apparato. Error dice perche' non c'e' niente
/// (<see cref="SnmpReport.NoAnswer"/>, <see cref="SnmpReport.NotLocal"/>, <see cref="SnmpReport.TooSlow"/>).
/// </summary>
public sealed record SnmpReport(string Address)
{
    /// <summary>L'agente non risponde: SNMP spento, community sbagliata o un filtro in mezzo.</summary>
    public const string NoAnswer = "noanswer";

    /// <summary>L'indirizzo non e' della rete locale: la community non esce verso Internet.</summary>
    public const string NotLocal = "notlocal";

    /// <summary>La lettura ci ha messo troppo ed e' stata interrotta.</summary>
    public const string TooSlow = "tooslow";

    /// <summary>SNMPv3: l'agente non conosce l'utente.</summary>
    public const string V3User = "v3user";

    /// <summary>SNMPv3 chiesto (sulla scheda) senza un utente da presentare: non parte niente.</summary>
    public const string V3None = "v3none";

    /// <summary>SNMPv3: la firma non torna (password o protocollo di autenticazione).</summary>
    public const string V3Auth = "v3auth";

    /// <summary>SNMPv3: la cifratura non torna (password o protocollo di cifratura).</summary>
    public const string V3Priv = "v3priv";

    /// <summary>SNMPv3: l'utente non accetta questo livello di sicurezza (con o senza firma, con o senza cifratura).</summary>
    public const string V3Level = "v3level";

    /// <summary>SNMPv3: il contesto non c'e' sull'agente.</summary>
    public const string V3Context = "v3context";

    /// <summary>SNMPv3: l'orologio dell'agente non si riesce ad allineare.</summary>
    public const string V3Time = "v3time";

    /// <summary>SNMPv3: l'utente c'e' ma non puo' leggere (la vista VACM non glielo permette).</summary>
    public const string V3Access = "v3access";

    /// <summary>API: la chiave (o utente e password) non e' accettata.</summary>
    public const string ApiKey = "apikey";

    /// <summary>API: a quell'indirizzo non c'e' l'API (non e' una console UniFi OS, REST spento sul MikroTik, niente HTTPS).</summary>
    public const string ApiMissing = "apimissing";

    /// <summary>API: il certificato della console non e' quello visto la prima volta.</summary>
    public const string ApiCertificate = "apicert";

    /// <summary>API: la console risponde ma fra i suoi apparati non c'e' quello chiesto.</summary>
    public const string ApiDevice = "apidevice";

    /// <summary>API: il sito scritto nell'accesso non c'e' sulla console.</summary>
    public const string ApiSite = "apisite";

    /// <summary>API UniFi: l'UNAS risponde ma non accetta la chiave (e' di un'altra console).</summary>
    public const string ApiDriveKey = "apidrivekey";

    /// <summary>Consiglio: i dischi di questo UNAS si leggono con una chiave creata sull'UNAS.</summary>
    public const string HintDriveKey = "drivekey";

    /// <summary>Consiglio: l'apparato non risponde in SNMP, l'ha letto la console UniFi che lo conosce.</summary>
    public const string HintConsole = "console";

    public string? Error { get; init; }

    public bool Ok => Error is null;

    public DateTimeOffset TakenAt { get; init; }

    /// <summary>Quando sono stati letti i contatori, sull'orologio monotono (TimeProvider.GetTimestamp).</summary>
    public long CountersStamp { get; init; }

    /// <summary>Su quanti secondi sono calcolati i bit al secondo (0: nessun calcolo).</summary>
    public double RateSeconds { get; init; }

    /// <summary>Su quanti secondi sono contati gli errori nuovi delle porte (0: nessun conto).</summary>
    public double ErrorSeconds { get; init; }

    /// <summary>La versione che l'agente parla: <see cref="SnmpPdu.Version3"/>, <see cref="SnmpPdu.Version2c"/> o <see cref="SnmpPdu.Version1"/>.</summary>
    public int Version { get; init; } = SnmpPdu.Version2c;

    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Location { get; init; } = string.Empty;

    public string ObjectId { get; init; } = string.Empty;

    public TimeSpan? Uptime { get; init; }

    /// <summary>Marca, modello, seriale e firmware: dall'inventario (ENTITY-MIB), dai MIB delle marche, dal catalogo.</summary>
    public string Vendor { get; init; } = string.Empty;

    public string Model { get; init; } = string.Empty;

    public string Serial { get; init; } = string.Empty;

    public string Firmware { get; init; } = string.Empty;

    /// <summary>Che apparato e', coi tipi della mappa ("switch", "router", "firewall", "ap", "nas", "printer", "ups"...); vuoto se non si capisce.</summary>
    public string Kind { get; init; } = string.Empty;

    /// <summary>Cosa dice di saper fare (LLDP): "bridge", "router", "ap", "phone"...</summary>
    public IReadOnlyList<string> Capabilities { get; init; } = [];

    /// <summary>Le prese del pannello frontale: solo quelle vere (niente VLAN, bridge, tunnel, aggregati).</summary>
    public IReadOnlyList<SnmpPort> Ports { get; init; } = [];

    /// <summary>Da dove vengono le prese: "catalog" (il modello e' noto), "entity" (l'inventario), "interfaces".</summary>
    public string PortsFrom { get; init; } = string.Empty;

    public IReadOnlyList<SnmpVlan> Vlans { get; init; } = [];

    public IReadOnlyList<SnmpPortVlan> PortVlans { get; init; } = [];

    public SnmpUps? Ups { get; init; }

    public IReadOnlyList<SnmpInterface> Interfaces { get; init; } = [];

    public IReadOnlyList<SnmpNeighbor> Neighbors { get; init; } = [];

    public IReadOnlyList<SnmpMacEntry> Macs { get; init; } = [];

    public IReadOnlyList<SnmpArpEntry> Arp { get; init; } = [];

    /// <summary>La salute dell'apparato (processore, memoria, sensori, PoE, Spanning Tree); null se non dice niente.</summary>
    public SnmpHealth? Health { get; init; }

    /// <summary>L'apparato si e' riavviato dalla lettura di prima (il tempo acceso e' tornato indietro).</summary>
    public bool Rebooted { get; init; }

    /// <summary>I dischi (i NAS: Synology, QNAP; gli altri da HOST-RESOURCES), in ordine di alloggiamento.</summary>
    public IReadOnlyList<SnmpDisk> Disks { get; init; } = [];

    /// <summary>I volumi o i gruppi RAID del NAS.</summary>
    public IReadOnlyList<SnmpVolume> Volumes { get; init; } = [];

    /// <summary>Quanti alloggiamenti ha il NAS (dal modello o dalle righe della tabella dei dischi); 0 se non si sa.</summary>
    public int Bays { get; init; }

    /// <summary>Le linee Internet del gateway (API UniFi), com'e' la connessione su ognuna; vuoto per gli altri apparati.</summary>
    public IReadOnlyList<SnmpWan> Wans { get; init; } = [];

    /// <summary>Un consiglio su una lettura riuscita (<see cref="HintDriveKey"/>): cosa si leggerebbe in piu' e come.</summary>
    public string Hint { get; init; } = string.Empty;

    /// <summary>I nomi dei client che l'apparato conosce, per MAC (l'API UniFi li sa tutti): danno un nome agli host trovati sulle porte.</summary>
    public IReadOnlyDictionary<string, string> Names { get; init; } = new Dictionary<string, string>();

    /// <summary>Da dove viene la lettura: "snmp", o l'API di una marca ("unifi", "mikrotik").</summary>
    public string Source { get; init; } = "snmp";

    /// <summary>Il nome dell'accesso usato (le Impostazioni), per la scheda; vuoto: quello predefinito.</summary>
    public string Access { get; init; } = string.Empty;

    /// <summary>Quante richieste sono servite (per le prove e per capire quanto pesa una lettura).</summary>
    public int Requests { get; init; }
}
