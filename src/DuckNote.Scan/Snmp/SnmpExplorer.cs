using System.Net;

namespace DuckNote.Scan.Snmp;

/// <summary>Un passo dell'esplorazione: un apparato letto (o che non ha risposto) e come va il giro.</summary>
/// <param name="Address">L'indirizzo chiesto.</param>
/// <param name="Report">La lettura, se e' riuscita ed e' un apparato nuovo (per quello di partenza anche se non ha risposto: col perche'); null se non ha risposto o era gia' letto.</param>
/// <param name="Done">Gli apparati letti finora.</param>
/// <param name="Waiting">Quelli ancora da leggere (in coda o in lettura).</param>
/// <param name="Silent">Quelli che non hanno risposto.</param>
public sealed record SnmpExploreStep(string Address, SnmpReport? Report, int Done, int Waiting, int Silent)
{
    /// <summary>E' l'apparato da cui si e' partiti (Address e' gia' il suo indirizzo vero).</summary>
    public bool Seed { get; init; }
}

/// <summary>Com'e' finita: gli indirizzi letti (il primo e' quello di partenza), quanti non hanno risposto, se ci si e' fermati prima.</summary>
public sealed record SnmpExploreResult(string Seed, IReadOnlyList<string> Read, int Silent, bool Cut);

/// <summary>
/// L'esplorazione a cascata via SNMP: si legge un apparato, poi i vicini LLDP e CDP che dicono
/// un indirizzo di gestione della rete locale, poi i loro vicini, finche' ce ne sono. Al massimo
/// Most apparati (e il doppio di tentativi), Together alla volta, Longest in tutto. I vicini che
/// si dicono solo telefoni o computer non si leggono: sono gia' nella lettura di chi li vede. Lo
/// stesso apparato raggiunto da due indirizzi (due SVI, un'interfaccia di gestione e una di
/// servizio) si legge una volta: lo riconosce il seriale o il MAC piu' basso delle sue interfacce.
/// </summary>
public static class SnmpExplorer
{
    public const int Most = 64;
    public const int Together = 4;
    public static readonly TimeSpan Longest = TimeSpan.FromMinutes(5);

    /// <summary>Quello che fa di un vicino un apparato di rete da leggere (LLDP, CDP).</summary>
    private static readonly string[] NetworkCapabilities = ["bridge", "router", "ap", "repeater", "docsis"];

    /// <param name="seed">Da dove si parte: un indirizzo o un nome (lo risolve read).</param>
    /// <param name="read">Legge un apparato (con le credenziali e le regole di chi chiama).</param>
    /// <param name="allowed">Se un indirizzo detto da un vicino si puo' leggere (solo la rete locale).</param>
    public static async Task<SnmpExploreResult> ExploreAsync(
        string seed,
        Func<string, CancellationToken, Task<SnmpReport>> read,
        Func<IPAddress, bool> allowed,
        IProgress<SnmpExploreStep>? progress = null,
        int most = Most,
        TimeSpan? longest = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(allowed);

        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(longest ?? Longest);

        string start = seed.Trim();
        Queue<string> queue = new();
        queue.Enqueue(start);
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase) { start };
        HashSet<string> identities = new(StringComparer.OrdinalIgnoreCase);
        List<string> done = [];
        List<Task<(string Address, SnmpReport Report)>> running = [];
        string first = start;
        int silent = 0;
        int tried = 0;
        bool cut = false;
        int limit = Math.Max(1, most);

        while (queue.Count > 0 || running.Count > 0)
        {
            // un muto libera il suo posto: si prova il prossimo, fino al doppio dei tentativi
            while (queue.Count > 0 && running.Count < Together && done.Count + running.Count < limit && tried < limit * 2 && !deadline.IsCancellationRequested)
            {
                tried++;
                running.Add(ReadOneAsync(queue.Dequeue(), read, deadline.Token, cancellationToken));
            }

            if (running.Count == 0)
            {
                // niente in lettura e niente che possa partire: quello che resta in coda non si legge
                cut = queue.Count > 0;
                break;
            }

            Task<(string Address, SnmpReport Report)> finished = await Task.WhenAny(running).ConfigureAwait(false);
            running.Remove(finished);
            (string address, SnmpReport report) = await finished.ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // il primo: da qui in poi conta il suo indirizzo vero (il nome scritto sulla scheda si e' risolto)
            bool seedRead = string.Equals(address, start, StringComparison.OrdinalIgnoreCase);
            if (seedRead && report.Address.Length > 0)
            {
                first = report.Address;
                seen.Add(first);
            }

            if (!report.Ok)
            {
                // il primo che non risponde porta il suo perche' (la chiave, la community): la scheda lo mostra
                silent++;
                progress?.Report(new SnmpExploreStep(seedRead ? first : address, seedRead ? report : null, done.Count, queue.Count + running.Count, silent) { Seed = seedRead });
                continue;
            }

            string identity = IdentityOf(report);
            if (identity.Length > 0 && !identities.Add(identity))
            {
                progress?.Report(new SnmpExploreStep(address, null, done.Count, queue.Count + running.Count, silent));
                continue;
            }

            string where = seedRead ? first : address;
            done.Add(where);
            foreach (SnmpNeighbor neighbor in report.Neighbors)
            {
                if (Worth(neighbor) && IPAddress.TryParse(neighbor.Address, out IPAddress? next) && allowed(next) && seen.Add(next.ToString()))
                {
                    queue.Enqueue(next.ToString());
                }
            }

            progress?.Report(new SnmpExploreStep(where, report, done.Count, queue.Count + running.Count, silent) { Seed = seedRead });
        }

        // il tempo e' finito con qualche lettura ancora in corso
        cut |= deadline.IsCancellationRequested && !cancellationToken.IsCancellationRequested;
        return new SnmpExploreResult(first, done, silent, cut);
    }

    /// <summary>Un vicino da leggere: un apparato di rete, o uno che non dice cos'e'.</summary>
    public static bool Worth(SnmpNeighbor neighbor)
    {
        if (neighbor.Capabilities.Count == 0)
        {
            return true;
        }

        bool Has(string capability) => neighbor.Capabilities.Contains(capability, StringComparer.OrdinalIgnoreCase);

        // un telefono dice «bridge» per la porta del PC: non e' uno switch (e non parla SNMP), salvo
        // che faccia anche da router o da access point
        if (Has("phone") && !Has("router") && !Has("ap"))
        {
            return false;
        }

        return neighbor.Capabilities.Any(one => NetworkCapabilities.Contains(one, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>Chi e' l'apparato, al di la' dell'indirizzo: il seriale, o il MAC piu' basso delle sue interfacce.</summary>
    public static string IdentityOf(SnmpReport report)
    {
        if (report.Serial.Length > 0)
        {
            return "s:" + report.Serial;
        }

        string? mac = report.Interfaces.Select(one => one.Mac).Where(one => one.Length > 0 && one != "00:00:00:00:00:00")
            .Order(StringComparer.OrdinalIgnoreCase).FirstOrDefault();
        return mac is null ? string.Empty : "m:" + mac;
    }

    private static async Task<(string Address, SnmpReport Report)> ReadOneAsync(
        string address, Func<string, CancellationToken, Task<SnmpReport>> read, CancellationToken deadline, CancellationToken cancellationToken)
    {
        try
        {
            return (address, await read(address, deadline).ConfigureAwait(false));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (address, new SnmpReport(address) { Error = SnmpReport.TooSlow });
        }
    }
}
