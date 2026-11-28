namespace DuckNote.Core.Crypto;

/// <summary>
/// Quale derivazione porta dalla password alla chiave che apre la chiave dei dati. Sta scritta
/// nel contenitore: la versione 2 implica <see cref="LegacyDuck"/>, la versione 3 la dichiara.
/// </summary>
public enum KdfAlgorithm : byte
{
    /// <summary>La derivazione storica di DuckNote (<see cref="LegacyArgon2id"/>) e poi PBKDF2-HMAC-SHA512: solo per leggere e migrare.</summary>
    LegacyDuck = 1,

    /// <summary>Argon2id RFC 9106 (<see cref="Argon2idRfc9106"/>) e poi PBKDF2-HMAC-SHA512: i contenitori nuovi.</summary>
    Argon2idRfc9106 = 2
}

public sealed record KdfParameters(int MemoryKib, int Passes, int Lanes, int Pbkdf2Iterations, KdfAlgorithm Algorithm = KdfAlgorithm.Argon2idRfc9106)
{
    /// <summary>I costi dei contenitori nuovi: 256 MiB, 3 passaggi, 4 corsie, poi 600.000 PBKDF2.</summary>
    public static readonly KdfParameters Default = new(
        MemoryKib: 256 * 1024,
        Passes: 3,
        Lanes: 4,
        Pbkdf2Iterations: 600_000);

    private const int MaximumMemoryKib = 1024 * 1024;
    private const int MaximumPasses = 16;
    private const int MaximumLanes = 16;
    private const int MaximumPbkdf2 = 10_000_000;

    public bool IsPlausible =>
        MemoryKib >= 8 * Lanes && MemoryKib <= MaximumMemoryKib
        && Passes is >= 1 and <= MaximumPasses
        && Lanes is >= 1 and <= MaximumLanes
        && Pbkdf2Iterations is >= 1 and <= MaximumPbkdf2
        && Enum.IsDefined(Algorithm);

    /// <summary>Gli stessi costi con la derivazione standard: il contenitore migrato non diventa piu' lento ne' piu' leggero.</summary>
    public KdfParameters Upgraded() => this with { Algorithm = KdfAlgorithm.Argon2idRfc9106 };
}
