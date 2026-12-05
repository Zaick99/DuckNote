using System.Collections.Concurrent;
using System.Net;
using DuckNote.Scan;
using DuckNote.Scan.Snmp;

namespace DuckNote.App.Scanning;

/// <summary>
/// Le letture SNMP che chiede la mappa, per gli apparati con l'interruttore SNMP acceso: solo
/// verso la rete locale, una per apparato alla volta, poche insieme. L'ultima lettura riuscita
/// di ogni apparato resta qui: fa da primo campione del traffico della lettura dopo. Niente
/// WPF qui: lo usano le due app (e le prove, con un agente finto).
/// </summary>
public sealed class SnmpReader
{
    /// <summary>Oltre questo tempo una lettura si interrompe (uno switch lento con una tabella MAC enorme).</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromSeconds(90);

    private readonly ConcurrentDictionary<string, SnmpReport> _last = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (SnmpCredentials Asked, SnmpCredentials Working)> _working = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, byte> _running = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _slots = new(4, 4);
    private readonly Func<IPEndPoint, ISnmpTransport> _transport;
    private readonly Func<string, CancellationToken, Task<IPAddress?>> _resolve;
    private readonly SnmpReadOptions _options;
    private readonly Func<IVendorLookup?>? _vendors;
    private readonly Func<IPAddress, CancellationToken, Task<UbiquitiInfo?>> _ubiquiti;
    private int _exploring;

    public SnmpReader(
        Func<IPEndPoint, ISnmpTransport>? transport = null,
        Func<string, CancellationToken, Task<IPAddress?>>? resolve = null,
        SnmpReadOptions? options = null,
        Func<IVendorLookup?>? vendors = null,
        Func<IPAddress, CancellationToken, Task<UbiquitiInfo?>>? ubiquiti = null)
    {
        _transport = transport ?? (endpoint => new UdpSnmpTransport(endpoint, TimeSpan.FromSeconds(1.5)));
        _resolve = resolve ?? SnmpTarget.ResolveAsync;
        _options = options ?? new SnmpReadOptions();
        _vendors = vendors;
        _ubiquiti = ubiquiti ?? ((address, token) => UbiquitiDiscovery.AskAsync(address, TimeSpan.FromSeconds(1.5), token));
    }

    /// <summary>La lettura con la sola community (v1 e v2c).</summary>
    public Task<Dictionary<string, object?>?> ReadAsync(string host, string community, CancellationToken cancellationToken = default) =>
        ReadAsync(host, SnmpCredentials.FromCommunity(community), string.Empty, cancellationToken);

    /// <summary>
    /// La lettura di un apparato com'e' per la pagina (<see cref="MapFeed.Snmp"/>). Null se ce n'e'
    /// gia' una in corso per lo stesso indirizzo: quella arriva comunque alla pagina. modelHint:
    /// il modello scritto sulla scheda della mappa, per riconoscere quello del catalogo.
    /// </summary>
    public async Task<Dictionary<string, object?>?> ReadAsync(string host, SnmpCredentials credentials, string modelHint = "", CancellationToken cancellationToken = default)
    {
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
                return MapFeed.Snmp(key, await ReadReportAsync(key, credentials, modelHint, _options, cancellationToken).ConfigureAwait(false));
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

    /// <summary>
    /// Esplora la rete da un apparato (<see cref="SnmpExplorer"/>): lo legge, poi i vicini LLDP e
    /// CDP con un indirizzo della rete locale, a cascata. Le stesse regole delle letture (solo la
    /// rete locale, quattro letture alla volta in tutta l'app), senza il secondo campione del
    /// traffico. Ogni passo arriva a progress. Null se un'esplorazione e' gia' in corso.
    /// </summary>
    public async Task<SnmpExploreResult?> ExploreAsync(
        string seed, SnmpCredentials credentials, string modelHint, IProgress<SnmpExploreStep>? progress, int most = SnmpExplorer.Most, CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _exploring, 1) == 1)
        {
            return null;
        }

        try
        {
            string first = seed.Trim();
            SnmpReadOptions quick = _options with { SkipTraffic = true };
            return await SnmpExplorer.ExploreAsync(
                first,
                async (address, token) =>
                {
                    await _slots.WaitAsync(token).ConfigureAwait(false);
                    try
                    {
                        // il modello scritto sulla scheda vale solo per l'apparato da cui si parte
                        return await ReadReportAsync(address, credentials, string.Equals(address, first, StringComparison.OrdinalIgnoreCase) ? modelHint : string.Empty, quick, token).ConfigureAwait(false);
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

    /// <summary>Si dimentica le letture e i protocolli v3 trovati (la nota si chiude a chiave, le credenziali cambiano).</summary>
    public void Forget()
    {
        _last.Clear();
        _working.Clear();
    }

    /// <summary>
    /// La lettura vera: solo verso la rete locale, con i protocolli v3 gia' trovati la volta
    /// prima per lo stesso apparato (se le credenziali sono le stesse), la lettura di prima come
    /// primo campione del traffico.
    /// </summary>
    internal async Task<SnmpReport> ReadReportAsync(string key, SnmpCredentials credentials, string modelHint, SnmpReadOptions baseOptions, CancellationToken cancellationToken)
    {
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
}
