using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Api;

/// <summary>
/// La lettura di un router o switch MikroTik con l'API REST di RouterOS 7 (servizio www-ssl,
/// utente e password): chi e' (identita', scheda, seriale, versione), le interfacce col traffico,
/// le prese del pannello, i vicini (LLDP, CDP, MNDP), la tabella dei MAC del bridge, l'ARP e le
/// VLAN. Lo stesso rapporto di una lettura SNMP.
/// </summary>
public static partial class MikroTikApi
{
    public static async Task<SnmpReport> ReadAsync(
        HttpClient http, string address, string user, string password, string reportAddress, ApiCertificateCheck? check = null, TimeProvider? time = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        time ??= TimeProvider.System;
        string token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"));
        ApiAsker asker = new(http, check, request => request.Headers.Authorization = new AuthenticationHeaderValue("Basic", token));

        async Task<(JsonElement? Json, string? Problem)> AskAsync(string path)
        {
            if (ApiHttp.Base(address, "rest/" + path) is not { } uri)
            {
                return (null, SnmpReport.ApiMissing);
            }

            (int status, JsonElement? json, string? problem) = await asker.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            return status == 200 && json is not null ? (json, null) : (null, problem ?? ApiAsker.Failure(status));
        }

        (JsonElement? identity, string? failure) = await AskAsync("system/identity").ConfigureAwait(false);
        if (identity is not { ValueKind: JsonValueKind.Object } who)
        {
            return new SnmpReport(reportAddress) { Error = failure ?? SnmpReport.ApiMissing, TakenAt = time.GetUtcNow(), Requests = asker.Requests, Source = ApiAccess.MikroTik };
        }

        JsonElement resource = (await AskAsync("system/resource").ConfigureAwait(false)).Json ?? default;
        JsonElement board = (await AskAsync("system/routerboard").ConfigureAwait(false)).Json ?? default;
        List<JsonElement> all = [.. (await AskAsync("interface").ConfigureAwait(false)).Json.Items()];
        List<JsonElement> ethernet = [.. (await AskAsync("interface/ethernet").ConfigureAwait(false)).Json.Items()];
        List<JsonElement> neighbors = [.. (await AskAsync("ip/neighbor").ConfigureAwait(false)).Json.Items()];
        List<JsonElement> arp = [.. (await AskAsync("ip/arp").ConfigureAwait(false)).Json.Items()];
        List<JsonElement> hosts = [.. (await AskAsync("interface/bridge/host").ConfigureAwait(false)).Json.Items()];
        List<JsonElement> vlans = [.. (await AskAsync("interface/vlan").ConfigureAwait(false)).Json.Items()];
        List<JsonElement> bridgeVlans = [.. (await AskAsync("interface/bridge/vlan").ConfigureAwait(false)).Json.Items()];
        List<JsonElement> bridgePorts = [.. (await AskAsync("interface/bridge/port").ConfigureAwait(false)).Json.Items()];
        JsonElement health = (await AskAsync("system/health").ConfigureAwait(false)).Json ?? default;

        SnmpReport report = Build(reportAddress, who, resource, board, all, ethernet, neighbors, arp, hosts, vlans, bridgeVlans, bridgePorts, time.GetUtcNow(), health);
        return report with { Requests = asker.Requests };
    }

    /// <summary>Il rapporto dai JSON di RouterOS: e' la parte che le prove guardano senza rete.</summary>
    public static SnmpReport Build(
        string address,
        JsonElement identity,
        JsonElement resource,
        JsonElement board,
        IReadOnlyList<JsonElement> interfaces,
        IReadOnlyList<JsonElement> ethernet,
        IReadOnlyList<JsonElement> neighbors,
        IReadOnlyList<JsonElement> arp,
        IReadOnlyList<JsonElement> hosts,
        IReadOnlyList<JsonElement> vlans,
        IReadOnlyList<JsonElement> bridgeVlans,
        IReadOnlyList<JsonElement> bridgePorts,
        DateTimeOffset at,
        JsonElement health = default)
    {
        // gli indici: quello di RouterOS (".id" = "*1A" e' 26), o uno nuovo dopo l'ultimo
        Dictionary<string, int> indexByName = new(StringComparer.Ordinal);
        List<SnmpInterface> list = [];
        int next = 100000;
        Dictionary<string, JsonElement> ethernetByName = new(StringComparer.Ordinal);
        foreach (JsonElement one in ethernet)
        {
            ethernetByName.TryAdd(one.Text("name"), one);
        }

        foreach (JsonElement one in interfaces)
        {
            string name = one.Text("name");
            if (name.Length == 0 || indexByName.ContainsKey(name))
            {
                continue;
            }

            string id = one.Text(".id").TrimStart('*');
            int index = int.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int parsed) && parsed > 0 ? parsed : ++next;
            indexByName[name] = index;
            string type = one.Text("type");
            ethernetByName.TryGetValue(name, out JsonElement port);
            long speed = port.ValueKind == JsonValueKind.Object ? Speed(port.Text("speed")) : 0;
            bool running = one.Flag("running") && !one.Flag("disabled");
            list.Add(new SnmpInterface(
                index,
                name,
                one.Text("default-name") is { Length: > 0 } original && original != name ? original : string.Empty,
                one.Text("comment"),
                TypeOf(type),
                speed,
                ApiJson.Mac(one.Text("mac-address")),
                running ? 1 : 2,
                (ulong)Math.Max(0, one.Number("rx-byte")),
                (ulong)Math.Max(0, one.Number("tx-byte")),
                true)
            {
                // spenta su RouterOS ("disabled"), e gli errori contati dall'interfaccia
                Admin = one.Get("disabled") is null ? 0 : (one.Flag("disabled") ? 2 : 1),
                InErrors = one.Get("rx-error") is null ? null : (ulong)Math.Max(0, one.Number("rx-error")),
                OutErrors = one.Get("tx-error") is null ? null : (ulong)Math.Max(0, one.Number("tx-error")),
                InDiscards = one.Get("rx-drop") is null ? null : (ulong)Math.Max(0, one.Number("rx-drop")),
                OutDiscards = one.Get("tx-drop") is null ? null : (ulong)Math.Max(0, one.Number("tx-drop")),
                LinkDowns = one.Get("link-downs") is null ? null : Math.Max(0, one.Number("link-downs")),
                // la velocita' fissata su RouterOS (negoziazione spenta). Quella negoziata la dice solo
                // "monitor", che e' un comando: DuckNote non lo manda
                LimitMbps = port.ValueKind == JsonValueKind.Object && port.Get("auto-negotiation") is not null && !port.Flag("auto-negotiation") ? speed : 0
            });
        }

        // le prese del pannello: le ethernet col loro nome di fabbrica (ether1, sfp-sfpplus1, combo1, qsfp28-1-1)
        List<(int Index, bool Cage, int Order, string Name)> physical = [];
        foreach (JsonElement one in ethernet)
        {
            string name = one.Text("name");
            string original = one.Text("default-name") is { Length: > 0 } fabric ? fabric : name;
            if (!indexByName.TryGetValue(name, out int index))
            {
                continue;
            }

            Match match = PortName().Match(original);
            if (!match.Success)
            {
                continue;
            }

            bool cage = !match.Groups["kind"].Value.StartsWith("ether", StringComparison.OrdinalIgnoreCase)
                && !match.Groups["kind"].Value.StartsWith("combo", StringComparison.OrdinalIgnoreCase);
            int order = int.TryParse(match.Groups["n"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 0;
            int sub = int.TryParse(match.Groups["m"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int m) ? m : 0;
            physical.Add((index, cage, (order * 100) + sub, name));
        }

        List<SnmpPort> ports = [];
        int copper = 0;
        int sfp = 0;
        foreach ((int index, bool cage, _, _) in physical.OrderBy(one => one.Cage).ThenBy(one => one.Order))
        {
            ports.Add(new SnmpPort(index, cage ? "sfp" : "rj45", cage ? ++sfp : ++copper, string.Empty));
        }

        int IndexOf(string? names)
        {
            // "ether2,bridge": la porta e poi il bridge
            foreach (string name in (names ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (indexByName.TryGetValue(name, out int index))
                {
                    return index;
                }
            }

            return 0;
        }

        List<SnmpNeighbor> seen = [];
        foreach (JsonElement one in neighbors)
        {
            string local = one.Text("interface").Split(',')[0].Trim();
            string by = one.Text("discovered-by");
            string protocol = by.Contains("lldp", StringComparison.OrdinalIgnoreCase) ? "lldp" : by.Contains("cdp", StringComparison.OrdinalIgnoreCase) ? "cdp" : "mndp";
            string neighborAddress = ApiJson.Ip(one.Text("address4")) is { Length: > 0 } four ? four : ApiJson.Ip(one.Text("address"));
            List<string> capabilities = [];
            foreach (string capability in (one.Text("system-caps-enabled") is { Length: > 0 } enabled ? enabled : one.Text("system-caps")).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string kind = capability switch { "wlan-ap" => "ap", "telephone" => "phone", "station-only" => "station", _ => capability };
                if (!capabilities.Contains(kind))
                {
                    capabilities.Add(kind);
                }
            }

            seen.Add(new SnmpNeighbor(IndexOf(one.Text("interface")), local, protocol, one.Text("identity"), ApiJson.Mac(one.Text("mac-address")), neighborAddress,
                one.Text("interface-name"), one.Text("system-description") is { Length: > 0 } description ? description : one.Text("platform"))
            {
                Capabilities = capabilities,
                Vendor = one.Text("platform") == "MikroTik" ? "MikroTik" : string.Empty,
                Model = one.Text("board"),
                Firmware = one.Text("version")
            });
        }

        List<SnmpMacEntry> macs = [];
        foreach (JsonElement one in hosts)
        {
            string mac = ApiJson.Mac(one.Text("mac-address"));
            if (mac.Length == 0 || one.Flag("local"))
            {
                continue;
            }

            macs.Add(new SnmpMacEntry(mac, IndexOf(one.Text("on-interface")), (int)one.Number("vid")));
        }

        List<SnmpArpEntry> table = [];
        foreach (JsonElement one in arp)
        {
            string ip = ApiJson.Ip(one.Text("address"));
            string mac = ApiJson.Mac(one.Text("mac-address"));
            if (ip.Length > 0 && mac.Length > 0 && !one.Flag("invalid"))
            {
                table.Add(new SnmpArpEntry(ip, mac, IndexOf(one.Text("interface"))));
            }
        }

        // le VLAN: le interfacce vlan e quelle del filtro del bridge; per porta la PVID e le etichettate
        Dictionary<int, string> named = [];
        foreach (JsonElement one in vlans)
        {
            int id = (int)one.Number("vlan-id");
            if (id is >= 1 and <= 4094 && !named.ContainsKey(id))
            {
                named[id] = one.Text("name");
            }
        }

        Dictionary<int, (int Untagged, SortedSet<int> Tagged)> perPort = [];
        foreach (JsonElement one in bridgePorts)
        {
            int index = IndexOf(one.Text("interface"));
            int pvid = (int)one.Number("pvid");
            if (index > 0 && pvid is >= 1 and <= 4094)
            {
                perPort[index] = (pvid, perPort.TryGetValue(index, out var known) ? known.Tagged : []);
            }
        }

        foreach (JsonElement one in bridgeVlans)
        {
            List<int> ids = Ids(one.Text("vlan-ids"));
            foreach (int id in ids)
            {
                named.TryAdd(id, string.Empty);
            }

            string tagged = one.Text("current-tagged") is { Length: > 0 } current ? current : one.Text("tagged");
            foreach (string name in tagged.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (indexByName.TryGetValue(name, out int index))
                {
                    (int untagged, SortedSet<int> set) = perPort.TryGetValue(index, out var known) ? known : (0, []);
                    set.UnionWith(ids);
                    perPort[index] = (untagged, set);
                }
            }
        }

        string model = board.ValueKind == JsonValueKind.Object && board.Text("model") is { Length: > 0 } routerboard ? routerboard
            : resource.ValueKind == JsonValueKind.Object ? resource.Text("board-name") : string.Empty;
        string version = resource.ValueKind == JsonValueKind.Object ? resource.Text("version") : string.Empty;
        string firmware = version.Split(' ')[0];

        return new SnmpReport(address)
        {
            TakenAt = at,
            Name = identity.Text("name"),
            Description = $"RouterOS {version} {model}".Trim(),
            Uptime = resource.ValueKind == JsonValueKind.Object ? Uptime(resource.Text("uptime")) : null,
            Vendor = "MikroTik",
            Model = model,
            Serial = board.ValueKind == JsonValueKind.Object ? board.Text("serial-number") : string.Empty,
            Firmware = firmware.Length > 0 ? $"RouterOS {firmware}" : string.Empty,
            Kind = KindOf(model, list),
            Capabilities = KindOf(model, list) switch { "switch" => ["bridge"], "ap" => ["ap", "bridge"], _ => ["router", "bridge"] },
            Ports = ports,
            PortsFrom = "api",
            Vlans = [.. named.OrderBy(pair => pair.Key).Select(pair => new SnmpVlan(pair.Key, pair.Value))],
            PortVlans = [.. perPort.OrderBy(pair => pair.Key).Select(pair => new SnmpPortVlan(pair.Key, pair.Value.Untagged, [.. pair.Value.Tagged]))],
            Interfaces = list,
            Neighbors = seen,
            Macs = macs,
            Arp = table,
            Health = HealthOf(resource, health),
            Source = ApiAccess.MikroTik
        };
    }

    /// <summary>
    /// La salute di RouterOS: CPU e memoria da /system/resource, i sensori da /system/health
    /// (RouterOS 7: un elenco di nome, valore e unita'; RouterOS 6: un oggetto coi valori).
    /// </summary>
    public static SnmpHealth? HealthOf(JsonElement resource, JsonElement health)
    {
        int? cpu = null;
        int? memory = null;
        long bytes = 0;
        if (resource.ValueKind == JsonValueKind.Object)
        {
            cpu = resource.Get("cpu-load") is null ? null : (int)Math.Clamp(resource.Number("cpu-load"), 0, 100);
            long total = resource.Number("total-memory");
            if (total > 0 && resource.Get("free-memory") is not null)
            {
                bytes = total;
                memory = (int)Math.Clamp(Math.Round(100.0 * (total - resource.Number("free-memory")) / total), 0, 100);
            }
        }

        List<SnmpSensor> sensors = [];
        void Add(string name, string type, JsonElement row, string field)
        {
            string text = row.Text(field);
            string unit = type.ToUpperInvariant() switch
            {
                "C" or "°C" => "°C",
                "RPM" => "rpm",
                "V" => "V",
                "A" => "A",
                "W" => "W",
                _ => name.Contains("temperature", StringComparison.OrdinalIgnoreCase) ? "°C"
                    : name.Contains("speed", StringComparison.OrdinalIgnoreCase) ? "rpm"
                    : name.Contains("voltage", StringComparison.OrdinalIgnoreCase) ? "V"
                    : name.Contains("current", StringComparison.OrdinalIgnoreCase) ? "A"
                    : name.Contains("power", StringComparison.OrdinalIgnoreCase) && !name.Contains("state", StringComparison.OrdinalIgnoreCase) ? "W"
                    : string.Empty
            };
            string kind = unit switch { "°C" => "temperature", "rpm" => "fan", "V" => "voltage", "A" => "current", "W" => "watts", _ => string.Empty };
            if (kind.Length > 0 && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) && double.IsFinite(value))
            {
                sensors.Add(new SnmpSensor(kind, name, Math.Round(value, 1), unit, string.Empty));
            }
            else if (unit.Length == 0 && (text.Equals("ok", StringComparison.OrdinalIgnoreCase) || text.Equals("fail", StringComparison.OrdinalIgnoreCase)))
            {
                // "psu1-state: ok", "fan-state: fail": lo stato di un alimentatore o di una ventola
                string what = name.Contains("fan", StringComparison.OrdinalIgnoreCase) ? "fan" : name.Contains("psu", StringComparison.OrdinalIgnoreCase) ? "power" : "system";
                sensors.Add(new SnmpSensor(what, name, null, string.Empty, text.Equals("ok", StringComparison.OrdinalIgnoreCase) ? "ok" : "failed"));
            }
        }

        if (health.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement row in health.EnumerateArray())
            {
                if (row.Text("name") is { Length: > 0 } name)
                {
                    Add(name, row.Text("type"), row, "value");
                }
            }
        }
        else if (health.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty property in health.EnumerateObject())
            {
                if (!property.Name.StartsWith('.'))
                {
                    Add(property.Name, string.Empty, health, property.Name);
                }
            }
        }

        SnmpHealth found = new() { Cpu = cpu, Memory = memory, MemoryBytes = bytes, Sensors = [.. sensors.Take(SnmpTopology.MostSensors)] };
        return found.IsEmpty ? null : found;
    }

    /// <summary>Che apparato e': i CRS e i CSS sono switch, i cAP e i wAP access point, il resto router.</summary>
    private static string KindOf(string model, IReadOnlyList<SnmpInterface> interfaces)
    {
        string name = model.ToUpperInvariant();
        if (name.StartsWith("CRS", StringComparison.Ordinal) || name.StartsWith("CSS", StringComparison.Ordinal))
        {
            return "switch";
        }

        return name.StartsWith("CAP", StringComparison.Ordinal) || name.StartsWith("WAP", StringComparison.Ordinal) ? "ap" : "router";
    }

    private static int TypeOf(string type) => type switch
    {
        "ether" => 6,
        "bridge" => 209,
        "vlan" => 135,
        "wlan" or "wifi" or "wifiwave2" or "cap" => 71,
        "bond" => 161,
        "pppoe-out" or "pppoe-in" or "ppp-out" => 23,
        "loopback" => 24,
        "wg" or "eoip" or "gre-tunnel" or "ipip-tunnel" or "l2tp-out" or "sstp-out" or "ovpn-out" or "vxlan" => 131,
        _ => 1
    };

    /// <summary>"1Gbps", "10Gbps", "100Mbps", "1G-baseT-full", "10G-baseSR-LR", "2.5G-baseT": in Mbit/s; 0 se non si capisce.</summary>
    public static long Speed(string? text)
    {
        Match match = SpeedText().Match(text ?? string.Empty);
        if (!match.Success || !double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
        {
            return 0;
        }

        return (long)Math.Round(match.Groups[2].Value.ToUpperInvariant() == "G" ? value * 1000 : value);
    }

    /// <summary>"1w2d3h4m5s", "3h4m", "45s": il tempo; null se non si capisce.</summary>
    public static TimeSpan? Uptime(string? text)
    {
        MatchCollection parts = UptimePart().Matches(text ?? string.Empty);
        if (parts.Count == 0)
        {
            return null;
        }

        double seconds = 0;
        foreach (Match part in parts)
        {
            double value = double.Parse(part.Groups[1].Value, CultureInfo.InvariantCulture);
            seconds += part.Groups[2].Value switch { "w" => value * 604800, "d" => value * 86400, "h" => value * 3600, "m" => value * 60, _ => value };
        }

        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>"10", "10,20", "100-103": i numeri delle VLAN (al massimo 512).</summary>
    public static List<int> Ids(string? text)
    {
        List<int> ids = [];
        foreach (string piece in (text ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string[] range = piece.Split('-', 2);
            if (int.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out int from)
                && int.TryParse(range.Length > 1 ? range[1] : range[0], NumberStyles.None, CultureInfo.InvariantCulture, out int to))
            {
                for (int id = Math.Max(1, from); id <= Math.Min(4094, to) && ids.Count < 512; id++)
                {
                    if (!ids.Contains(id))
                    {
                        ids.Add(id);
                    }
                }
            }
        }

        return ids;
    }

    [GeneratedRegex(@"^(?<kind>ether|combo|sfp-sfpplus|sfp28-|sfpplus|sfp|qsfpplus|qsfp28-|qsfp)(?<n>\d+)(?:-(?<m>\d+))?$", RegexOptions.IgnoreCase)]
    private static partial Regex PortName();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*([GM])", RegexOptions.IgnoreCase)]
    private static partial Regex SpeedText();

    [GeneratedRegex(@"(\d+(?:\.\d+)?)([wdhms])")]
    private static partial Regex UptimePart();
}
