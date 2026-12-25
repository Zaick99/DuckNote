using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;

namespace DuckNote.Core.Crypto;

/// <summary>
/// Argon2id come lo definisce la RFC 9106 (versione 0x13), dall'implementazione mantenuta di
/// BouncyCastle (BouncyCastle.Cryptography). E' la derivazione dei contenitori nuovi (formato 3).
/// I test la confrontano coi vettori del codice C di riferimento, anche coi segmenti lunghi e coi
/// parametri di produzione (Fixtures/Argon2/riferimento.json).
/// </summary>
public static class Argon2idRfc9106
{
    public static byte[] Hash(byte[] password, byte[] salt, int memoryKib, int iterations, int lanes, int outputLength)
    {
        ArgumentNullException.ThrowIfNull(password);
        ArgumentNullException.ThrowIfNull(salt);

        if (salt.Length < 8)
        {
            throw new ArgumentException(L.T("Serve un salt di almeno 8 byte."), nameof(salt));
        }

        if (lanes is < 1 or > 0xFFFFFF || iterations < 1 || outputLength < 4 || memoryKib < 8 * lanes)
        {
            throw new ArgumentOutOfRangeException(nameof(memoryKib), L.T("Parametri di Argon2id non validi."));
        }

        Argon2BytesGenerator generator = new();
        generator.Init(new Argon2Parameters.Builder(Argon2Parameters.Argon2id)
            .WithVersion(Argon2Parameters.Version13)
            .WithSalt(salt)
            .WithMemoryAsKB(memoryKib)
            .WithIterations(iterations)
            .WithParallelism(lanes)
            .Build());

        byte[] tag = new byte[outputLength];
        generator.GenerateBytes(password, tag);
        return tag;
    }
}
