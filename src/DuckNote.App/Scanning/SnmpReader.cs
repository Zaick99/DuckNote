using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using DuckNote.Scan;
using DuckNote.Scan.Api;
using DuckNote.Scan.Snmp;

namespace DuckNote.App.Scanning;

/// <summary>
/// Le letture che chiede la mappa, per gli apparati con l'interruttore della lettura acceso: via
/// SNMP (v1, v2c, v3) o con l'API della marca (la console UniFi con la sua chiave, un MikroTik con
/// REST), secondo l'accesso scelto. Solo verso la rete locale, una per apparato alla volta, poche
/// insieme. L'ultima lettura SNMP riuscita di ogni apparato resta qui: fa da primo campione del
/// traffico della lettura dopo. Una console UniFi si legge tutta in una volta e vale per tutti i
/// suoi apparati per qualche decina di secondi. Niente WPF qui: lo usano le due app (e le prove).
/// </summary>
public sealed class SnmpReader
{
    /// <summary>Oltre questo tempo una lettura si interrompe (uno switch lento con una tabella MAC enorme).</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(90);

    /// <summary>Per quanto una lettura della console UniFi vale per i suoi apparati (e un errore, per non insistere).</summary>
    private static readonly TimeSpan ConsoleFresh = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan ConsoleFailedFresh = TimeSpan.FromSeconds(10);
    /// <summary>Quanto si aspettano in tutto le console UniFi per un apparato che in SNMP non risponde.</summary>
    internal static readonly TimeSpan ConsoleBudget = TimeSpan.FromSeconds(45);

    private readonly ConcurrentDictionary<string, SnmpReport> _last = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, SnmpReport> _lastApi = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (SnmpCredentials Asked, SnmpCredentials Working)> _working = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _running = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (Task<UniFiSnapshot> Read, DateTimeOffset At)> _consoles = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _slots = new(4, 4);
    private readonly Func<IPEndPoint, ISnmpTransport> _transport;
    private readonly Func<string, CancellationToken, Task<IPAddress?>> _resolve;
    private readonly SnmpReadOptions _options;
    private readonly Func<IVendorLookup?>? _vendors;
    private readonly Func<IPAddress, CancellationToken, Task<UbiquitiInfo?>> _ubiquiti;
    private readonly Func<ApiCertificateCheck, HttpClient> _http;
    private int _exploring;

    public SnmpReader(
        Func<IPEndPoint, ISnmpTransport>? transport = null,
        Func<string, CancellationToken, Task<IPAddress?>>? resolve = null,
        SnmpReadOptions? options = null,
        Func<IVendorLookup?>? vendors = null,
        Func<IPAddress, CancellationToken, Task<UbiquitiInfo?>>? ubiquiti = null,
        Func<ApiCertificateCheck, HttpClient>? http = null)
    {
        _transport = transport ?? (endpoint => new UdpSnmpTransport(endpoint, TimeSpan.FromSeconds(1.5)));
        _resolve = resolve ?? SnmpTarget.ResolveAsync;
        _options = options ?? new SnmpReadOptions();
        _vendors = vendors;
        _ubiquiti = ubiquiti ?? ((address, token) => UbiquitiDiscovery.AskAsync(address, TimeSpan.FromSeconds(1.5), token));
        _http = http ?? (check => ApiHttp.Create(check));
    }

    /// <summary>
    /// Un certificato fatto da se' visto per la prima volta da un accesso API (il nome
    /// dell'accesso, l'indirizzo a cui si e' chiesto e l'impronta): l'app lo ricorda, e da li'
    /// per quell'indirizzo accetta solo quello.
    /// </summary>
    public event Action<string, string, string>? CertificateSeen;

    /// <summary>La lettura con la sola community (v1 e v2c).</summary>
    public Task<Dictionary<string, object?>?> ReadAsync(string host, string community, CancellationToken cancellationToken = default) =>
        ReadAsync(host, SnmpCredentials.FromCommunity(community), string.Empty, cancellationToken);

    /// <summary>La lettura SNMP con queste credenziali (quelle predefinite delle Impostazioni).</summary>
    public Task<Dictionary<string, object?>?> ReadAsync(string host, SnmpCredentials credentials, string modelHint = "", CancellationToken cancellationToken = default) =>
        ReadAsync(host, DeviceAccess.Of(credentials), modelHint, string.Empty, cancellationToken);

    /// <summary>
    /// La lettura di un apparato com'e' per la pagina (<see cref="MapFeed.Snmp"/>), con l'accesso
    /// scelto (SNMP o API). Null se ce n'e' gia' una in corso per lo stesso indirizzo: quella
    /// arriva comunque alla pagina. modelHint: il modello scritto sulla scheda della mappa; mac:
    /// il MAC che la mappa conosce (trova l'apparato fra quelli della console UniFi).
    /// </summary>
    public Task<Dictionary<string, object?>?> ReadAsync(string host, DeviceAccess access, string modelHint = "", string mac = "", CancellationToken cancellationToken = default) =>
        ReadAsync(host, access, modelHint, mac, [], cancellationToken);

    /// <summary>
    /// La lettura per la pagina con le console UniFi a cui chiedere l'apparato se in SNMP non
    /// risponde (l'accesso «Automatico»: un AP UniFi senza agente SNMP lo conosce la console).
    /// </summary>
    public async Task<Dictionary<string, object?>?> ReadAsync(string host, DeviceAccess access, string modelHint, string mac, IReadOnlyList<ApiAccess> consoles, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(consoles);
        ArgumentNullException.ThrowIfNull(access);
        string key = host.Trim();
        if (key.Length == 0 || !_running.TryAdd(key, 0))
        {
            return null;
        }

        try
        {
            await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                return MapFeed.Snmp(key, await ReadReportAsync(key, access, modelHint, mac, _options, cancellationToken, consoles).ConfigureAwait(false));
            }
            finally
            {
                _slots.Release();
            }
        }
        finally
        {
            _running.TryRemove(key, out _);
        }
    }

    /// <summary>L'esplorazione con le credenziali SNMP predefinite (come prima degli accessi).</summary>
    public Task<SnmpExploreResult?> ExploreAsync(
        string seed, SnmpCredentials credentials, string modelHint, IProgress<SnmpExploreStep>? progress, int most = SnmpExplorer.Most, CancellationToken cancellationToken = default) =>
        ExploreAsync(seed, DeviceAccess.Of(credentials), _ => DeviceAccess.Of(credentials), modelHint, string.Empty, progress, most, cancellationToken);

    /// <summary>
    /// Esplora la rete da un apparato. Da una console UniFi letta con l'API: tutti i suoi apparati
    /// in una volta. Altrimenti a cascata (<see cref="SnmpExplorer"/>): lo legge, poi i vicini LLDP,
    /// CDP e MNDP con un indirizzo della rete locale, ognuno col suo accesso (accessFor: quello
    /// che vale per il suo indirizzo, o il predefinito). Le stesse regole delle letture (solo la
    /// rete locale, quattro alla volta in tutta l'app), senza il secondo campione del traffico. Ogni
    /// passo arriva a progress. Null se un'esplorazione e' gia' in corso.
    /// </summary>
    public async Task<SnmpExploreResult?> ExploreAsync(
        string seed,
        DeviceAccess access,
        Func<string, DeviceAccess> accessFor,
        string modelHint,
        string mac,
        IProgress<SnmpExploreStep>? progress,
        int most = SnmpExplorer.Most,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(accessFor);
        if (Interlocked.Exchange(ref _exploring, 1) == 1)
        {
            return null;
        }

        try
        {
            string first = seed.Trim();
            if (access.Api is { Kind: ApiAccess.UniFi } unifi)
            {
                return await ExploreConsoleAsync(first, unifi, mac, modelHint, progress, most, cancellationToken).ConfigureAwait(false);
            }

            SnmpReadOptions quick = _options with { SkipTraffic = true };
            return await SnmpExplorer.ExploreAsync(
                first,
                async (address, token) =>
                {
                    await _slots.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        // il modello scritto sulla scheda e l'accesso scelto valgono per l'apparato da cui si parte
                        bool start = string.Equals(address, first, StringComparison.OrdinalIgnoreCase);
                        return await ReadReportAsync(address, start ? access : accessFor(address), start ? modelHint : string.Empty, start ? mac : string.Empty, quick, token).ConfigureAwait(false);
                    }
                    finally
                    {
                        _slots.Release();
                    }
                },
                SnmpTarget.IsLocal,
                progress,
                most,
                cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            Volatile.Write(ref _exploring, 0);
        }
    }

    /// <summary>Si dimentica le letture, i protocolli v3 trovati e le console UniFi lette (la nota si chiude a chiave, gli accessi cambiano).</summary>
    public void Forget()
    {
        _last.Clear();
        _lastApi.Clear();
        _working.Clear();
        _consoles.Clear();
    }

    /// <summary>
    /// La lettura vera, SNMP o API, col nome dell'accesso scritto nel rapporto. consoles: se in
    /// SNMP l'apparato non risponde affatto, le console UniFi a cui chiederlo, una dopo l'altra (la
    /// prima che lo conosce lo legge). Alla console va la sua chiave e basta: niente UniFi Drive
    /// sull'UNAS (la chiave andrebbe a un altro apparato), solo il consiglio di come leggerne i dischi.
    /// </summary>
    internal async Task<SnmpReport> ReadReportAsync(
        string key, DeviceAccess access, string modelHint, string mac, SnmpReadOptions baseOptions, CancellationToken cancellationToken, IReadOnlyList<ApiAccess>? consoles = null)
    {
        SnmpReport report = access.Api is { } api
            ? await ReadApiAsync(key, api, mac, modelHint, cancellationToken).ConfigureAwait(false)
            : await ReadReportAsync(key, access.Snmp, modelHint, baseOptions, cancellationToken).ConfigureAwait(false);
        report = access.Profile.Length > 0 ? report with { Access = access.Profile } : report;
        if (report.Error != SnmpReport.NoAnswer || access.Api is not null || consoles is not { Count: > 0 })
        {
            return report;
        }

        // le console hanno ConsoleBudget in tutto: la pagina da' per persa una lettura dopo 100 secondi
        using CancellationTokenSource budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(ConsoleBudget);
        try
        {
            foreach (ApiAccess console in consoles.Where(one => one.Kind == ApiAccess.UniFi && one.Address.Trim().Length > 0))
            {
                SnmpReport known = await ReadApiAsync(key, console, mac, modelHint, budget.Token, askDrive: false).ConfigureAwait(false);
                if (known.Ok)
                {
                    return known with { Access = console.Profile, Hint = known.Hint.Length > 0 ? known.Hint : SnmpReport.HintConsole };
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // nessuna console ha risposto in tempo: resta il silenzio in SNMP
        }

        return report;
    }

    /// <summary>
    /// La lettura SNMP: solo verso la rete locale, con i protocolli v3 gia' trovati la volta prima
    /// per lo stesso apparato (se le credenziali sono le stesse), la lettura di prima come primo
    /// campione del traffico.
    /// </summary>
    internal async Task<SnmpReport> ReadReportAsync(string key, SnmpCredentials credentials, string modelHint, SnmpReadOptions baseOptions, CancellationToken cancellationToken)
    {
        // SNMPv3 scelto sulla scheda, ma nelle Impostazioni non c'e' l'utente: niente community al
        // suo posto (non e' quello che si e' chiesto), si dice cosa manca
        if (credentials.Version == 3 && credentials.User.Length == 0)
        {
            return new SnmpReport(key) { Error = SnmpReport.V3None, TakenAt = baseOptions.Time.GetUtcNow() };
        }

        IPAddress? address = await _resolve(key, cancellationToken).ConfigureAwait(false);
        if (address is null)
        {
            return new SnmpReport(key) { Error = SnmpReport.NotLocal, TakenAt = baseOptions.Time.GetUtcNow() };
        }

        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Longest);
        _last.TryGetValue(key, out SnmpReport? previous);
        SnmpCredentials asked = credentials.IsV3 || credentials.Community.Length > 0 ? credentials : credentials with { Community = SnmpCredentials.DefaultCommunity };
        SnmpCredentials use = _working.TryGetValue(key, out (SnmpCredentials Asked, SnmpCredentials Working) known) && known.Asked == asked ? known.Working : asked;
        SnmpSession session = new(_transport(new IPEndPoint(address, UdpSnmpTransport.Port)), use);
        SnmpReadOptions options = baseOptions with
        {
            ModelHint = modelHint.Trim(),
            Vendors = _vendors?.Invoke(),
            Ubiquiti = (_, token) => _ubiquiti(address, token)
        };

        SnmpReport report;
        try
        {
            report = await SnmpTopology.ReadAsync(session, address.ToString(), previous, options, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            report = new SnmpReport(address.ToString()) { Error = SnmpReport.TooSlow, TakenAt = baseOptions.Time.GetUtcNow(), Requests = session.Requests };
        }

        if (report.Ok)
        {
            _last[key] = report;
            if (asked.IsV3)
            {
                _working[key] = (asked, session.Working);
            }
        }

        return report;
    }

    /// <summary>
    /// La lettura con l'API: l'apparato e chi risponde per lui (la console, il router) devono essere
    /// della rete locale; la connessione va all'indirizzo risolto. UniFi: l'apparato e' quello della
    /// console col MAC o l'indirizzo giusto. askDrive: un UNAS dietro la console si chiede anche a
    /// UniFi Drive, sull'UNAS stesso e con la stessa chiave (no: solo il consiglio di come farlo).
    /// </summary>
    internal async Task<SnmpReport> ReadApiAsync(string key, ApiAccess api, string mac, string modelHint, CancellationToken cancellationToken, bool askDrive = true)
    {
        DateTimeOffset now = _options.Time.GetUtcNow();
        IPAddress? address = await _resolve(key, cancellationToken).ConfigureAwait(false);
        string written = api.Address.Trim().Length > 0 ? api.Address.Trim() : key;
        IPAddress? target = address is not null && written == key ? address : await _resolve(ApiHttp.HostOf(written), cancellationToken).ConfigureAwait(false);
        if (address is null || target is null)
        {
            return new SnmpReport(address?.ToString() ?? key) { Error = SnmpReport.NotLocal, TakenAt = now, Source = api.Kind };
        }

        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Longest);
        string connect = ApiHttp.WithAddress(written, target);
        try
        {
            if (api.Kind == ApiAccess.MikroTik)
            {
                ApiCertificateCheck check = new(api.CertificateFor(written));
                using HttpClient http = _http(check);
                SnmpReport read = await MikroTikApi.ReadAsync(http, connect, api.User, api.Password, address.ToString(), check, _options.Time, deadline.Token).ConfigureAwait(false);
                Remember(api, written, check);
                return Counted(key, read);
            }

            UniFiSnapshot snapshot = await ConsoleAsync(api, written, connect, deadline.Token).ConfigureAwait(false);
            if (snapshot.Error is not null)
            {
                return new SnmpReport(address.ToString()) { Error = snapshot.Error, TakenAt = now, Source = ApiAccess.UniFi, Requests = snapshot.Requests };
            }

            SnmpReport? found = Pick(snapshot, address, mac, target);

            // un UNAS dietro la console del sito: i dischi li dice solo UniFi Drive, sull'UNAS stesso
            if (!askDrive && found is not null && !snapshot.Drive && !address.Equals(target) && UniFiDriveApi.IsUnas(found.Model))
            {
                found = found with { Hint = SnmpReport.HintDriveKey };
            }
            else if (askDrive && !snapshot.Drive && !address.Equals(target) && (UniFiDriveApi.IsUnas(found?.Model) || (found is null && UniFiDriveApi.IsUnas(modelHint))))
            {
                (SnmpReport? drive, string? failure) = await UnasAsync(api, address, deadline.Token).ConfigureAwait(false);
                if (drive is not null)
                {
                    found = found is null ? drive : WithDrive(found, drive);
                }
                else if (found is null)
                {
                    return new SnmpReport(address.ToString())
                    {
                        Error = failure == SnmpReport.ApiKey ? SnmpReport.ApiDriveKey : SnmpReport.ApiDevice,
                        TakenAt = now,
                        Source = ApiAccess.UniFi
                    };
                }
                else if (failure == SnmpReport.ApiKey)
                {
                    found = found with { Hint = SnmpReport.HintDriveKey };
                }
            }

            return found is not null
                ? Counted(key, found)
                : new SnmpReport(address.ToString()) { Error = SnmpReport.ApiDevice, TakenAt = now, Source = ApiAccess.UniFi };
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new SnmpReport(address.ToString()) { Error = SnmpReport.TooSlow, TakenAt = now, Source = api.Kind };
        }
    }

    /// <summary>
    /// UniFi Drive chiesto all'UNAS stesso (non alla console del sito), con la stessa chiave: il
    /// rapporto coi dischi, o perche' no. Il certificato si ricorda per l'indirizzo dell'UNAS.
    /// </summary>
    private async Task<(SnmpReport? Report, string? Failure)> UnasAsync(ApiAccess api, IPAddress address, CancellationToken cancellationToken)
    {
        string written = address.ToString();
        ApiCertificateCheck check = new(api.CertificateFor(written));
        using HttpClient http = _http(check);
        (SnmpReport? report, string? failure, _) = await UniFiDriveApi.ReadAsync(http, ApiHttp.WithAddress(written, address), api.Key, written, check, _options.Time, cancellationToken).ConfigureAwait(false);
        Remember(api, written, check);
        return (report, failure);
    }

    /// <summary>L'UNAS come lo dice la console (porte, uplink, nome) coi dischi, i pool e la salute che dice Drive.</summary>
    private static SnmpReport WithDrive(SnmpReport console, SnmpReport drive) => console with
    {
        Kind = "nas",
        Model = console.Model.Length > 0 ? console.Model : drive.Model,
        Firmware = console.Firmware.Length > 0 ? console.Firmware : drive.Firmware,
        Uptime = console.Uptime ?? drive.Uptime,
        Ports = console.Ports.Count > 0 ? console.Ports : drive.Ports,
        PortsFrom = console.Ports.Count > 0 ? console.PortsFrom : drive.PortsFrom,
        Interfaces = console.Ports.Count > 0 ? console.Interfaces : drive.Interfaces,
        Health = drive.Health ?? console.Health,
        Disks = drive.Disks,
        Volumes = drive.Volumes,
        Bays = drive.Bays
    };

    /// <summary>
    /// Una lettura via API con gli errori nuovi delle porte, contati dalla lettura di prima dello
    /// stesso apparato. La stessa lettura della console (ancora fresca) resta quella gia' contata.
    /// </summary>
    private SnmpReport Counted(string key, SnmpReport report)
    {
        if (!report.Ok)
        {
            return report;
        }

        _lastApi.TryGetValue(key, out SnmpReport? previous);
        if (previous is not null && previous.TakenAt == report.TakenAt && previous.Address == report.Address)
        {
            return previous;
        }

        SnmpReport counted = SnmpTopology.WithNewErrors(report, previous, _options.Reuse);
        _lastApi[key] = counted;
        return counted;
    }

    /// <summary>L'apparato della console: col MAC che la mappa conosce, o con l'indirizzo; la console stessa se e' fra gli apparati.</summary>
    private static SnmpReport? Pick(UniFiSnapshot snapshot, IPAddress address, string mac, IPAddress console)
    {
        string wanted = Hex(mac ?? string.Empty);
        if (wanted.Length == 12 && snapshot.Reports.FirstOrDefault(one => one.Interfaces.Any(port => Hex(port.Mac) == wanted)) is { } byMac)
        {
            return byMac;
        }

        string text = address.ToString();
        return snapshot.Reports.FirstOrDefault(one => one.Address == text)
            ?? (address.Equals(console) ? snapshot.Reports.FirstOrDefault(one => one.Kind == "router") : null);
    }

    private static string Hex(string mac) => new([.. mac.Where(Uri.IsHexDigit).Select(char.ToLowerInvariant)]);

    /// <summary>
    /// La lettura di una console UniFi: una sola alla volta per console, chiave e sito, e la stessa
    /// per qualche decina di secondi (un errore per pochi: non si insiste con una chiave sbagliata).
    /// </summary>
    private Task<UniFiSnapshot> ConsoleAsync(ApiAccess api, string written, string connect, CancellationToken cancellationToken)
    {
        string fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(api.Key)))[..16];
        string cacheKey = $"{connect}|{api.Site.Trim().ToLowerInvariant()}|{fingerprint}|{api.CertificateFor(written)}";
        DateTimeOffset now = _options.Time.GetUtcNow();
        if (_consoles.TryGetValue(cacheKey, out (Task<UniFiSnapshot> Read, DateTimeOffset At) known))
        {
            bool fresh = !known.Read.IsCompleted
                || (known.Read.IsCompletedSuccessfully && now - known.At < (known.Read.Result.Error is null ? ConsoleFresh : ConsoleFailedFresh));
            if (fresh)
            {
                return known.Read.WaitAsync(cancellationToken);
            }
        }

        // la lettura non dipende da chi l'ha chiesta per primo: chi arriva dopo la aspetta anche se il primo rinuncia
        Task<UniFiSnapshot> read = ReadConsoleAsync(api, written, connect);
        _consoles[cacheKey] = (read, now);
        return read.WaitAsync(cancellationToken);
    }

    private async Task<UniFiSnapshot> ReadConsoleAsync(ApiAccess api, string written, string connect)
    {
        await Task.Yield();
        using CancellationTokenSource deadline = new(Longest);
        ApiCertificateCheck check = new(api.CertificateFor(written));
        using HttpClient http = _http(check);
        try
        {
            UniFiSnapshot snapshot = await UniFiApi.ReadAsync(http, connect, api.Key, api.Site, check, _options.Time, deadline.Token).ConfigureAwait(false);
            Remember(api, written, check);
            return snapshot;
        }
        catch (OperationCanceledException)
        {
            return UniFiSnapshot.Failed(SnmpReport.TooSlow, 0, _options.Time.GetUtcNow());
        }
    }

    /// <summary>Il certificato fatto da se' visto la prima volta a quell'indirizzo: lo ricorda l'app nell'accesso.</summary>
    private void Remember(ApiAccess api, string written, ApiCertificateCheck check)
    {
        if (api.Profile.Length > 0 && check.Expected.Length == 0 && check.Seen.Length > 0 && !check.Trusted)
        {
            CertificateSeen?.Invoke(api.Profile, ApiAccess.CertificateKey(written), check.Seen);
        }
    }

    /// <summary>Da una console UniFi: tutti i suoi apparati, quello di partenza per primo.</summary>
    private async Task<SnmpExploreResult> ExploreConsoleAsync(string seed, ApiAccess api, string mac, string modelHint, IProgress<SnmpExploreStep>? progress, int most, CancellationToken cancellationToken)
    {
        SnmpReport first = await ReadApiAsync(seed, api, mac, modelHint, cancellationToken).ConfigureAwait(false);
        if (!first.Ok && first.Error != SnmpReport.ApiDevice)
        {
            progress?.Report(new SnmpExploreStep(first.Address, first with { Access = api.Profile }, 0, 0, 1) { Seed = true });
            return new SnmpExploreResult(first.Address, [], 1, false);
        }

        IPAddress? address = await _resolve(seed, cancellationToken).ConfigureAwait(false);
        string written = api.Address.Trim().Length > 0 ? api.Address.Trim() : seed;
        IPAddress? target = await _resolve(ApiHttp.HostOf(written), cancellationToken).ConfigureAwait(false);
        if (address is null || target is null)
        {
            return new SnmpExploreResult(seed, [], 1, false);
        }

        UniFiSnapshot snapshot = await ConsoleAsync(api, written, ApiHttp.WithAddress(written, target), cancellationToken).ConfigureAwait(false);
        List<SnmpReport> order = [.. snapshot.Reports];
        SnmpReport? start = first.Ok ? order.FirstOrDefault(one => one.Address == first.Address) : null;
        if (start is not null)
        {
            order.Remove(start);
            order.Insert(0, start);
        }
        else if (first.Ok)
        {
            // l'apparato di partenza non e' fra quelli della console (un UNAS letto con Drive): per primo
            start = first;
            order.Insert(0, first);
        }

        List<string> read = [];
        int limit = Math.Max(1, most);
        foreach (SnmpReport report in order.Where(one => IPAddress.TryParse(one.Address, out IPAddress? ip) && SnmpTarget.IsLocal(ip)).Take(limit))
        {
            read.Add(report.Address);
            progress?.Report(new SnmpExploreStep(report.Address, report with { Access = api.Profile }, read.Count, Math.Min(order.Count, limit) - read.Count, 0) { Seed = report == start });
        }

        return new SnmpExploreResult(start?.Address ?? address.ToString(), read, 0, order.Count > limit);
    }

    /// <summary>
    /// La prova di un accesso (il tasto «Prova» delle Impostazioni): una lettura vera di quell'apparato,
    /// senza il traffico e senza la console UniFi letta da poco. Con l'API UniFi dice anche quanti
    /// apparati ha il sito. Il certificato fatto da se' visto torna nel risultato: chi prova un
    /// accesso non ancora salvato lo ricorda da se'. Le stesse regole delle letture: solo la rete locale.
    /// </summary>
    public async Task<AccessTest> TestAsync(string host, DeviceAccess access, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(access);
        string key = host.Trim();
        DateTimeOffset now = _options.Time.GetUtcNow();
        if (key.Length == 0)
        {
            return new AccessTest(new SnmpReport(string.Empty) { Error = SnmpReport.NotLocal, TakenAt = now, Source = access.Api?.Kind ?? "snmp" });
        }

        await _slots.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (access.Api is not { } api)
            {
                SnmpReadOptions quick = _options with { SkipTraffic = true, MostMacs = 256, MostArp = 256 };
                return new AccessTest(await ReadReportAsync(key, access.Snmp, string.Empty, quick, cancellationToken).ConfigureAwait(false));
            }

            IPAddress? address = await _resolve(key, cancellationToken).ConfigureAwait(false);
            string written = api.Address.Trim().Length > 0 ? api.Address.Trim() : key;
            IPAddress? target = address is not null && written == key ? address : await _resolve(ApiHttp.HostOf(written), cancellationToken).ConfigureAwait(false);
            if (address is null || target is null)
            {
                return new AccessTest(new SnmpReport(address?.ToString() ?? key) { Error = SnmpReport.NotLocal, TakenAt = now, Source = api.Kind });
            }

            using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(Longest);
            ApiCertificateCheck check = new(api.CertificateFor(written));
            string connect = ApiHttp.WithAddress(written, target);
            try
            {
                using HttpClient http = _http(check);
                if (api.Kind == ApiAccess.MikroTik)
                {
                    SnmpReport read = await MikroTikApi.ReadAsync(http, connect, api.User, api.Password, address.ToString(), check, _options.Time, deadline.Token).ConfigureAwait(false);
                    return new AccessTest(read) { Certificate = SelfSigned(check), CertificateHost = ApiAccess.CertificateKey(written) };
                }

                UniFiSnapshot snapshot = await UniFiApi.ReadAsync(http, connect, api.Key, api.Site, check, _options.Time, deadline.Token).ConfigureAwait(false);
                if (snapshot.Error is not null)
                {
                    return new AccessTest(new SnmpReport(address.ToString()) { Error = snapshot.Error, TakenAt = now, Source = ApiAccess.UniFi, Requests = snapshot.Requests })
                    {
                        Certificate = SelfSigned(check),
                        CertificateHost = ApiAccess.CertificateKey(written)
                    };
                }

                // la console ha risposto: l'apparato provato, se e' dei suoi (la console stessa quando e' un gateway)
                SnmpReport? device = Pick(snapshot, address, string.Empty, target);

                // non e' dei suoi: forse e' un UNAS, che risponde da se' con UniFi Drive
                if (device is null && !snapshot.Drive && !address.Equals(target))
                {
                    (SnmpReport? drive, string? failure) = await UnasAsync(api, address, deadline.Token).ConfigureAwait(false);
                    if (drive is not null)
                    {
                        return new AccessTest(drive) { Console = true, Certificate = SelfSigned(check), CertificateHost = ApiAccess.CertificateKey(written) };
                    }

                    if (failure == SnmpReport.ApiKey)
                    {
                        return new AccessTest(new SnmpReport(address.ToString()) { Error = SnmpReport.ApiDriveKey, TakenAt = now, Source = ApiAccess.UniFi })
                        {
                            Certificate = SelfSigned(check),
                            CertificateHost = ApiAccess.CertificateKey(written)
                        };
                    }
                }

                return new AccessTest(device ?? new SnmpReport(address.ToString()) { TakenAt = now, Source = ApiAccess.UniFi })
                {
                    Found = device is not null,
                    Console = address.Equals(target),
                    Devices = snapshot.Drive ? 0 : snapshot.Reports.Count,
                    Site = snapshot.Site,
                    Certificate = SelfSigned(check),
                    CertificateHost = ApiAccess.CertificateKey(written)
                };
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new AccessTest(new SnmpReport(address.ToString()) { Error = SnmpReport.TooSlow, TakenAt = now, Source = api.Kind });
            }
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <summary>L'impronta del certificato visto, se non e' di quelli di cui il sistema si fida gia'.</summary>
    private static string SelfSigned(ApiCertificateCheck check) => check.Trusted ? string.Empty : check.Seen;
}

/// <summary>
/// Com'e' andata la prova di un accesso: la lettura dell'apparato (o perche' non e' riuscita). Con
/// l'API UniFi anche quanti apparati ha il sito e se l'indirizzo provato e' uno dei suoi.
/// </summary>
public sealed record AccessTest(SnmpReport Report)
{
    /// <summary>UniFi: l'indirizzo provato e' un apparato della console.</summary>
    public bool Found { get; init; } = true;

    /// <summary>UniFi: l'indirizzo provato e' quello della console.</summary>
    public bool Console { get; init; }

    /// <summary>UniFi: quanti apparati ha il sito.</summary>
    public int Devices { get; init; }

    /// <summary>UniFi: il sito letto.</summary>
    public string Site { get; init; } = string.Empty;

    /// <summary>L'impronta SHA-256 del certificato fatto da se' visto (vuota: nessuno, o uno di cui il sistema si fida).</summary>
    public string Certificate { get; init; } = string.Empty;

    /// <summary>A quale indirizzo l'ha presentato (la chiave con cui l'accesso lo ricorda).</summary>
    public string CertificateHost { get; init; } = string.Empty;

    /// <summary>Il certificato visto non e' quello ricordato per quell'indirizzo.</summary>
    public bool CertificateChanged => Report.Error == SnmpReport.ApiCertificate;
}
