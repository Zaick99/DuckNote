using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Tests;

/// <summary>Un utente dell'agente v3 finto: protocolli scritti come net-snmp ("sha1", "aes128", "aes256c"...).</summary>
internal sealed record FakeUser(string Name, string Auth = "", string AuthPassword = "", string Priv = "", string PrivPassword = "", int MinimumLevel = 0)
{
    public int Level => Auth.Length == 0 ? 0 : Priv.Length == 0 ? 1 : 2;
}

/// <summary>
/// Un agente SNMPv3 in memoria, sopra l'albero di un <see cref="FakeAgent"/>. Tutto quello che fa
/// (BER, chiavi, firme, cifrature) e' scritto qui da capo, con le API di .NET diverse da quelle
/// dell'app (HMAC a oggetti, AES-CFB di .NET invece del CFB fatto a mano): le prove non
/// controllano il codice con se stesso. Come net-snmp: la scoperta risponde con un rapporto, la
/// firma si controlla prima dell'orologio, quello che non si decifra si butta senza dire niente.
/// </summary>
internal sealed class FakeV3Agent(FakeAgent inner, ManualClock clock) : ISnmpTransport
{
    private readonly double _start = clock.Seconds;
    private readonly Dictionary<string, uint> _counters = [];
    private ulong _salt = 0x1122334455667788;

    public byte[] EngineId { get; init; } = Convert.FromHexString("80001F8880AABBCCDD00112233");

    public int Boots { get; set; } = 5;

    /// <summary>Il suo orologio: secondi da quando si e' acceso (parte da 1000).</summary>
    public int EngineTime => (int)(clock.Seconds - _start) + 1000;

    public Dictionary<string, FakeUser> Users { get; } = [];

    public HashSet<string> Contexts { get; } = [string.Empty];

    /// <summary>Alla scoperta dice engine ID ma non orologio (riavvii e tempo a zero): la prima richiesta e' fuori finestra.</summary>
    public bool QuietDiscovery { get; init; }

    /// <summary>Firma le risposte con un byte sbagliato (una risposta falsa).</summary>
    public bool ForgeMac { get; set; }

    public List<string> Reports { get; } = [];

    /// <summary>I flag (auth, priv, reportable) di ogni messaggio arrivato.</summary>
    public List<byte> Flags { get; } = [];

    /// <summary>I messaggi buttati perche' non si decifrano.</summary>
    public int Dropped { get; private set; }

    public Task<byte[]?> AskAsync(byte[] request, CancellationToken cancellationToken) => Task.FromResult(Answer(request));

    public byte[]? Answer(byte[] request)
    {
        Node message = Read(request, 0);
        Node version = Read(request, message.Start);
        if (Number(request, version) != 3)
        {
            return null;
        }

        Node header = Read(request, version.End);
        Node security = Read(request, header.End);
        Node body = Read(request, security.End);
        Node id = Read(request, header.Start);
        Node size = Read(request, id.End);
        Node flagsNode = Read(request, size.End);
        Node usm = Read(request, security.Start);
        Node engine = Read(request, usm.Start);
        Node boots = Read(request, engine.End);
        Node time = Read(request, boots.End);
        Node userNode = Read(request, time.End);
        Node auth = Read(request, userNode.End);
        Node priv = Read(request, auth.End);

        int messageId = (int)Number(request, id);
        byte flags = request[flagsNode.Start];
        Flags.Add(flags);
        bool signs = (flags & 1) != 0;
        bool encrypts = (flags & 2) != 0;
        byte[] engineId = Bytes(request, engine);
        string userName = Encoding.UTF8.GetString(Bytes(request, userNode));

        if (engineId.Length == 0 || !engineId.AsSpan().SequenceEqual(EngineId))
        {
            return Report(messageId, SnmpV3.UnknownEngineIds, null, QuietDiscovery);
        }

        if (!Users.TryGetValue(userName, out FakeUser? user))
        {
            return Report(messageId, SnmpV3.UnknownUserNames, null);
        }

        if ((signs && user.Auth.Length == 0) || (encrypts && user.Priv.Length == 0))
        {
            return Report(messageId, SnmpV3.UnsupportedSecLevels, null);
        }

        if (signs)
        {
            byte[] copy = (byte[])request.Clone();
            Array.Clear(copy, auth.Start, auth.Length);
            byte[] expected = Mac(user.Auth, Key(user.Auth, user.AuthPassword, EngineId), copy);
            if (!expected.AsSpan().SequenceEqual(Bytes(request, auth)))
            {
                return Report(messageId, SnmpV3.WrongDigests, null);
            }

            // l'orologio si guarda solo dopo la firma (RFC 3414 3.2.7)
            if (Number(request, boots) != Boots || Math.Abs(Number(request, time) - EngineTime) > 150)
            {
                return Report(messageId, SnmpV3.NotInTimeWindows, user);
            }
        }

        byte[] scoped;
        if (encrypts)
        {
            byte[]? plain = Decrypt(user.Priv, PrivKey(user, EngineId), (int)Number(request, boots), (int)Number(request, time), Bytes(request, priv), Bytes(request, body));
            if (plain is null)
            {
                return Report(messageId, SnmpV3.DecryptionErrors, null);
            }

            scoped = plain;
        }
        else
        {
            scoped = request[body.Head..body.End];
        }

        Node scopedNode;
        Node contextName;
        Node pdu;
        try
        {
            scopedNode = Read(scoped, 0);
            Node contextEngine = Read(scoped, scopedNode.Start);
            contextName = Read(scoped, contextEngine.End);
            pdu = Read(scoped, contextName.End);
            if (scopedNode.Tag != 0x30 || pdu.Tag is not (SnmpPdu.Get or SnmpPdu.GetNext or SnmpPdu.GetBulk))
            {
                throw new FormatException();
            }
        }
        catch (Exception exception) when (exception is FormatException or IndexOutOfRangeException or ArgumentException)
        {
            // decifrato con la chiave sbagliata: spazzatura, si butta (net-snmp fa cosi')
            Dropped++;
            return null;
        }

        string context = Encoding.UTF8.GetString(Bytes(scoped, contextName));
        if (!Contexts.Contains(context))
        {
            return Report(messageId, SnmpV3.UnknownContexts, null);
        }

        Node requestId = Read(scoped, pdu.Start);
        Node first = Read(scoped, requestId.End);
        Node second = Read(scoped, first.End);
        Node list = Read(scoped, second.End);
        List<uint[]> oids = [];
        for (int at = list.Start; at < list.End;)
        {
            Node pair = Read(scoped, at);
            oids.Add(SnmpPdu.DecodeOid(Bytes(scoped, Read(scoped, pair.Start))));
            at = pair.End;
        }

        int level = (signs ? 1 : 0) + (encrypts ? 1 : 0);
        (int error, int errorIndex, List<(uint[] Oid, SnmpValue Value)> bindings) = level < user.MinimumLevel
            ? (SnmpPdu.AuthorizationError, 0, [])
            : inner.Respond(pdu.Tag, oids, (int)Number(scoped, second), false);

        byte[] response = Ber.Tlv(0xA2,
            Ber.Tlv(0x02, Ber.Integer(Number(scoped, requestId))),
            Ber.Tlv(0x02, Ber.Integer(error)),
            Ber.Tlv(0x02, Ber.Integer(errorIndex)),
            Ber.Tlv(0x30, [.. bindings.Select(binding => Ber.Tlv(0x30, Ber.Tlv(0x06, Ber.Oid(binding.Oid)), Ber.Tlv(binding.Value.Type, binding.Value.Raw)))]));
        byte[] answer = Ber.Tlv(0x30, Ber.Tlv(0x04, EngineId), Ber.Tlv(0x04, Encoding.UTF8.GetBytes(context)), response);

        int now = EngineTime;
        byte[] data = answer;
        byte[] salt = [];
        if (encrypts)
        {
            (byte[] cipher, salt) = Encrypt(user.Priv, PrivKey(user, EngineId), Boots, now, ++_salt, answer);
            data = Ber.Tlv(0x04, cipher);
        }

        byte[] reply = Message(messageId, (byte)(flags & 3), user, signs, data, salt, Boots, now);
        if (ForgeMac && signs)
        {
            Node outer = Read(reply, 0);
            Node v = Read(reply, outer.Start);
            Node h = Read(reply, v.End);
            Node s = Read(reply, h.End);
            Node u = Read(reply, s.Start);
            Node a = Read(reply, Read(reply, Read(reply, Read(reply, Read(reply, u.Start).End).End).End).End);
            reply[a.Start] ^= 0xFF;
        }

        return reply;
    }

    // ------------------------------------------------------------------ messaggi

    private byte[] Report(int messageId, string oid, FakeUser? signer, bool quiet = false)
    {
        Reports.Add(oid);
        uint count = _counters[oid] = _counters.GetValueOrDefault(oid) + 1;
        byte[] pdu = Ber.Tlv(0xA8,
            Ber.Tlv(0x02, Ber.Integer(0)),
            Ber.Tlv(0x02, Ber.Integer(0)),
            Ber.Tlv(0x02, Ber.Integer(0)),
            Ber.Tlv(0x30, Ber.Tlv(0x30, Ber.Tlv(0x06, Ber.Oid(SnmpPdu.Oid(oid))), Ber.Tlv(0x41, Ber.Unsigned(count)))));
        byte[] scoped = Ber.Tlv(0x30, Ber.Tlv(0x04, EngineId), Ber.Tlv(0x04, []), pdu);
        return Message(messageId, (byte)(signer is null ? 0 : 1), signer, signer is not null, scoped, [], quiet ? 0 : Boots, quiet ? 0 : EngineTime);
    }

    private byte[] Message(int messageId, byte flags, FakeUser? user, bool sign, byte[] data, byte[] salt, int boots, int time)
    {
        int macLength = sign ? MacLength(user!.Auth) : 0;
        byte[] usm = Ber.Tlv(0x30,
            Ber.Tlv(0x04, EngineId),
            Ber.Tlv(0x02, Ber.Integer(boots)),
            Ber.Tlv(0x02, Ber.Integer(time)),
            Ber.Tlv(0x04, Encoding.UTF8.GetBytes(user?.Name ?? string.Empty)),
            Ber.Tlv(0x04, new byte[macLength]),
            Ber.Tlv(0x04, salt));
        byte[] message = Ber.Tlv(0x30,
            Ber.Tlv(0x02, Ber.Integer(3)),
            Ber.Tlv(0x30, Ber.Tlv(0x02, Ber.Integer(messageId)), Ber.Tlv(0x02, Ber.Integer(65507)), Ber.Tlv(0x04, [flags]), Ber.Tlv(0x02, Ber.Integer(3))),
            Ber.Tlv(0x04, usm),
            data);
        if (sign)
        {
            // dove sta la firma: lo si ritrova leggendo il messaggio appena scritto
            Node outer = Read(message, 0);
            Node v = Read(message, outer.Start);
            Node h = Read(message, v.End);
            Node s = Read(message, h.End);
            Node u = Read(message, s.Start);
            Node e = Read(message, u.Start);
            Node b = Read(message, e.End);
            Node t = Read(message, b.End);
            Node n = Read(message, t.End);
            Node a = Read(message, n.End);
            Mac(user!.Auth, Key(user.Auth, user.AuthPassword, EngineId), message).CopyTo(message, a.Start);
        }

        return message;
    }

    // ------------------------------------------------------------------ chiavi, firme, cifrature

    public static byte[] Key(string auth, string password, byte[] engine) => Key(auth, Encoding.UTF8.GetBytes(password), engine);

    public static byte[] Key(string auth, byte[] password, byte[] engine)
    {
        using MemoryStream expanded = new();
        while (expanded.Length < 1_048_576)
        {
            expanded.Write(password, 0, (int)Math.Min(password.Length, 1_048_576 - expanded.Length));
        }

        byte[] ku = Digest(auth, expanded.ToArray());
        return Digest(auth, [.. ku, .. engine, .. ku]);
    }

    public static byte[] PrivKey(FakeUser user, byte[] engine)
    {
        byte[] key = Key(user.Auth, user.PrivPassword.Length > 0 ? user.PrivPassword : user.AuthPassword, engine);
        int need = user.Priv switch { "des" or "aes128" => 16, "aes192" or "aes192c" => 24, _ => 32 };
        while (key.Length < need)
        {
            key = user.Priv.EndsWith('c') ? [.. key, .. Key(user.Auth, key, engine)] : [.. key, .. Digest(user.Auth, key)];
        }

        return key[..need];
    }

    private static int MacLength(string auth) => auth switch { "md5" or "sha1" => 12, "sha256" => 24, "sha384" => 32, _ => 48 };

    private static byte[] Mac(string auth, byte[] key, byte[] data)
    {
        using HMAC hmac = auth switch
        {
            "md5" => new HMACMD5(key),
            "sha1" => new HMACSHA1(key),
            "sha256" => new HMACSHA256(key),
            "sha384" => new HMACSHA384(key),
            _ => new HMACSHA512(key)
        };
        return hmac.ComputeHash(data)[..MacLength(auth)];
    }

    private static byte[] Digest(string auth, byte[] data)
    {
        using HashAlgorithm hash = auth switch
        {
            "md5" => MD5.Create(),
            "sha1" => SHA1.Create(),
            "sha256" => SHA256.Create(),
            "sha384" => SHA384.Create(),
            _ => SHA512.Create()
        };
        return hash.ComputeHash(data);
    }

    private static (byte[] Cipher, byte[] Salt) Encrypt(string priv, byte[] key, int boots, int time, ulong counter, byte[] plain)
    {
        if (priv == "des")
        {
            byte[] salt = new byte[8];
            BinaryPrimitives.WriteInt32BigEndian(salt, boots);
            BinaryPrimitives.WriteUInt32BigEndian(salt.AsSpan(4), (uint)counter);
            using DES des = DES.Create();
            des.Key = key[..8];
            byte[] padded = new byte[(plain.Length + 7) / 8 * 8];
            plain.CopyTo(padded, 0);
            return (des.EncryptCbc(padded, Xor(key[8..16], salt), PaddingMode.None), salt);
        }

        byte[] aesSalt = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(aesSalt, counter);
        using Aes aes = Aes.Create();
        aes.Key = key;
        byte[] buffer = new byte[(plain.Length + 15) / 16 * 16];
        plain.CopyTo(buffer, 0);
        return (aes.EncryptCfb(buffer, AesIv(boots, time, aesSalt), PaddingMode.None, 128)[..plain.Length], aesSalt);
    }

    private static byte[]? Decrypt(string priv, byte[] key, int boots, int time, byte[] salt, byte[] cipher)
    {
        if (salt.Length != 8)
        {
            return null;
        }

        if (priv == "des")
        {
            if (cipher.Length % 8 != 0)
            {
                return null;
            }

            using DES des = DES.Create();
            des.Key = key[..8];
            return des.DecryptCbc(cipher, Xor(key[8..16], salt), PaddingMode.None);
        }

        using Aes aes = Aes.Create();
        aes.Key = key;
        byte[] buffer = new byte[(cipher.Length + 15) / 16 * 16];
        cipher.CopyTo(buffer, 0);
        return aes.DecryptCfb(buffer, AesIv(boots, time, salt), PaddingMode.None, 128)[..cipher.Length];
    }

    private static byte[] AesIv(int boots, int time, byte[] salt)
    {
        byte[] iv = new byte[16];
        BinaryPrimitives.WriteInt32BigEndian(iv, boots);
        BinaryPrimitives.WriteInt32BigEndian(iv.AsSpan(4), time);
        salt.CopyTo(iv, 8);
        return iv;
    }

    private static byte[] Xor(byte[] a, byte[] b) => [.. a.Zip(b, (x, y) => (byte)(x ^ y))];

    // ------------------------------------------------------------------ BER con le posizioni

    private readonly record struct Node(byte Tag, int Head, int Start, int Length)
    {
        public int End => Start + Length;
    }

    private static Node Read(byte[] data, int at)
    {
        byte tag = data[at];
        int length = data[at + 1];
        int start = at + 2;
        if (length >= 0x80)
        {
            int count = length & 0x7F;
            length = 0;
            for (int i = 0; i < count; i++)
            {
                length = (length << 8) | data[start + i];
            }

            start += count;
        }

        return start + length > data.Length ? throw new FormatException("Troncato.") : new Node(tag, at, start, length);
    }

    private static byte[] Bytes(byte[] data, Node node) => data[node.Start..node.End];

    private static long Number(byte[] data, Node node)
    {
        long value = (data[node.Start] & 0x80) != 0 ? -1 : 0;
        for (int i = node.Start; i < node.End; i++)
        {
            value = (value << 8) | data[i];
        }

        return value;
    }
}
