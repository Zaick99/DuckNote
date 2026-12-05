using System.Globalization;
using System.Net;
using DuckNote.Scan.Snmp;
using DuckNote.Scan.Wire;

namespace DuckNote.Scan.Probes;

/// <summary>
/// La domanda al gruppo system di un host durante l'analisi: descrizione, nome, posto, tempo
/// acceso. In v2c con la community; in v3 con l'utente delle Impostazioni (e la community di
/// riserva se l'apparato v3 non lo parla e le Impostazioni lo permettono).
/// </summary>
public static class SnmpProbe
{
    private const int Port = 161;

    public static async Task<IReadOnlyDictionary<string, string>> AskAsync(
        string address, string community, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        byte[] request = SnmpMessage.BuildGet(community, SnmpMessage.SystemGroup, Random.Shared.Next(1, 2_147_483_000));
        byte[]? reply = await UdpExchange.AskAsync(address, Port, request, timeout, cancellationToken)
                                         .ConfigureAwait(false);

        return reply is null
            ? new Dictionary<string, string>()
            : SnmpMessage.ReadResponse(reply, SnmpMessage.SystemGroup);
    }

    /// <summary>Con l'utente v3, se c'e'; altrimenti (o se v3 tace e la riserva e' permessa) con la community.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> AskAsync(
        string address, string community, SnmpCredentials? v3, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        if (v3 is { IsV3: true })
        {
            IReadOnlyDictionary<string, string> found = await AskV3Async(address, v3, timeout, cancellationToken).ConfigureAwait(false);
            if (found.Count > 0 || !v3.Fallback)
            {
                return found;
            }
        }

        return await AskAsync(address, community, timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Il gruppo system in SNMPv3: gli stessi campi, scritti come quelli di v2c.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> AskV3Async(
        string address, SnmpCredentials credentials, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        Dictionary<string, string> values = [];
        if (!IPAddress.TryParse(address, out IPAddress? ip))
        {
            return values;
        }

        SnmpSession session = new(new UdpSnmpTransport(new IPEndPoint(ip, Port), timeout), credentials with { Fallback = false }, retries: 0);
        IReadOnlyList<uint[]> oids = [.. SnmpMessage.SystemGroup.Select(item => item.Oid.Select(arc => (uint)arc).ToArray())];
        IReadOnlyList<SnmpBinding>? bindings = await session.GetAsync(oids, cancellationToken).ConfigureAwait(false);
        if (bindings is null)
        {
            return values;
        }

        for (int i = 0; i < SnmpMessage.SystemGroup.Count; i++)
        {
            SnmpBinding? binding = bindings.FirstOrDefault(one => one.Oid.AsSpan().SequenceEqual(oids[i]));
            if (binding is not { Value.IsMissing: false } found)
            {
                continue;
            }

            string text = found.Value.Type == SnmpValue.TimeTicks
                ? Uptime(found.Value.AsUnsigned())
                : found.Value.AsText(400);
            if (text.Length > 0)
            {
                values[SnmpMessage.SystemGroup[i].Field] = text;
            }
        }

        return values;
    }

    /// <summary>Il tempo acceso come lo scrive la lettura v2c: "3g 04:05:06".</summary>
    private static string Uptime(ulong ticks)
    {
        TimeSpan uptime = TimeSpan.FromSeconds(ticks / 100.0);
        return string.Create(CultureInfo.InvariantCulture, $"{uptime.Days}g {uptime.Hours:00}:{uptime.Minutes:00}:{uptime.Seconds:00}");
    }
}
