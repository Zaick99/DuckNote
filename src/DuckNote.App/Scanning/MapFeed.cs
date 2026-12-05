using DuckNote.Notes.Groups;
using DuckNote.Notes.Hosts;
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

    /// <summary>
    /// Una lettura SNMP com'e' per la pagina (dm.snmp): chi e' l'apparato, le interfacce col
    /// traffico, i vicini LLDP/CDP, i MAC imparati su ogni interfaccia e la tabella ARP. La
    /// community non c'e' mai. error: perche' non c'e' niente, gia' scritto per chi legge.
    /// </summary>
    public static Dictionary<string, object?> Snmp(string host, SnmpReport report)
    {
        string error = report.Error switch
        {
            null => string.Empty,
            SnmpReport.NotLocal => $"SNMP solo verso la rete locale: «{host}» non è un indirizzo privato.",
            SnmpReport.TooSlow => "La lettura SNMP ci ha messo troppo ed è stata interrotta.",
            _ => "Nessuna risposta SNMP: controlla che SNMP sia acceso sull'apparato e la community nelle Impostazioni."
        };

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
            ["at"] = report.TakenAt.ToUnixTimeMilliseconds(),
            ["address"] = report.Address,
            ["name"] = report.Name,
            ["description"] = report.Description,
            ["location"] = report.Location,
            ["uptime"] = report.Uptime is { } uptime ? (long)uptime.TotalSeconds : null,
            ["version"] = report.Version == SnmpPdu.Version1 ? "v1" : "v2c",
            ["window"] = Math.Round(report.RateSeconds),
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
                ["outBps"] = one.OutBps is { } outBps ? Math.Round(outBps) : null
            }).ToList(),
            ["neighbors"] = report.Neighbors.Select(one => new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["ifIndex"] = one.IfIndex,
                ["port"] = one.LocalPort,
                ["protocol"] = one.Protocol,
                ["name"] = one.Name,
                ["mac"] = one.Mac,
                ["address"] = one.Address,
                ["remotePort"] = one.Port,
                ["description"] = one.Description
            }).ToList(),
            ["macs"] = macs,
            ["arp"] = arp
        };
    }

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
