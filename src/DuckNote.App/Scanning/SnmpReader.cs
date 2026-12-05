using System.Collections.Concurrent;
using System.Net;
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
    private readonly ConcurrentDictionary<string, byte> _running = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _slots = new(4, 4);
    private readonly Func<IPEndPoint, ISnmpTransport> _transport;
    private readonly Func<string, CancellationToken, Task<IPAddress?>> _resolve;
    private readonly SnmpReadOptions _options;

    public SnmpReader(
        Func<IPEndPoint, ISnmpTransport>? transport = null,
        Func<string, CancellationToken, Task<IPAddress?>>? resolve = null,
        SnmpReadOptions? options = null)
    {
        _transport = transport ?? (endpoint => new UdpSnmpTransport(endpoint, TimeSpan.FromSeconds(1.5)));
        _resolve = resolve ?? SnmpTarget.ResolveAsync;
        _options = options ?? new SnmpReadOptions();
    }

    /// <summary>
    /// La lettura di un apparato com'e' per la pagina (<see cref="MapFeed.Snmp"/>). Null se ce n'e'
    /// gia' una in corso per lo stesso indirizzo: quella arriva comunque alla pagina.
    /// </summary>
    public async Task<Dictionary<string, object?>?> ReadAsync(string host, string community, CancellationToken cancellationToken = default)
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
                return MapFeed.Snmp(key, await ReadReportAsync(key, community, cancellationToken).ConfigureAwait(false));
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

    /// <summary>Si dimentica le letture (la nota si chiude a chiave, la community cambia).</summary>
    public void Forget() => _last.Clear();

    private async Task<SnmpReport> ReadReportAsync(string key, string community, CancellationToken cancellationToken)
    {
        IPAddress? address = await _resolve(key, cancellationToken).ConfigureAwait(false);
        if (address is null)
        {
            return new SnmpReport(key) { Error = SnmpReport.NotLocal, TakenAt = _options.Time.GetUtcNow() };
        }

        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(Longest);
        _last.TryGetValue(key, out SnmpReport? previous);
        SnmpSession session = new(_transport(new IPEndPoint(address, UdpSnmpTransport.Port)), community.Length > 0 ? community : "public");

        SnmpReport report;
        try
        {
            report = await SnmpTopology.ReadAsync(session, address.ToString(), previous, _options, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            report = new SnmpReport(address.ToString()) { Error = SnmpReport.TooSlow, TakenAt = _options.Time.GetUtcNow(), Requests = session.Requests };
        }

        if (report.Ok)
        {
            _last[key] = report;
        }

        return report;
    }
}
