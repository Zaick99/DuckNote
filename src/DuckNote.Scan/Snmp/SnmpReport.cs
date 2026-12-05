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
    string Description);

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

    public string? Error { get; init; }

    public bool Ok => Error is null;

    public DateTimeOffset TakenAt { get; init; }

    /// <summary>Quando sono stati letti i contatori, sull'orologio monotono (TimeProvider.GetTimestamp).</summary>
    public long CountersStamp { get; init; }

    /// <summary>Su quanti secondi sono calcolati i bit al secondo (0: nessun calcolo).</summary>
    public double RateSeconds { get; init; }

    /// <summary>La versione che l'agente parla: <see cref="SnmpPdu.Version2c"/> o <see cref="SnmpPdu.Version1"/>.</summary>
    public int Version { get; init; } = SnmpPdu.Version2c;

    public string Name { get; init; } = string.Empty;

    public string Description { get; init; } = string.Empty;

    public string Location { get; init; } = string.Empty;

    public string ObjectId { get; init; } = string.Empty;

    public TimeSpan? Uptime { get; init; }

    public IReadOnlyList<SnmpInterface> Interfaces { get; init; } = [];

    public IReadOnlyList<SnmpNeighbor> Neighbors { get; init; } = [];

    public IReadOnlyList<SnmpMacEntry> Macs { get; init; } = [];

    public IReadOnlyList<SnmpArpEntry> Arp { get; init; } = [];

    /// <summary>Quante richieste sono servite (per le prove e per capire quanto pesa una lettura).</summary>
    public int Requests { get; init; }
}
