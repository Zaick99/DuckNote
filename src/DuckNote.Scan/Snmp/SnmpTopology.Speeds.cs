namespace DuckNote.Scan.Snmp;

/// <summary>
/// La negoziazione delle porte (MAU-MIB, RFC 4836): le velocita' che la porta sa fare, quelle che
/// annuncia e quelle che annuncia l'apparato dall'altra parte del cavo. Servono a capire perche'
/// una porta Gigabit va a 100 Mbit/s: se anche l'altro capo regge 1 Gbit/s, il problema e' il cavo
/// (il Gigabit usa le quattro coppie, i 100 Mbit/s due: con una coppia rotta la porta scende a 100);
/// se l'altro capo arriva solo a 100, va bene cosi'; se la porta e' fissata a 100, l'ha voluto chi
/// gestisce l'apparato. Solo lettura, come tutto il resto.
/// </summary>
public static partial class SnmpTopology
{
    // ifMauAutoNegTable: indice ifIndex.ifMauIndex
    private static readonly uint[] MauAutoNegAdminStatus = SnmpPdu.Oid("1.3.6.1.2.1.26.5.1.1.1");
    private static readonly uint[] MauAutoNegCapability = SnmpPdu.Oid("1.3.6.1.2.1.26.5.1.1.9");
    private static readonly uint[] MauAutoNegAdvertised = SnmpPdu.Oid("1.3.6.1.2.1.26.5.1.1.10");
    private static readonly uint[] MauAutoNegReceived = SnmpPdu.Oid("1.3.6.1.2.1.26.5.1.1.11");

    /// <summary>
    /// La negoziazione di una porta, in Mbit/s (0: non si sa): quello che sa fare, quello che
    /// annuncia, quello che annuncia l'altro capo; Off se la negoziazione e' spenta (velocita' fissa).
    /// </summary>
    internal readonly record struct Negotiation(long Capable, long Advertised, long Received, bool Off);

    /// <summary>
    /// La tabella della negoziazione per ifIndex (la prima MAU di ogni porta). Vuota se l'apparato
    /// non ha MAU-MIB: costa una domanda sola.
    /// </summary>
    private static async Task<Dictionary<int, Negotiation>> NegotiationAsync(SnmpSession session, int most, CancellationToken cancellationToken)
    {
        Dictionary<int, long> capable = Fastest(await RowsAsync(session, MauAutoNegCapability, most, cancellationToken).ConfigureAwait(false));
        if (capable.Count == 0)
        {
            return [];
        }

        Dictionary<int, long> advertised = Fastest(await RowsAsync(session, MauAutoNegAdvertised, most, cancellationToken).ConfigureAwait(false));
        Dictionary<int, long> received = Fastest(await RowsAsync(session, MauAutoNegReceived, most, cancellationToken).ConfigureAwait(false));
        Dictionary<int, bool> off = [];
        foreach ((uint[] index, SnmpValue value) in await RowsAsync(session, MauAutoNegAdminStatus, most, cancellationToken).ConfigureAwait(false))
        {
            if (index.Length == 2 && index[0] is > 0 and <= int.MaxValue)
            {
                off.TryAdd((int)index[0], value.AsLong() == 2);
            }
        }

        Dictionary<int, Negotiation> table = [];
        foreach ((int index, long can) in capable)
        {
            table[index] = new Negotiation(can, advertised.GetValueOrDefault(index), received.GetValueOrDefault(index), off.GetValueOrDefault(index));
        }

        return table;
    }

    /// <summary>La velocita' piu' alta di ogni riga (ifIndex.ifMauIndex), la prima MAU per porta.</summary>
    private static Dictionary<int, long> Fastest(List<(uint[] Index, SnmpValue Value)> rows)
    {
        Dictionary<int, long> fastest = [];
        foreach ((uint[] index, SnmpValue value) in rows)
        {
            if (index.Length == 2 && index[0] is > 0 and <= int.MaxValue && value.Type == SnmpValue.OctetString)
            {
                fastest.TryAdd((int)index[0], FastestOf(value.Raw));
            }
        }

        return fastest;
    }

    /// <summary>
    /// La velocita' piu' alta in un insieme di IANAifMauAutoNegCapBits (BITS: il bit 0 e' il piu'
    /// alto del primo byte): 1000 (bit 12-15, 1000BASE-X e -T), 100 (bit 3-7), 10 (bit 1-2); 0 se nessuna.
    /// </summary>
    internal static long FastestOf(byte[] bits)
    {
        bool Has(int bit) => bit / 8 < bits.Length && (bits[bit / 8] & (0x80 >> (bit % 8))) != 0;
        return Has(12) || Has(13) || Has(14) || Has(15) ? 1000
            : Has(3) || Has(4) || Has(5) || Has(6) || Has(7) ? 100
            : Has(1) || Has(2) ? 10
            : 0;
    }

    /// <summary>
    /// La porta con quello che dice la negoziazione: la velocita' piu' alta (la piu' alta fra nome e
    /// MAU-MIB: i bit di MAU-MIB non vanno oltre 1 Gbit/s), quella dell'altro capo (solo con la porta
    /// su e la negoziazione accesa) e il limite messo da chi gestisce l'apparato (velocita' fissa, o
    /// annunciata meno di quanto la porta sappia fare).
    /// </summary>
    internal static SnmpInterface Negotiated(SnmpInterface one, Negotiation said)
    {
        long limit = said.Off ? (one.IsUp ? one.SpeedMbps : 0)
            : said.Advertised > 0 && said.Capable > 0 && said.Advertised < said.Capable ? said.Advertised
            : 0;
        return one with
        {
            MaxSpeedMbps = Math.Max(one.MaxSpeedMbps, said.Capable),
            PeerMaxSpeedMbps = !said.Off && one.IsUp ? said.Received : 0,
            LimitMbps = limit
        };
    }
}
