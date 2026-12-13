using System.Text;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Tests;

/// <summary>Lo switch finto delle prove SNMP (v2c e v3).</summary>
internal static class SnmpFakes
{
    // ------------------------------------------------------------------ lo switch finto

    /// <summary>
    /// Uno switch a 24 porte con quattro interfacce in uso, una VLAN, un vicino LLDP che e' uno
    /// switch (Te1/1/1), un NAS con lldpd (Gi1/0/2), un telefono Cisco in CDP (Gi1/0/1) con un PC
    /// dietro, e i contatori che crescono col tempo dell'orologio finto.
    /// </summary>
    public static FakeAgent Switch(ManualClock clock)
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "DuckSwitch 24");
        agent.Set("1.3.6.1.2.1.1.2.0", () => new SnmpValue(SnmpValue.ObjectId, Ber.Oid(SnmpPdu.Oid("1.3.6.1.4.1.99999.1"))));
        agent.Set("1.3.6.1.2.1.1.3.0", () => new SnmpValue(SnmpValue.TimeTicks, Ber.Unsigned(agent.Uptime)));
        agent.Text("1.3.6.1.2.1.1.5.0", "sw-core");
        agent.Text("1.3.6.1.2.1.1.6.0", "Rack 1");

        (int Index, string Descr, string Name, int Type, long Mbps, string Mac, int Status, double In, double Out)[] ports =
        [
            (1, "GigabitEthernet1/0/1", "Gi1/0/1", 6, 1000, "001122000001", 1, 125_000, 1_250_000),
            (2, "GigabitEthernet1/0/2", "Gi1/0/2", 6, 1000, "001122000002", 1, 50_000, 60_000),
            (3, "GigabitEthernet1/0/3", "Gi1/0/3", 6, 1000, "001122000003", 2, 0, 0),
            (4, "TenGigabitEthernet1/1/1", "Te1/1/1", 6, 10000, "001122000004", 1, 12_500_000, 2_500_000),
            (100, "Vlan1", "Vlan1", 53, 1000, "001122000064", 1, 1_000, 1_000)
        ];
        foreach ((int index, string descr, string name, int type, long mbps, string mac, int status, double inRate, double outRate) in ports)
        {
            agent.Text($"1.3.6.1.2.1.2.2.1.2.{index}", descr);
            agent.Int($"1.3.6.1.2.1.2.2.1.3.{index}", type);
            agent.Gauge($"1.3.6.1.2.1.2.2.1.5.{index}", (uint)Math.Min(mbps * 1_000_000, uint.MaxValue));
            agent.Set($"1.3.6.1.2.1.2.2.1.6.{index}", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString(mac)));
            agent.Int($"1.3.6.1.2.1.2.2.1.8.{index}", status);
            agent.Text($"1.3.6.1.2.1.31.1.1.1.1.{index}", name);
            agent.Counter64($"1.3.6.1.2.1.31.1.1.1.6.{index}", () => 5_000_000_000UL + (ulong)(clock.Seconds * inRate));
            agent.Counter64($"1.3.6.1.2.1.31.1.1.1.10.{index}", () => 7_000_000_000UL + (ulong)(clock.Seconds * outRate));
            agent.Gauge($"1.3.6.1.2.1.31.1.1.1.15.{index}", (uint)mbps);
            agent.Text($"1.3.6.1.2.1.31.1.1.1.18.{index}", index == 1 ? "Telefono reception" : string.Empty);
        }

        // lo stato delle porte: la 3 spenta da chi gestisce lo switch; da quando ognuna e' cosi'
        // (0: da prima che l'agente partisse); gli errori (sulla 2 crescono, 2 al secondo); il duplex
        // (EtherLike-MIB: la 2 in half duplex, la 3 non lo sa, la VLAN non e' nella tabella)
        foreach ((int index, int admin, uint change, uint duplex) in new[] { (1, 1, 100_000u, 3u), (2, 1, 0u, 2u), (3, 2, 50_000u, 1u), (4, 1, 123_000u, 3u), (100, 1, 0u, 0u) })
        {
            agent.Int($"1.3.6.1.2.1.2.2.1.7.{index}", admin);
            agent.Set($"1.3.6.1.2.1.2.2.1.9.{index}", () => new SnmpValue(SnmpValue.TimeTicks, Ber.Unsigned(change)));
            if (duplex > 0)
            {
                agent.Int($"1.3.6.1.2.1.10.7.2.1.19.{index}", duplex);
            }

            agent.Counter32($"1.3.6.1.2.1.2.2.1.14.{index}", () => index switch { 1 => 7, 2 => (uint)(clock.Seconds * 2), _ => 0 });
            agent.Counter32($"1.3.6.1.2.1.2.2.1.20.{index}", () => index == 2 ? 1u : 0u);
        }

        // LLDP: le porte locali hanno numeri suoi (101-104), i nomi dicono quali interfacce sono
        foreach ((int number, string id, string desc) in new[] { (101, "Gi1/0/1", "GigabitEthernet1/0/1"), (102, "Gi1/0/2", "GigabitEthernet1/0/2"), (104, "Te1/1/1", "TenGigabitEthernet1/1/1") })
        {
            agent.Text($"1.0.8802.1.1.2.1.3.7.1.3.{number}", id);
            agent.Text($"1.0.8802.1.1.2.1.3.7.1.4.{number}", desc);
        }

        // un vicino sulla 104 (Te1/1/1): uno switch col MAC come chassis e il nome della porta
        const string Floor = "0.104.1";
        agent.Int($"1.0.8802.1.1.2.1.4.1.1.4.{Floor}", 4);
        agent.Set($"1.0.8802.1.1.2.1.4.1.1.5.{Floor}", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("00AABBCCDD01")));
        agent.Int($"1.0.8802.1.1.2.1.4.1.1.6.{Floor}", 5);
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.7.{Floor}", "Te1/0/48");
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.8.{Floor}", "TenGigabitEthernet1/0/48");
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.9.{Floor}", "sw-floor1");
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.10.{Floor}", "Floor switch");
        agent.Int($"1.0.8802.1.1.2.1.4.2.1.3.{Floor}.1.4.192.168.1.2", 2);

        // un NAS con lldpd sulla 102 (Gi1/0/2): la porta e' il MAC, il nome e' nella descrizione;
        // l'indirizzo di gestione senza la lunghezza nell'indice (alcuni apparati fanno cosi')
        const string Nas = "0.102.2";
        agent.Int($"1.0.8802.1.1.2.1.4.1.1.4.{Nas}", 4);
        agent.Set($"1.0.8802.1.1.2.1.4.1.1.5.{Nas}", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("00AABBCCDD02")));
        agent.Int($"1.0.8802.1.1.2.1.4.1.1.6.{Nas}", 3);
        agent.Set($"1.0.8802.1.1.2.1.4.1.1.7.{Nas}", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("00AABBCCDD02")));
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.8.{Nas}", "eth0");
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.9.{Nas}", "nas");
        agent.Text($"1.0.8802.1.1.2.1.4.1.1.10.{Nas}", "Debian GNU/Linux 13");
        agent.Int($"1.0.8802.1.1.2.1.4.2.1.3.{Nas}.1.192.168.1.20", 2);

        // CDP sulla Gi1/0/1: un telefono Cisco
        agent.Int("1.3.6.1.4.1.9.9.23.1.2.1.1.3.1.1", 1);
        agent.Set("1.3.6.1.4.1.9.9.23.1.2.1.1.4.1.1", () => new SnmpValue(SnmpValue.OctetString, [192, 168, 1, 50]));
        agent.Text("1.3.6.1.4.1.9.9.23.1.2.1.1.6.1.1", "SEP001122334455");
        agent.Text("1.3.6.1.4.1.9.9.23.1.2.1.1.7.1.1", "Port 1");
        agent.Text("1.3.6.1.4.1.9.9.23.1.2.1.1.8.1.1", "Cisco IP Phone 7841");

        // le porte del bridge e la tabella MAC per VLAN
        for (int port = 1; port <= 4; port++)
        {
            agent.Int($"1.3.6.1.2.1.17.1.4.1.2.{port}", port);
        }

        foreach ((string mac, int port) in new[]
        {
            ("001122334455", 1), ("00AABBCCDD03", 1), ("00AABBCCDD02", 2), ("00AABBCCDD01", 4), ("00AABBCCDD10", 4),
            ("001122000064", 0), ("01005E000001", 3), ("001122000001", 1)
        })
        {
            string arcs = string.Join('.', Convert.FromHexString(mac));
            agent.Int($"1.3.6.1.2.1.17.7.1.2.2.1.2.1.{arcs}", port);
        }

        // ARP
        agent.Set("1.3.6.1.2.1.4.22.1.2.100.192.168.1.20", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("00AABBCCDD02")));
        agent.Set("1.3.6.1.2.1.4.22.1.2.100.192.168.1.30", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("00AABBCCDD03")));
        agent.Set("1.3.6.1.2.1.4.22.1.2.100.192.168.1.99", () => new SnmpValue(SnmpValue.OctetString, Convert.FromHexString("000000000000")));
        return agent;
    }
}

internal sealed class ManualClock : TimeProvider
{
    private long _ticks = TimeSpan.TicksPerHour;

    public double Seconds => (double)_ticks / TimeSpan.TicksPerSecond;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => _ticks;

    public override DateTimeOffset GetUtcNow() => new DateTimeOffset(2026, 12, 5, 9, 0, 0, TimeSpan.Zero).AddTicks(_ticks);

    public void Advance(TimeSpan span) => _ticks += span.Ticks;
}

// ------------------------------------------------------------------ l'agente finto

internal sealed record Decoded(int Version, string Community, byte Type, int Id, int NonRepeaters, int MaxRepetitions, List<uint[]> Oids);

/// <summary>
/// Un agente SNMP v1/v2c in memoria: Get, GetNext e GetBulk sul suo albero, tooBig oltre una
/// certa dimensione, community, richieste perse, e (per le prove) uno che torna indietro.
/// </summary>
internal sealed class FakeAgent : ISnmpTransport
{
    private readonly SortedDictionary<uint[], Func<SnmpValue>> _tree = new(Comparer<uint[]>.Create((a, b) => SnmpPdu.Compare(a, b)));

    public string Community { get; init; } = "public";

    public bool OnlyV1 { get; init; }

    public bool Backwards { get; init; }

    public int MaxPacket { get; init; } = 60_000;

    public int Drop { get; set; }

    public int TooBig { get; private set; }

    public ulong Uptime { get; set; } = 123_456;

    public List<byte> Types { get; } = [];

    public void Set(string oid, Func<SnmpValue> value) => _tree[SnmpPdu.Oid(oid)] = value;

    public void Text(string oid, string text) => Set(oid, () => new SnmpValue(SnmpValue.OctetString, Encoding.UTF8.GetBytes(text)));

    public void Int(string oid, long value) => Set(oid, () => new SnmpValue(SnmpValue.Integer, Ber.Integer(value)));

    public void Gauge(string oid, uint value) => Set(oid, () => new SnmpValue(SnmpValue.Gauge32, Ber.Unsigned(value)));

    public void Counter32(string oid, Func<uint> value) => Set(oid, () => new SnmpValue(SnmpValue.Counter32, Ber.Unsigned(value())));

    public void Counter64(string oid, Func<ulong> value) => Set(oid, () => new SnmpValue(SnmpValue.Counter64, Ber.Unsigned(value())));

    public Task<byte[]?> AskAsync(byte[] request, CancellationToken cancellationToken) => Task.FromResult(Answer(request));

    public byte[]? Answer(byte[] request)
    {
        if (Drop > 0)
        {
            Drop--;
            return null;
        }

        // un messaggio v3 per un agente che parla solo v1 e v2c: niente risposta
        Decoded asked;
        try
        {
            asked = Ber.DecodeRequest(request);
        }
        catch (Exception exception) when (exception is IndexOutOfRangeException or ArgumentException)
        {
            return null;
        }

        if (asked.Version is not (SnmpPdu.Version1 or SnmpPdu.Version2c) || asked.Community != Community || (OnlyV1 && asked.Version != SnmpPdu.Version1))
        {
            return null;
        }

        (int error, int errorIndex, List<(uint[] Oid, SnmpValue Value)> bindings) = Respond(asked.Type, asked.Oids, asked.MaxRepetitions, asked.Version == SnmpPdu.Version1);

        byte[] response = Ber.Response(asked.Version, asked.Community, asked.Id, error, errorIndex, bindings);
        if (response.Length > MaxPacket)
        {
            TooBig++;
            return Ber.Response(asked.Version, asked.Community, asked.Id, SnmpPdu.TooBig, 0, []);
        }

        return response;
    }

    /// <summary>La risposta a una PDU (Get, GetNext, GetBulk) sul proprio albero: errore, indice, coppie.</summary>
    public (int Error, int ErrorIndex, List<(uint[] Oid, SnmpValue Value)> Bindings) Respond(byte type, IReadOnlyList<uint[]> oids, int maxRepetitions, bool v1)
    {
        Types.Add(type);
        List<(uint[] Oid, SnmpValue Value)> bindings = [];
        int error = 0;
        int errorIndex = 0;

        if (type == SnmpPdu.Get)
        {
            foreach (uint[] oid in oids)
            {
                bool found = _tree.TryGetValue(oid, out Func<SnmpValue>? value);
                if (!found && v1)
                {
                    error = SnmpPdu.NoSuchName;
                    errorIndex = bindings.Count + 1;
                }

                bindings.Add((oid, found ? value!() : new SnmpValue(SnmpValue.NoSuchObject, [])));
            }
        }
        else
        {
            int rounds = type == SnmpPdu.GetBulk ? Math.Max(1, maxRepetitions) : 1;
            List<uint[]> cursors = [.. oids];
            for (int round = 0; round < rounds; round++)
            {
                for (int i = 0; i < cursors.Count; i++)
                {
                    KeyValuePair<uint[], Func<SnmpValue>>? next = Next(cursors[i]);
                    if (next is null)
                    {
                        if (v1)
                        {
                            error = SnmpPdu.NoSuchName;
                            errorIndex = i + 1;
                            bindings.Add((cursors[i], new SnmpValue(SnmpValue.Null, [])));
                            continue;
                        }

                        bindings.Add((cursors[i], new SnmpValue(SnmpValue.EndOfMibView, [])));
                        continue;
                    }

                    // l'agente guasto risponde con l'OID di partenza invece del successivo
                    uint[] at = Backwards && round > 0 ? oids[i] : next.Value.Key;
                    bindings.Add((at, next.Value.Value()));
                    cursors[i] = next.Value.Key;
                }
            }
        }

        if (v1 && error != 0)
        {
            bindings = [.. oids.Select(oid => (oid, new SnmpValue(SnmpValue.Null, [])))];
        }

        return (error, errorIndex, bindings);
    }

    private KeyValuePair<uint[], Func<SnmpValue>>? Next(uint[] after)
    {
        foreach (KeyValuePair<uint[], Func<SnmpValue>> pair in _tree)
        {
            if (SnmpPdu.Compare(pair.Key, after) > 0)
            {
                return pair;
            }
        }

        return null;
    }
}

/// <summary>Un codificatore e lettore BER minimo, scritto a parte da quello dell'app.</summary>
internal static class Ber
{
    public static byte[] Tlv(byte tag, params byte[][] parts)
    {
        byte[] content = [.. parts.SelectMany(part => part)];
        List<byte> output = [tag];
        if (content.Length < 128)
        {
            output.Add((byte)content.Length);
        }
        else if (content.Length < 256)
        {
            output.AddRange([0x81, (byte)content.Length]);
        }
        else
        {
            output.AddRange([0x82, (byte)(content.Length >> 8), (byte)content.Length]);
        }

        output.AddRange(content);
        return [.. output];
    }

    public static byte[] Integer(long value)
    {
        byte[] big = BitConverter.GetBytes(value);
        Array.Reverse(big);
        int skip = 0;
        while (skip < 7 && ((big[skip] == 0x00 && (big[skip + 1] & 0x80) == 0) || (big[skip] == 0xFF && (big[skip + 1] & 0x80) != 0)))
        {
            skip++;
        }

        return big[skip..];
    }

    public static byte[] Unsigned(ulong value)
    {
        byte[] big = BitConverter.GetBytes(value);
        Array.Reverse(big);
        int skip = 0;
        while (skip < 7 && big[skip] == 0)
        {
            skip++;
        }

        byte[] trimmed = big[skip..];
        return (trimmed[0] & 0x80) != 0 ? [0x00, .. trimmed] : trimmed;
    }

    public static byte[] Oid(uint[] arcs)
    {
        List<byte> output = [];
        foreach (uint arc in new[] { (arcs[0] * 40) + arcs[1] }.Concat(arcs.Skip(2)))
        {
            Stack<byte> groups = new();
            uint rest = arc;
            groups.Push((byte)(rest & 0x7F));
            while ((rest >>= 7) > 0)
            {
                groups.Push((byte)(0x80 | (rest & 0x7F)));
            }

            output.AddRange(groups);
        }

        return [.. output];
    }

    public static byte[] Response(int version, string community, int id, int error, int errorIndex, List<(uint[] Oid, SnmpValue Value)> bindings) =>
        Tlv(0x30,
            Tlv(0x02, Integer(version)),
            Tlv(0x04, Encoding.UTF8.GetBytes(community)),
            Tlv(0xA2,
                Tlv(0x02, Integer(id)),
                Tlv(0x02, Integer(error)),
                Tlv(0x02, Integer(errorIndex)),
                Tlv(0x30, [.. bindings.Select(binding => Tlv(0x30, Tlv(0x06, Oid(binding.Oid)), Tlv(binding.Value.Type, binding.Value.Raw)))])));

    public static Decoded DecodeRequest(byte[] data)
    {
        int at = 0;
        (byte _, byte[] message) = Read(data, ref at);
        int m = 0;
        (_, byte[] version) = Read(message, ref m);
        (_, byte[] community) = Read(message, ref m);
        (byte type, byte[] pdu) = Read(message, ref m);
        int p = 0;
        (_, byte[] id) = Read(pdu, ref p);
        (_, byte[] first) = Read(pdu, ref p);
        (_, byte[] second) = Read(pdu, ref p);
        (_, byte[] list) = Read(pdu, ref p);
        List<uint[]> oids = [];
        int l = 0;
        while (l < list.Length)
        {
            (_, byte[] pair) = Read(list, ref l);
            int q = 0;
            (_, byte[] name) = Read(pair, ref q);
            oids.Add(SnmpPdu.DecodeOid(name));
        }

        return new Decoded((int)Number(version), Encoding.UTF8.GetString(community), type, (int)Number(id), (int)Number(first), (int)Number(second), oids);
    }

    private static (byte Tag, byte[] Content) Read(byte[] data, ref int at)
    {
        byte tag = data[at++];
        int length = data[at++];
        if (length >= 0x80)
        {
            int count = length & 0x7F;
            length = 0;
            for (int i = 0; i < count; i++)
            {
                length = (length << 8) | data[at++];
            }
        }

        byte[] content = data[at..(at + length)];
        at += length;
        return (tag, content);
    }

    private static long Number(byte[] raw)
    {
        long value = (raw[0] & 0x80) != 0 ? -1 : 0;
        foreach (byte b in raw)
        {
            value = (value << 8) | b;
        }

        return value;
    }
}
