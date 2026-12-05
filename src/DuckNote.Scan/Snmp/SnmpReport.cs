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
public sealed record SnmpPort(int IfIndex, string Kind, int Number, string Label, string Role = "");

/// <summary>Una VLAN dell'apparato: il numero e il nome.</summary>
public sealed record SnmpVlan(int Id, string Name);

/// <summary>Le VLAN di una porta: quella senza etichetta (PVID, accesso) e quelle con l'etichetta (trunk).</summary>
public sealed record SnmpPortVlan(int IfIndex, int Untagged, IReadOnlyList<int> Tagged);

/// <summary>Un UPS: marca, modello, firmware, VA, batteria (carica e minuti) e se sta andando a batteria.</summary>
public sealed record SnmpUps(string Vendor, string Model, string Firmware, int VoltAmps, int Charge, int Minutes, bool OnBattery, int Load);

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

    public string? Error { get; init; }

    public bool Ok => Error is null;

    public DateTimeOffset TakenAt { get; init; }

    /// <summary>Quando sono stati letti i contatori, sull'orologio monotono (TimeProvider.GetTimestamp).</summary>
    public long CountersStamp { get; init; }

    /// <summary>Su quanti secondi sono calcolati i bit al secondo (0: nessun calcolo).</summary>
    public double RateSeconds { get; init; }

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

    /// <summary>Quante richieste sono servite (per le prove e per capire quanto pesa una lettura).</summary>
    public int Requests { get; init; }
}
