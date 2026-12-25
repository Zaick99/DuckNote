using System.Globalization;
using System.Text;

namespace DuckNote.Scan.Snmp;

/// <summary>
/// Un valore SNMP com'e' arrivato: il tipo BER e i byte. I contatori si leggono senza segno,
/// gli interi col segno, le stringhe come testo pulito o come MAC (i chassis di LLDP, le tabelle
/// MAC degli switch: byte, non testo).
/// </summary>
public readonly record struct SnmpValue(byte Type, byte[] Raw)
{
    public const byte Integer = 0x02;
    public const byte OctetString = 0x04;
    public const byte Null = 0x05;
    public const byte ObjectId = 0x06;
    public const byte IpAddress = 0x40;
    public const byte Counter32 = 0x41;
    public const byte Gauge32 = 0x42;
    public const byte TimeTicks = 0x43;
    public const byte Counter64 = 0x46;
    public const byte NoSuchObject = 0x80;
    public const byte NoSuchInstance = 0x81;
    public const byte EndOfMibView = 0x82;

    /// <summary>Niente valore: l'oggetto non c'e' o la tabella e' finita.</summary>
    public bool IsMissing => Type is Null or NoSuchObject or NoSuchInstance or EndOfMibView;

    /// <summary>Un intero col segno (INTEGER), o un contatore se e' quello.</summary>
    public long AsLong()
    {
        if (Type is Counter32 or Gauge32 or TimeTicks or Counter64)
        {
            ulong unsigned = AsUnsigned();
            return unsigned > long.MaxValue ? long.MaxValue : (long)unsigned;
        }

        if (Raw.Length is 0 or > 8)
        {
            return 0;
        }

        long value = (Raw[0] & 0x80) != 0 ? -1 : 0;
        foreach (byte b in Raw)
        {
            value = (value << 8) | b;
        }

        return value;
    }

    /// <summary>Un contatore o un indicatore (senza segno, fino a 64 bit).</summary>
    public ulong AsUnsigned()
    {
        ulong value = 0;
        int start = Raw.Length > 8 && Raw[0] == 0 ? Raw.Length - 8 : 0;
        if (Raw.Length - start > 8)
        {
            return 0;
        }

        for (int i = start; i < Raw.Length; i++)
        {
            value = (value << 8) | Raw[i];
        }

        return value;
    }

    /// <summary>Il testo, pulito: i caratteri di controllo via, al massimo tanti caratteri.</summary>
    public string AsText(int most = 200)
    {
        if (Type == IpAddress)
        {
            return AsIp();
        }

        if (Type is Integer or Counter32 or Gauge32 or TimeTicks or Counter64)
        {
            return AsLong().ToString(CultureInfo.InvariantCulture);
        }

        if (Type == ObjectId)
        {
            return SnmpPdu.Format(SnmpPdu.DecodeOid(Raw));
        }

        if (Type != OctetString || Raw.Length == 0)
        {
            return string.Empty;
        }

        // niente zeri in fondo (alcuni apparati li mettono) e niente byte che non siano testo
        int length = Raw.Length;
        while (length > 0 && Raw[length - 1] == 0)
        {
            length--;
        }

        string text = Encoding.UTF8.GetString(Raw, 0, length);
        StringBuilder clean = new(Math.Min(text.Length, most));
        foreach (char c in text)
        {
            if (clean.Length >= most)
            {
                break;
            }

            clean.Append(char.IsControl(c) || c == '�' ? ' ' : c);
        }

        return clean.ToString().Trim();
    }

    /// <summary>Sei byte come MAC ("aa:bb:cc:dd:ee:ff"); vuoto altrimenti.</summary>
    public string AsMac() => Raw.Length == 6 && Type == OctetString ? FormatMac(Raw) : string.Empty;

    /// <summary>Un indirizzo IPv4 (IpAddress, o quattro byte in una stringa); vuoto altrimenti.</summary>
    public string AsIp() => Raw.Length == 4 && Type is IpAddress or OctetString
        ? string.Join('.', Raw.Select(b => b.ToString(CultureInfo.InvariantCulture)))
        : string.Empty;

    public static string FormatMac(ReadOnlySpan<byte> bytes)
    {
        StringBuilder text = new(17);
        for (int i = 0; i < bytes.Length; i++)
        {
            if (i > 0)
            {
                text.Append(':');
            }

            text.Append(bytes[i].ToString("x2", CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    /// <summary>Un testo che sembra stampabile (per scegliere fra testo e MAC nei chassis LLDP).</summary>
    public bool LooksPrintable => Type == OctetString && Raw.Length > 0 && Raw.All(b => b is >= 0x20 and < 0x7F or 0);
}

/// <summary>Un OID e il suo valore, da una risposta.</summary>
public readonly record struct SnmpBinding(uint[] Oid, SnmpValue Value);

/// <summary>La risposta di un agente: l'esito (0 = tutto bene) e le coppie OID-valore.</summary>
public sealed record SnmpResponse(int Version, int RequestId, int ErrorStatus, int ErrorIndex, IReadOnlyList<SnmpBinding> Bindings);

/// <summary>
/// I messaggi SNMP v1 e v2c (RFC 3416) in BER: le richieste Get, GetNext e GetBulk, e la lettura
/// delle risposte. I messaggi di SNMPv3 (utenti, firma, cifratura) sono in <see cref="SnmpV3"/>,
/// con la stessa PDU dentro.
/// </summary>
public static class SnmpPdu
{
    public const int Version1 = 0;
    public const int Version2c = 1;
    public const int Version3 = 3;

    public const byte Get = 0xA0;
    public const byte GetNext = 0xA1;
    public const byte Response = 0xA2;
    public const byte GetBulk = 0xA5;

    /// <summary>Il rapporto di SNMPv3: l'agente dice perche' non risponde (utente, firma, orologio...).</summary>
    public const byte Report = 0xA8;

    /// <summary>Errori della risposta: troppo grande per un pacchetto, nome sconosciuto (v1: fine della tabella).</summary>
    public const int TooBig = 1;
    public const int NoSuchName = 2;

    /// <summary>SNMPv3: l'utente c'e' ma non puo' leggere (la vista VACM non glielo permette).</summary>
    public const int AuthorizationError = 16;

    internal const byte IntegerTag = 0x02;
    internal const byte OctetStringTag = 0x04;
    internal const byte NullTag = 0x05;
    internal const byte OidTag = 0x06;
    internal const byte SequenceTag = 0x30;

    public static byte[] Request(int version, string community, byte type, int requestId, IReadOnlyList<uint[]> oids, int nonRepeaters = 0, int maxRepetitions = 0) =>
        Tlv(SequenceTag,
        [
            .. Tlv(IntegerTag, EncodeInteger(version)),
            .. Tlv(OctetStringTag, Encoding.UTF8.GetBytes(community)),
            .. Pdu(type, requestId, oids, nonRepeaters, maxRepetitions)
        ]);

    /// <summary>La PDU di una richiesta (uguale in v1, v2c e v3): id, i due campi dell'errore, gli OID con NULL.</summary>
    internal static byte[] Pdu(byte type, int requestId, IReadOnlyList<uint[]> oids, int nonRepeaters = 0, int maxRepetitions = 0)
    {
        List<byte> varbinds = [];
        foreach (uint[] oid in oids)
        {
            varbinds.AddRange(Tlv(SequenceTag, [.. Tlv(OidTag, EncodeOid(oid)), .. Tlv(NullTag, [])]));
        }

        // in GetBulk i due campi dell'errore sono non-repeaters e max-repetitions
        bool bulk = type == GetBulk;
        return Tlv(type,
        [
            .. Tlv(IntegerTag, EncodeInteger(requestId)),
            .. Tlv(IntegerTag, EncodeInteger(bulk ? nonRepeaters : 0)),
            .. Tlv(IntegerTag, EncodeInteger(bulk ? maxRepetitions : 0)),
            .. Tlv(SequenceTag, [.. varbinds])
        ]);
    }

    /// <summary>Una risposta (Response PDU); null se il pacchetto non lo e' o e' rovinato.</summary>
    public static SnmpResponse? Parse(ReadOnlySpan<byte> data)
    {
        try
        {
            int at = 0;
            Element message = Read(data, ref at);
            if (message.Tag != SequenceTag)
            {
                return null;
            }

            ReadOnlySpan<byte> body = data.Slice(message.Start, message.Length);
            int inner = 0;
            Element version = Read(body, ref inner);
            Element community = Read(body, ref inner);
            Element pdu = Read(body, ref inner);
            if (version.Tag != IntegerTag || community.Tag != OctetStringTag || pdu.Tag != Response)
            {
                return null;
            }

            return ParsePdu(body.Slice(pdu.Start, pdu.Length), (int)Integer(body.Slice(version.Start, version.Length)));
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>I campi di una PDU di risposta (o di un rapporto v3): id, errore, indice, le coppie OID-valore.</summary>
    internal static SnmpResponse? ParsePdu(ReadOnlySpan<byte> fields, int version)
    {
        int f = 0;
        Element id = Read(fields, ref f);
        Element status = Read(fields, ref f);
        Element index = Read(fields, ref f);
        Element list = Read(fields, ref f);
        if (id.Tag != IntegerTag || status.Tag != IntegerTag || index.Tag != IntegerTag || list.Tag != SequenceTag)
        {
            return null;
        }

        List<SnmpBinding> bindings = [];
        ReadOnlySpan<byte> pairs = fields.Slice(list.Start, list.Length);
        int p = 0;
        while (p < pairs.Length)
        {
            Element pair = Read(pairs, ref p);
            ReadOnlySpan<byte> both = pairs.Slice(pair.Start, pair.Length);
            int b = 0;
            Element name = Read(both, ref b);
            Element value = Read(both, ref b);
            if (pair.Tag != SequenceTag || name.Tag != OidTag)
            {
                return null;
            }

            bindings.Add(new SnmpBinding(DecodeOid(both.Slice(name.Start, name.Length)), new SnmpValue(value.Tag, both.Slice(value.Start, value.Length).ToArray())));
        }

        return new SnmpResponse(
            version,
            (int)Integer(fields.Slice(id.Start, id.Length)),
            (int)Integer(fields.Slice(status.Start, status.Length)),
            (int)Integer(fields.Slice(index.Start, index.Length)),
            bindings);
    }

    // ------------------------------------------------------------------ OID

    public static uint[] Oid(string dotted) =>
        [.. dotted.Trim('.').Split('.', StringSplitOptions.RemoveEmptyEntries).Select(arc => uint.Parse(arc, NumberStyles.None, CultureInfo.InvariantCulture))];

    public static string Format(IEnumerable<uint> oid) => string.Join('.', oid);

    public static bool StartsWith(ReadOnlySpan<uint> oid, ReadOnlySpan<uint> root) => oid.Length > root.Length && oid[..root.Length].SequenceEqual(root);

    /// <summary>L'ordine lessicografico degli OID (quello delle tabelle SNMP).</summary>
    public static int Compare(ReadOnlySpan<uint> a, ReadOnlySpan<uint> b)
    {
        for (int i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            if (a[i] != b[i])
            {
                return a[i] < b[i] ? -1 : 1;
            }
        }

        return a.Length.CompareTo(b.Length);
    }

    public static byte[] EncodeOid(ReadOnlySpan<uint> arcs)
    {
        if (arcs.Length < 2 || arcs[0] > 2 || (arcs[0] < 2 && arcs[1] > 39))
        {
            throw new ArgumentException(L.T("OID non valido."), nameof(arcs));
        }

        List<byte> encoded = [];
        AppendArc(encoded, (arcs[0] * 40) + arcs[1]);
        for (int i = 2; i < arcs.Length; i++)
        {
            AppendArc(encoded, arcs[i]);
        }

        return [.. encoded];
    }

    public static uint[] DecodeOid(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
        {
            return [];
        }

        List<uint> arcs = [];
        ulong accumulator = 0;
        bool first = true;
        foreach (byte b in data)
        {
            accumulator = (accumulator << 7) | (uint)(b & 0x7F);
            if (accumulator > uint.MaxValue)
            {
                throw new FormatException(L.T("Arco dell'OID troppo grande."));
            }

            if ((b & 0x80) != 0)
            {
                continue;
            }

            if (first)
            {
                uint head = (uint)Math.Min(accumulator / 40, 2);
                arcs.Add(head);
                arcs.Add((uint)(accumulator - (head * 40)));
                first = false;
            }
            else
            {
                arcs.Add((uint)accumulator);
            }

            accumulator = 0;
        }

        return [.. arcs];
    }

    private static void AppendArc(List<byte> encoded, uint arc)
    {
        Span<byte> chunk = stackalloc byte[5];
        int n = 0;
        do
        {
            chunk[n++] = (byte)(arc & 0x7F);
            arc >>= 7;
        }
        while (arc > 0);

        for (int i = n - 1; i >= 0; i--)
        {
            encoded.Add((byte)(chunk[i] | (i > 0 ? 0x80 : 0)));
        }
    }

    // ------------------------------------------------------------------ BER

    internal readonly record struct Element(byte Tag, int Start, int Length)
    {
        public int End => Start + Length;
    }

    internal static Element Read(ReadOnlySpan<byte> data, ref int at)
    {
        if (at + 2 > data.Length)
        {
            throw new FormatException(L.T("Pacchetto troncato."));
        }

        byte tag = data[at++];
        int length = data[at++];
        if ((length & 0x80) != 0)
        {
            int count = length & 0x7F;
            if (count is < 1 or > 3 || at + count > data.Length)
            {
                throw new FormatException(L.T("Lunghezza non valida."));
            }

            length = 0;
            for (int i = 0; i < count; i++)
            {
                length = (length << 8) | data[at++];
            }
        }

        if (at + length > data.Length)
        {
            throw new FormatException(L.T("Pacchetto troncato."));
        }

        Element element = new(tag, at, length);
        at += length;
        return element;
    }

    internal static long Integer(ReadOnlySpan<byte> raw)
    {
        if (raw.Length is 0 or > 8)
        {
            return 0;
        }

        long value = (raw[0] & 0x80) != 0 ? -1 : 0;
        foreach (byte b in raw)
        {
            value = (value << 8) | b;
        }

        return value;
    }

    internal static byte[] Tlv(byte tag, ReadOnlySpan<byte> value)
    {
        List<byte> encoded = [tag];
        if (value.Length < 0x80)
        {
            encoded.Add((byte)value.Length);
        }
        else
        {
            List<byte> length = [];
            for (int rest = value.Length; rest > 0; rest >>= 8)
            {
                length.Insert(0, (byte)(rest & 0xFF));
            }

            encoded.Add((byte)(0x80 | length.Count));
            encoded.AddRange(length);
        }

        encoded.AddRange(value.ToArray());
        return [.. encoded];
    }

    internal static byte[] EncodeInteger(long value)
    {
        List<byte> bytes = [];
        long rest = value;
        do
        {
            bytes.Insert(0, (byte)(rest & 0xFF));
            rest >>= 8;
        }
        while (!(rest == 0 && (bytes[0] & 0x80) == 0) && !(rest == -1 && (bytes[0] & 0x80) != 0));

        return [.. bytes];
    }
}
