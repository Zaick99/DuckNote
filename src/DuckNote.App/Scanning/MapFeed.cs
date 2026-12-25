using DuckNote.Notes.Groups;
using DuckNote.Notes.Hosts;
using DuckNote.Scan;
using DuckNote.Scan.Snmp;

namespace DuckNote.App.Scanning;

/// <summary>
/// Gli host della tabella come li vuole la pagina della mappa (dm.hosts): chiave (com'e'
/// scritto, o l'IP), IP, nome, MAC, marca, tipo, sistema, stato, risposta e i gruppi in cui sta
/// ("nota" per quelli scritti nella nota). Serve alla libreria "Dalla rete" e al colore degli
/// apparati. Niente WPF qui: lo usano le due app. Per ogni host anche le sue aperture (pagina
/// web, condivisioni, SSH, desktop remoto), solo tipo e nome: la pagina chiede di aprirne una e
/// l'app la ricalcola qui (<see cref="Door"/>), mai un indirizzo che arrivi dalla pagina. Le
/// porte aperte e la scadenza del certificato servono agli avvisi sulle schede. Le letture SNMP
/// arrivano alla pagina da <see cref="Snmp"/>.
/// </summary>
public static class MapFeed
{
    /// <summary>Oltre questo numero la libreria non serve piu' a scegliere: si tengono i primi.</summary>
    private const int Most = 4000;

    public static List<Dictionary<string, object>> Hosts(ScanSession session, GroupHosts groups)
    {
        List<Dictionary<string, object>> list = [];

        foreach (HostRow row in session.Rows)
        {
            if (list.Count >= Most)
            {
                break;
            }

            // gli host dei gruppi con l'interruttore spento non vanno sulla mappa
            if (row.Shown.Length == 0 || session.IsHidden(row.Shown) || groups.Silenced(row))
            {
                continue;
            }

            List<string> member = [.. groups.GroupsOf(row)];

            // «Nota» come nella pagina Rete: gli indirizzi scritti nei fogli; quelli delle mappe hanno
            // il segno della Mappa (cosi' non passano per la Ricerca, che e' chi non ha segni)
            if (row.OnMap)
            {
                member.Insert(0, GroupViews.Mapped);
            }

            if (row.InSheets)
            {
                member.Insert(0, ScanGroups.Note);
            }

            list.Add(new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["key"] = row.Shown,
                ["ip"] = row.IP,
                ["name"] = row.Label,
                ["mac"] = row.Mac,
                ["vendor"] = row.Vendor,
                ["type"] = row.DeviceType,
                ["typeText"] = row.Kind,
                ["os"] = row.Os,
                ["model"] = row.Model,
                ["state"] = row.IsUp ? "up" : row.IsDown ? "down" : row.IsChecked ? "wait" : "unknown",
                ["rtt"] = row.IsUp ? row.RoundTripShort : string.Empty,
                // per gli avvisi sulle schede: le porte aperte e quando scade il certificato
                ["ports"] = HostDoors.Ports(row.OpenPorts).Distinct().Order().Take(64).ToList(),
                ["tls"] = row.TlsExpiry,
                ["groups"] = member,
                ["doors"] = Doors(row).Select(door => new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["kind"] = door.Kind,
                    ["label"] = door.Label
                }).ToList()
            });
        }

        return list;
    }

    /// <summary>
    /// Il modello scritto nella scheda dell'apparato, che la lettura SNMP usa quando l'apparato non
    /// dice il suo (le console UniFi rispondono come un Linux qualunque): una riga di testo
    /// stampabile, al massimo 120 caratteri. Vuoto se la pagina non lo manda.
    /// </summary>
    public static string ModelHint(string? text)
    {
        string line = new([.. (text ?? string.Empty).Where(ch => !char.IsControl(ch))]);
        line = line.Trim();
        return line.Length > 120 ? line[..120] : line;
    }

    /// <summary>
    /// Le console della mappa che la pagina manda con una lettura in «Automatico»: gli apparati che
    /// si leggono con un accesso API, col nome dell'accesso e il loro indirizzo. Al massimo quattro,
    /// testi brevi, un indirizzo senza spazi; il resto si ignora. Servono solo agli accessi UniFi
    /// delle Impostazioni senza l'indirizzo della console (la console e' l'apparato che li usa).
    /// </summary>
    public static IReadOnlyList<(string Access, string Host)> Consoles(System.Text.Json.Nodes.JsonNode? value)
    {
        List<(string Access, string Host)> found = [];
        if (value is not System.Text.Json.Nodes.JsonArray list)
        {
            return found;
        }

        foreach (System.Text.Json.Nodes.JsonObject one in list.Take(16).OfType<System.Text.Json.Nodes.JsonObject>())
        {
            string access = TextOf(one["access"]);
            string host = TextOf(one["host"]);
            if (access.Length is 0 or > 64 || access.Any(char.IsControl)
                || host.Length is 0 or > 253 || host.Any(ch => char.IsWhiteSpace(ch) || char.IsControl(ch))
                || found.Any(seen => string.Equals(seen.Access, access, StringComparison.OrdinalIgnoreCase) && string.Equals(seen.Host, host, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            found.Add((access, host));
            if (found.Count == 4)
            {
                break;
            }
        }

        return found;
    }

    private static string TextOf(System.Text.Json.Nodes.JsonNode? node) =>
        node is System.Text.Json.Nodes.JsonValue value && value.TryGetValue(out string? text) ? (text ?? string.Empty).Trim() : string.Empty;

    /// <summary>
    /// La sottorete di una zona che la mappa chiede di analizzare: solo un IPv4 con il suo
    /// prefisso, da /16 (65.536 indirizzi) a /32. Il resto (nomi, intervalli scritti a mano,
    /// reti enormi) si analizza dalla pagina Rete.
    /// </summary>
    public static bool IsSubnet(string? text)
    {
        string[] parts = (text ?? string.Empty).Trim().Split('/');

        return parts.Length == 2
            && System.Net.IPAddress.TryParse(parts[0], out System.Net.IPAddress? address)
            && address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork
            && parts[0].Count(ch => ch == '.') == 3
            && int.TryParse(parts[1], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int prefix)
            && prefix is >= 16 and <= 32;
    }

    /// <summary>
    /// L'URL pubblico scritto nella scheda di un apparato esposto, se si puo' aprire: solo una pagina
    /// web (http o https; senza schema vale https) con un nome o un indirizzo, senza nome utente o
    /// password dentro. Null altrimenti: la pagina della mappa chiede, l'app decide.
    /// </summary>
    public static Uri? PublicUrl(string? written)
    {
        string text = (written ?? string.Empty).Trim();

        if (text.Length is 0 or > 2048 || text.Any(char.IsWhiteSpace) || text.StartsWith("mailto:", StringComparison.OrdinalIgnoreCase)
            || DuckNote.Notes.Links.WebAddress.Parse(text.Contains("://", StringComparison.Ordinal) ? text : "https://" + text) is not { } address
            || address.Scheme is not ("http" or "https") || address.Host.Length == 0 || address.UserInfo.Length > 0)
        {
            return null;
        }

        return address;
    }

    /// <summary>Quello che si apre su un host, dalle porte aperte che la scansione ha trovato.</summary>
    private static IReadOnlyList<HostDoor> Doors(HostRow row) =>
        HostDoors.For(row.IP.Length > 0 ? row.IP : row.NoteKey, row.OpenPorts, OperatingSystem.IsMacOS());

    /// <summary>
    /// L'apertura chiesta dalla mappa per un host (tipo e nome, come li ha ricevuti), ricalcolata
    /// dalla tabella: null se l'host non c'e' o non ha quell'apertura. Cosi' la pagina puo' solo
    /// scegliere fra le aperture che l'app stessa ha trovato.
    /// </summary>
    public static HostDoor? Door(ScanSession session, string host, string kind, string label)
    {
        string wanted = host.Trim();
        HostRow? row = session.Rows.FirstOrDefault(one =>
            string.Equals(one.Shown, wanted, StringComparison.OrdinalIgnoreCase)
            || string.Equals(one.IP, wanted, StringComparison.OrdinalIgnoreCase)
            || string.Equals(one.NoteKey, wanted, StringComparison.OrdinalIgnoreCase));

        if (row is null)
        {
            return null;
        }

        IReadOnlyList<HostDoor> doors = Doors(row);
        return doors.FirstOrDefault(door => door.Kind == kind && door.Label == label) ?? doors.FirstOrDefault(door => door.Kind == kind);
    }

    /// <summary>Perche' una lettura non e' riuscita, detto per chi deve sistemarla (vuoto se e' riuscita).</summary>
    public static string ErrorText(string host, SnmpReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        string api = report.Source == DuckNote.Scan.Api.ApiAccess.MikroTik ? "MikroTik" : "UniFi";
        bool viaApi = report.Source != "snmp";
        return report.Error switch
        {
            null => string.Empty,
            SnmpReport.NotLocal when viaApi => L.F($"API {api} solo verso la rete locale: l'apparato o la console non hanno un indirizzo privato."),
            SnmpReport.TooSlow when viaApi => L.F($"L'API {api} ci ha messo troppo a rispondere."),
            SnmpReport.NoAnswer when viaApi => L.F($"L'API {api} non risponde: la porta HTTPS è chiusa o l'indirizzo della console è sbagliato."),
            SnmpReport.ApiKey => report.Source == DuckNote.Scan.Api.ApiAccess.MikroTik
                ? L.T("API MikroTik: utente o password non accettati (nell'accesso, nelle Impostazioni).")
                : L.T("API UniFi: la chiave non è accettata. Creala in UniFi Network, Impostazioni › Control Plane › Integrations, e scrivila nell'accesso."),
            SnmpReport.ApiMissing => report.Source == DuckNote.Scan.Api.ApiAccess.MikroTik
                ? L.T("API MikroTik: niente REST a questo indirizzo (serve RouterOS 7 con il servizio www-ssl acceso).")
                : L.T("API UniFi: a questo indirizzo non c'è una console UniFi che risponde (serve UniFi Network 9 o successivo)."),
            SnmpReport.ApiCertificate => L.F($"API {api}: il certificato non è più quello della prima volta. Se l'hai rinnovato tu, «Dimentica il certificato» nell'accesso, nelle Impostazioni."),
            SnmpReport.ApiDevice => L.T("La console UniFi non ha un apparato con questo indirizzo: controlla l'indirizzo della console nell'accesso."),
            SnmpReport.ApiDriveKey => L.T("L'UNAS risponde, ma non accetta questa chiave: è di un'altra console. Creane una sull'UNAS (in UniFi OS, Integrations) e mettila in un accesso API UniFi con l'indirizzo dell'UNAS."),
            SnmpReport.ApiSite => L.T("Il sito scritto nell'accesso non c'è sulla console UniFi."),
            SnmpReport.NotLocal => L.F($"SNMP solo verso la rete locale: «{host}» non è un indirizzo privato."),
            SnmpReport.TooSlow => L.T("La lettura SNMP ci ha messo troppo ed è stata interrotta."),
            SnmpReport.V3User => L.T("SNMPv3: l'apparato non conosce questo utente. Controlla il nome nelle Impostazioni."),
            SnmpReport.V3None => L.T("SNMPv3 senza utente: scrivilo nelle Impostazioni › Accessi, SNMP predefinito, o scegli sulla scheda un accesso SNMPv3."),
            SnmpReport.V3Auth => L.T("SNMPv3: la password o il tipo di autenticazione non tornano (sugli apparati UniFi è SHA)."),
            SnmpReport.V3Priv => L.T("SNMPv3: la cifratura non torna, tipo o password (sugli apparati UniFi è AES-128 con la stessa password)."),
            SnmpReport.V3Level => L.T("SNMPv3: l'utente sull'apparato vuole un altro livello di sicurezza (con o senza cifratura)."),
            SnmpReport.V3Context => L.T("SNMPv3: il contesto scritto nelle Impostazioni non c'è sull'apparato."),
            SnmpReport.V3Time => L.T("SNMPv3: l'orologio dell'apparato non si riesce ad allineare."),
            SnmpReport.V3Access => L.T("SNMPv3: l'utente c'è ma non ha il permesso di leggere (la vista sull'apparato non lo include)."),
            _ => L.T("Nessuna risposta SNMP: controlla che SNMP sia acceso sull'apparato e la community (o l'utente v3) nel suo accesso o nelle Impostazioni.")
        };
    }

    /// <summary>Un consiglio su una lettura riuscita, gia' scritto per chi legge (vuoto se non ce n'e').</summary>
    public static string HintText(SnmpReport report)
    {
        ArgumentNullException.ThrowIfNull(report);
        return report.Hint switch
        {
            SnmpReport.HintDriveKey => L.T("I dischi di un UNAS li dice solo l'UNAS: crea una chiave sull'UNAS (in UniFi OS, Integrations) e scegli qui un accesso API UniFi con quella chiave."),
            SnmpReport.HintConsole => L.T("Non risponde in SNMP: l'ha letto la console UniFi, con le porte e l'uplink che conosce lei."),
            _ => string.Empty
        };
    }

    /// <summary>
    /// L'esito della prova di un accesso (il tasto «Prova» delle Impostazioni) in una riga: chi ha
    /// risposto, come, cosa si e' visto; o perche' non va.
    /// </summary>
    public static (bool Ok, string Text) TestText(string host, AccessTest test)
    {
        ArgumentNullException.ThrowIfNull(test);
        SnmpReport report = test.Report;
        if (!report.Ok)
        {
            return (false, ErrorText(host, report));
        }

        System.Globalization.CultureInfo culture = System.Globalization.CultureInfo.CurrentCulture;
        string devices = test.Devices == 1 ? L.T("1 apparato") : L.F(culture, $"{test.Devices} apparati");
        string site = test.Site.Length > 0 ? L.F($" nel sito «{test.Site}»") : string.Empty;
        if (report.Source == DuckNote.Scan.Api.ApiAccess.UniFi && !test.Found)
        {
            return (true, test.Console
                ? L.F($"La console UniFi risponde: {devices}{site}.")
                : L.F($"La console UniFi risponde ({devices}{site}), ma nessuno ha l'indirizzo {report.Address}: prova con quello di un suo apparato."));
        }

        string how = report.Source switch
        {
            DuckNote.Scan.Api.ApiAccess.UniFi => L.T("l'API UniFi"),
            DuckNote.Scan.Api.ApiAccess.MikroTik => L.T("l'API MikroTik"),
            _ => report.Version switch { SnmpPdu.Version1 => "SNMP v1", SnmpPdu.Version3 => "SNMPv3", _ => "SNMP v2c" }
        };

        string name = report.Name.Length > 0 ? report.Name : report.Address;
        List<string> parts = [L.F($"{name} risponde con {how}")];
        string model = report.Model.Length == 0 ? report.Vendor
            : report.Vendor.Length == 0 || report.Model.StartsWith(report.Vendor, StringComparison.OrdinalIgnoreCase) ? report.Model
            : $"{report.Vendor} {report.Model}";
        if (model.Length > 0)
        {
            parts.Add(model);
        }

        if (report.Ports.Count > 0)
        {
            parts.Add(report.Ports.Count == 1 ? L.T("1 porta") : L.F(culture, $"{report.Ports.Count} porte"));
        }

        // gli alloggiamenti vuoti (l'UNAS li dice) non sono dischi
        int disks = report.Disks.Count(one => one.State != "empty");
        if (disks > 0)
        {
            parts.Add(disks == 1 ? L.T("1 disco") : L.F(culture, $"{disks} dischi"));
        }

        if (report.Source == DuckNote.Scan.Api.ApiAccess.UniFi && test.Devices > 0)
        {
            parts.Add(L.F($"{devices} sulla console{site}"));
        }

        return (true, string.Join(" · ", parts) + ".");
    }

    /// <summary>
    /// Una lettura SNMP com'e' per la pagina (dm.snmp): chi e' l'apparato (marca, modello,
    /// seriale, firmware, tipo), le prese del pannello, le interfacce col traffico, le VLAN, i
    /// vicini LLDP/CDP, i MAC imparati su ogni interfaccia, la tabella ARP, l'UPS. La community
    /// e le credenziali v3 non ci sono mai. error: perche' non c'e' niente, gia' scritto per chi legge.
    /// </summary>
    public static Dictionary<string, object?> Snmp(string host, SnmpReport report)
    {
        string api = report.Source == DuckNote.Scan.Api.ApiAccess.MikroTik ? "MikroTik" : "UniFi";
        bool viaApi = report.Source != "snmp";
        string error = ErrorText(host, report);

        // i MAC per interfaccia e l'ARP per indirizzo: le chiavi non si ripetono migliaia di volte
        Dictionary<string, List<string>> macs = new(StringComparer.Ordinal);
        foreach (SnmpMacEntry entry in report.Macs)
        {
            string key = entry.IfIndex.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!macs.TryGetValue(key, out List<string>? list))
            {
                macs[key] = list = [];
            }

            if (!list.Contains(entry.Mac, StringComparer.Ordinal))
            {
                list.Add(entry.Mac);
            }
        }

        Dictionary<string, string> arp = new(StringComparer.Ordinal);
        foreach (SnmpArpEntry entry in report.Arp)
        {
            arp.TryAdd(entry.Ip, entry.Mac);
        }

        return new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["ok"] = report.Ok,
            ["error"] = error,
            // il perche' in breve (noanswer, notlocal...), per i consigli della pagina
            ["failure"] = report.Ok ? string.Empty : report.Error ?? string.Empty,
            ["at"] = report.TakenAt.ToUnixTimeMilliseconds(),
            ["address"] = report.Address,
            ["name"] = report.Name,
            ["description"] = report.Description,
            ["location"] = report.Location,
            ["uptime"] = report.Uptime is { } uptime ? (long)uptime.TotalSeconds : null,
            ["version"] = viaApi ? $"API {api}" : report.Version switch { SnmpPdu.Version1 => "v1", SnmpPdu.Version3 => "v3", _ => "v2c" },
            ["source"] = report.Source,
            ["access"] = report.Access,
            ["window"] = Math.Round(report.RateSeconds),
            ["errorWindow"] = Math.Round(report.ErrorSeconds),
            ["rebooted"] = report.Rebooted,
            ["vendor"] = report.Vendor,
            ["model"] = report.Model,
            ["serial"] = report.Serial,
            ["firmware"] = report.Firmware,
            ["kind"] = report.Kind,
            ["capabilities"] = report.Capabilities.ToList(),
            ["ports"] = report.Ports.Select(port => new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["index"] = port.IfIndex,
                ["kind"] = port.Kind,
                ["number"] = port.Number,
                ["label"] = port.Label,
                ["role"] = port.Role,
                ["poe"] = port.Poe,
                ["powered"] = port.Powered
            }).ToList(),
            ["portsFrom"] = report.PortsFrom,
            ["vlans"] = report.Vlans.Select(vlan => new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["id"] = vlan.Id,
                ["name"] = vlan.Name
            }).ToList(),
            ["portVlans"] = report.PortVlans.ToDictionary(
                port => port.IfIndex.ToString(System.Globalization.CultureInfo.InvariantCulture),
                port => new Dictionary<string, object>(StringComparer.Ordinal) { ["untagged"] = port.Untagged, ["tagged"] = port.Tagged.ToList() },
                StringComparer.Ordinal),
            ["ups"] = report.Ups is { } ups ? new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["vendor"] = ups.Vendor,
                ["model"] = ups.Model,
                ["firmware"] = ups.Firmware,
                ["va"] = ups.VoltAmps,
                ["charge"] = ups.Charge,
                ["minutes"] = ups.Minutes,
                ["onBattery"] = ups.OnBattery,
                ["load"] = ups.Load,
                ["battery"] = ups.Battery,
                ["replace"] = ups.Replace,
                ["source"] = ups.Source,
                ["celsius"] = ups.Celsius,
                ["inputVolts"] = ups.InputVolts,
                ["outputVolts"] = ups.OutputVolts,
                ["watts"] = ups.Watts,
                ["secondsOnBattery"] = ups.SecondsOnBattery,
                ["test"] = ups.Test,
                ["alarms"] = ups.Alarms.ToList()
            } : null,
            ["interfaces"] = report.Interfaces.Select(one => new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["index"] = one.Index,
                ["name"] = one.Name,
                ["descr"] = one.Description,
                ["alias"] = one.Alias,
                ["type"] = one.Type,
                ["speed"] = one.SpeedMbps,
                ["mac"] = one.Mac,
                ["up"] = one.IsUp,
                ["inBps"] = one.InBps is { } inBps ? Math.Round(inBps) : null,
                ["outBps"] = one.OutBps is { } outBps ? Math.Round(outBps) : null,
                // lo stato della porta: ifOperStatus com'e' (1 su, 2 giu', 6 manca il modulo...), accesa o
                // spenta da chi gestisce l'apparato, da quanti secondi e' cosi', gli errori, il duplex
                ["status"] = one.Status,
                ["admin"] = one.Admin,
                ["since"] = one.Since is { } since ? (long)since.TotalSeconds : null,
                ["inErrors"] = one.InErrors,
                ["outErrors"] = one.OutErrors,
                ["newInErrors"] = one.NewInErrors,
                ["newOutErrors"] = one.NewOutErrors,
                ["duplex"] = one.Duplex,
                // gli scarti (code piene), se e' caduta e tornata dalla lettura di prima, il PoE, lo Spanning Tree
                ["inDiscards"] = one.InDiscards,
                ["outDiscards"] = one.OutDiscards,
                ["newInDiscards"] = one.NewInDiscards,
                ["newOutDiscards"] = one.NewOutDiscards,
                ["flapped"] = one.Flapped,
                ["poe"] = one.Poe,
                ["poeWatts"] = one.PoeWatts,
                ["stp"] = one.Stp,
                // quanto regge la porta, quanto offre l'altro capo, a quanto l'ha fermata chi la gestisce (0: non si sa)
                ["maxSpeed"] = one.MaxSpeedMbps,
                ["peerMax"] = one.PeerMaxSpeedMbps,
                ["limit"] = one.LimitMbps
            }).ToList(),
            // la salute: CPU e memoria in %, i sensori, il budget PoE, i cambi di topologia dello Spanning Tree
            ["health"] = report.Health is { } health ? new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["cpu"] = health.Cpu,
                ["memory"] = health.Memory,
                ["memoryBytes"] = health.MemoryBytes,
                ["sensors"] = health.Sensors.Select(sensor => new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["kind"] = sensor.Kind,
                    ["name"] = sensor.Name,
                    ["value"] = sensor.Value,
                    ["unit"] = sensor.Unit,
                    ["state"] = sensor.State,
                    ["high"] = sensor.High
                }).ToList(),
                ["poe"] = health.Poe is { } poe ? new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["budget"] = poe.BudgetWatts,
                    ["used"] = poe.UsedWatts,
                    ["state"] = poe.State
                } : null,
                ["topologyChanges"] = health.TopologyChanges,
                ["newTopologyChanges"] = health.NewTopologyChanges,
                ["sinceTopologyChange"] = health.SinceTopologyChange is { } change ? (long)change.TotalSeconds : null
            } : null,
            ["neighbors"] = report.Neighbors.Select(one => new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["ifIndex"] = one.IfIndex,
                ["port"] = one.LocalPort,
                ["protocol"] = one.Protocol,
                ["name"] = one.Name,
                ["mac"] = one.Mac,
                ["address"] = one.Address,
                ["remotePort"] = one.Port,
                ["description"] = one.Description,
                ["capabilities"] = one.Capabilities.ToList(),
                ["vendor"] = one.Vendor,
                ["model"] = one.Model,
                ["serial"] = one.Serial,
                ["firmware"] = one.Firmware
            }).ToList(),
            ["macs"] = macs,
            ["arp"] = arp,
            // i nomi dei client che l'apparato conosce (la console UniFi): danno un nome agli host trovati sulle porte
            ["names"] = report.Names.Take(MostVendors).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal),
            ["disks"] = report.Disks.Select(disk => new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["slot"] = disk.Slot,
                ["name"] = disk.Name,
                ["model"] = disk.Model,
                ["state"] = disk.State,
                ["detail"] = disk.Detail,
                ["kind"] = disk.Kind,
                ["bytes"] = disk.Bytes,
                ["celsius"] = disk.Celsius,
                // i dati SMART che il NAS riassume: la salute, i settori danneggiati, i tentativi, la vita residua, il ruolo
                ["health"] = disk.Health,
                ["badSectors"] = disk.BadSectors,
                ["newBadSectors"] = disk.NewBadSectors,
                ["retries"] = disk.Retries,
                ["newRetries"] = disk.NewRetries,
                ["life"] = disk.Life,
                ["role"] = disk.Role
            }).ToList(),
            ["volumes"] = report.Volumes.Select(volume => new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["name"] = volume.Name,
                ["level"] = volume.Level,
                ["state"] = volume.State,
                ["detail"] = volume.Detail,
                ["bytes"] = volume.Bytes,
                ["free"] = volume.FreeBytes
            }).ToList(),
            ["bays"] = report.Bays,
            // le linee Internet del gateway (API UniFi): disponibilita', latenza, controlli in allarme, avvisi della console
            ["wans"] = report.Wans.Select(wan => new Dictionary<string, object?>(StringComparer.Ordinal)
            {
                ["name"] = wan.Name,
                ["port"] = wan.Port,
                ["up"] = wan.Up,
                ["active"] = wan.Active,
                ["availability"] = wan.Availability,
                ["period"] = wan.PeriodSeconds,
                ["down"] = wan.DownSeconds,
                ["latency"] = wan.LatencyMs,
                ["drops"] = wan.Drops,
                ["alerting"] = wan.Alerting.Select(WanCheck).ToList(),
                ["checks"] = wan.Checks.Select(WanCheck).ToList(),
                ["status"] = wan.Status,
                ["isp"] = wan.Isp,
                ["packetLoss"] = wan.PacketLoss,
                ["highLatency"] = wan.HighLatency,
                ["outages"] = wan.Outages
            }).ToList(),
            ["hint"] = HintText(report)
        };
    }

    private static Dictionary<string, object?> WanCheck(SnmpWanCheck check) => new(StringComparer.Ordinal)
    {
        ["target"] = check.Target,
        ["type"] = check.Type,
        ["availability"] = check.Availability,
        ["latency"] = check.LatencyMs
    };

    /// <summary>
    /// Un passo dell'esplorazione SNMP per la pagina (dm.snmpExplore): da dove si e' partiti (come
    /// l'ha chiesto la pagina), l'indirizzo letto, se e' quello di partenza, quanti letti, in coda e
    /// muti, il nome dell'ultimo e le marche dei MAC che ha visto (per dare un nome agli host
    /// trovati sulle porte). La lettura vera arriva a parte, con dm.snmp.
    /// </summary>
    public static Dictionary<string, object?> ExploreStep(string seed, SnmpExploreStep step, IVendorLookup? vendors = null)
    {
        Dictionary<string, string> names = new(StringComparer.Ordinal);
        if (step.Report is { } report && vendors is not null)
        {
            IEnumerable<string> macs = report.Macs.Select(one => one.Mac).Concat(report.Arp.Select(one => one.Mac)).Concat(report.Neighbors.Select(one => one.Mac));
            foreach (string mac in macs)
            {
                if (names.Count >= MostVendors)
                {
                    break;
                }

                if (mac.Length == 0 || names.ContainsKey(mac))
                {
                    continue;
                }

                string vendor = vendors.Describe(mac).Trim();
                if (vendor.Length > 0)
                {
                    names[mac] = vendor.Length > 60 ? vendor[..60] : vendor;
                }
            }
        }

        return new(StringComparer.Ordinal)
        {
            ["state"] = "running",
            ["seed"] = seed,
            ["address"] = step.Address,
            ["first"] = step.Seed,
            ["done"] = step.Done,
            ["waiting"] = step.Waiting,
            ["silent"] = step.Silent,
            ["name"] = step.Report?.Name ?? string.Empty,
            ["vendors"] = names
        };
    }

    /// <summary>Le marche dei MAC di una lettura, al massimo (una tabella MAC enorme non le manda tutte).</summary>
    private const int MostVendors = 4096;

    /// <summary>
    /// La fine dell'esplorazione: gli indirizzi letti (il primo e' quello di partenza), quanti non
    /// hanno risposto, se ci si e' fermati al limite. "busy" se ce n'era gia' una in corso,
    /// "failed" se non e' potuta partire.
    /// </summary>
    public static Dictionary<string, object?> ExploreDone(string seed, SnmpExploreResult? result, bool failed = false) => new(StringComparer.Ordinal)
    {
        ["state"] = failed ? "failed" : result is null ? "busy" : "done",
        ["seed"] = seed,
        ["address"] = result?.Seed ?? string.Empty,
        ["read"] = result?.Read.ToList() ?? [],
        ["silent"] = result?.Silent ?? 0,
        ["cut"] = result?.Cut ?? false
    };

    /// <summary>
    /// I gruppi della nota per il selettore della libreria: identificativo, nome e monitoraggio.
    /// Quelli con l'interruttore spento non ci sono: i loro host non vanno sulla mappa.
    /// </summary>
    public static List<Dictionary<string, object>> Groups(GroupHosts groups) =>
    [
        .. groups.All.Where(group => group.Monitor).Select(group => new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["id"] = group.Id,
            ["name"] = group.Name,
            ["monitor"] = group.Monitor
        })
    ];
}
