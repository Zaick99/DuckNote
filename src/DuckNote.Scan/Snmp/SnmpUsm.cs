using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace DuckNote.Scan.Snmp;

/// <summary>
/// La sicurezza di SNMPv3 (USM): dalla password alla chiave dell'apparato (RFC 3414 A.2: la
/// password ripetuta fino a un megabyte, poi "localizzata" con l'engine ID), la firma HMAC
/// (RFC 3414 e 7860) e la cifratura: DES-CBC (RFC 3414 8.1), AES-CFB (RFC 3826) e AES-192/256
/// con la chiave allungata come nella bozza Blumenthal (net-snmp) o come fa Cisco (Reeder).
/// </summary>
public static class SnmpUsm
{
    /// <summary>Quanti byte di password vanno nell'hash: un megabyte.</summary>
    private const int Expanded = 1_048_576;

    /// <summary>Quanto e' lungo l'hash di ogni autenticazione.</summary>
    public static int DigestLength(SnmpAuth auth) => auth switch
    {
        SnmpAuth.Md5 => 16,
        SnmpAuth.Sha1 => 20,
        SnmpAuth.Sha224 => 28,
        SnmpAuth.Sha256 => 32,
        SnmpAuth.Sha384 => 48,
        SnmpAuth.Sha512 => 64,
        _ => 0
    };

    /// <summary>Quanti byte di firma vanno nel messaggio: 12 per MD5 e SHA, poi 16, 24, 32, 48 (RFC 7860).</summary>
    public static int MacLength(SnmpAuth auth) => auth switch
    {
        SnmpAuth.Md5 or SnmpAuth.Sha1 => 12,
        SnmpAuth.Sha224 => 16,
        SnmpAuth.Sha256 => 24,
        SnmpAuth.Sha384 => 32,
        SnmpAuth.Sha512 => 48,
        _ => 0
    };

    /// <summary>Quanti byte di chiave servono alla cifratura: DES 8 + 8 di pre-IV, AES 16, 24 o 32.</summary>
    public static int KeyLength(SnmpPriv priv) => priv switch
    {
        SnmpPriv.Des or SnmpPriv.Aes128 => 16,
        SnmpPriv.Aes192 or SnmpPriv.Aes192Cisco => 24,
        SnmpPriv.Aes256 or SnmpPriv.Aes256Cisco => 32,
        _ => 0
    };

    /// <summary>Ku: la password ripetuta fino a un megabyte e passata all'hash (RFC 3414 A.2.1).</summary>
    public static byte[] PasswordToKey(SnmpAuth auth, ReadOnlySpan<byte> password)
    {
        if (password.Length == 0)
        {
            throw new ArgumentException(L.T("Password vuota."), nameof(password));
        }

        byte[] buffer = new byte[Expanded];
        for (int at = 0; at < Expanded; at += password.Length)
        {
            password[..Math.Min(password.Length, Expanded - at)].CopyTo(buffer.AsSpan(at));
        }

        return Hash(auth, buffer);
    }

    public static byte[] PasswordToKey(SnmpAuth auth, string password) => PasswordToKey(auth, Encoding.UTF8.GetBytes(password));

    /// <summary>Kul: la chiave di quell'apparato, H(Ku || engineID || Ku) (RFC 3414 A.2.2).</summary>
    public static byte[] Localize(SnmpAuth auth, ReadOnlySpan<byte> ku, ReadOnlySpan<byte> engineId) =>
        Hash(auth, [.. ku, .. engineId, .. ku]);

    /// <summary>La chiave per firmare verso un apparato.</summary>
    public static byte[] AuthKey(SnmpAuth auth, string password, ReadOnlySpan<byte> engineId) =>
        Localize(auth, PasswordToKey(auth, password), engineId);

    /// <summary>
    /// La chiave per cifrare verso un apparato: localizzata con l'hash dell'autenticazione e, se
    /// e' corta per AES-192/256, allungata. Blumenthal: si aggiunge l'hash di tutto quello che
    /// c'e' gia'. Cisco (Reeder): si aggiunge la chiave che si otterrebbe usando quella di prima
    /// come password.
    /// </summary>
    public static byte[] PrivKey(SnmpAuth auth, SnmpPriv priv, string password, ReadOnlySpan<byte> engineId)
    {
        int need = KeyLength(priv);
        byte[] key = AuthKey(auth, password, engineId);
        while (key.Length < need)
        {
            byte[] more = priv is SnmpPriv.Aes192Cisco or SnmpPriv.Aes256Cisco
                ? Localize(auth, PasswordToKey(auth, key), engineId)
                : Hash(auth, key);
            key = [.. key, .. more];
        }

        return key[..need];
    }

    /// <summary>La firma di un messaggio (gia' coi byte della firma a zero), tagliata alla lunghezza del protocollo.</summary>
    public static byte[] Sign(SnmpAuth auth, ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
    {
        byte[] full = auth switch
        {
            SnmpAuth.Md5 => HMACMD5.HashData(key, message),
            SnmpAuth.Sha1 => HMACSHA1.HashData(key, message),
            SnmpAuth.Sha224 => Sha224.Hmac(key, message),
            SnmpAuth.Sha256 => HMACSHA256.HashData(key, message),
            SnmpAuth.Sha384 => HMACSHA384.HashData(key, message),
            SnmpAuth.Sha512 => HMACSHA512.HashData(key, message),
            _ => throw new ArgumentOutOfRangeException(nameof(auth))
        };

        return full[..MacLength(auth)];
    }

    /// <summary>
    /// Cifra il contenuto (la scopedPDU in BER). salt: un numero che non si ripete (un contatore).
    /// Torna il cifrato e i "privacy parameters" da mettere nel messaggio (gli 8 byte del sale).
    /// </summary>
    public static byte[] Encrypt(SnmpPriv priv, ReadOnlySpan<byte> key, int boots, int time, ulong salt, ReadOnlySpan<byte> plain, out byte[] parameters)
    {
        parameters = new byte[8];
        if (priv == SnmpPriv.Des)
        {
            // il sale: engineBoots e un contatore a 32 bit; l'IV: il pre-IV (gli ultimi 8 byte della chiave) xor il sale
            BinaryPrimitives.WriteInt32BigEndian(parameters, boots);
            BinaryPrimitives.WriteUInt32BigEndian(parameters.AsSpan(4), (uint)salt);
            byte[] padded = new byte[(plain.Length + 7) / 8 * 8];
            plain.CopyTo(padded);
            using DES des = DES.Create();
            des.Key = key[..8].ToArray();
            return des.EncryptCbc(padded, DesIv(key, parameters), PaddingMode.None);
        }

        BinaryPrimitives.WriteUInt64BigEndian(parameters, salt);
        return Cfb(key[..KeyLength(priv)], AesIv(boots, time, parameters), plain, true);
    }

    /// <summary>Decifra; null se il cifrato non puo' essere di questo protocollo (lunghezze sbagliate).</summary>
    public static byte[]? Decrypt(SnmpPriv priv, ReadOnlySpan<byte> key, int boots, int time, ReadOnlySpan<byte> parameters, ReadOnlySpan<byte> cipher)
    {
        if (parameters.Length != 8 || key.Length < KeyLength(priv))
        {
            return null;
        }

        if (priv == SnmpPriv.Des)
        {
            if (cipher.Length == 0 || cipher.Length % 8 != 0)
            {
                return null;
            }

            using DES des = DES.Create();
            des.Key = key[..8].ToArray();
            return des.DecryptCbc(cipher.ToArray(), DesIv(key, parameters), PaddingMode.None);
        }

        return Cfb(key[..KeyLength(priv)], AesIv(boots, time, parameters), cipher, false);
    }

    private static byte[] DesIv(ReadOnlySpan<byte> key, ReadOnlySpan<byte> salt)
    {
        byte[] iv = new byte[8];
        for (int i = 0; i < 8; i++)
        {
            iv[i] = (byte)(key[8 + i] ^ salt[i]);
        }

        return iv;
    }

    private static byte[] AesIv(int boots, int time, ReadOnlySpan<byte> salt)
    {
        byte[] iv = new byte[16];
        BinaryPrimitives.WriteInt32BigEndian(iv, boots);
        BinaryPrimitives.WriteInt32BigEndian(iv.AsSpan(4), time);
        salt.CopyTo(iv.AsSpan(8));
        return iv;
    }

    /// <summary>AES in CFB a 128 bit, come un flusso: il cifrato e' lungo quanto il chiaro, niente riempimento.</summary>
    private static byte[] Cfb(ReadOnlySpan<byte> key, byte[] iv, ReadOnlySpan<byte> input, bool encrypt)
    {
        using Aes aes = Aes.Create();
        aes.Key = key.ToArray();
        byte[] output = new byte[input.Length];
        Span<byte> feedback = stackalloc byte[16];
        Span<byte> stream = stackalloc byte[16];
        iv.CopyTo(feedback);
        for (int at = 0; at < input.Length; at += 16)
        {
            aes.EncryptEcb(feedback, stream, PaddingMode.None);
            int n = Math.Min(16, input.Length - at);
            for (int i = 0; i < n; i++)
            {
                output[at + i] = (byte)(input[at + i] ^ stream[i]);
            }

            if (n == 16)
            {
                (encrypt ? output.AsSpan(at, 16) : input.Slice(at, 16)).CopyTo(feedback);
            }
        }

        return output;
    }

    private static byte[] Hash(SnmpAuth auth, ReadOnlySpan<byte> data) => auth switch
    {
        SnmpAuth.Md5 => MD5.HashData(data),
        SnmpAuth.Sha1 => SHA1.HashData(data),
        SnmpAuth.Sha224 => Sha224.Hash(data),
        SnmpAuth.Sha256 => SHA256.HashData(data),
        SnmpAuth.Sha384 => SHA384.HashData(data),
        SnmpAuth.Sha512 => SHA512.HashData(data),
        _ => throw new ArgumentOutOfRangeException(nameof(auth))
    };
}

/// <summary>
/// SHA-224 (FIPS 180-4): SHA-256 con altri valori di partenza e 28 byte di risultato. .NET non lo
/// ha e SNMPv3 lo usa (usmHMAC128SHA224AuthProtocol). Con i valori di partenza di SHA-256 da' lo
/// SHA-256 vero: le prove lo confrontano con quello di .NET.
/// </summary>
internal sealed class Sha224
{
    private static readonly uint[] K =
    [
        0x428a2f98, 0x71374491, 0xb5c0fbcf, 0xe9b5dba5, 0x3956c25b, 0x59f111f1, 0x923f82a4, 0xab1c5ed5,
        0xd807aa98, 0x12835b01, 0x243185be, 0x550c7dc3, 0x72be5d74, 0x80deb1fe, 0x9bdc06a7, 0xc19bf174,
        0xe49b69c1, 0xefbe4786, 0x0fc19dc6, 0x240ca1cc, 0x2de92c6f, 0x4a7484aa, 0x5cb0a9dc, 0x76f988da,
        0x983e5152, 0xa831c66d, 0xb00327c8, 0xbf597fc7, 0xc6e00bf3, 0xd5a79147, 0x06ca6351, 0x14292967,
        0x27b70a85, 0x2e1b2138, 0x4d2c6dfc, 0x53380d13, 0x650a7354, 0x766a0abb, 0x81c2c92e, 0x92722c85,
        0xa2bfe8a1, 0xa81a664b, 0xc24b8b70, 0xc76c51a3, 0xd192e819, 0xd6990624, 0xf40e3585, 0x106aa070,
        0x19a4c116, 0x1e376c08, 0x2748774c, 0x34b0bcb5, 0x391c0cb3, 0x4ed8aa4a, 0x5b9cca4f, 0x682e6ff3,
        0x748f82ee, 0x78a5636f, 0x84c87814, 0x8cc70208, 0x90befffa, 0xa4506ceb, 0xbef9a3f7, 0xc67178f2
    ];

    internal static readonly uint[] Start224 = [0xc1059ed8, 0x367cd507, 0x3070dd17, 0xf70e5939, 0xffc00b31, 0x68581511, 0x64f98fa7, 0xbefa4fa4];

    internal static readonly uint[] Start256 = [0x6a09e667, 0xbb67ae85, 0x3c6ef372, 0xa54ff53a, 0x510e527f, 0x9b05688c, 0x1f83d9ab, 0x5be0cd19];

    private readonly uint[] _h;
    private readonly int _length;
    private readonly byte[] _block = new byte[64];
    private readonly uint[] _w = new uint[64];
    private int _used;
    private ulong _total;

    internal Sha224(uint[]? start = null, int length = 28)
    {
        _h = [.. start ?? Start224];
        _length = length;
    }

    public static byte[] Hash(ReadOnlySpan<byte> data)
    {
        Sha224 hash = new();
        hash.Append(data);
        return hash.Finish();
    }

    /// <summary>HMAC (RFC 2104) con SHA-224: blocchi di 64 byte.</summary>
    public static byte[] Hmac(ReadOnlySpan<byte> key, ReadOnlySpan<byte> data)
    {
        Span<byte> pad = stackalloc byte[64];
        pad.Clear();
        if (key.Length > 64)
        {
            Hash(key).CopyTo(pad);
        }
        else
        {
            key.CopyTo(pad);
        }

        Sha224 inner = new();
        Span<byte> ipad = stackalloc byte[64];
        for (int i = 0; i < 64; i++)
        {
            ipad[i] = (byte)(pad[i] ^ 0x36);
        }

        inner.Append(ipad);
        inner.Append(data);
        byte[] innerHash = inner.Finish();

        Sha224 outer = new();
        Span<byte> opad = stackalloc byte[64];
        for (int i = 0; i < 64; i++)
        {
            opad[i] = (byte)(pad[i] ^ 0x5c);
        }

        outer.Append(opad);
        outer.Append(innerHash);
        return outer.Finish();
    }

    public void Append(ReadOnlySpan<byte> data)
    {
        _total += (ulong)data.Length;
        while (data.Length > 0)
        {
            int n = Math.Min(64 - _used, data.Length);
            data[..n].CopyTo(_block.AsSpan(_used));
            _used += n;
            data = data[n..];
            if (_used == 64)
            {
                Compress();
                _used = 0;
            }
        }
    }

    public byte[] Finish()
    {
        ulong bits = _total * 8;
        Span<byte> tail = stackalloc byte[72];
        int padding = (_used < 56 ? 56 : 120) - _used;
        tail.Clear();
        tail[0] = 0x80;
        BinaryPrimitives.WriteUInt64BigEndian(tail[padding..], bits);
        ulong total = _total;
        Append(tail[..(padding + 8)]);
        _total = total;

        byte[] output = new byte[32];
        for (int i = 0; i < 8; i++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(output.AsSpan(i * 4), _h[i]);
        }

        return output[.._length];
    }

    private void Compress()
    {
        uint[] w = _w;
        for (int i = 0; i < 16; i++)
        {
            w[i] = BinaryPrimitives.ReadUInt32BigEndian(_block.AsSpan(i * 4));
        }

        for (int i = 16; i < 64; i++)
        {
            uint s0 = uint.RotateRight(w[i - 15], 7) ^ uint.RotateRight(w[i - 15], 18) ^ (w[i - 15] >> 3);
            uint s1 = uint.RotateRight(w[i - 2], 17) ^ uint.RotateRight(w[i - 2], 19) ^ (w[i - 2] >> 10);
            w[i] = w[i - 16] + s0 + w[i - 7] + s1;
        }

        uint a = _h[0], b = _h[1], c = _h[2], d = _h[3], e = _h[4], f = _h[5], g = _h[6], h = _h[7];
        for (int i = 0; i < 64; i++)
        {
            uint sum1 = uint.RotateRight(e, 6) ^ uint.RotateRight(e, 11) ^ uint.RotateRight(e, 25);
            uint choice = (e & f) ^ (~e & g);
            uint t1 = h + sum1 + choice + K[i] + w[i];
            uint sum0 = uint.RotateRight(a, 2) ^ uint.RotateRight(a, 13) ^ uint.RotateRight(a, 22);
            uint majority = (a & b) ^ (a & c) ^ (b & c);
            uint t2 = sum0 + majority;
            h = g;
            g = f;
            f = e;
            e = d + t1;
            d = c;
            c = b;
            b = a;
            a = t1 + t2;
        }

        _h[0] += a;
        _h[1] += b;
        _h[2] += c;
        _h[3] += d;
        _h[4] += e;
        _h[5] += f;
        _h[6] += g;
        _h[7] += h;
    }
}
