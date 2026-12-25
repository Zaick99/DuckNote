using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Api;

/// <summary>
/// La lettura di un UniFi UNAS (UNAS 2 e 4, UNAS Pro, Pro 4, Pro 8) con l'app UniFi Drive della
/// console: i dischi di ogni alloggiamento coi dati SMART (temperatura, settori danneggiati,
/// errori di lettura, vita residua degli SSD, la salute che stima la console), gli SSD della
/// cache, i pool coi gruppi RAID, il processore, la memoria e le porte. Solo GET, con la chiave
/// dell'API (X-API-KEY) creata sull'UNAS. L'API di Drive non e' documentata: i nomi sono quelli
/// che usa la sua pagina web e si leggono con indulgenza (un campo che manca resta vuoto).
/// </summary>
public static partial class UniFiDriveApi
{
    /// <summary>Dove sta l'app: /proxy/drive sulle console di oggi, /proxy/users/drive su alcune versioni.</summary>
    private static readonly string[] Prefixes = ["proxy/drive/", "proxy/users/drive/"];

    private const int MostDisks = 64;

    /// <summary>
    /// Legge l'UNAS a console (l'indirizzo con la porta, gia' risolto): il rapporto per address, o
    /// perche' no coi codici di <see cref="SnmpReport"/> (la chiave non accettata, niente Drive).
    /// </summary>
    public static async Task<(SnmpReport? Report, string? Failure, int Requests)> ReadAsync(
        HttpClient http, string console, string key, string address, ApiCertificateCheck? check = null, TimeProvider? time = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        time ??= TimeProvider.System;
        ApiAsker asker = new(http, check, request => request.Headers.TryAddWithoutValidation("X-API-KEY", key ?? string.Empty));

        JsonElement? storage = null;
        string failure = SnmpReport.ApiMissing;
        string used = Prefixes[0];
        foreach (string prefix in Prefixes)
        {
            if (ApiHttp.Base(console, $"{prefix}api/v2/storage") is not { } uri)
            {
                return (null, SnmpReport.ApiMissing, asker.Requests);
            }

            (int status, JsonElement? json, string? problem) = await asker.GetAsync(uri, cancellationToken).ConfigureAwait(false);
            if (status == 200 && json is { ValueKind: JsonValueKind.Object } found)
            {
                storage = found;
                used = prefix;
                break;
            }

            // la chiave, il certificato, nessuna risposta: l'altra strada non cambierebbe niente
            failure = problem ?? ApiAsker.Failure(status);
            if (failure != SnmpReport.ApiMissing)
            {
                break;
            }
        }

        if (storage is not { } read)
        {
            return (null, failure, asker.Requests);
        }

        // chi e' (nome, modello, versione), il processore, la memoria e le porte: senza, restano i dischi
        JsonElement? info = null;
        foreach (string prefix in used == Prefixes[0] ? new[] { used } : new[] { used, Prefixes[0] })
        {
            if (ApiHttp.Base(console, $"{prefix}api/v2/systems/device-info") is { } uri
                && await asker.GetAsync(uri, cancellationToken).ConfigureAwait(false) is (200, { ValueKind: JsonValueKind.Object } found, _))
            {
                info = found;
                break;
            }
        }

        SnmpReport report = Build(address, read, info, time.GetUtcNow()) with { Requests = asker.Requests };
        return (report, null, asker.Requests);
    }

    /// <summary>
    /// Che console e' (GET /api/system, che UniFi OS dice anche prima dell'accesso): il modello
    /// ("UNASPRO") o il nome; vuoto se non risponde. Serve a dire che la chiave va creata sull'UNAS.
    /// </summary>
    public static async Task<string> ConsoleModelAsync(HttpClient http, string console, ApiCertificateCheck? check = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        ApiAsker asker = new(http, check, _ => { });
        if (ApiHttp.Base(console, "api/system") is not { } uri
            || await asker.GetAsync(uri, cancellationToken).ConfigureAwait(false) is not (200, { ValueKind: JsonValueKind.Object } system, _))
        {
            return string.Empty;
        }

        string shortname = system.Get("hardware") is { ValueKind: JsonValueKind.Object } hardware ? hardware.Text("shortname") : string.Empty;
        return shortname.Length > 0 ? shortname : system.Text("model") is { Length: > 0 } model ? model : system.Text("name");
    }

    /// <summary>Il rapporto dai JSON di Drive (storage e device-info): e' la parte che le prove guardano senza rete.</summary>
    public static SnmpReport Build(string address, JsonElement storage, JsonElement? info, DateTimeOffset at)
    {
        JsonElement root = Unwrap(storage);
        JsonElement? device = info is { } given ? Unwrap(given) : null;
        string model = ModelName(device?.Text("model") ?? string.Empty);

        List<SnmpDisk> disks = [];
        int order = 0;
        foreach (JsonElement one in root.Items("disks").Take(MostDisks))
        {
            disks.Add(Disk(one, ++order, cache: false));
        }

        // gli alloggiamenti: quelli che Drive elenca (anche vuoti) o quelli del modello, se sono di piu'
        int bays = Math.Max(disks.Count == 0 ? 0 : disks.Max(one => one.Slot), BaysOf(model));

        // gli SSD della cache (gli M.2) non sono alloggiamenti: in fondo, col loro nome
        int cache = 0;
        foreach (JsonElement one in root.Items("cacheSlots").Take(MostDisks))
        {
            SnmpDisk disk = Disk(one, ++cache, cache: true);
            if (disk.State != "empty")
            {
                disks.Add(disk with { Slot = bays + cache, Name = $"M.2 {cache.ToString(CultureInfo.InvariantCulture)}" });
            }
        }

        List<SnmpVolume> volumes = [];
        int pools = 0;
        foreach (JsonElement pool in root.Items("pools").Take(MostDisks))
        {
            volumes.Add(Pool(pool, ++pools));
        }

        (List<SnmpPort> ports, List<SnmpInterface> interfaces) = Ports(device);
        string version = device?.Text("version") ?? string.Empty;
        string firmware = device?.Text("firmwareVersion") ?? string.Empty;
        DateTimeOffset? started = DateTimeOffset.TryParse(device?.Text("startupTime"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset start) ? start : null;
        string name = device?.Text("name") ?? string.Empty;
        return new SnmpReport(address)
        {
            TakenAt = at,
            Name = name,
            Description = string.Join(" · ", new[] { $"UniFi {model}".Trim(), version.Length > 0 ? $"UniFi Drive {version}" : string.Empty }.Where(part => part.Length > 0 && part != "UniFi")),
            Uptime = started is { } since && at > since ? at - since : null,
            Vendor = "Ubiquiti",
            Model = model,
            Firmware = firmware.Length > 0 ? firmware : version,
            Kind = "nas",
            Ports = ports,
            PortsFrom = ports.Count > 0 ? "api" : string.Empty,
            Interfaces = interfaces,
            Health = HealthOf(device),
            Disks = disks,
            Volumes = volumes,
            Bays = bays,
            Source = ApiAccess.UniFi
        };
    }

    /// <summary>Un UNAS dal suo modello ("UNASPro", "UNAS-Pro-8", "UNAS Pro 4", "UNAS2"): il nome scritto come sulla scatola.</summary>
    public static string ModelName(string text)
    {
        string plain = new([.. (text ?? string.Empty).Where(char.IsLetterOrDigit)]);
        Match match = UnasModel().Match(plain);
        if (!match.Success)
        {
            return (text ?? string.Empty).Trim();
        }

        string pro = match.Groups[1].Success ? " Pro" : string.Empty;
        string size = match.Groups[2].Success ? $" {match.Groups[2].Value}" : string.Empty;
        return $"UNAS{pro}{size}";
    }

    /// <summary>Gli alloggiamenti di un UNAS dal modello: Pro 7, Pro 8 8, Pro 4 4, UNAS 2 2, UNAS 4 4; 0 se non si sa.</summary>
    public static int BaysOf(string model) => ModelName(model) switch
    {
        "UNAS Pro" => 7,
        "UNAS Pro 8" => 8,
        "UNAS Pro 4" => 4,
        "UNAS 2" => 2,
        "UNAS 4" => 4,
        _ => 0
    };

    /// <summary>Un apparato (dal modello o dal nome) che e' un UNAS: i suoi dischi li sa solo Drive.</summary>
    public static bool IsUnas(string? text) => (text ?? string.Empty).Contains("UNAS", StringComparison.OrdinalIgnoreCase);

    private static JsonElement Unwrap(JsonElement element) =>
        element.Get("data") is { ValueKind: JsonValueKind.Object } data ? data : element;

    private static SnmpDisk Disk(JsonElement one, int order, bool cache)
    {
        int slot = int.TryParse(one.Text("slotId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) && number is > 0 and <= MostDisks ? number : order;
        string raw = one.Text("state");
        string model = one.Text("model");
        string state = raw.Length == 0 && model.Length == 0 ? "empty" : DiskState(raw);
        if (state == "empty")
        {
            return new SnmpDisk(slot, L.F($"Disco {slot.ToString(CultureInfo.InvariantCulture)}"), string.Empty, "empty", string.Empty, 0, 0) { Detail = Said(raw), Role = cache ? "cache" : string.Empty };
        }

        string type = one.Text("type").ToLowerInvariant();
        string kind = one.Text("nvmeVersion").Length > 0 ? "nvme" : type is "hdd" or "ssd" or "nvme" ? type : one.Number("rpm") > 0 ? "hdd" : string.Empty;
        bool sectors = one.Get("badSectorCount") is not null || one.Get("uncorrectableSectorCount") is not null;
        string role = cache ? "cache"
            : one.Flag("isGlobalHotSpare") || one.Flag("isLocalHotSpare") ? "spare"
            : one.Text("poolId").Length > 0 ? "data"
            : string.Empty;
        string health = Health(one);

        // la console vede rischi (riskReasons): almeno da controllare
        if (one.Items("riskReasons").Any() && health is "" or "ok")
        {
            health = "warning";
        }

        return new SnmpDisk(
            slot,
            L.F($"Disco {slot.ToString(CultureInfo.InvariantCulture)}"),
            model,
            state,
            kind,
            Math.Max(0, one.Number("size")),
            (int)Math.Clamp(Math.Round(one.Real("temperature")), 0, 150))
        {
            Detail = Said(raw),
            Health = health,
            BadSectors = sectors ? Math.Max(0, one.Number("badSectorCount")) + Math.Max(0, one.Number("uncorrectableSectorCount")) : null,
            Retries = one.Get("smartReadErrorCount") is null ? null : Math.Max(0, one.Number("smartReadErrorCount")),
            Life = one.Get("lifeSpan") is null || (kind == "hdd" && one.Number("lifeSpan") == 0) ? null : (int)Math.Clamp(one.Number("lifeSpan"), 0, 100),
            Role = role
        };
    }

    /// <summary>Lo stato di un disco come lo scrive Drive ("optimal", "healthy", "failed", "empty"...): "ok", "warning", "failed", "empty".</summary>
    private static string DiskState(string raw)
    {
        string text = raw.ToLowerInvariant();
        return Has(text, "empty", "nodisk", "no_disk", "absent", "notinstalled", "not_installed", "none") ? "empty"
            : Has(text, "fail", "fault", "crash", "broken", "error", "dead", "bad", "offline") ? "failed"
            : Has(text, "warn", "degrad", "risk", "abnormal", "unhealthy", "caution", "smart") ? "warning"
            : "ok";
    }

    /// <summary>
    /// La salute che Drive stima per il disco (healthScore): da 0 a 5 sulla sua pagina (5 = bene),
    /// o in percentuale. "ok", "warning", "critical", "failing"; vuoto se non la dice.
    /// </summary>
    private static string Health(JsonElement one)
    {
        if (one.Get("healthScore") is null)
        {
            return string.Empty;
        }

        double score = Math.Max(0, one.Real("healthScore"));
        double percent = score <= 5 ? score * 20 : Math.Min(100, score);
        return percent >= 80 ? "ok" : percent >= 60 ? "warning" : percent >= 20 ? "critical" : "failing";
    }

    private static SnmpVolume Pool(JsonElement pool, int order)
    {
        int number = (int)pool.Number("number");
        string name = pool.Text("name") is { Length: > 0 } written ? written : $"Storage pool {(number > 0 ? number : order).ToString(CultureInfo.InvariantCulture)}";
        string active = pool.Text("activeRaidGroupId");
        List<JsonElement> groups = [.. pool.Items("raidGroups").Where(one => !one.Flag("isSSDCache"))];
        JsonElement? group = groups.FirstOrDefault(one => active.Length > 0 && one.Text("id") == active) is { ValueKind: JsonValueKind.Object } chosen ? chosen
            : groups.Count > 0 ? groups[0] : null;
        string level = Level(group?.Text("currentLevel") is { Length: > 0 } current ? current : pool.Text("preferLevel"));
        string raw = pool.Text("status");
        string state = PoolState(raw);
        string initializing = pool.Text("initializingStatus").ToLowerInvariant();
        bool preparing = state == "ok" && initializing.Length > 0 && initializing is not ("done" or "completed" or "complete" or "finished" or "none");
        if (preparing)
        {
            state = "busy";
        }

        // il gruppo RAID protegge meno di quanto dovrebbe: un disco manca
        bool exposed = state == "ok" && group is { } raid && raid.Get("expectedProtection") is not null && raid.Number("currentProtection") < raid.Number("expectedProtection");
        if (exposed)
        {
            state = "warning";
        }

        long capacity = Math.Max(0, pool.Number("capacity"));
        long usage = Math.Clamp(pool.Number("usage"), 0, capacity);
        return new SnmpVolume(name, level, state, capacity, capacity - usage) { Detail = preparing ? L.T("In preparazione") : exposed ? L.T("Protezione ridotta: manca un disco") : Said(raw) };
    }

    /// <summary>Lo stato di un pool ("fullyOperational", "healthy", "degraded", "rebuilding", "failed"): "ok", "warning", "busy", "failed".</summary>
    private static string PoolState(string raw)
    {
        string text = raw.ToLowerInvariant();
        return Has(text, "fail", "crash", "broken", "offline", "error", "missing", "inaccessible") ? "failed"
            : Has(text, "degrad", "warn", "risk", "unprotected") ? "warning"
            : Has(text, "rebuild", "repair", "resync", "sync", "initializ", "expand", "migrat", "progress", "scrub") ? "busy"
            : "ok";
    }

    /// <summary>Il livello RAID come si legge ("RAID5" e' "RAID 5"; "basic" e' un disco solo).</summary>
    private static string Level(string text)
    {
        string level = text.Trim();
        Match raid = RaidLevel().Match(level);
        return raid.Success ? $"RAID {raid.Groups[1].Value}"
            : level.Equals("basic", StringComparison.OrdinalIgnoreCase) || level.Equals("single", StringComparison.OrdinalIgnoreCase) ? L.T("Disco singolo")
            : level.Equals("jbod", StringComparison.OrdinalIgnoreCase) ? "JBOD"
            : level;
    }

    /// <summary>Il processore (carico e temperatura) e la memoria che Drive dice della console.</summary>
    private static SnmpHealth? HealthOf(JsonElement? device)
    {
        if (device is not { } info)
        {
            return null;
        }

        int? cpu = null;
        List<SnmpSensor> sensors = [];
        if (info.Get("cpu") is { ValueKind: JsonValueKind.Object } processor)
        {
            if (processor.Get("currentLoad") is not null)
            {
                cpu = (int)Math.Clamp(Math.Round(processor.Real("currentLoad")), 0, 100);
            }

            double celsius = processor.Real("temperature");
            if (celsius is > 0 and < 150)
            {
                sensors.Add(new SnmpSensor("temperature", L.T("Processore"), Math.Round(celsius, 1), "°C", string.Empty));
            }
        }

        int? memory = null;
        long total = 0;
        if (info.Get("memory") is { ValueKind: JsonValueKind.Object } ram && ram.Number("total") > 0)
        {
            total = ram.Number("total");
            long free = ram.Get("available") is not null ? ram.Number("available") : ram.Number("free");
            memory = (int)Math.Clamp(Math.Round((total - Math.Clamp(free, 0, total)) * 100.0 / total), 0, 100);
        }

        SnmpHealth health = new() { Cpu = cpu, Memory = memory, MemoryBytes = total, Sensors = sensors };
        return health.IsEmpty ? null : health;
    }

    /// <summary>Le porte della console (networkInterfaces): "Port 1", "SFP+ 1", collegate o no, a che velocita'.</summary>
    private static (List<SnmpPort> Ports, List<SnmpInterface> Interfaces) Ports(JsonElement? device)
    {
        List<SnmpPort> ports = [];
        List<SnmpInterface> interfaces = [];
        int index = 0;
        int copper = 0;
        int sfp = 0;
        foreach (JsonElement one in device?.Items("networkInterfaces") ?? [])
        {
            string label = one.Text("interfaceName");
            string system = one.Text("interface");
            bool cage = label.Contains("SFP", StringComparison.OrdinalIgnoreCase) || system.StartsWith("sfp", StringComparison.OrdinalIgnoreCase);
            int number = cage ? ++sfp : ++copper;
            bool up = one.Flag("connected");
            long speed = one.Number("linkSpeed");
            index++;
            ports.Add(new SnmpPort(index, cage ? "sfp" : "rj45", number, string.Empty));
            interfaces.Add(new SnmpInterface(
                index,
                label.Length > 0 ? label : $"Port {index.ToString(CultureInfo.InvariantCulture)}",
                cage ? "SFP" : "RJ45",
                string.Empty,
                6,
                up ? Math.Max(0, speed) : 0,
                ApiJson.Mac(one.Text("mac")),
                up ? 1 : 2,
                null,
                null,
                true));
        }

        return (ports, interfaces);
    }

    /// <summary>
    /// Uno stato di Drive in italiano, per la scheda: quelli che vanno bene non si dicono (lo dice
    /// gia' lo stato); "rebuilding" e' "In ricostruzione"; uno che non si conosce resta com'e',
    /// leggibile ("someNewState" e' "Some new state").
    /// </summary>
    private static string Said(string raw)
    {
        string text = raw.Replace("_", string.Empty, StringComparison.Ordinal).Replace(" ", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
        return text switch
        {
            "" or "ok" or "optimal" or "healthy" or "normal" or "good" or "fullyoperational" or "operational" or "online" or "empty" or "nodisk" => string.Empty,
            _ when Has(text, "rebuild") => L.T("In ricostruzione"),
            _ when Has(text, "resync", "sync") => L.T("In sincronizzazione"),
            _ when Has(text, "initializ") => L.T("In preparazione"),
            _ when Has(text, "expand") => L.T("In espansione"),
            _ when Has(text, "migrat") => L.T("In migrazione"),
            _ when Has(text, "scrub") => L.T("Verifica dei dati in corso"),
            _ when Has(text, "repair") => L.T("In riparazione"),
            _ when Has(text, "degrad") => L.T("Degradato"),
            _ when Has(text, "fail", "fault", "crash", "broken", "dead") => L.T("Guasto"),
            _ when Has(text, "offline", "missing", "inaccessible") => L.T("Non raggiungibile"),
            _ when Has(text, "warn", "risk", "abnormal", "unhealthy", "caution") => L.T("Da controllare"),
            _ => Pretty(raw)
        };
    }

    /// <summary>Uno stato di Drive come si legge: "fullyOperational" e' "Fully operational".</summary>
    private static string Pretty(string raw)
    {
        string text = CamelWords().Replace(raw.Replace('_', ' ').Trim(), " $1").ToLowerInvariant();
        return text.Length == 0 ? string.Empty : char.ToUpperInvariant(text[0]) + text[1..];
    }

    private static bool Has(string text, params string[] words) => words.Any(word => text.Contains(word, StringComparison.Ordinal));

    [GeneratedRegex(@"^UNAS(Pro)?(\d{1,2})?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnasModel();

    [GeneratedRegex(@"^RAID[\s_-]?(\d{1,2})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex RaidLevel();

    [GeneratedRegex(@"(?<=[a-z])([A-Z])", RegexOptions.CultureInvariant)]
    private static partial Regex CamelWords();
}
