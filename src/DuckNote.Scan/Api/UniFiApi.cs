using System.Globalization;
using System.Text.Json;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Api;

/// <summary>
/// Quello che una console UniFi ha detto in una lettura: un rapporto per apparato, come quelli di
/// SNMP (porte, radio, client sulle porte, vicini, reti), o perche' niente (Error).
/// </summary>
public sealed record UniFiSnapshot(IReadOnlyList<SnmpReport> Reports)
{
    public string? Error { get; init; }

    /// <summary>Il sito letto (il nome come lo scrive la console).</summary>
    public string Site { get; init; } = string.Empty;

    /// <summary>Anche la lettura classica (uplink, porte dei client, reti) ha risposto.</summary>
    public bool Classic { get; init; }

    /// <summary>La console non ha UniFi Network ma UniFi Drive (un UNAS): il rapporto e' quello dell'UNAS.</summary>
    public bool Drive { get; init; }

    public int Requests { get; init; }

    public DateTimeOffset TakenAt { get; init; }

    public static UniFiSnapshot Failed(string error, int requests, DateTimeOffset at) => new([]) { Error = error, Requests = requests, TakenAt = at };
}

/// <summary>
/// La lettura di una console UniFi (UDM, Cloud Gateway, Cloud Key, Network Server) con la chiave
/// dell'API (Impostazioni di UniFi, Integrations): l'API ufficiale (Network Integration v1) dice
/// gli apparati con porte, PoE e radio, e i client con l'apparato a cui sono collegati; la lettura
/// classica (stat/device, stat/sta, rest/networkconf), se accetta la stessa chiave, aggiunge gli
/// uplink fra gli apparati, la porta di ogni client, il traffico e le reti con le VLAN.
/// </summary>
public static class UniFiApi
{
    public const int MostDevices = 256;
    public const int MostClients = 10000;
    private const int Page = 200;
    private const int Together = 4;

    /// <summary>L'indice delle radio fra le interfacce (1001, 1002...); 1000 e' "Wi-Fi" quando non si sa quale.</summary>
    public const int RadioBase = 1000;

    public static async Task<UniFiSnapshot> ReadAsync(
        HttpClient http, string console, string key, string site = "", ApiCertificateCheck? check = null, TimeProvider? time = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        time ??= TimeProvider.System;
        ApiAsker asker = new(http, check, request => request.Headers.TryAddWithoutValidation("X-API-KEY", key ?? string.Empty));

        // UniFi OS (UDM, Cloud Gateway, Cloud Key G2) mette l'app sotto /proxy/network; il Network Server no
        string prefix = string.Empty;
        JsonElement? sites = null;
        string failure = SnmpReport.ApiMissing;
        foreach (string candidate in new[] { "proxy/network/", string.Empty })
        {
            if (ApiHttp.Base(console, $"{candidate}integration/v1/sites?offset=0&limit={Page}") is not { } uri)
            {
                return UniFiSnapshot.Failed(SnmpReport.ApiMissing, asker.Requests, time.GetUtcNow());
            }

            (int status, JsonElement? json, string? problem) = await asker.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            if (status == 200 && json is { ValueKind: JsonValueKind.Object })
            {
                sites = json;
                prefix = candidate;
                break;
            }

            failure = problem ?? ApiAsker.Failure(status);
            if (failure != SnmpReport.ApiMissing)
            {
                break;
            }
        }

        if (sites is not { } siteDocument)
        {
            // una console senza UniFi Network (un UNAS): i dischi li dice UniFi Drive, con la stessa chiave
            if (failure is SnmpReport.ApiMissing or SnmpReport.ApiKey)
            {
                (SnmpReport? drive, string? driveFailure, int driveRequests) = await UniFiDriveApi.ReadAsync(http, console, key ?? string.Empty, ApiHttp.HostOf(console), check, time, cancellationToken).ConfigureAwait(false);
                if (drive is not null)
                {
                    return new UniFiSnapshot([drive]) { Drive = true, Requests = asker.Requests + driveRequests, TakenAt = time.GetUtcNow() };
                }

                // Drive c'e' ma la chiave no: se la console e' un UNAS, lo si dice proprio (la chiave va creata li')
                if (driveFailure == SnmpReport.ApiKey && UniFiDriveApi.IsUnas(await UniFiDriveApi.ConsoleModelAsync(http, console, check, cancellationToken).ConfigureAwait(false)))
                {
                    return UniFiSnapshot.Failed(SnmpReport.ApiDriveKey, asker.Requests + driveRequests + 1, time.GetUtcNow());
                }

                failure = failure == SnmpReport.ApiMissing && driveFailure is { } other && other != SnmpReport.ApiMissing ? other : failure;
                return UniFiSnapshot.Failed(failure, asker.Requests + driveRequests, time.GetUtcNow());
            }

            return UniFiSnapshot.Failed(failure, asker.Requests, time.GetUtcNow());
        }

        List<JsonElement> siteList = [.. siteDocument.Items("data")];
        string wanted = (site ?? string.Empty).Trim();
        JsonElement? chosen = null;
        foreach (JsonElement one in siteList)
        {
            bool named = wanted.Length > 0 && (Same(one.Text("name"), wanted) || Same(one.Text("internalReference"), wanted) || Same(one.Text("id"), wanted));
            if (named || (wanted.Length == 0 && one.Text("internalReference") == "default"))
            {
                chosen = one;
                break;
            }
        }

        if (chosen is null && wanted.Length == 0 && siteList.Count > 0)
        {
            chosen = siteList[0];
        }

        if (chosen is not { } siteElement || siteElement.Text("id").Length == 0)
        {
            return UniFiSnapshot.Failed(wanted.Length > 0 ? SnmpReport.ApiSite : SnmpReport.ApiMissing, asker.Requests, time.GetUtcNow());
        }

        string siteId = Uri.EscapeDataString(siteElement.Text("id"));
        string reference = siteElement.Text("internalReference") is { Length: > 0 } internalReference ? internalReference : "default";

        (List<JsonElement> list, string? devicesProblem) = await PagesAsync(asker, console, $"{prefix}integration/v1/sites/{siteId}/devices", MostDevices, cancellationToken).ConfigureAwait(false);
        if (devicesProblem is not null)
        {
            return UniFiSnapshot.Failed(devicesProblem, asker.Requests, time.GetUtcNow());
        }

        // i dettagli (porte, radio, firmware), quattro alla volta
        Dictionary<string, JsonElement> details = new(StringComparer.Ordinal);
        using (SemaphoreSlim slots = new(Together, Together))
        {
            List<Task> asks = [];
            foreach (string id in list.Select(one => one.Text("id")).Where(id => id.Length > 0).Distinct(StringComparer.Ordinal))
            {
                asks.Add(DetailAsync(id));
            }

            await Task.WhenAll(asks).ConfigureAwait(false);

            async Task DetailAsync(string id)
            {
                await slots.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (ApiHttp.Base(console, $"{prefix}integration/v1/sites/{siteId}/devices/{Uri.EscapeDataString(id)}") is { } uri
                        && await asker.GetAsync(uri, cancellationToken).ConfigureAwait(false) is (200, { ValueKind: JsonValueKind.Object } detail, _))
                    {
                        lock (details)
                        {
                            details[id] = detail;
                        }
                    }
                }
                finally
                {
                    slots.Release();
                }
            }
        }

        (List<JsonElement> clients, _) = await PagesAsync(asker, console, $"{prefix}integration/v1/sites/{siteId}/clients", MostClients, cancellationToken).ConfigureAwait(false);

        // la lettura classica: se la chiave non basta, o la console e' vecchia, si fa senza
        string classic = $"{prefix}api/s/{Uri.EscapeDataString(reference)}/";
        List<JsonElement>? classicDevices = await ClassicAsync(asker, console, classic + "stat/device", cancellationToken).ConfigureAwait(false);
        List<JsonElement>? classicClients = classicDevices is null ? null : await ClassicAsync(asker, console, classic + "stat/sta", cancellationToken).ConfigureAwait(false);
        List<JsonElement>? networks = classicDevices is null ? null : await ClassicAsync(asker, console, classic + "rest/networkconf", cancellationToken).ConfigureAwait(false);

        // la linea Internet: la salute del sito (wan, www) e, per ogni WAN, gli avvisi recenti della console
        List<JsonElement>? siteHealth = classicDevices is null ? null : await ClassicAsync(asker, console, classic + "stat/health", cancellationToken).ConfigureAwait(false);
        Dictionary<string, JsonElement> isp = new(StringComparer.OrdinalIgnoreCase);
        foreach (string group in classicDevices is null ? [] : WanGroups(classicDevices, siteHealth ?? []))
        {
            if (ApiHttp.Base(console, $"{prefix}v2/api/site/{Uri.EscapeDataString(reference)}/wan/{Uri.EscapeDataString(group)}/isp-status") is { } uri
                && await asker.GetAsync(uri, cancellationToken).ConfigureAwait(false) is (200, { ValueKind: JsonValueKind.Object } status, _))
            {
                isp[group] = status;
            }
        }

        // senza la lettura classica, CPU e memoria dalle statistiche dell'API ufficiale (quattro alla volta)
        Dictionary<string, JsonElement> statistics = new(StringComparer.Ordinal);
        if (classicDevices is null)
        {
            using SemaphoreSlim slots = new(Together, Together);
            await Task.WhenAll(details.Keys.Select(StatisticsAsync)).ConfigureAwait(false);

            async Task StatisticsAsync(string id)
            {
                await slots.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    if (ApiHttp.Base(console, $"{prefix}integration/v1/sites/{siteId}/devices/{Uri.EscapeDataString(id)}/statistics/latest") is { } uri
                        && await asker.GetAsync(uri, cancellationToken).ConfigureAwait(false) is (200, { ValueKind: JsonValueKind.Object } latest, _))
                    {
                        lock (statistics)
                        {
                            statistics[id] = latest;
                        }
                    }
                }
                finally
                {
                    slots.Release();
                }
            }
        }

        IReadOnlyList<SnmpReport> reports = Build(list, details, clients, classicDevices ?? [], classicClients ?? [], networks ?? [], time.GetUtcNow(), statistics, siteHealth, isp);
        return new UniFiSnapshot(reports)
        {
            Site = siteElement.Text("name"),
            Classic = classicDevices is not null,
            Requests = asker.Requests,
            TakenAt = time.GetUtcNow()
        };
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);

    /// <summary>Un elenco a pagine (offset, limit) fino a most righe. Un errore alla prima pagina e' un errore; dopo, si tiene quello che c'e'.</summary>
    private static async Task<(List<JsonElement> Rows, string? Problem)> PagesAsync(ApiAsker asker, string console, string path, int most, CancellationToken cancellationToken)
    {
        List<JsonElement> rows = [];
        for (int offset = 0; rows.Count < most; offset += Page)
        {
            if (ApiHttp.Base(console, $"{path}?offset={offset.ToString(CultureInfo.InvariantCulture)}&limit={Page.ToString(CultureInfo.InvariantCulture)}") is not { } uri)
            {
                break;
            }

            (int status, JsonElement? json, string? problem) = await asker.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            if (status != 200 || json is not { ValueKind: JsonValueKind.Object } document)
            {
                return offset == 0 ? (rows, problem ?? ApiAsker.Failure(status)) : (rows, null);
            }

            List<JsonElement> page = [.. document.Items("data")];
            rows.AddRange(page.Take(most - rows.Count));
            long total = document.Number("totalCount");
            if (page.Count == 0 || (total > 0 ? rows.Count >= total : page.Count < Page))
            {
                break;
            }
        }

        return (rows, null);
    }

    /// <summary>Una lettura classica ({"meta":{"rc":"ok"},"data":[...]}); null se la console non la da' con questa chiave.</summary>
    private static async Task<List<JsonElement>?> ClassicAsync(ApiAsker asker, string console, string path, CancellationToken cancellationToken)
    {
        if (ApiHttp.Base(console, path) is not { } uri)
        {
            return null;
        }

        (int status, JsonElement? json, _) = await asker.GetAsync(uri, cancellationToken).ConfigureAwait(false);
        return status == 200 && json is { ValueKind: JsonValueKind.Object } document
            && document.Get("meta") is { } meta && meta.Text("rc") == "ok"
            ? [.. document.Items("data")]
            : null;
    }

    // ------------------------------------------------------------------ dai JSON ai rapporti

    private sealed record Device(string Id, string Name, string Model, string Mac, string Ip, bool Online, HashSet<string> Features, JsonElement? Detail, JsonElement? Classic)
    {
        public string Kind { get; set; } = string.Empty;

        public DeviceModel? Catalog { get; set; }

        public List<SnmpNeighbor> Neighbors { get; } = [];

        public List<SnmpMacEntry> Macs { get; } = [];

        public List<(int Index, string Name, double Ghz, string Text)> Radios { get; } = [];

        /// <summary>Le statistiche dell'API ufficiale (CPU, memoria), quando la lettura classica non c'e'.</summary>
        public JsonElement? Statistics { get; set; }
    }

    /// <summary>I rapporti, uno per apparato con un indirizzo: e' la parte che le prove guardano senza rete.</summary>
    public static IReadOnlyList<SnmpReport> Build(
        IReadOnlyList<JsonElement> list,
        IReadOnlyDictionary<string, JsonElement> details,
        IReadOnlyList<JsonElement> clients,
        IReadOnlyList<JsonElement> classicDevices,
        IReadOnlyList<JsonElement> classicClients,
        IReadOnlyList<JsonElement> networks,
        DateTimeOffset at,
        IReadOnlyDictionary<string, JsonElement>? statistics = null,
        IReadOnlyList<JsonElement>? health = null,
        IReadOnlyDictionary<string, JsonElement>? isp = null)
    {
        Dictionary<string, JsonElement> classicByMac = new(StringComparer.Ordinal);
        foreach (JsonElement one in classicDevices)
        {
            string mac = ApiJson.Mac(one.Text("mac"));
            if (mac.Length > 0)
            {
                classicByMac[mac] = one;
            }
        }

        List<Device> devices = [];
        foreach (JsonElement one in list)
        {
            string id = one.Text("id");
            details.TryGetValue(id, out JsonElement detail);
            JsonElement source = detail.ValueKind == JsonValueKind.Object ? detail : one;
            string mac = ApiJson.Mac(source.Text("macAddress"));
            classicByMac.TryGetValue(mac, out JsonElement classic);
            JsonElement? old = classic.ValueKind == JsonValueKind.Object ? classic : null;
            string ip = ApiJson.Ip(source.Text("ipAddress"));
            if (ip.Length == 0 && old is { } c)
            {
                ip = ApiJson.Ip(c.Text("ip"));
            }

            Device device = new(
                id,
                source.Text("name") is { Length: > 0 } name ? name : old?.Text("name") ?? string.Empty,
                source.Text("model"),
                mac,
                ip,
                !string.Equals(source.Text("state"), "OFFLINE", StringComparison.OrdinalIgnoreCase),
                Features(one, detail),
                detail.ValueKind == JsonValueKind.Object ? detail : null,
                old);
            device.Catalog = SnmpDevices.Find("Ubiquiti", device.Model, old?.Text("model"), device.Name);
            device.Statistics = statistics is not null && statistics.TryGetValue(id, out JsonElement latest) ? latest : null;
            device.Kind = KindOf(device, old?.Text("type") ?? string.Empty);
            devices.Add(device);
        }

        Dictionary<string, Device> byMac = devices.Where(one => one.Mac.Length > 0).GroupBy(one => one.Mac).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);
        Dictionary<string, Device> byId = devices.Where(one => one.Id.Length > 0).GroupBy(one => one.Id).ToDictionary(group => group.Key, group => group.First(), StringComparer.Ordinal);

        foreach (Device device in devices)
        {
            int radio = 0;
            foreach (JsonElement one in (device.Detail?.Get("interfaces") ?? default(JsonElement?))?.Items("radios") ?? [])
            {
                double ghz = one.Real("frequencyGHz");
                string band = ghz > 0 ? $"{ghz.ToString("0.#", CultureInfo.InvariantCulture)} GHz" : string.Empty;
                string channel = one.Number("channel") is > 0 and var number ? L.F($"canale {number.ToString(CultureInfo.InvariantCulture)}") : string.Empty;
                string width = one.Number("channelWidthMHz") is > 0 and var mhz ? $"{mhz.ToString(CultureInfo.InvariantCulture)} MHz" : string.Empty;
                string text = string.Join(", ", new[] { one.Text("wlanStandard"), channel, width }.Where(part => part.Length > 0));
                device.Radios.Add((RadioBase + ++radio, band.Length > 0 ? $"Wi-Fi {band}" : $"Wi-Fi {radio}", ghz, text));
            }
        }

        // gli uplink (classici): il capo di sotto e quello di sopra si vedono a vicenda, come con LLDP
        foreach (Device device in devices)
        {
            if (device.Classic?.Get("uplink") is not { ValueKind: JsonValueKind.Object } uplink)
            {
                continue;
            }

            string upMac = ApiJson.Mac(uplink.Text("uplink_mac"));
            if (upMac.Length == 0 || upMac == device.Mac || !byMac.TryGetValue(upMac, out Device? up))
            {
                continue;
            }

            int local = (int)uplink.Number("port_idx");
            int remote = (int)uplink.Number("uplink_remote_port");
            bool wireless = string.Equals(uplink.Text("type"), "wireless", StringComparison.OrdinalIgnoreCase);
            int upIndex = wireless ? FirstRadio(up) : remote;
            AddNeighbor(device, local, up, upIndex);
            AddNeighbor(up, upIndex, device, local);
        }

        // i vicini LLDP che la console ha imparato (classici)
        foreach (Device device in devices)
        {
            foreach (JsonElement one in device.Classic?.Items("lldp_table") ?? [])
            {
                string chassis = ApiJson.Mac(one.Text("chassis_id"));
                int local = (int)one.Number("local_port_idx");
                if (chassis.Length == 0 || chassis == device.Mac || device.Neighbors.Any(known => known.Mac == chassis))
                {
                    continue;
                }

                byMac.TryGetValue(chassis, out Device? other);
                device.Neighbors.Add(new SnmpNeighbor(local, PortName(local), "lldp", other?.Name ?? string.Empty, chassis, other?.Ip ?? string.Empty, one.Text("port_id"), string.Empty)
                {
                    Capabilities = other is null ? [] : Capabilities(other.Kind),
                    Vendor = other is null ? string.Empty : "Ubiquiti",
                    Model = other?.Model ?? string.Empty
                });
            }
        }

        // i client: sulla porta dello switch se la lettura classica la dice, altrimenti sull'apparato (porta 0: non si sa)
        Dictionary<string, JsonElement> stations = new(StringComparer.Ordinal);
        foreach (JsonElement one in classicClients)
        {
            string mac = ApiJson.Mac(one.Text("mac"));
            if (mac.Length > 0)
            {
                stations[mac] = one;
            }
        }

        Dictionary<string, string> names = new(StringComparer.Ordinal);
        List<SnmpArpEntry> arp = [];
        HashSet<string> placed = new(StringComparer.Ordinal);
        foreach (JsonElement one in clients)
        {
            string mac = ApiJson.Mac(one.Text("macAddress"));
            if (mac.Length == 0 || byMac.ContainsKey(mac) || !placed.Add(mac))
            {
                continue;
            }

            string ip = ApiJson.Ip(one.Text("ipAddress"));
            string name = one.Text("name");
            stations.TryGetValue(mac, out JsonElement station);
            bool known = station.ValueKind == JsonValueKind.Object;
            if (name.Length == 0 && known)
            {
                name = station.Text("name") is { Length: > 0 } alias ? alias : station.Text("hostname");
            }

            if (name.Length > 0)
            {
                names[mac] = name.Length > 60 ? name[..60] : name;
            }

            if (ip.Length == 0 && known)
            {
                ip = ApiJson.Ip(station.Text("ip"));
            }

            if (ip.Length > 0)
            {
                arp.Add(new SnmpArpEntry(ip, mac, 0));
            }

            int vlan = known ? (int)station.Number("vlan") : 0;
            bool wireless = string.Equals(one.Text("type"), "WIRELESS", StringComparison.OrdinalIgnoreCase) || (known && !station.Flag("is_wired"));
            if (wireless)
            {
                Device? ap = byId.GetValueOrDefault(one.Text("uplinkDeviceId")) ?? (known ? byMac.GetValueOrDefault(ApiJson.Mac(station.Text("ap_mac"))) : null);
                if (ap is not null)
                {
                    ap.Macs.Add(new SnmpMacEntry(mac, RadioFor(ap, known ? station.Text("radio") : string.Empty), vlan));
                }

                continue;
            }

            Device? switchDevice = known ? byMac.GetValueOrDefault(ApiJson.Mac(station.Text("sw_mac"))) : null;
            int port = switchDevice is null ? 0 : (int)station.Number("sw_port");
            switchDevice ??= byId.GetValueOrDefault(one.Text("uplinkDeviceId"));
            switchDevice?.Macs.Add(new SnmpMacEntry(mac, port, vlan));
        }

        List<SnmpVlan> vlans = [];
        foreach (JsonElement one in networks)
        {
            string purpose = one.Text("purpose");
            if (purpose is not ("corporate" or "guest" or "vlan-only"))
            {
                continue;
            }

            int id = one.Flag("vlan_enabled") ? (int)one.Number("vlan") : 1;
            if (id is >= 1 and <= 4094 && vlans.All(known => known.Id != id))
            {
                vlans.Add(new SnmpVlan(id, one.Text("name")));
            }
        }

        vlans.Sort((a, b) => a.Id.CompareTo(b.Id));

        // l'ARP va al gateway (e' lui a conoscere gli indirizzi); senza gateway, al primo apparato
        Device? gateway = devices.FirstOrDefault(one => one.Kind == "router" && one.Ip.Length > 0) ?? devices.FirstOrDefault(one => one.Ip.Length > 0);
        List<SnmpReport> reports = [];
        foreach (Device device in devices.Where(one => one.Ip.Length > 0))
        {
            reports.Add(Report(device, device == gateway ? arp : [], device.Kind is "router" or "switch" ? vlans : [], names, at) with
            {
                Wans = WansOf(device, health ?? [], isp, at)
            });
        }

        return reports;
    }

    /// <summary>Le linee Internet dei gateway del sito ("WAN", "WAN2"), dalle loro statistiche o dalla salute del sito; al massimo quattro.</summary>
    private static List<string> WanGroups(IReadOnlyList<JsonElement> classicDevices, IReadOnlyList<JsonElement> health)
    {
        List<string> groups = [];
        IEnumerable<JsonElement> sources = classicDevices.Where(one => one.Text("type") is "udm" or "ugw" or "uxg")
            .Concat(health.Where(one => one.Text("subsystem") == "wan"));
        foreach (JsonElement source in sources)
        {
            if (source.Get("uptime_stats") is not { ValueKind: JsonValueKind.Object } stats)
            {
                continue;
            }

            foreach (JsonProperty one in stats.EnumerateObject())
            {
                if (WanNumber(one.Name) > 0 && !groups.Contains(one.Name, StringComparer.OrdinalIgnoreCase))
                {
                    groups.Add(one.Name);
                }
            }
        }

        return [.. groups.Take(4)];
    }

    /// <summary>Il numero della linea dal nome che usa UniFi: "WAN" e' 1, "WAN2" e' 2; 0 se non e' una WAN.</summary>
    private static int WanNumber(string name)
    {
        string text = name.Trim().ToUpperInvariant();
        return text == "WAN" ? 1
            : text.StartsWith("WAN", StringComparison.Ordinal) && int.TryParse(text[3..], NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number is >= 1 and <= 8 ? number
            : 0;
    }

    /// <summary>
    /// Le linee Internet di un gateway: la porta e se e' su (wan1, wan2), la disponibilita', la
    /// latenza media e i controlli della console (uptime_stats, anche dalla salute del sito), la
    /// salute di Internet (www: stato, latenza, cadute) sulla linea che lo porta adesso, gli avvisi
    /// recenti (isp-status: perdita di pacchetti, latenza alta, linea caduta).
    /// </summary>
    private static IReadOnlyList<SnmpWan> WansOf(Device device, IReadOnlyList<JsonElement> health, IReadOnlyDictionary<string, JsonElement>? isp, DateTimeOffset at)
    {
        if (device.Kind != "router" || device.Classic is not { } classic)
        {
            return [];
        }

        // la salute del sito parla del gateway del sito: vale per questo se il MAC e' il suo (o non lo dice)
        JsonElement? wanHealth = health.FirstOrDefault(one => one.Text("subsystem") == "wan") is { ValueKind: JsonValueKind.Object } wan ? wan : null;
        JsonElement? www = health.FirstOrDefault(one => one.Text("subsystem") == "www") is { ValueKind: JsonValueKind.Object } internet ? internet : null;
        string gatewayMac = ApiJson.Mac(wanHealth?.Text("gw_mac") is { Length: > 0 } mac ? mac : www?.Text("gw_mac"));
        if (gatewayMac.Length > 0 && gatewayMac != device.Mac)
        {
            wanHealth = null;
            www = null;
        }

        Dictionary<int, JsonElement> stats = [];
        foreach (JsonElement? source in new[] { classic.Get("uptime_stats"), wanHealth?.Get("uptime_stats") })
        {
            if (source is not { ValueKind: JsonValueKind.Object } table)
            {
                continue;
            }

            foreach (JsonProperty one in table.EnumerateObject())
            {
                if (WanNumber(one.Name) is > 0 and var number && one.Value.ValueKind == JsonValueKind.Object)
                {
                    stats.TryAdd(number, one.Value);
                }
            }
        }

        int uplinkPort = classic.Get("uplink") is { ValueKind: JsonValueKind.Object } uplink ? (int)uplink.Number("port_idx") : 0;
        List<SnmpWan> wans = [];
        for (int number = 1; number <= 4; number++)
        {
            JsonElement? line = classic.Get($"wan{number.ToString(CultureInfo.InvariantCulture)}") is { ValueKind: JsonValueKind.Object } found ? found : null;
            bool hasStats = stats.TryGetValue(number, out JsonElement stat);
            // una WAN che la console non usa non c'e': una di scorta conta se la console la controlla
            // (le statistiche), se ha l'indirizzo o se e' su; la prima anche se dice solo se e' su
            bool used = hasStats || (line is { } said && (said.Text("ip").Length > 0 || said.Flag("up") || (number == 1 && said.Get("up") is not null)));
            if (!used)
            {
                continue;
            }

            int port = line is { } l ? (int)l.Number("port_idx") : 0;
            bool? up = line?.Get("up") is not null ? line.Value.Flag("up") : null;
            bool active = line is { } u && u.Flag("is_uplink") || (uplinkPort > 0 && port == uplinkPort) || (number == 1 && uplinkPort == 0);
            string name = number == 1 ? "WAN" : $"WAN{number.ToString(CultureInfo.InvariantCulture)}";
            JsonElement? warnings = isp is not null && isp.TryGetValue(name, out JsonElement status) ? status.Get("connection_warnings") : null;

            List<SnmpWanCheck> Checks(string field) => hasStats
                ? [.. stat.Items(field).Where(one => one.ValueKind == JsonValueKind.Object).Take(8).Select(one => new SnmpWanCheck(
                    one.Text("target"),
                    one.Text("type"),
                    one.Get("availability") is null ? null : Math.Clamp(one.Real("availability"), 0, 100),
                    one.Get("latency_average") is null ? null : (int)Math.Clamp(one.Number("latency_average"), 0, 100_000)))]
                : [];

            int? latency = hasStats && stat.Get("latency_average") is not null ? (int)Math.Clamp(stat.Number("latency_average"), 0, 100_000)
                : active && www?.Get("latency") is not null ? (int)Math.Clamp(www.Value.Number("latency"), 0, 100_000)
                : line?.Get("latency") is not null ? (int)Math.Clamp(line.Value.Number("latency"), 0, 100_000)
                : null;
            string state = active && www?.Text("status") is { Length: > 0 } internetStatus ? internetStatus : number == 1 ? wanHealth?.Text("status") ?? string.Empty : string.Empty;
            wans.Add(new SnmpWan(name, port)
            {
                Up = up,
                Active = active,
                Availability = hasStats && stat.Get("availability") is not null ? Math.Clamp(stat.Real("availability"), 0, 100) : null,
                // il periodo delle statistiche: in secondi, o in millisecondi secondo il firmware (86400000 sono 24 ore)
                PeriodSeconds = hasStats ? Period(stat.Number("time_period")) : 0,
                DownSeconds = hasStats && stat.Get("downtime") is not null ? Math.Max(0, stat.Number("downtime")) : null,
                LatencyMs = latency,
                Drops = active && www?.Get("drops") is not null ? Math.Max(0, www.Value.Number("drops")) : null,
                Alerting = Checks("alerting_monitors"),
                Checks = Checks("monitors"),
                Status = state.ToLowerInvariant(),
                Isp = number == 1 ? wanHealth?.Text("isp_name") is { Length: > 0 } provider ? provider : wanHealth?.Text("isp_organization") ?? string.Empty : string.Empty,
                PacketLoss = Recent(warnings, "packet_loss", at),
                HighLatency = Recent(warnings, "high_latencies", at),
                Outages = Recent(warnings, "downtimes", at)
            });
        }

        return wans;
    }

    /// <summary>Il periodo delle statistiche di una WAN in secondi: oltre i 35 giorni e' detto in millisecondi.</summary>
    private static long Period(long value) => value <= 0 ? 0 : value >= 3_000_000 ? value / 1000 : value;

    /// <summary>Gli avvisi di un elenco della console nell'ultimo giorno (quelli senza un'ora si contano tutti).</summary>
    private static int Recent(JsonElement? warnings, string name, DateTimeOffset at)
    {
        int count = 0;
        foreach (JsonElement one in warnings?.Items(name) ?? [])
        {
            JsonElement warning = one;
            long time = new[] { "timestamp", "time", "start", "start_time", "startTime", "end", "end_time" }.Select(field => warning.Number(field)).FirstOrDefault(value => value > 0);
            if (time > 0)
            {
                DateTimeOffset when = time > 100_000_000_000 ? DateTimeOffset.FromUnixTimeMilliseconds(Math.Min(time, 253_402_300_799_000)) : DateTimeOffset.FromUnixTimeSeconds(Math.Min(time, 253_402_300_799));
                if (at - when > TimeSpan.FromDays(1))
                {
                    continue;
                }
            }

            count++;
        }

        return Math.Min(count, 999);
    }

    private static HashSet<string> Features(JsonElement summary, JsonElement detail)
    {
        HashSet<string> features = new(StringComparer.OrdinalIgnoreCase);
        foreach (JsonElement source in new[] { summary, detail })
        {
            if (source.ValueKind != JsonValueKind.Object || source.Get("features") is not { } value)
            {
                continue;
            }

            if (value.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement one in value.EnumerateArray().Where(one => one.ValueKind == JsonValueKind.String))
                {
                    features.Add(one.GetString() ?? string.Empty);
                }
            }
            else if (value.ValueKind == JsonValueKind.Object)
            {
                foreach (JsonProperty one in value.EnumerateObject())
                {
                    features.Add(one.Name);
                }
            }
        }

        return features;
    }

    /// <summary>Il tipo della mappa: dal catalogo, dal tipo classico (ugw, udm, usw, uap), dalle funzioni dell'API.</summary>
    private static string KindOf(Device device, string classicType)
    {
        if (device.Catalog is { } model)
        {
            return model.Kind;
        }

        switch (classicType)
        {
            case "ugw" or "udm" or "uxg":
                return "router";
            case "usw":
                return "switch";
            case "uap":
                return "ap";
        }

        string name = device.Model.ToUpperInvariant();
        if (device.Features.Contains("gateway") || device.Features.Contains("routing") || name.StartsWith("UD", StringComparison.Ordinal)
            || name.StartsWith("UCG", StringComparison.Ordinal) || name.StartsWith("UXG", StringComparison.Ordinal) || name.StartsWith("USG", StringComparison.Ordinal))
        {
            return "router";
        }

        return device.Features.Contains("accessPoint") ? "ap" : device.Features.Contains("switching") ? "switch" : string.Empty;
    }

    private static IReadOnlyList<string> Capabilities(string kind) => kind switch
    {
        "router" => ["router", "bridge"],
        "switch" => ["bridge"],
        "ap" => ["ap", "bridge"],
        _ => []
    };

    private static string PortName(int index) => index > 0 ? $"Port {index.ToString(CultureInfo.InvariantCulture)}" : string.Empty;

    private static int FirstRadio(Device device) => device.Radios.Count > 0 ? device.Radios[0].Index : RadioBase;

    /// <summary>La radio di un client: "ng" 2,4 GHz, "na" 5 GHz, "6e" 6 GHz (classici); la prima se non si sa.</summary>
    private static int RadioFor(Device ap, string radio)
    {
        double ghz = radio switch { "ng" => 2.4, "na" => 5, "6e" => 6, _ => 0 };
        foreach ((int index, _, double band, _) in ap.Radios)
        {
            if (ghz > 0 && Math.Abs(band - ghz) < 0.5)
            {
                return index;
            }
        }

        return FirstRadio(ap);
    }

    private static void AddNeighbor(Device device, int local, Device other, int remote)
    {
        if (device.Neighbors.Any(known => known.Mac == other.Mac))
        {
            return;
        }

        string remotePort = remote >= RadioBase ? "Wi-Fi" : PortName(remote);
        device.Neighbors.Add(new SnmpNeighbor(local, local >= RadioBase ? "Wi-Fi" : PortName(local), "api", other.Name, other.Mac, other.Ip, remotePort, $"UniFi {other.Model}".Trim())
        {
            Capabilities = Capabilities(other.Kind),
            Vendor = "Ubiquiti",
            Model = other.Model
        });
    }

    private static SnmpReport Report(Device device, IReadOnlyList<SnmpArpEntry> arp, IReadOnlyList<SnmpVlan> vlans, IReadOnlyDictionary<string, string> names, DateTimeOffset at)
    {
        Dictionary<int, JsonElement> classicPorts = [];
        foreach (JsonElement one in device.Classic?.Items("port_table") ?? [])
        {
            int index = (int)one.Number("port_idx");
            if (index > 0)
            {
                classicPorts[index] = one;
            }
        }

        List<JsonElement> apiPorts = [.. ((device.Detail?.Get("interfaces")) ?? default(JsonElement?))?.Items("ports") ?? []];
        List<(int Index, bool Cage, long Speed, long Max, bool Up, string Poe, bool Powered, bool PoeOn)> rows = [];
        foreach (JsonElement one in apiPorts)
        {
            int index = (int)one.Number("idx");
            if (index <= 0)
            {
                continue;
            }

            string connector = one.Text("connector").ToUpperInvariant();
            JsonElement? poe = one.Get("poe");
            string standard = poe?.Text("standard") ?? string.Empty;
            rows.Add((
                index,
                connector.StartsWith("SFP", StringComparison.Ordinal) || connector.StartsWith("QSFP", StringComparison.Ordinal),
                one.Number("speedMbps"),
                one.Number("maxSpeedMbps"),
                string.Equals(one.Text("state"), "UP", StringComparison.OrdinalIgnoreCase),
                poe is null ? string.Empty : standard.Length > 0 ? standard.Replace("802.3", string.Empty, StringComparison.OrdinalIgnoreCase).Trim() : "poe",
                poe is { } p && p.Flag("enabled") && string.Equals(p.Text("state"), "UP", StringComparison.OrdinalIgnoreCase),
                poe is { } on && on.Flag("enabled")));
        }

        // senza l'API dettagliata, le porte della lettura classica
        if (rows.Count == 0)
        {
            foreach ((int index, JsonElement one) in classicPorts.OrderBy(pair => pair.Key))
            {
                string media = one.Text("media").ToUpperInvariant();
                bool cage = media.Contains("SFP", StringComparison.Ordinal);
                bool poe = one.Flag("port_poe");
                rows.Add((index, cage, one.Number("speed"), 0, one.Flag("up"), poe ? "poe" : string.Empty,
                    poe && one.Flag("poe_enable") && one.Real("poe_power") > 0, poe && one.Flag("poe_enable")));
            }
        }

        rows.Sort((a, b) => a.Index.CompareTo(b.Index));
        List<SnmpPort> ports = [];
        List<SnmpInterface> interfaces = [];
        int copper = 0;
        int sfp = 0;
        foreach ((int index, bool cage, long speed, long max, bool up, string poe, bool powered, bool poeOn) in rows)
        {
            classicPorts.TryGetValue(index, out JsonElement old);
            bool hasOld = old.ValueKind == JsonValueKind.Object;
            int number = cage ? ++sfp : ++copper;
            PortSpec[] specs = cage ? device.Catalog?.Sfp ?? [] : device.Catalog?.Copper ?? [];
            PortSpec? spec = number - 1 < specs.Length ? specs[number - 1] : null;
            ports.Add(new SnmpPort(index, cage ? "sfp" : "rj45", number, spec?.Label ?? string.Empty, spec?.Role ?? string.Empty) { Poe = poe, Powered = powered });

            string name = hasOld ? old.Text("name") : string.Empty;
            string standard = PortName(index);
            long rx = hasOld ? old.Number("rx_bytes") : 0;
            long tx = hasOld ? old.Number("tx_bytes") : 0;
            interfaces.Add(new SnmpInterface(
                index,
                standard,
                cage ? "SFP" : "RJ45",
                name.Length > 0 && !string.Equals(name, standard, StringComparison.OrdinalIgnoreCase) ? name : string.Empty,
                6,
                speed > 0 ? speed : up ? max : 0,
                device.Mac,
                up && device.Online ? 1 : 2,
                hasOld ? (ulong)Math.Max(0, rx) : null,
                hasOld ? (ulong)Math.Max(0, tx) : null,
                true)
            {
                InBps = hasOld && old.Get("rx_bytes-r") is not null ? Math.Max(0, old.Real("rx_bytes-r")) * 8 : null,
                OutBps = hasOld && old.Get("tx_bytes-r") is not null ? Math.Max(0, old.Real("tx_bytes-r")) * 8 : null,
                // dalla lettura classica: la porta spenta nella console, gli errori, il duplex (se e' collegata)
                Admin = hasOld && old.Get("enable") is not null ? (old.Flag("enable") ? 1 : 2) : 0,
                InErrors = hasOld && old.Get("rx_errors") is not null ? (ulong)Math.Max(0, old.Number("rx_errors")) : null,
                OutErrors = hasOld && old.Get("tx_errors") is not null ? (ulong)Math.Max(0, old.Number("tx_errors")) : null,
                Duplex = up && hasOld && old.Get("full_duplex") is not null ? (old.Flag("full_duplex") ? "full" : "half") : string.Empty,
                // gli scarti, il PoE della presa (acceso, in attesa di un apparato, spento) con i watt, lo Spanning Tree
                InDiscards = hasOld && old.Get("rx_dropped") is not null ? (ulong)Math.Max(0, old.Number("rx_dropped")) : null,
                OutDiscards = hasOld && old.Get("tx_dropped") is not null ? (ulong)Math.Max(0, old.Number("tx_dropped")) : null,
                Poe = poe.Length == 0 ? string.Empty : !poeOn || (hasOld && old.Text("poe_mode") == "off") ? "off" : powered ? "on" : "searching",
                PoeWatts = poe.Length > 0 && hasOld && old.Get("poe_power") is not null ? Math.Round(Math.Max(0, old.Real("poe_power")), 2) : null,
                Stp = hasOld ? StpState(old.Text("stp_state")) : string.Empty,
                // quanto regge la presa (l'API la dice; la lettura classica dal tipo della presa) e la
                // velocita' fissata nella console (negoziazione spenta)
                MaxSpeedMbps = max > 0 ? max : hasOld ? ClassicMax(old) : 0,
                LimitMbps = up && speed > 0 && hasOld && old.Get("autoneg") is not null && !old.Flag("autoneg") ? speed : 0
            });
        }

        foreach ((int index, string name, _, string text) in device.Radios)
        {
            interfaces.Add(new SnmpInterface(index, name, text, string.Empty, 71, 0, string.Empty, device.Online ? 1 : 2, null, null, true));
        }

        // un client senza fili di un apparato senza radio note: l'interfaccia "Wi-Fi" generica
        if (device.Macs.Any(one => one.IfIndex == RadioBase) && interfaces.All(one => one.Index != RadioBase))
        {
            interfaces.Add(new SnmpInterface(RadioBase, "Wi-Fi", string.Empty, string.Empty, 71, 0, string.Empty, 1, null, null, true));
        }

        string firmware = device.Detail?.Text("firmwareVersion") is { Length: > 0 } version ? version : device.Classic?.Text("version") ?? string.Empty;
        long uptime = device.Classic?.Number("uptime") ?? 0;
        string model = device.Model.Length > 0 ? device.Model : device.Catalog?.Model ?? string.Empty;
        Dictionary<string, string> known = new(StringComparer.Ordinal);
        foreach (SnmpMacEntry one in device.Macs)
        {
            if (names.TryGetValue(one.Mac, out string? name))
            {
                known[one.Mac] = name;
            }
        }

        foreach (SnmpArpEntry one in arp)
        {
            if (names.TryGetValue(one.Mac, out string? name))
            {
                known[one.Mac] = name;
            }
        }

        return new SnmpReport(device.Ip)
        {
            TakenAt = at,
            Name = device.Name,
            Description = $"UniFi {model} {firmware}".Trim(),
            Uptime = uptime > 0 ? TimeSpan.FromSeconds(uptime) : null,
            Vendor = "Ubiquiti",
            Model = model,
            Serial = device.Classic?.Text("serial") ?? string.Empty,
            Firmware = firmware,
            Kind = device.Kind,
            Capabilities = Capabilities(device.Kind),
            Ports = ports,
            PortsFrom = "api",
            Vlans = vlans,
            Interfaces = interfaces,
            Neighbors = device.Neighbors,
            Macs = device.Macs,
            Arp = arp,
            Names = known,
            Health = HealthOf(device, interfaces),
            Source = ApiAccess.UniFi
        };
    }

    /// <summary>
    /// La velocita' piu' alta di una presa dalla lettura classica, dal suo tipo ("FE", "GE", "2P5GE",
    /// "SFP+"...), in Mbit/s; 0 se il tipo non si conosce.
    /// </summary>
    internal static long ClassicMax(JsonElement port) => port.Text("media").ToUpperInvariant() switch
    {
        "FE" => 100,
        "GE" or "SFP" => 1_000,
        "2P5GE" => 2_500,
        "5GE" => 5_000,
        "10GE" or "SFP+" => 10_000,
        "SFP28" => 25_000,
        "QSFP+" => 40_000,
        "QSFP28" => 100_000,
        _ => 0
    };

    /// <summary>Lo stato Spanning Tree come lo scrive UniFi ("forwarding", "discarding" di RSTP...) come quello di BRIDGE-MIB.</summary>
    private static string StpState(string text) => text.ToLowerInvariant() switch
    {
        "forwarding" => "forwarding",
        "blocking" or "discarding" => "blocking",
        "learning" => "learning",
        "listening" => "listening",
        "broken" => "broken",
        "disabled" => "disabled",
        _ => string.Empty
    };

    /// <summary>
    /// La salute di un apparato UniFi: CPU e memoria (la lettura classica, o le statistiche dell'API
    /// ufficiale), le temperature (o quella generale; il surriscaldamento lo dice l'apparato), il
    /// budget PoE con i watt che le prese stanno dando.
    /// </summary>
    private static SnmpHealth? HealthOf(Device device, IReadOnlyList<SnmpInterface> interfaces)
    {
        static int? Percent(JsonElement element, string name) =>
            element.Get(name) is null ? null : (int)Math.Clamp(Math.Round(element.Real(name)), 0, 100);

        JsonElement? classic = device.Classic;
        int? cpu = null;
        int? memory = null;
        long bytes = 0;
        if (classic?.Get("system-stats") is { ValueKind: JsonValueKind.Object } stats)
        {
            cpu = Percent(stats, "cpu");
            memory = Percent(stats, "mem");
        }

        if (classic?.Get("sys_stats") is { ValueKind: JsonValueKind.Object } system && system.Number("mem_total") > 0)
        {
            bytes = system.Number("mem_total");
        }

        if (device.Statistics is { } latest)
        {
            cpu ??= Percent(latest, "cpuUtilizationPct");
            memory ??= Percent(latest, "memoryUtilizationPct");
        }

        List<SnmpSensor> sensors = [];
        foreach (JsonElement one in classic?.Items("temperatures") ?? [])
        {
            double value = one.Real("value");
            string name = one.Text("name") is { Length: > 0 } label ? label : one.Text("type");
            if (value > 0 && name.Length > 0)
            {
                sensors.Add(new SnmpSensor("temperature", name, Math.Round(value, 1), "°C", string.Empty));
            }
        }

        if (sensors.Count == 0 && classic is { } general && general.Real("general_temperature") > 0)
        {
            sensors.Add(new SnmpSensor("temperature", L.T("Apparato"), Math.Round(general.Real("general_temperature"), 1), "°C", string.Empty));
        }

        if (classic is { } hot && hot.Flag("overheating"))
        {
            // il surriscaldamento lo dice l'apparato: sulla temperatura piu' alta, o da solo
            int hottest = sensors.Count == 0 ? -1 : sensors.IndexOf(sensors.MaxBy(one => one.Value ?? 0)!);
            if (hottest < 0)
            {
                sensors.Add(new SnmpSensor("temperature", L.T("Apparato"), null, "°C", "critical"));
            }
            else
            {
                sensors[hottest] = sensors[hottest] with { State = "critical" };
            }
        }

        double budget = classic?.Real("total_max_power") ?? 0;
        SnmpPoe? poe = budget > 0 ? new SnmpPoe(budget, Math.Round(interfaces.Sum(one => one.PoeWatts ?? 0), 1), "on") : null;
        SnmpHealth health = new() { Cpu = cpu, Memory = memory, MemoryBytes = bytes, Sensors = [.. sensors.Take(SnmpTopology.MostSensors)], Poe = poe };
        return health.IsEmpty ? null : health;
    }
}
