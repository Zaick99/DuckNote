using DuckNote.Core.Crypto;

namespace DuckNote.Core.Vault;

/// <summary>Com'e' andata la migrazione di un contenitore al formato 3.</summary>
public enum VaultUpgradeOutcome
{
    /// <summary>Il contenitore e' ora nel formato 3, riaperto dal disco e uguale in tutto; accanto resta la copia .v2.</summary>
    Upgraded,

    /// <summary>Era gia' nel formato 3: niente da fare.</summary>
    AlreadyCurrent,

    /// <summary>Non si migra un contenitore col contenuto danneggiato: prima si recupera.</summary>
    Damaged,

    /// <summary>Non e' riuscita (disco, verifica): il file e' tornato quello di prima, nel formato 2.</summary>
    RolledBack
}

public sealed record VaultUpgradeResult(VaultUpgradeOutcome Outcome, string? Problem = null);

/// <summary>
/// Porta un contenitore dalla derivazione storica (formato 2) ad Argon2id RFC 9106 (formato 3),
/// dopo uno sblocco riuscito, con gli stessi costi. Il contenuto e la chiave dei dati non
/// cambiano: cambia l'involucro della chiave. I passi:
///   1. una copia recuperabile del file com'e' (store.bin.v2), riletta e confrontata byte per byte;
///   2. la chiave dei dati avvolta con la chiave nuova, scritta in modo atomico;
///   3. il file riletto dal disco, la chiave ricavata di nuovo dall'intestazione appena scritta,
///      il contenitore riaperto e confrontato sezione per sezione con quello in memoria.
/// Se un passo non riesce il file di prima torna al suo posto e la sessione resta nel formato 2.
/// Un'interruzione in mezzo lascia sempre un file intero: o il formato 2 (la scrittura e'
/// atomica) o il 3, e comunque la copia .v2.
/// </summary>
public static class VaultUpgrade
{
    /// <param name="deriveFromDisk">Ricava la chiave dall'intestazione riletta (salt e costi): la stessa password, una copia apposta.</param>
    public static VaultUpgradeResult Run(VaultStore store, byte[] keyEncryptionKey, KdfParameters kdf, byte[] salt, Func<VaultHeader, byte[]> deriveFromDisk)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(keyEncryptionKey);
        ArgumentNullException.ThrowIfNull(kdf);
        ArgumentNullException.ThrowIfNull(deriveFromDisk);

        if (store.Kdf.Algorithm != KdfAlgorithm.LegacyDuck)
        {
            return new VaultUpgradeResult(VaultUpgradeOutcome.AlreadyCurrent);
        }

        if (store.IsDamaged)
        {
            return new VaultUpgradeResult(VaultUpgradeOutcome.Damaged, L.T("Il contenuto della cassaforte è danneggiato: prima si recupera dalla copia."));
        }

        if (kdf.Algorithm == KdfAlgorithm.LegacyDuck)
        {
            throw new ArgumentException(L.T("La migrazione porta alla derivazione standard."), nameof(kdf));
        }

        byte[] original;

        // 1. la copia recuperabile, nel formato che le versioni precedenti sanno aprire
        try
        {
            original = File.ReadAllBytes(store.Path);

            if (VaultHeader.Parse(original) is not { FormatVersion: 2 })
            {
                return new VaultUpgradeResult(VaultUpgradeOutcome.RolledBack, L.T("Il file sul disco non è nel formato 2: niente da migrare adesso."));
            }

            SecureFile.WriteAtomically(store.LegacyCopyPath, original);

            if (!File.ReadAllBytes(store.LegacyCopyPath).AsSpan().SequenceEqual(original))
            {
                return new VaultUpgradeResult(VaultUpgradeOutcome.RolledBack, L.T("La copia di sicurezza non si è scritta uguale."));
            }
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return new VaultUpgradeResult(VaultUpgradeOutcome.RolledBack, L.T("La copia di sicurezza non si è potuta scrivere: ") + problem.Message);
        }

        // 2. l'involucro nuovo, scritto tutto o niente
        VaultStore.Wrapping before = store.Rewrap(keyEncryptionKey, kdf, salt);

        try
        {
            store.Save();
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return Back(store, before, original, L.T("Il formato nuovo non si è potuto scrivere: ") + problem.Message);
        }

        // 3. riletto dal disco e riaperto da capo: deve essere tutto uguale
        string? wrong = Check(store, kdf, salt, deriveFromDisk);
        return wrong is null
            ? new VaultUpgradeResult(VaultUpgradeOutcome.Upgraded)
            : Back(store, before, original, wrong);
    }

    private static string? Check(VaultStore store, KdfParameters kdf, byte[] salt, Func<VaultHeader, byte[]> deriveFromDisk)
    {
        VaultHeader? header = VaultStore.ReadHeader(store.Path);

        if (header is not { FormatVersion: 3 } || header.Kdf != kdf || !header.Salt.AsSpan().SequenceEqual(salt))
        {
            return L.T("Il file riletto non ha l'intestazione scritta.");
        }

        byte[] key = deriveFromDisk(header);

        try
        {
            using VaultStore? reopened = VaultStore.Open(store.Path, key);

            if (reopened is null)
            {
                return L.T("Il file riletto non si apre con la chiave ricavata da capo.");
            }

            if (reopened.IsDamaged || !reopened.SameContent(store))
            {
                return L.T("Il file riletto non ha lo stesso contenuto.");
            }

            return null;
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(key);
        }
    }

    private static VaultUpgradeResult Back(VaultStore store, VaultStore.Wrapping before, byte[] original, string problem)
    {
        store.Unwrap(before);

        try
        {
            SecureFile.WriteAtomically(store.Path, original);
        }
        catch (Exception again) when (again is IOException or UnauthorizedAccessException)
        {
            // il file sul disco potrebbe essere rimasto quello nuovo: la copia .v2 c'e' ed e' intera
            return new VaultUpgradeResult(VaultUpgradeOutcome.RolledBack, L.F($"{problem} Rimettere il file di prima non è riuscito ({again.Message}): la copia store.bin.v2 è intera."));
        }

        return new VaultUpgradeResult(VaultUpgradeOutcome.RolledBack, problem);
    }
}
