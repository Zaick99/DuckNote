using System.Security.Cryptography;
using System.Text;

namespace DuckNote.Scan.Snmp;

/// <summary>
/// Chi e' l'agente v3 (il motore "autorevole", RFC 3414): il suo engine ID, quante volte si e'
/// riavviato e da quanti secondi e' acceso. Ogni messaggio firmato li porta, e devono tornare.
/// </summary>
public sealed record SnmpEngine(byte[] Id, int Boots, int Time);

/// <summary>Le chiavi verso un agente, gia' localizzate col suo engine ID.</summary>
public sealed record SnmpKeys(SnmpAuth Auth, byte[] AuthKey, SnmpPriv Priv, byte[] PrivKey)
{
    public static readonly SnmpKeys None = new(SnmpAuth.None, [], SnmpPriv.None, []);

    public bool Signs => Auth is not (SnmpAuth.None or SnmpAuth.Auto);

    public bool Encrypts => Signs && Priv is not (SnmpPriv.None or SnmpPriv.Auto);
}

/// <summary>
/// Un messaggio v3 arrivato: l'id del messaggio, i flag, l'agente, se la firma torna con le
/// nostre chiavi, e la PDU (una risposta o un rapporto). Response e' null se la PDU cifrata non
/// si legge (chiave o protocollo di cifratura sbagliati).
/// </summary>
public sealed record SnmpV3Reply(int MessageId, byte Flags, SnmpEngine Engine, string User, bool Authentic, byte PduType, SnmpResponse? Response)
{
    public bool IsReport => PduType == SnmpPdu.Report;

    /// <summary>L'OID del contatore del rapporto (usmStatsWrongDigests.0...); vuoto se non e' un rapporto.</summary>
    public string ReportOid => IsReport && Response is { Bindings.Count: > 0 } response ? SnmpPdu.Format(response.Bindings[0].Oid) : string.Empty;
}

/// <summary>
/// I messaggi di SNMPv3 (RFC 3412) col modello di sicurezza USM (RFC 3414): la scoperta
/// dell'agente, le richieste firmate e cifrate e la lettura delle risposte e dei rapporti. La
/// PDU dentro e' quella di v2c (<see cref="SnmpPdu"/>).
/// </summary>
public static class SnmpV3
{
    public const byte AuthFlag = 0x01;
    public const byte PrivFlag = 0x02;
    public const byte ReportableFlag = 0x04;

    /// <summary>I contatori dei rapporti: perche' l'agente non ha risposto (RFC 3414 e 3413).</summary>
    public const string UnsupportedSecLevels = "1.3.6.1.6.3.15.1.1.1.0";
    public const string NotInTimeWindows = "1.3.6.1.6.3.15.1.1.2.0";
    public const string UnknownUserNames = "1.3.6.1.6.3.15.1.1.3.0";
    public const string UnknownEngineIds = "1.3.6.1.6.3.15.1.1.4.0";
    public const string WrongDigests = "1.3.6.1.6.3.15.1.1.5.0";
    public const string DecryptionErrors = "1.3.6.1.6.3.15.1.1.6.0";
    public const string UnknownContexts = "1.3.6.1.6.3.12.1.5.0";

    private const int UsmModel = 3;

    /// <summary>La piu' grande risposta che accettiamo: un datagramma UDP.</summary>
    private const int MaxSize = 65507;

    /// <summary>
    /// La scoperta (RFC 3414 4): senza utente, senza engine e senza OID. L'agente risponde con un
    /// rapporto (usmStatsUnknownEngineIDs) che porta il suo engine ID, i riavvii e l'orologio.
    /// </summary>
    public static byte[] Discovery(int messageId, int requestId) =>
        Message(messageId, new SnmpEngine([], 0, 0), string.Empty, SnmpKeys.None, 0, [], string.Empty, SnmpPdu.Pdu(SnmpPdu.Get, requestId, []));

    /// <summary>Una richiesta (Get, GetNext, GetBulk) firmata e cifrata come dicono le chiavi.</summary>
    public static byte[] Request(
        int messageId, SnmpEngine engine, string user, SnmpKeys keys, ulong salt, string context,
        byte type, int requestId, IReadOnlyList<uint[]> oids, int nonRepeaters = 0, int maxRepetitions = 0) =>
        Message(messageId, engine, user, keys, salt, engine.Id, context, SnmpPdu.Pdu(type, requestId, oids, nonRepeaters, maxRepetitions));

    private static byte[] Message(int messageId, SnmpEngine engine, string user, SnmpKeys keys, ulong salt, byte[] contextEngineId, string context, byte[] pdu)
    {
        byte flags = (byte)((keys.Signs ? AuthFlag : 0) | (keys.Encrypts ? PrivFlag : 0) | ReportableFlag);
        byte[] scoped = SnmpPdu.Tlv(SnmpPdu.SequenceTag,
        [
            .. SnmpPdu.Tlv(SnmpPdu.OctetStringTag, contextEngineId),
            .. SnmpPdu.Tlv(SnmpPdu.OctetStringTag, Encoding.UTF8.GetBytes(context)),
            .. pdu
        ]);

        byte[] privacy = [];
        byte[] data = keys.Encrypts
            ? SnmpPdu.Tlv(SnmpPdu.OctetStringTag, SnmpUsm.Encrypt(keys.Priv, keys.PrivKey, engine.Boots, engine.Time, salt, scoped, out privacy))
            : scoped;

        // la firma si calcola su tutto il messaggio coi suoi byte a zero, poi si scrive al loro posto
        int macLength = keys.Signs ? SnmpUsm.MacLength(keys.Auth) : 0;
        byte[][] usmFields =
        [
            SnmpPdu.Tlv(SnmpPdu.OctetStringTag, engine.Id),
            SnmpPdu.Tlv(SnmpPdu.IntegerTag, SnmpPdu.EncodeInteger(engine.Boots)),
            SnmpPdu.Tlv(SnmpPdu.IntegerTag, SnmpPdu.EncodeInteger(engine.Time)),
            SnmpPdu.Tlv(SnmpPdu.OctetStringTag, Encoding.UTF8.GetBytes(user)),
            SnmpPdu.Tlv(SnmpPdu.OctetStringTag, new byte[macLength]),
            SnmpPdu.Tlv(SnmpPdu.OctetStringTag, privacy)
        ];
        byte[] usm = SnmpPdu.Tlv(SnmpPdu.SequenceTag, [.. usmFields.SelectMany(field => field)]);
        byte[] version = SnmpPdu.Tlv(SnmpPdu.IntegerTag, SnmpPdu.EncodeInteger(SnmpPdu.Version3));
        byte[] header = SnmpPdu.Tlv(SnmpPdu.SequenceTag,
        [
            .. SnmpPdu.Tlv(SnmpPdu.IntegerTag, SnmpPdu.EncodeInteger(messageId)),
            .. SnmpPdu.Tlv(SnmpPdu.IntegerTag, SnmpPdu.EncodeInteger(MaxSize)),
            .. SnmpPdu.Tlv(SnmpPdu.OctetStringTag, [flags]),
            .. SnmpPdu.Tlv(SnmpPdu.IntegerTag, SnmpPdu.EncodeInteger(UsmModel))
        ]);
        byte[] security = SnmpPdu.Tlv(SnmpPdu.OctetStringTag, usm);
        byte[] message = SnmpPdu.Tlv(SnmpPdu.SequenceTag, [.. version, .. header, .. security, .. data]);

        if (macLength > 0)
        {
            int outer = message.Length - (version.Length + header.Length + security.Length + data.Length);
            int at = outer + version.Length + header.Length
                + (security.Length - usm.Length)
                + (usm.Length - usmFields.Sum(field => field.Length))
                + usmFields[0].Length + usmFields[1].Length + usmFields[2].Length + usmFields[3].Length
                + (usmFields[4].Length - macLength);
            SnmpUsm.Sign(keys.Auth, keys.AuthKey, message).CopyTo(message, at);
        }

        return message;
    }

    /// <summary>
    /// Legge un messaggio v3. La firma si controlla con le chiavi date (Authentic); la parte
    /// cifrata si decifra solo se la firma torna. Null se il pacchetto non e' un messaggio v3 USM.
    /// </summary>
    public static SnmpV3Reply? Parse(ReadOnlySpan<byte> data, SnmpKeys keys)
    {
        try
        {
            int at = 0;
            SnmpPdu.Element message = SnmpPdu.Read(data, ref at);
            if (message.Tag != SnmpPdu.SequenceTag)
            {
                return null;
            }

            int m = message.Start;
            SnmpPdu.Element version = Child(data, ref m, message);
            SnmpPdu.Element header = Child(data, ref m, message);
            SnmpPdu.Element security = Child(data, ref m, message);
            int bodyAt = m;
            SnmpPdu.Element body = Child(data, ref m, message);
            if (version.Tag != SnmpPdu.IntegerTag || SnmpPdu.Integer(Content(data, version)) != SnmpPdu.Version3
                || header.Tag != SnmpPdu.SequenceTag || security.Tag != SnmpPdu.OctetStringTag)
            {
                return null;
            }

            int h = header.Start;
            SnmpPdu.Element id = Child(data, ref h, header);
            Child(data, ref h, header);
            SnmpPdu.Element flags = Child(data, ref h, header);
            SnmpPdu.Element model = Child(data, ref h, header);
            if (id.Tag != SnmpPdu.IntegerTag || flags.Tag != SnmpPdu.OctetStringTag || flags.Length != 1 || SnmpPdu.Integer(Content(data, model)) != UsmModel)
            {
                return null;
            }

            int s = security.Start;
            SnmpPdu.Element usm = Child(data, ref s, security);
            if (usm.Tag != SnmpPdu.SequenceTag)
            {
                return null;
            }

            int u = usm.Start;
            SnmpPdu.Element engineId = Child(data, ref u, usm);
            SnmpPdu.Element boots = Child(data, ref u, usm);
            SnmpPdu.Element time = Child(data, ref u, usm);
            SnmpPdu.Element user = Child(data, ref u, usm);
            SnmpPdu.Element authentication = Child(data, ref u, usm);
            SnmpPdu.Element privacy = Child(data, ref u, usm);
            if (engineId.Tag != SnmpPdu.OctetStringTag || boots.Tag != SnmpPdu.IntegerTag || time.Tag != SnmpPdu.IntegerTag
                || user.Tag != SnmpPdu.OctetStringTag || authentication.Tag != SnmpPdu.OctetStringTag || privacy.Tag != SnmpPdu.OctetStringTag)
            {
                return null;
            }

            byte flag = data[flags.Start];
            SnmpEngine engine = new(Content(data, engineId).ToArray(), Clamp(SnmpPdu.Integer(Content(data, boots))), Clamp(SnmpPdu.Integer(Content(data, time))));
            int messageId = (int)SnmpPdu.Integer(Content(data, id));
            string userName = Encoding.UTF8.GetString(Content(data, user));

            bool authentic = false;
            if ((flag & AuthFlag) != 0 && keys.Signs && authentication.Length == SnmpUsm.MacLength(keys.Auth))
            {
                byte[] copy = data[..message.End].ToArray();
                copy.AsSpan(authentication.Start, authentication.Length).Clear();
                authentic = CryptographicOperations.FixedTimeEquals(SnmpUsm.Sign(keys.Auth, keys.AuthKey, copy), Content(data, authentication));
            }

            SnmpV3Reply Unreadable(byte type = 0) => new(messageId, flag, engine, userName, authentic, type, null);

            byte[] scoped;
            if ((flag & PrivFlag) != 0)
            {
                if (body.Tag != SnmpPdu.OctetStringTag || !keys.Encrypts || !authentic)
                {
                    return Unreadable();
                }

                byte[]? plain = SnmpUsm.Decrypt(keys.Priv, keys.PrivKey, engine.Boots, engine.Time, Content(data, privacy), Content(data, body));
                if (plain is null)
                {
                    return Unreadable();
                }

                scoped = plain;
            }
            else
            {
                if (body.Tag != SnmpPdu.SequenceTag)
                {
                    return null;
                }

                scoped = data[bodyAt..body.End].ToArray();
            }

            try
            {
                int p = 0;
                SnmpPdu.Element sequence = SnmpPdu.Read(scoped, ref p);
                if (sequence.Tag != SnmpPdu.SequenceTag)
                {
                    return Unreadable();
                }

                int q = sequence.Start;
                SnmpPdu.Element contextEngine = Child(scoped, ref q, sequence);
                SnmpPdu.Element contextName = Child(scoped, ref q, sequence);
                SnmpPdu.Element pdu = Child(scoped, ref q, sequence);
                if (contextEngine.Tag != SnmpPdu.OctetStringTag || contextName.Tag != SnmpPdu.OctetStringTag || pdu.Tag is not (SnmpPdu.Response or SnmpPdu.Report))
                {
                    return Unreadable();
                }

                SnmpResponse? response = SnmpPdu.ParsePdu(scoped.AsSpan(pdu.Start, pdu.Length), SnmpPdu.Version3);
                return response is null ? Unreadable(pdu.Tag) : new SnmpV3Reply(messageId, flag, engine, userName, authentic, pdu.Tag, response);
            }
            catch (FormatException)
            {
                return Unreadable();
            }
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Un elemento dentro un altro: non puo' uscire dal contenitore.</summary>
    private static SnmpPdu.Element Child(ReadOnlySpan<byte> data, ref int at, SnmpPdu.Element parent)
    {
        if (at >= parent.End)
        {
            throw new FormatException(L.T("Elemento mancante."));
        }

        SnmpPdu.Element element = SnmpPdu.Read(data, ref at);
        return element.End > parent.End ? throw new FormatException(L.T("Elemento fuori dal contenitore.")) : element;
    }

    private static ReadOnlySpan<byte> Content(ReadOnlySpan<byte> data, SnmpPdu.Element element) => data.Slice(element.Start, element.Length);

    private static int Clamp(long value) => (int)Math.Clamp(value, 0, int.MaxValue);
}
