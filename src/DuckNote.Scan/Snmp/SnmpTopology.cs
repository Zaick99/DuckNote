using System.Globalization;
using System.Text.RegularExpressions;

namespace DuckNote.Scan.Snmp;

/// <summary>Come si fa una lettura: l'attesa fra i due campioni dei contatori, l'orologio, i limiti delle tabelle, gli aiuti per riconoscere l'apparato.</summary>
public sealed record SnmpReadOptions
{
    /// <summary>Fra i due campioni dei contatori, quando la lettura di prima non puo' fare da primo.</summary>
    public TimeSpan Gap { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Fino a quanto vecchia la lettura di prima fa da primo campione (e da inizio della finestra
    /// degli errori nuovi): la mappa rilegge ogni 10 minuti, con un po' di margine.
    /// </summary>
    public TimeSpan Reuse { get; init; } = TimeSpan.FromMinutes(12);

    /// <summary>I contatori a 32 bit fanno il giro in fretta (34 s a 1 Gbit/s): oltre questo la lettura di prima non vale.</summary>
    public TimeSpan NarrowReuse { get; init; } = TimeSpan.FromSeconds(30);

    public TimeProvider Time { get; init; } = TimeProvider.System;

    /// <summary>L'attesa fra i due campioni; le prove la sostituiscono per non aspettare davvero.</summary>
    public Func<TimeSpan, CancellationToken, Task>? Delay { get; init; }

    /// <summary>Senza il traffico: niente secondo campione dei contatori (l'esplorazione di tanti apparati).</summary>
    public bool SkipTraffic { get; init; }

    /// <summary>Le marche dai MAC (OUI): una console UniFi si presenta come Linux, ma il MAC e' di Ubiquiti.</summary>
    public IVendorLookup? Vendors { get; init; }

    /// <summary>La scoperta Ubiquiti (UDP 10001) per l'indirizzo: il modello quando SNMP non lo dice. Null: niente scoperta.</summary>
    public Func<string, CancellationToken, Task<UbiquitiInfo?>>? Ubiquiti { get; init; }

    /// <summary>Il modello scritto sulla scheda della mappa ("UDM SE"): aiuta a trovare quello del catalogo.</summary>
    public string ModelHint { get; init; } = string.Empty;

    public int MostInterfaces { get; init; } = 1024;

    public int MostNeighbors { get; init; } = 512;

    public int MostMacs { get; init; } = 8192;

    public int MostArp { get; init; } = 4096;

    /// <summary>I pezzi dell'inventario da guardare (uno chassis grande ha migliaia di sensori).</summary>
    public int MostEntities { get; init; } = 2048;

    public int MostVlans { get; init; } = 512;

    /// <summary>Le VLAN di cui leggere la tabella dei MAC propria (Cisco): ognuna costa qualche richiesta.</summary>
    public int MostVlanContexts { get; init; } = 32;
}

/// <summary>
/// La lettura di un apparato via SNMP per la mappa: chi e' (gruppo system), le interfacce con i
/// contatori (IF-MIB), i vicini che vede (LLDP e CDP), i MAC imparati su ogni porta (BRIDGE-MIB,
/// Q-BRIDGE-MIB) e la tabella ARP. Il traffico viene da due campioni dei contatori: la lettura di
/// prima, se e' recente, o un secondo giro pochi secondi dopo il primo.
/// </summary>
public static partial class SnmpTopology
{
    private static readonly uint[] SysDescr = SnmpPdu.Oid("1.3.6.1.2.1.1.1.0");
    private static readonly uint[] SysObjectId = SnmpPdu.Oid("1.3.6.1.2.1.1.2.0");
    private static readonly uint[] SysUpTime = SnmpPdu.Oid("1.3.6.1.2.1.1.3.0");
    private static readonly uint[] SysName = SnmpPdu.Oid("1.3.6.1.2.1.1.5.0");
    private static readonly uint[] SysLocation = SnmpPdu.Oid("1.3.6.1.2.1.1.6.0");

    // IF-MIB: ifTable e ifXTable
    private static readonly uint[] IfDescr = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.2");
    private static readonly uint[] IfType = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.3");
    private static readonly uint[] IfSpeed = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.5");
    private static readonly uint[] IfPhysAddress = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.6");
    private static readonly uint[] IfAdminStatus = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.7");
    private static readonly uint[] IfOperStatus = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.8");
    private static readonly uint[] IfLastChange = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.9");
    private static readonly uint[] IfInOctets = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.10");
    private static readonly uint[] IfInDiscards = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.13");
    private static readonly uint[] IfInErrors = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.14");
    private static readonly uint[] IfOutOctets = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.16");
    private static readonly uint[] IfOutDiscards = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.19");
    private static readonly uint[] IfOutErrors = SnmpPdu.Oid("1.3.6.1.2.1.2.2.1.20");

    // EtherLike-MIB: il duplex negoziato di ogni porta ethernet (dot3StatsIndex e' l'ifIndex)
    private static readonly uint[] Dot3StatsDuplexStatus = SnmpPdu.Oid("1.3.6.1.2.1.10.7.2.1.19");
    private static readonly uint[] IfName = SnmpPdu.Oid("1.3.6.1.2.1.31.1.1.1.1");
    private static readonly uint[] IfHcInOctets = SnmpPdu.Oid("1.3.6.1.2.1.31.1.1.1.6");
    private static readonly uint[] IfHcOutOctets = SnmpPdu.Oid("1.3.6.1.2.1.31.1.1.1.10");
    private static readonly uint[] IfHighSpeed = SnmpPdu.Oid("1.3.6.1.2.1.31.1.1.1.15");
    private static readonly uint[] IfAlias = SnmpPdu.Oid("1.3.6.1.2.1.31.1.1.1.18");

    // LLDP-MIB (IEEE 802.1AB): le porte locali, i vicini e i loro indirizzi di gestione
    private static readonly uint[] LldpLocPortId = SnmpPdu.Oid("1.0.8802.1.1.2.1.3.7.1.3");
    private static readonly uint[] LldpLocPortDesc = SnmpPdu.Oid("1.0.8802.1.1.2.1.3.7.1.4");
    private static readonly uint[] LldpRemChassisIdSubtype = SnmpPdu.Oid("1.0.8802.1.1.2.1.4.1.1.4");
    private static readonly uint[] LldpRemChassisId = SnmpPdu.Oid("1.0.8802.1.1.2.1.4.1.1.5");
    private static readonly uint[] LldpRemPortIdSubtype = SnmpPdu.Oid("1.0.8802.1.1.2.1.4.1.1.6");
    private static readonly uint[] LldpRemPortId = SnmpPdu.Oid("1.0.8802.1.1.2.1.4.1.1.7");
    private static readonly uint[] LldpRemPortDesc = SnmpPdu.Oid("1.0.8802.1.1.2.1.4.1.1.8");
    private static readonly uint[] LldpRemSysName = SnmpPdu.Oid("1.0.8802.1.1.2.1.4.1.1.9");
    private static readonly uint[] LldpRemSysDesc = SnmpPdu.Oid("1.0.8802.1.1.2.1.4.1.1.10");
    private static readonly uint[] LldpRemManAddrIfSubtype = SnmpPdu.Oid("1.0.8802.1.1.2.1.4.2.1.3");
    private static readonly uint[] LldpRemSysCapEnabled = SnmpPdu.Oid("1.0.8802.1.1.2.1.4.1.1.12");

    // LLDP-MED: l'inventario che mandano telefoni e access point (stesso indice dei vicini)
    private static readonly uint[] LldpMedRemFirmwareRev = SnmpPdu.Oid("1.0.8802.1.1.2.1.5.4795.1.3.3.1.3");
    private static readonly uint[] LldpMedRemSoftwareRev = SnmpPdu.Oid("1.0.8802.1.1.2.1.5.4795.1.3.3.1.4");
    private static readonly uint[] LldpMedRemSerialNum = SnmpPdu.Oid("1.0.8802.1.1.2.1.5.4795.1.3.3.1.5");
    private static readonly uint[] LldpMedRemMfgName = SnmpPdu.Oid("1.0.8802.1.1.2.1.5.4795.1.3.3.1.6");
    private static readonly uint[] LldpMedRemModelName = SnmpPdu.Oid("1.0.8802.1.1.2.1.5.4795.1.3.3.1.7");

    // CISCO-CDP-MIB: la cache dei vicini
    private static readonly uint[] CdpAddressType = SnmpPdu.Oid("1.3.6.1.4.1.9.9.23.1.2.1.1.3");
    private static readonly uint[] CdpAddress = SnmpPdu.Oid("1.3.6.1.4.1.9.9.23.1.2.1.1.4");
    private static readonly uint[] CdpDeviceId = SnmpPdu.Oid("1.3.6.1.4.1.9.9.23.1.2.1.1.6");
    private static readonly uint[] CdpDevicePort = SnmpPdu.Oid("1.3.6.1.4.1.9.9.23.1.2.1.1.7");
    private static readonly uint[] CdpPlatform = SnmpPdu.Oid("1.3.6.1.4.1.9.9.23.1.2.1.1.8");
    private static readonly uint[] CdpVersion = SnmpPdu.Oid("1.3.6.1.4.1.9.9.23.1.2.1.1.5");
    private static readonly uint[] CdpCapabilitiesColumn = SnmpPdu.Oid("1.3.6.1.4.1.9.9.23.1.2.1.1.9");

    // BRIDGE-MIB e Q-BRIDGE-MIB: da porta del bridge a interfaccia, e i MAC imparati
    private static readonly uint[] Dot1dBasePortIfIndex = SnmpPdu.Oid("1.3.6.1.2.1.17.1.4.1.2");
    private static readonly uint[] Dot1qTpFdbPort = SnmpPdu.Oid("1.3.6.1.2.1.17.7.1.2.2.1.2");
    private static readonly uint[] Dot1dTpFdbPort = SnmpPdu.Oid("1.3.6.1.2.1.17.4.3.1.2");

    // IP-MIB: la tabella ARP
    private static readonly uint[] IpNetToMediaPhysAddress = SnmpPdu.Oid("1.3.6.1.2.1.4.22.1.2");

    /// <summary>Le finestre piu' corte di cosi' danno numeri ballerini: niente traffico.</summary>
    private static readonly TimeSpan ShortestWindow = TimeSpan.FromSeconds(1);

    /// <summary>Un campione dei contatori: i byte entrati e usciti e, nella stessa finestra, gli errori e gli scarti.</summary>
    private sealed record Counters(
        Dictionary<int, ulong> In, Dictionary<int, ulong> Out, bool Wide,
        Dictionary<int, ulong> InErrors, Dictionary<int, ulong> OutErrors,
        Dictionary<int, ulong> InDiscards, Dictionary<int, ulong> OutDiscards)
    {
        public static readonly Counters None = new([], [], false, [], [], [], []);

        public bool Any => In.Count > 0 || Out.Count > 0;
    }

    /// <summary>Quello che serve di una lettura per il conto di dopo: byte, errori e scarti di un'interfaccia.</summary>
    private readonly record struct Baseline(ulong? In, ulong? Out, bool Wide, ulong? InErrors, ulong? OutErrors, ulong? InDiscards, ulong? OutDiscards)
    {
        public static Baseline Of(SnmpInterface one) =>
            new(one.InOctets, one.OutOctets, one.Wide, one.InErrors, one.OutErrors, one.InDiscards, one.OutDiscards);
    }

    /// <summary>
    /// Legge l'apparato. previous: la lettura di prima dello stesso apparato (per il traffico
    /// senza aspettare). Un apparato che non risponde da' un rapporto con Error = NoAnswer.
    /// </summary>
    public static async Task<SnmpReport> ReadAsync(
        SnmpSession session, string address, SnmpReport? previous = null, SnmpReadOptions? options = null, CancellationToken cancellationToken = default)
    {
        options ??= new SnmpReadOptions();
        TimeProvider time = options.Time;

        uint[][] group = [SysDescr, SysObjectId, SysUpTime, SysName, SysLocation];
        IReadOnlyList<SnmpBinding>? system = await session.GetAsync(group, cancellationToken).ConfigureAwait(false);
        if (system is null && session.Failure is null)
        {
            // ha risposto con un errore: in v1 basta un oggetto che manca per rifiutare tutto. Uno alla volta
            List<SnmpBinding> found = [];
            foreach (uint[] oid in group)
            {
                IReadOnlyList<SnmpBinding>? one = await session.GetAsync([oid], cancellationToken).ConfigureAwait(false);
                if (one is not null)
                {
                    found.AddRange(one);
                }
                else if (session.Failure is not null)
                {
                    break;
                }
            }

            system = found.Count > 0 ? found : null;
        }

        if (system is null)
        {
            return new SnmpReport(address) { Error = session.Failure ?? SnmpReport.NoAnswer, TakenAt = time.GetUtcNow(), Version = session.Version, Requests = session.Requests };
        }

        SnmpValue? ticks = Find(system, SysUpTime);
        TimeSpan? uptime = ticks is { IsMissing: false } t ? TimeSpan.FromMilliseconds(t.AsUnsigned() * 10.0) : null;

        // la lettura di prima dello stesso apparato, se non si e' riavviato nel frattempo
        bool rebooted = previous?.Uptime is { } before && uptime is { } after && after < before;
        SnmpReport? same = previous is { Ok: true } && previous.Address == address ? previous : null;

        // il primo campione dei contatori subito: le tabelle che seguono riempiono l'attesa del secondo
        Counters first = await CountersAsync(session, options.MostInterfaces, cancellationToken).ConfigureAwait(false);
        long firstStamp = time.GetTimestamp();

        List<SnmpInterface> interfaces = await InterfacesAsync(session, first, uptime, options.MostInterfaces, cancellationToken).ConfigureAwait(false);
        List<SnmpNeighbor> neighbors = await LldpAsync(session, interfaces, options.MostNeighbors, cancellationToken).ConfigureAwait(false);
        neighbors.AddRange(await CdpAsync(session, interfaces, options.MostNeighbors, cancellationToken).ConfigureAwait(false));
        Dictionary<int, SnmpValue> bridge = await ColumnAsync(session, Dot1dBasePortIfIndex, 4096, cancellationToken).ConfigureAwait(false);
        (List<SnmpMacEntry> macs, bool perVlan) = await MacsAsync(session, interfaces, bridge, options.MostMacs, 0, cancellationToken).ConfigureAwait(false);
        List<SnmpArpEntry> arp = await ArpAsync(session, options.MostArp, cancellationToken).ConfigureAwait(false);

        // chi e' (marca, modello, tipo), le prese vere, le VLAN; su Cisco i MAC delle altre VLAN
        Inventory inventory = await InventoryAsync(session, system, interfaces, options, address, cancellationToken).ConfigureAwait(false);
        (List<SnmpPort> ports, string portsFrom) = SnmpPorts.Classify(interfaces, inventory.Catalog, inventory.EntityPorts, inventory.Connectors);
        int enterprise = SnmpDevices.EnterpriseOf(Text(system, SysObjectId));
        VlanTable vlans = await VlansAsync(session, bridge, enterprise, options, cancellationToken).ConfigureAwait(false);
        int extraRequests = 0;
        if (!perVlan && vlans.Contexts.Count > 0 && macs.Count < options.MostMacs)
        {
            (List<SnmpMacEntry> more, extraRequests) = await VlanMacsAsync(session, vlans.Contexts, interfaces, options.MostMacs - macs.Count, options, cancellationToken).ConfigureAwait(false);
            macs.AddRange(more);
        }

        // i dischi e i volumi di un NAS (Synology, QNAP, gli altri da HOST-RESOURCES)
        (List<SnmpDisk> disks, List<SnmpVolume> volumes, int bays) = inventory.Kind == "nas" || enterprise is 6574 or 24681
            ? await StorageAsync(session, enterprise, inventory.Vendor, inventory.Model, cancellationToken).ConfigureAwait(false)
            : ([], [], 0);
        disks = WithDiskGrowth(disks, same?.Disks ?? []);

        // la salute: CPU, memoria, sensori, PoE, Spanning Tree. Synology e QNAP si presentano spesso
        // con l'OID di net-snmp: conta la marca che l'inventario ha riconosciuto
        int brand = inventory.Vendor switch { "Synology" => 6574, "QNAP" => 24681, _ => enterprise };
        HealthReading health = await HealthAsync(
            session, brand, inventory.Kind, bridge, ports, interfaces, rebooted ? null : same?.Health, cancellationToken).ConfigureAwait(false);

        // la negoziazione delle porte (MAU-MIB): quanto sanno fare, quanto annunciano, quanto offre l'altro capo
        Dictionary<int, Negotiation> negotiation = inventory.Kind is "switch" or "router" or "firewall" or "ap" or "" && session.Failure is null
            ? await NegotiationAsync(session, options.MostInterfaces, cancellationToken).ConfigureAwait(false)
            : [];

        // il traffico: dalla lettura di prima se e' recente (e lo stesso apparato non si e' riavviato), o da un secondo campione
        Counters final = first;
        long finalStamp = firstStamp;
        Dictionary<int, Baseline> baseline = [];
        double seconds = 0;
        TimeSpan since = previous is { Ok: true, CountersStamp: not 0 } && previous.Address == address
            ? time.GetElapsedTime(previous.CountersStamp, firstStamp)
            : TimeSpan.MaxValue;
        if (first.Any && !rebooted && since >= ShortestWindow && since <= options.Reuse && (first.Wide || since <= options.NarrowReuse))
        {
            foreach (SnmpInterface one in previous!.Interfaces)
            {
                baseline[one.Index] = Baseline.Of(one);
            }

            seconds = since.TotalSeconds;
        }
        else if (first.Any && !options.SkipTraffic)
        {
            TimeSpan waited = time.GetElapsedTime(firstStamp);
            if (waited < options.Gap)
            {
                Func<TimeSpan, CancellationToken, Task> delay = options.Delay ?? ((span, token) => Task.Delay(span, time, token));
                await delay(options.Gap - waited, cancellationToken).ConfigureAwait(false);
            }

            final = await CountersAsync(session, options.MostInterfaces, cancellationToken).ConfigureAwait(false);
            finalStamp = time.GetTimestamp();
            foreach (SnmpInterface one in interfaces)
            {
                baseline[one.Index] = Baseline.Of(one);
            }

            seconds = time.GetElapsedTime(firstStamp, finalStamp).TotalSeconds;
        }

        // gli errori nuovi si contano nella stessa finestra del traffico; le porte cadute e tornate
        // dalla lettura di prima (se e' lo stesso apparato e non si e' riavviato)
        Dictionary<int, SnmpInterface> earlier = same is not null && !rebooted
            ? same.Interfaces.DistinctBy(one => one.Index).ToDictionary(one => one.Index)
            : [];
        List<SnmpInterface> measured = [];
        foreach (SnmpInterface one in interfaces)
        {
            ulong? inNow = final.In.TryGetValue(one.Index, out ulong i) ? i : null;
            ulong? outNow = final.Out.TryGetValue(one.Index, out ulong o) ? o : null;
            ulong? inErrors = final.InErrors.TryGetValue(one.Index, out ulong ie) ? ie : null;
            ulong? outErrors = final.OutErrors.TryGetValue(one.Index, out ulong oe) ? oe : null;
            ulong? inDiscards = final.InDiscards.TryGetValue(one.Index, out ulong id) ? id : null;
            ulong? outDiscards = final.OutDiscards.TryGetValue(one.Index, out ulong od) ? od : null;
            bool had = baseline.TryGetValue(one.Index, out Baseline then);
            bool known = had && then.Wide == final.Wide;
            measured.Add(one with
            {
                InOctets = inNow,
                OutOctets = outNow,
                Wide = final.Wide,
                InBps = known ? Rate(then.In, inNow, final.Wide, seconds, one.SpeedMbps) : null,
                OutBps = known ? Rate(then.Out, outNow, final.Wide, seconds, one.SpeedMbps) : null,
                InErrors = inErrors,
                OutErrors = outErrors,
                NewInErrors = had ? Grown(then.InErrors, inErrors) : null,
                NewOutErrors = had ? Grown(then.OutErrors, outErrors) : null,
                InDiscards = inDiscards,
                OutDiscards = outDiscards,
                NewInDiscards = had ? Grown(then.InDiscards, inDiscards) : null,
                NewOutDiscards = had ? Grown(then.OutDiscards, outDiscards) : null,
                Flapped = Flapped(one, earlier),
                Poe = health.Poe.GetValueOrDefault(one.Index, one.Poe),
                Stp = health.Stp.GetValueOrDefault(one.Index, one.Stp)
            });
            if (negotiation.TryGetValue(one.Index, out Negotiation said))
            {
                measured[^1] = Negotiated(measured[^1], said);
            }
        }

        return new SnmpReport(address)
        {
            TakenAt = time.GetUtcNow(),
            CountersStamp = final.Any ? finalStamp : 0,
            RateSeconds = seconds,
            ErrorSeconds = baseline.Count > 0 && measured.Any(one => one.NewInErrors is not null || one.NewOutErrors is not null) ? seconds : 0,
            Version = session.Version,
            Name = Text(system, SysName),
            Description = Text(system, SysDescr),
            Location = Text(system, SysLocation),
            ObjectId = Text(system, SysObjectId),
            Uptime = uptime,
            Vendor = inventory.Vendor,
            Model = inventory.Model,
            Serial = inventory.Serial,
            Firmware = inventory.Firmware,
            Kind = inventory.Kind,
            Capabilities = inventory.Capabilities,
            Ports = ports,
            PortsFrom = portsFrom,
            Vlans = vlans.Vlans,
            PortVlans = vlans.Ports,
            Ups = inventory.Ups,
            Interfaces = measured,
            Neighbors = neighbors,
            Macs = macs,
            Arp = arp,
            Disks = disks,
            Volumes = volumes,
            Bays = bays,
            Health = health.Health,
            Rebooted = same is not null && rebooted,
            Requests = session.Requests + extraRequests
        };
    }

    /// <summary>
    /// I bit al secondo fra due letture di un contatore. Un contatore a 32 bit che torna indietro
    /// ha fatto il giro; uno a 64 bit che torna indietro e' stato azzerato: niente numero. Un
    /// risultato oltre una volta e mezza la velocita' della porta e' un salto, non traffico.
    /// </summary>
    public static double? Rate(ulong? before, ulong? after, bool wide, double seconds, long speedMbps = 0)
    {
        if (before is not { } from || after is not { } to || seconds < ShortestWindow.TotalSeconds)
        {
            return null;
        }

        ulong delta;
        if (to >= from)
        {
            delta = to - from;
        }
        else if (!wide && from <= uint.MaxValue && to <= uint.MaxValue)
        {
            delta = (1UL << 32) - from + to;
        }
        else
        {
            return null;
        }

        double bps = delta * 8.0 / seconds;
        return speedMbps > 0 && bps > speedMbps * 1_000_000.0 * 1.5 ? null : bps;
    }

    /// <summary>
    /// Quanti errori in piu' fra due letture di un contatore. Uno che torna indietro e' stato
    /// azzerato (a mano, o col riavvio): niente numero, non un giro di migliaia di milioni di errori.
    /// </summary>
    public static ulong? Grown(ulong? before, ulong? after) =>
        before is { } from && after is { } to && to >= from ? to - from : null;

    /// <summary>
    /// La porta e' caduta e tornata (o si e' accesa e rispenta) dalla lettura di prima: lo stesso
    /// stato di allora, ma un cambio piu' recente. Senza la lettura di prima non si sa.
    /// </summary>
    private static bool Flapped(SnmpInterface now, Dictionary<int, SnmpInterface> before) =>
        before.TryGetValue(now.Index, out SnmpInterface? then)
        && then.LastChange is { } was && now.LastChange is { } changed
        && changed > was && now.Status == then.Status;

    /// <summary>
    /// Da quanto una porta e' nello stato che ha: sysUpTime meno ifLastChange. Zero vuol dire da
    /// prima che l'agente partisse: almeno da tutto il tempo acceso. Un cambio "dopo" il tempo
    /// acceso (sysUpTime ha fatto il giro dei 497 giorni) non si sa.
    /// </summary>
    public static TimeSpan? SinceOf(TimeSpan? uptime, ulong? lastChangeTicks)
    {
        if (uptime is not { } up || lastChangeTicks is not { } ticks)
        {
            return null;
        }

        TimeSpan at = TimeSpan.FromMilliseconds(ticks * 10.0);
        return at <= up ? up - at : null;
    }

    /// <summary>
    /// Gli errori nuovi di una lettura via API (UniFi, MikroTik danno i contatori una volta sola):
    /// dalla lettura di prima dello stesso apparato, se non e' piu' vecchia di reuse e l'apparato
    /// non si e' riavviato nel frattempo.
    /// </summary>
    public static SnmpReport WithNewErrors(SnmpReport report, SnmpReport? previous, TimeSpan reuse)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (!report.Ok || previous is not { Ok: true } || previous.Address != report.Address)
        {
            return report;
        }

        if (previous.Uptime is { } before && report.Uptime is { } after && after < before)
        {
            return report with { Rebooted = true };
        }

        Dictionary<int, SnmpInterface> then = [];
        foreach (SnmpInterface one in previous.Interfaces)
        {
            then.TryAdd(one.Index, one);
        }

        // gli errori e gli scarti nuovi solo in una finestra corta; le porte cadute e tornate da quando si e' letto prima
        TimeSpan since = report.TakenAt - previous.TakenAt;
        bool window = since >= ShortestWindow && since <= reuse;
        bool any = false;
        bool changed = false;
        List<SnmpInterface> counted = [];
        foreach (SnmpInterface one in report.Interfaces)
        {
            if (!then.TryGetValue(one.Index, out SnmpInterface? old))
            {
                counted.Add(one);
                continue;
            }

            SnmpInterface now = one;
            if (window)
            {
                now = now with
                {
                    NewInErrors = Grown(old.InErrors, one.InErrors),
                    NewOutErrors = Grown(old.OutErrors, one.OutErrors),
                    NewInDiscards = Grown(old.InDiscards, one.InDiscards),
                    NewOutDiscards = Grown(old.OutDiscards, one.OutDiscards)
                };
                any |= now.NewInErrors is not null || now.NewOutErrors is not null;
            }

            if (!one.Flapped && ((one.LinkDowns is { } downs && old.LinkDowns is { } was && downs > was) || Flapped(one, then)))
            {
                now = now with { Flapped = true };
            }

            changed |= !ReferenceEquals(now, one);
            counted.Add(now);
        }

        return !changed ? report
            : any ? report with { Interfaces = counted, ErrorSeconds = since.TotalSeconds }
            : report with { Interfaces = counted };
    }

    // ------------------------------------------------------------------ interfacce

    private static async Task<Counters> CountersAsync(SnmpSession session, int most, CancellationToken cancellationToken)
    {
        Dictionary<int, ulong> inOctets;
        Dictionary<int, ulong> outOctets;
        bool wide;
        Dictionary<int, ulong> hcIn = Unsigned(await ColumnAsync(session, IfHcInOctets, most, cancellationToken).ConfigureAwait(false));
        if (hcIn.Count > 0)
        {
            (inOctets, outOctets, wide) = (hcIn, Unsigned(await ColumnAsync(session, IfHcOutOctets, most, cancellationToken).ConfigureAwait(false)), true);
        }
        else
        {
            Dictionary<int, ulong> narrowIn = Unsigned(await ColumnAsync(session, IfInOctets, most, cancellationToken).ConfigureAwait(false));
            if (narrowIn.Count == 0)
            {
                return Counters.None;
            }

            (inOctets, outOctets, wide) = (narrowIn, Unsigned(await ColumnAsync(session, IfOutOctets, most, cancellationToken).ConfigureAwait(false)), false);
        }

        // gli errori e gli scarti nello stesso campione dei byte: si contano nella stessa finestra del traffico
        Dictionary<int, ulong> inErrors = Unsigned(await ColumnAsync(session, IfInErrors, most, cancellationToken).ConfigureAwait(false));
        Dictionary<int, ulong> outErrors = inErrors.Count > 0 ? Unsigned(await ColumnAsync(session, IfOutErrors, most, cancellationToken).ConfigureAwait(false)) : [];
        Dictionary<int, ulong> inDiscards = Unsigned(await ColumnAsync(session, IfInDiscards, most, cancellationToken).ConfigureAwait(false));
        Dictionary<int, ulong> outDiscards = inDiscards.Count > 0 ? Unsigned(await ColumnAsync(session, IfOutDiscards, most, cancellationToken).ConfigureAwait(false)) : [];
        return new Counters(inOctets, outOctets, wide, inErrors, outErrors, inDiscards, outDiscards);
    }

    private static async Task<List<SnmpInterface>> InterfacesAsync(SnmpSession session, Counters counters, TimeSpan? uptime, int most, CancellationToken cancellationToken)
    {
        Dictionary<int, SnmpValue> descr = await ColumnAsync(session, IfDescr, most, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> names = await ColumnAsync(session, IfName, most, cancellationToken).ConfigureAwait(false);
        if (descr.Count == 0 && names.Count == 0)
        {
            return [];
        }

        Dictionary<int, SnmpValue> types = await ColumnAsync(session, IfType, most, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> speeds = await ColumnAsync(session, IfSpeed, most, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> macs = await ColumnAsync(session, IfPhysAddress, most, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> states = await ColumnAsync(session, IfOperStatus, most, cancellationToken).ConfigureAwait(false);

        // accesa o spenta da chi gestisce l'apparato, da quando e' cosi', il duplex (EtherLike-MIB, se c'e')
        Dictionary<int, SnmpValue> admin = await ColumnAsync(session, IfAdminStatus, most, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> changes = await ColumnAsync(session, IfLastChange, most, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> duplex = await ColumnAsync(session, Dot3StatsDuplexStatus, most, cancellationToken).ConfigureAwait(false);

        // ifXTable c'e' se c'e' ifName: senza, niente alias e niente velocita' alta
        Dictionary<int, SnmpValue> aliases = names.Count > 0 ? await ColumnAsync(session, IfAlias, most, cancellationToken).ConfigureAwait(false) : [];
        Dictionary<int, SnmpValue> high = names.Count > 0 ? await ColumnAsync(session, IfHighSpeed, most, cancellationToken).ConfigureAwait(false) : [];

        List<SnmpInterface> list = [];
        foreach (int index in descr.Keys.Union(names.Keys).Order().Take(most))
        {
            string description = descr.TryGetValue(index, out SnmpValue d) ? d.AsText(120) : string.Empty;
            string name = names.TryGetValue(index, out SnmpValue n) ? n.AsText(80) : string.Empty;
            long fast = high.TryGetValue(index, out SnmpValue h) ? h.AsLong() : 0;
            long slow = speeds.TryGetValue(index, out SnmpValue s) ? s.AsLong() : 0;
            list.Add(new SnmpInterface(
                index,
                name.Length > 0 ? name : description,
                description,
                aliases.TryGetValue(index, out SnmpValue a) ? a.AsText(120) : string.Empty,
                types.TryGetValue(index, out SnmpValue ty) ? (int)ty.AsLong() : 0,
                fast > 0 ? fast : slow / 1_000_000,
                macs.TryGetValue(index, out SnmpValue m) ? m.AsMac() : string.Empty,
                states.TryGetValue(index, out SnmpValue st) ? (int)st.AsLong() : 0,
                counters.In.TryGetValue(index, out ulong i) ? i : null,
                counters.Out.TryGetValue(index, out ulong o) ? o : null,
                counters.Wide)
            {
                Admin = admin.TryGetValue(index, out SnmpValue ad) && ad.AsLong() is >= 1 and <= 3 ? (int)ad.AsLong() : 0,
                Since = SinceOf(uptime, changes.TryGetValue(index, out SnmpValue lc) ? lc.AsUnsigned() : null),
                LastChange = changes.TryGetValue(index, out SnmpValue at) ? TimeSpan.FromMilliseconds(at.AsUnsigned() * 10.0) : null,
                InErrors = counters.InErrors.TryGetValue(index, out ulong ie) ? ie : null,
                OutErrors = counters.OutErrors.TryGetValue(index, out ulong oe) ? oe : null,
                Duplex = duplex.TryGetValue(index, out SnmpValue dx) ? dx.AsLong() switch { 2 => "half", 3 => "full", _ => string.Empty } : string.Empty,
                // quanto regge la porta, se il nome lo dice (Gi1/0/1, Te1/1/1, ge-0/0/1, "Gigabit - Level")
                MaxSpeedMbps = SnmpPorts.MaxSpeedOf(name, description)
            });
        }

        return list;
    }

    // ------------------------------------------------------------------ vicini

    private static async Task<List<SnmpNeighbor>> LldpAsync(SnmpSession session, List<SnmpInterface> interfaces, int most, CancellationToken cancellationToken)
    {
        List<(uint[] Index, SnmpValue Value)> chassis = await RowsAsync(session, LldpRemChassisId, most, cancellationToken).ConfigureAwait(false);
        if (chassis.Count == 0)
        {
            return [];
        }

        Dictionary<string, SnmpValue> chassisType = Remote(await RowsAsync(session, LldpRemChassisIdSubtype, most, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> portType = Remote(await RowsAsync(session, LldpRemPortIdSubtype, most, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> portId = Remote(await RowsAsync(session, LldpRemPortId, most, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> portDesc = Remote(await RowsAsync(session, LldpRemPortDesc, most, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> sysName = Remote(await RowsAsync(session, LldpRemSysName, most, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> sysDesc = Remote(await RowsAsync(session, LldpRemSysDesc, most, cancellationToken).ConfigureAwait(false));
        Dictionary<int, SnmpValue> localId = await ColumnAsync(session, LldpLocPortId, 1024, cancellationToken).ConfigureAwait(false);
        Dictionary<int, SnmpValue> localDesc = await ColumnAsync(session, LldpLocPortDesc, 1024, cancellationToken).ConfigureAwait(false);
        Dictionary<string, string> managed = ManagementAddresses(await RowsAsync(session, LldpRemManAddrIfSubtype, most * 4, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> capabilities = Remote(await RowsAsync(session, LldpRemSysCapEnabled, most, cancellationToken).ConfigureAwait(false));

        // LLDP-MED: il modello prima; se nessuno lo manda, il resto non serve
        Dictionary<string, SnmpValue> medModel = Remote(await RowsAsync(session, LldpMedRemModelName, most, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> medVendor = [], medSerial = [], medSoftware = [], medFirmware = [];
        if (medModel.Count > 0)
        {
            medVendor = Remote(await RowsAsync(session, LldpMedRemMfgName, most, cancellationToken).ConfigureAwait(false));
            medSerial = Remote(await RowsAsync(session, LldpMedRemSerialNum, most, cancellationToken).ConfigureAwait(false));
            medSoftware = Remote(await RowsAsync(session, LldpMedRemSoftwareRev, most, cancellationToken).ConfigureAwait(false));
            medFirmware = Remote(await RowsAsync(session, LldpMedRemFirmwareRev, most, cancellationToken).ConfigureAwait(false));
        }

        string Med(Dictionary<string, SnmpValue> column, string key) => column.TryGetValue(key, out SnmpValue value) ? value.AsText(80) : string.Empty;

        List<SnmpNeighbor> list = [];
        foreach ((uint[] index, SnmpValue value) in chassis)
        {
            if (index.Length < 3)
            {
                continue;
            }

            string key = RemoteKey(index);
            int portNumber = (int)index[1];
            long kind = chassisType.TryGetValue(key, out SnmpValue ct) ? ct.AsLong() : 0;

            // il chassis: un MAC (4), un indirizzo (5: famiglia 1 = IPv4, poi i quattro byte) o un testo
            string mac = kind == 4 ? value.AsMac() : string.Empty;
            string address = managed.TryGetValue(key, out string? ip) ? ip
                : kind == 5 && value.Raw.Length == 5 && value.Raw[0] == 1 ? string.Join('.', value.Raw.Skip(1))
                : string.Empty;
            string chassisText = kind is not (4 or 5) && value.LooksPrintable ? value.AsText(80) : string.Empty;
            string name = sysName.TryGetValue(key, out SnmpValue sn) ? sn.AsText(80) : string.Empty;

            SnmpInterface? local = LocalPort(interfaces, portNumber,
                localId.TryGetValue(portNumber, out SnmpValue li) && li.LooksPrintable ? li.AsText(80) : string.Empty,
                localDesc.TryGetValue(portNumber, out SnmpValue ld) ? ld.AsText(80) : string.Empty,
                out string localName);

            string description = sysDesc.TryGetValue(key, out SnmpValue sd) ? sd.AsText(160) : string.Empty;
            string vendor = Med(medVendor, key);
            list.Add(new SnmpNeighbor(
                local?.Index ?? 0,
                localName,
                "lldp",
                name.Length > 0 ? name : chassisText,
                mac,
                address,
                RemotePort(portType.TryGetValue(key, out SnmpValue pt) ? pt.AsLong() : 0,
                    portId.TryGetValue(key, out SnmpValue pi) ? pi : default,
                    portDesc.TryGetValue(key, out SnmpValue pd) ? pd.AsText(80) : string.Empty),
                description)
            {
                Capabilities = capabilities.TryGetValue(key, out SnmpValue caps) ? LldpCapabilities(caps) : [],
                Vendor = VendorFromText.Identify(vendor) is { Length: > 0 } known ? known : vendor.Length > 0 ? vendor : VendorFromText.Identify(description),
                Model = First(Med(medModel, key), SnmpDevices.ModelOf(description)),
                Serial = Med(medSerial, key),
                Firmware = First(Med(medSoftware, key), Med(medFirmware, key), SnmpDevices.FirmwareOf(description))
            });
        }

        return list;
    }

    private static async Task<List<SnmpNeighbor>> CdpAsync(SnmpSession session, List<SnmpInterface> interfaces, int most, CancellationToken cancellationToken)
    {
        List<(uint[] Index, SnmpValue Value)> ids = await RowsAsync(session, CdpDeviceId, most, cancellationToken).ConfigureAwait(false);
        if (ids.Count == 0)
        {
            return [];
        }

        Dictionary<string, SnmpValue> types = Keyed(await RowsAsync(session, CdpAddressType, most, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> addresses = Keyed(await RowsAsync(session, CdpAddress, most, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> ports = Keyed(await RowsAsync(session, CdpDevicePort, most, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> platforms = Keyed(await RowsAsync(session, CdpPlatform, most, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> versions = Keyed(await RowsAsync(session, CdpVersion, most, cancellationToken).ConfigureAwait(false));
        Dictionary<string, SnmpValue> capabilities = Keyed(await RowsAsync(session, CdpCapabilitiesColumn, most, cancellationToken).ConfigureAwait(false));

        List<SnmpNeighbor> list = [];
        foreach ((uint[] index, SnmpValue value) in ids)
        {
            if (index.Length != 2)
            {
                continue;
            }

            string key = SnmpPdu.Format(index);
            int ifIndex = (int)index[0];
            SnmpInterface? local = interfaces.FirstOrDefault(one => one.Index == ifIndex);
            string device = value.LooksPrintable ? value.AsText(80) : string.Empty;

            // i telefoni Cisco si chiamano SEP e il loro MAC
            Match phone = CiscoPhone().Match(device);
            string mac = phone.Success ? SnmpValue.FormatMac(Convert.FromHexString(phone.Groups[1].Value)) : string.Empty;

            string address = types.TryGetValue(key, out SnmpValue type) && type.AsLong() == 1 && addresses.TryGetValue(key, out SnmpValue raw) && raw.Raw.Length == 4
                ? string.Join('.', raw.Raw)
                : string.Empty;

            string platformText = platforms.TryGetValue(key, out SnmpValue platform) ? platform.AsText(160) : string.Empty;
            string version = versions.TryGetValue(key, out SnmpValue v) ? v.AsText(400) : string.Empty;

            // la piattaforma e' "cisco WS-C2960X-48FPD-L" o "Cisco IP Phone 8845": la marca e il modello
            Match brand = CdpPlatformText().Match(platformText);
            list.Add(new SnmpNeighbor(
                ifIndex,
                local?.Name ?? ifIndex.ToString(CultureInfo.InvariantCulture),
                "cdp",
                device,
                mac,
                address,
                ports.TryGetValue(key, out SnmpValue port) ? port.AsText(80) : string.Empty,
                platformText)
            {
                Capabilities = capabilities.TryGetValue(key, out SnmpValue caps) ? CdpCapabilities(caps) : [],
                Vendor = brand.Success ? "Cisco" : VendorFromText.Identify(platformText),
                Model = brand.Success ? brand.Groups[1].Value.Trim() : platformText.Length <= 60 ? platformText : string.Empty,
                Firmware = SnmpDevices.FirmwareOf(version)
            });
        }

        return list;
    }

    /// <summary>
    /// La porta locale di un vicino LLDP: l'interfaccia che ha il nome o la descrizione della porta
    /// LLDP, o (molti apparati fanno cosi') quella con lo stesso numero.
    /// </summary>
    private static SnmpInterface? LocalPort(List<SnmpInterface> interfaces, int number, string id, string description, out string name)
    {
        SnmpInterface? found = null;
        foreach (string wanted in new[] { id, description }.Where(text => text.Length > 0))
        {
            found ??= interfaces.FirstOrDefault(one =>
                string.Equals(one.Name, wanted, StringComparison.OrdinalIgnoreCase)
                || string.Equals(one.Description, wanted, StringComparison.OrdinalIgnoreCase));
        }

        found ??= interfaces.FirstOrDefault(one => one.Index == number);
        name = found?.Name is { Length: > 0 } known ? known
            : id.Length > 0 ? id
            : description.Length > 0 ? description
            : number.ToString(CultureInfo.InvariantCulture);
        return found;
    }

    /// <summary>
    /// La porta dell'altro capo: il nome dell'interfaccia (5) se lo dice; altrimenti la descrizione
    /// della porta (chi manda il MAC come identificativo di solito ci scrive eth0), o il numero.
    /// </summary>
    private static string RemotePort(long subtype, SnmpValue id, string description)
    {
        string text = id.Raw is not null && subtype is 1 or 2 or 5 or 6 or 7 && id.LooksPrintable ? id.AsText(80) : string.Empty;
        if (subtype == 5 && text.Length > 0)
        {
            return text;
        }

        if (text.Length > 0 && !text.All(char.IsAsciiDigit))
        {
            return text;
        }

        return description.Length > 0 ? description
            : text.Length > 0 ? text
            : id.Raw is { Length: 6 } ? SnmpValue.FormatMac(id.Raw)
            : string.Empty;
    }

    /// <summary>
    /// Gli indirizzi IPv4 di gestione dei vicini LLDP: stanno nell'indice della tabella
    /// (tempo.porta.vicino.tipo.lunghezza.a.b.c.d; qualche apparato non mette la lunghezza).
    /// </summary>
    private static Dictionary<string, string> ManagementAddresses(List<(uint[] Index, SnmpValue Value)> rows)
    {
        Dictionary<string, string> found = new(StringComparer.Ordinal);
        foreach ((uint[] index, _) in rows)
        {
            if (index.Length < 8 || index[3] != 1)
            {
                continue;
            }

            uint[] octets = index.Length == 9 && index[4] == 4 ? index[5..9] : index.Length == 8 ? index[4..8] : [];
            if (octets.Length == 4 && octets.All(octet => octet <= 255))
            {
                found.TryAdd(RemoteKey(index), string.Join('.', octets));
            }
        }

        return found;
    }

    // ------------------------------------------------------------------ tabelle MAC e ARP

    /// <summary>
    /// I MAC imparati su ogni porta. vlan: la VLAN del contesto (Cisco, una tabella per VLAN),
    /// 0 per quello normale. Dice anche se la tabella e' quella per VLAN (Q-BRIDGE).
    /// </summary>
    private static async Task<(List<SnmpMacEntry> Macs, bool PerVlan)> MacsAsync(
        SnmpSession session, List<SnmpInterface> interfaces, Dictionary<int, SnmpValue> bridge, int most, int vlan, CancellationToken cancellationToken)
    {
        // prima la tabella per VLAN (Q-BRIDGE: vlan.mac), poi quella vecchia (BRIDGE: solo mac)
        List<(uint[] Index, SnmpValue Value)> rows = await RowsAsync(session, Dot1qTpFdbPort, most, cancellationToken).ConfigureAwait(false);
        bool perVlan = rows.Count > 0 && vlan == 0;
        if (!perVlan)
        {
            rows = await RowsAsync(session, Dot1dTpFdbPort, most, cancellationToken).ConfigureAwait(false);
        }

        // i MAC dello switch stesso non sono apparati collegati
        HashSet<string> own = [.. interfaces.Select(one => one.Mac).Where(mac => mac.Length > 0)];
        List<SnmpMacEntry> list = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach ((uint[] index, SnmpValue value) in rows)
        {
            if (index.Length != (perVlan ? 7 : 6) || index[^6..].Any(arc => arc > 255))
            {
                continue;
            }

            byte[] bytes = [.. index[^6..].Select(arc => (byte)arc)];
            long port = value.AsLong();
            if (port <= 0 || (bytes[0] & 1) != 0 || bytes.All(b => b == 0))
            {
                continue;
            }

            // senza la tabella delle porte del bridge, la porta e' l'interfaccia (tanti switch piccoli)
            int ifIndex = bridge.Count == 0 ? (int)port : bridge.TryGetValue((int)port, out SnmpValue mapped) ? (int)mapped.AsLong() : 0;
            string mac = SnmpValue.FormatMac(bytes);
            int learnedOn = perVlan ? (int)index[0] : vlan;
            if (ifIndex <= 0 || own.Contains(mac) || !seen.Add($"{mac}/{learnedOn}/{ifIndex}"))
            {
                continue;
            }

            list.Add(new SnmpMacEntry(mac, ifIndex, learnedOn));
        }

        return (list, perVlan);
    }

    private static async Task<List<SnmpArpEntry>> ArpAsync(SnmpSession session, int most, CancellationToken cancellationToken)
    {
        List<SnmpArpEntry> list = [];
        foreach ((uint[] index, SnmpValue value) in await RowsAsync(session, IpNetToMediaPhysAddress, most, cancellationToken).ConfigureAwait(false))
        {
            string mac = value.AsMac();
            if (index.Length != 5 || index[1..].Any(arc => arc > 255) || mac.Length == 0 || mac is "00:00:00:00:00:00" or "ff:ff:ff:ff:ff:ff")
            {
                continue;
            }

            list.Add(new SnmpArpEntry(string.Join('.', index[1..]), mac, (int)index[0]));
        }

        return list;
    }

    // ------------------------------------------------------------------ giri delle tabelle

    /// <summary>Una colonna con un indice di un numero solo (ifIndex, porta), senza i valori che mancano.</summary>
    private static async Task<Dictionary<int, SnmpValue>> ColumnAsync(SnmpSession session, uint[] column, int most, CancellationToken cancellationToken)
    {
        Dictionary<int, SnmpValue> values = [];
        foreach (SnmpBinding row in await session.WalkAsync(column, cancellationToken, most).ConfigureAwait(false))
        {
            if (row.Oid.Length == column.Length + 1 && row.Oid[^1] <= int.MaxValue && !row.Value.IsMissing)
            {
                values[(int)row.Oid[^1]] = row.Value;
            }
        }

        return values;
    }

    /// <summary>Una colonna con un indice di piu' numeri: l'indice (cio' che segue la colonna) e il valore.</summary>
    private static async Task<List<(uint[] Index, SnmpValue Value)>> RowsAsync(SnmpSession session, uint[] column, int most, CancellationToken cancellationToken) =>
    [
        .. (await session.WalkAsync(column, cancellationToken, most).ConfigureAwait(false))
            .Where(row => !row.Value.IsMissing)
            .Select(row => (row.Oid[column.Length..], row.Value))
    ];

    private static Dictionary<int, ulong> Unsigned(Dictionary<int, SnmpValue> column) =>
        column.ToDictionary(pair => pair.Key, pair => pair.Value.AsUnsigned());

    private static Dictionary<string, SnmpValue> Keyed(List<(uint[] Index, SnmpValue Value)> rows)
    {
        Dictionary<string, SnmpValue> keyed = new(StringComparer.Ordinal);
        foreach ((uint[] index, SnmpValue value) in rows)
        {
            keyed[SnmpPdu.Format(index)] = value;
        }

        return keyed;
    }

    /// <summary>Le righe dei vicini LLDP per porta e vicino (l'indice comincia col tempo, che non serve).</summary>
    private static Dictionary<string, SnmpValue> Remote(List<(uint[] Index, SnmpValue Value)> rows)
    {
        Dictionary<string, SnmpValue> keyed = new(StringComparer.Ordinal);
        foreach ((uint[] index, SnmpValue value) in rows)
        {
            if (index.Length >= 3)
            {
                keyed[RemoteKey(index)] = value;
            }
        }

        return keyed;
    }

    private static string RemoteKey(uint[] index) => string.Create(CultureInfo.InvariantCulture, $"{index[1]}.{index[2]}");

    private static SnmpValue? Find(IReadOnlyList<SnmpBinding> bindings, uint[] oid)
    {
        foreach (SnmpBinding binding in bindings)
        {
            if (binding.Oid.AsSpan().SequenceEqual(oid))
            {
                return binding.Value;
            }
        }

        return null;
    }

    private static string Text(IReadOnlyList<SnmpBinding> bindings, uint[] oid) =>
        Find(bindings, oid) is { IsMissing: false } value ? value.AsText() : string.Empty;

    [GeneratedRegex("^SEP([0-9A-Fa-f]{12})$")]
    private static partial Regex CiscoPhone();

    [GeneratedRegex(@"^cisco\s+(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex CdpPlatformText();
}
