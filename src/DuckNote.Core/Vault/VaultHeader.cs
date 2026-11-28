using System.Text;
using DuckNote.Core.Crypto;

namespace DuckNote.Core.Vault;

/// <summary>
/// L'intestazione del contenitore e il resto del file. Due formati, con lo stesso marchio:
///   versione 2 (fino alla 0.0.26): marchio, 0x02, costi della derivazione, salt, chiave dei dati
///     avvolta, contenuto. La derivazione e' implicita: quella storica di DuckNote
///     (<see cref="KdfAlgorithm.LegacyDuck"/>).
///   versione 3: marchio, 0x03, un byte che dichiara la derivazione (<see cref="KdfAlgorithm"/>),
///     poi gli stessi campi della versione 2.
/// Le versioni fino alla 0.0.26 non leggono la 3: la trattano come un file che non riconoscono,
/// restano chiuse e non scrivono nulla.
/// </summary>
public sealed record VaultHeader(KdfParameters Kdf, byte[] Salt, byte[] Wrapped, byte[] Payload)
{
    private const string Magic = "DNVAULT2";
    private const byte Legacy = 2;
    private const byte Current = 3;
    private const int MinimumFile = 80;

    private const int MinimumSalt = 8;
    private const int MaximumSalt = 64;
    private const int MinimumWrapped = 68;
    private const int MaximumWrapped = 4096;

    /// <summary>La versione del formato che questa intestazione scrive: 2 con la derivazione storica, 3 con quella standard.</summary>
    public int FormatVersion => Kdf.Algorithm == KdfAlgorithm.LegacyDuck ? Legacy : Current;

    public byte[] Serialise()
    {
        using MemoryStream stream = new();
        using BinaryWriter writer = new(stream);

        writer.Write(Encoding.ASCII.GetBytes(Magic));

        if (Kdf.Algorithm == KdfAlgorithm.LegacyDuck)
        {
            writer.Write(Legacy);
        }
        else
        {
            writer.Write(Current);
            writer.Write((byte)Kdf.Algorithm);
        }

        writer.Write(Kdf.MemoryKib);
        writer.Write(Kdf.Passes);
        writer.Write((byte)Kdf.Lanes);
        writer.Write(Kdf.Pbkdf2Iterations);
        writer.Write((byte)Salt.Length);
        writer.Write(Salt);
        writer.Write(Wrapped.Length);
        writer.Write(Wrapped);
        writer.Write(Payload.Length);
        writer.Write(Payload);

        writer.Flush();
        return stream.ToArray();
    }

    public static VaultHeader? Parse(byte[] raw)
    {
        if (raw.Length < MinimumFile || Encoding.ASCII.GetString(raw, 0, Magic.Length) != Magic)
        {
            return null;
        }

        using MemoryStream stream = new(raw, writable: false);
        using BinaryReader reader = new(stream);

        try
        {
            reader.ReadBytes(Magic.Length);
            KdfAlgorithm algorithm;

            switch (reader.ReadByte())
            {
                case Legacy:
                    algorithm = KdfAlgorithm.LegacyDuck;
                    break;
                case Current:
                    algorithm = (KdfAlgorithm)reader.ReadByte();

                    if (!Enum.IsDefined(algorithm))
                    {
                        return null;
                    }

                    break;
                default:
                    return null;
            }

            KdfParameters kdf = new(
                MemoryKib: reader.ReadInt32(),
                Passes: reader.ReadInt32(),
                Lanes: reader.ReadByte(),
                Pbkdf2Iterations: reader.ReadInt32(),
                Algorithm: algorithm);

            if (!kdf.IsPlausible)
            {
                return null;
            }

            byte saltLength = reader.ReadByte();
            if (saltLength is < MinimumSalt or > MaximumSalt)
            {
                return null;
            }
            byte[] salt = reader.ReadBytes(saltLength);

            int wrappedLength = reader.ReadInt32();
            if (wrappedLength is < MinimumWrapped or > MaximumWrapped)
            {
                return null;
            }
            byte[] wrapped = reader.ReadBytes(wrappedLength);

            int payloadLength = reader.ReadInt32();
            if (payloadLength < 0 || payloadLength > stream.Length - stream.Position)
            {
                return null;
            }

            return new VaultHeader(kdf, salt, wrapped, reader.ReadBytes(payloadLength));
        }
        catch (EndOfStreamException)
        {
            return null;
        }
    }
}
