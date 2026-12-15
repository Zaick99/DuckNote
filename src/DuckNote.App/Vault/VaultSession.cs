using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Text;
using DuckNote.Core.Crypto;
using DuckNote.Core.Vault;
using DuckNote.Notes.Settings;

namespace DuckNote.App.Vault;

/// <summary>
/// La cassaforte della nota, se c'e'. Mentre esiste un contenitore nulla si scrive in chiaro:
/// nota, nota precedente, ultima scansione, host messi da parte e impostazioni riservate stanno
/// tutti in store.bin. Tre stati da non confondere: il contenitore sul disco (<see cref="Exists"/>),
/// aperto in memoria (<see cref="IsOpen"/>), e l'ultimo salvataggio riuscito o no (lo sa chi salva).
/// </summary>
public sealed class VaultSession : IDisposable
{
    private VaultStore? _store;

    public static bool Exists => File.Exists(AppPaths.Store);

    public bool IsOpen => _store is not null;

    public bool IsDamaged => _store?.IsDamaged ?? false;

    public static VaultHeader? Header() => VaultStore.ReadHeader(AppPaths.Store);

    /// <summary>Da password a chiave che apre la chiave: Argon2id e poi PBKDF2, in un thread a parte.</summary>
    public static Task<byte[]> DeriveAsync(SecureString password, byte[] salt, KdfParameters kdf) =>
        KeyDerivation.DeriveKeyEncryptionKeyAsync(PasswordBytes.FromSecureString(password), salt, kdf);

    public static byte[] FreshSalt() => RandomNumberGenerator.GetBytes(32);

    /// <summary>La derivazione del contenitore aperto (null se e' chiuso).</summary>
    public KdfParameters? Kdf => _store?.Kdf;

    /// <summary>
    /// Il contenitore aperto e' ancora nel formato 2 (la derivazione storica): dopo lo sblocco si
    /// porta al formato 3. Uno col contenuto danneggiato no: prima si recupera.
    /// </summary>
    public bool NeedsUpgrade => _store is { IsDamaged: false } store && store.Kdf.Algorithm == KdfAlgorithm.LegacyDuck;

    /// <summary>
    /// La migrazione al formato 3 (<see cref="VaultUpgrade"/>): copia .v2, scrittura atomica,
    /// riapertura e verifica. Si chiama dal thread delle scritture, mai in mezzo a un salvataggio.
    /// </summary>
    public VaultUpgradeResult Upgrade(byte[] keyEncryptionKey, KdfParameters kdf, byte[] salt, Func<VaultHeader, byte[]> deriveFromDisk) =>
        _store is { } store
            ? VaultUpgrade.Run(store, keyEncryptionKey, kdf, salt, deriveFromDisk)
            : new VaultUpgradeResult(VaultUpgradeOutcome.RolledBack, "La cassaforte non è aperta.");

    /// <summary>La copia del formato 2 lasciata dalla migrazione, se c'e'.</summary>
    public static string LegacyCopy => AppPaths.Store + ".v2";

    /// <summary>
    /// Toglie la copia del formato 2 (coperta prima di cancellarla): chi non deve piu' tornare a
    /// una versione 0.0.26 o precedente non ha motivo di tenerla.
    /// </summary>
    public static void ForgetLegacyCopy() => SecureFile.Shred(LegacyCopy);

    /// <summary>La copia di sicurezza del contenitore: com'era prima dell'ultimo salvataggio.</summary>
    public static string Backup => AppPaths.Store + ".bak";

    /// <summary>L'intestazione della copia di sicurezza (salt e derivazione), null se non c'e' o non si legge.</summary>
    public static VaultHeader? BackupHeader() => VaultStore.ReadHeader(Backup);

    /// <summary>Dove resta il contenitore danneggiato quando la copia di sicurezza prende il suo posto.</summary>
    public static string DamagedCopy => AppPaths.Store + ".danneggiato";

    /// <summary>
    /// Il contenuto del contenitore e' danneggiato ma la password e' giusta: la copia di sicurezza,
    /// se si apre con <paramref name="keyForBackup"/> (ricavata dalla sua intestazione, che puo'
    /// avere un'altra derivazione) ed e' integra, prende il suo posto. Il contenitore danneggiato
    /// non si cancella: resta accanto (<see cref="DamagedCopy"/>). La copia si scrive in modo
    /// atomico e si riapre per verifica. Torna false, senza toccare niente, se la copia non c'e'
    /// o non va; un errore del disco arriva a chi ha chiesto. La chiave viene azzerata.
    /// </summary>
    public bool RestoreBackup(byte[] keyForBackup)
    {
        try
        {
            if (!File.Exists(Backup))
            {
                return false;
            }

            byte[] image = File.ReadAllBytes(Backup);

            using (VaultStore? copy = VaultStore.OpenImage(Backup, image, keyForBackup))
            {
                if (copy is not { IsDamaged: false })
                {
                    return false;
                }
            }

            if (File.Exists(AppPaths.Store))
            {
                File.Copy(AppPaths.Store, DamagedCopy, overwrite: true);
            }

            SecureFile.WriteAtomically(AppPaths.Store, image);

            if (VaultStore.Open(AppPaths.Store, keyForBackup) is not { IsDamaged: false } restored)
            {
                throw new IOException("La copia di sicurezza scritta al posto del contenitore non si rilegge.");
            }

            _store?.Dispose();
            _store = restored;
            RemoveLeftovers();
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(keyForBackup);
        }
    }

    /// <summary>
    /// Dove si tiene la copia di recupero cifrata quando il salvataggio non riesce al blocco o alla
    /// chiusura: accanto al contenitore, o (se la cartella non scrive) nella cartella temporanea.
    /// Si apre solo con la password, come il contenitore.
    /// </summary>
    public static IReadOnlyList<string> RescuePaths =>
        [AppPaths.Store + ".recupero", Path.Combine(Path.GetTempPath(), "DuckNote-recupero.bin")];

    /// <summary>
    /// Apre il contenitore. Una copia di recupero piu' nuova (quella tenuta in memoria al blocco,
    /// o una scritta su disco) che si apre con la stessa chiave prende il posto del contenuto e
    /// si prova subito a scriverla. Le copie in chiaro rimaste accanto si tolgono solo se il
    /// contenuto e' integro: con un contenitore danneggiato potrebbero essere l'ultima nota buona.
    /// </summary>
    public UnlockResult Unlock(byte[] keyEncryptionKey, byte[]? rescue = null)
    {
        if (VaultStore.Open(AppPaths.Store, keyEncryptionKey) is not { } opened)
        {
            return UnlockResult.WrongPassword;
        }

        _store?.Dispose();
        _store = opened;

        if (opened.IsDamaged)
        {
            return UnlockResult.Damaged;
        }

        bool recovered = Recover(keyEncryptionKey, rescue);
        RemoveLeftovers();
        return recovered ? UnlockResult.Recovered : UnlockResult.Opened;
    }

    private bool Recover(byte[] keyEncryptionKey, byte[]? rescue)
    {
        if (_store is not { } store)
        {
            return false;
        }

        List<byte[]> images = [];

        if (rescue is not null)
        {
            images.Add(rescue);
        }

        foreach (string path in RescuePaths)
        {
            try
            {
                if (File.Exists(path))
                {
                    images.Add(File.ReadAllBytes(path));
                }
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
            }
        }

        foreach (byte[] image in images)
        {
            using VaultStore? copy = VaultStore.OpenImage(AppPaths.Store, image, keyEncryptionKey);

            if (copy is not { IsDamaged: false })
            {
                continue;
            }

            store.TakeContent(copy);

            try
            {
                store.Save();
                ForgetRescue();
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
                // ancora niente disco: il contenuto ripreso e' in memoria, la copia resta dov'e'
            }

            return true;
        }

        return false;
    }

    /// <summary>
    /// Crea la cassaforte con la nota, l'ultima scansione, gli host da parte e le impostazioni
    /// riservate. Tutto in memoria, poi una sola scrittura atomica, poi il file riletto e
    /// confrontato: solo allora le copie in chiaro si tolgono. Se qualcosa non va, il file mezzo
    /// fatto si toglie e la nota resta in chiaro com'era (l'errore arriva a chi ha chiesto).
    /// </summary>
    public void Create(byte[] keyEncryptionKey, KdfParameters kdf, byte[] salt, byte[] note, string lastScan, string hidden, string reserved = "", byte[]? library = null)
    {
        AppPaths.Ensure();
        VaultStore store = VaultStore.Create(AppPaths.Store, keyEncryptionKey, kdf, salt);

        try
        {
            store.SetSection(VaultSectionId.Note, note);
            store.SetSection(VaultSectionId.Library, library);
            store.SetSection(VaultSectionId.LastScan, Bytes(lastScan));
            store.SetSection(VaultSectionId.Private, Bytes(hidden));
            store.SetSection(VaultSectionId.Settings, Bytes(reserved));
            store.Save();

            using VaultStore? check = VaultStore.Open(AppPaths.Store, keyEncryptionKey);

            if (check is not { IsDamaged: false } || !check.SameContent(store))
            {
                throw new IOException("La cassaforte appena scritta non si rilegge uguale.");
            }
        }
        catch
        {
            store.Dispose();
            SecureFile.Shred(AppPaths.Store);
            throw;
        }

        _store?.Dispose();
        _store = store;
        RemoveLeftovers();
    }

    /// <summary>
    /// Cambia la password (e la chiave dei dati: vedi <see cref="VaultStore.ChangePassword"/>).
    /// La copia del formato 2 e le copie di recupero, protette dalla vecchia password, si tolgono
    /// o passano alla nuova: dopo, la vecchia password non apre piu' nulla di quello che DuckNote tiene.
    /// </summary>
    public void ChangePassword(byte[] keyEncryptionKey, KdfParameters kdf, byte[] salt)
    {
        if (_store is not { } store)
        {
            throw new InvalidOperationException("La cassaforte non è aperta.");
        }

        store.ChangePassword(keyEncryptionKey, kdf, salt);
        // la copia di sicurezza ha le chiavi dei libri di adesso (sono cambiate con la password)
        store.RefreshBackup();
        SecureFile.Shred(LegacyCopy);
        ForgetRescue();
    }

    public void Lock()
    {
        _store?.Dispose();
        _store = null;
    }

    public byte[]? Note => _store?.GetSection(VaultSectionId.Note);

    /// <summary>
    /// Le chiavi dei libri cifrati (vedi <see cref="LibraryKeys"/>), come sezione: si scrivono con
    /// <see cref="Save"/>. Chi le legge cancella la copia quando ha finito.
    /// </summary>
    public byte[]? Library
    {
        get => _store?.GetSection(VaultSectionId.Library);
        set => _store?.SetSection(VaultSectionId.Library, value);
    }

    /// <summary>
    /// Scrive la nota nel contenitore. Se non si puo' (chiusa, danneggiata, disco) l'errore arriva
    /// a chi salva: una nota non scritta non deve sembrare salvata.
    /// </summary>
    public void WriteNote(byte[] note)
    {
        if (_store is null)
        {
            throw new InvalidOperationException("La cassaforte è chiusa: la nota non si scrive.");
        }

        if (_store.IsDamaged)
        {
            throw new InvalidOperationException("Il contenuto della cassaforte è danneggiato: la nota non si scrive per non coprire quello che c'è.");
        }

        _store.RotatePreviousNote();
        _store.SetSection(VaultSectionId.Note, note);
        _store.Save();
    }

    public string LastScan
    {
        get => Text(VaultSectionId.LastScan);
        set => SetText(VaultSectionId.LastScan, value);
    }

    /// <summary>Gli host messi da parte, separati da virgole (la sezione "privata" del contenitore).</summary>
    public string Hidden
    {
        get => Text(VaultSectionId.Private);
        set => SetText(VaultSectionId.Private, value);
    }

    /// <summary>Le impostazioni riservate (ultimo intervallo, community SNMP, server DNS, in JSON): fuori da settings.json.</summary>
    public string Reserved
    {
        get => Text(VaultSectionId.Settings);
        set => SetText(VaultSectionId.Settings, value);
    }

    public void Save()
    {
        if (_store is { IsDamaged: false } store)
        {
            store.Save();
        }
    }

    /// <summary>
    /// Il contenitore com'e' in memoria, cifrato: la copia di recupero quando il disco non scrive.
    /// </summary>
    public byte[]? SealedImage() => _store is { IsDamaged: false } store ? store.Image() : null;

    /// <summary>
    /// Mette su disco la copia di recupero cifrata nel primo posto che scrive. Torna dove, o null.
    /// </summary>
    public static string? KeepRescue(byte[] image)
    {
        foreach (string path in RescuePaths)
        {
            try
            {
                string? folder = Path.GetDirectoryName(path);

                if (folder is not null)
                {
                    Directory.CreateDirectory(folder);
                }

                SecureFile.WriteAtomically(path, image);
                return path;
            }
            catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
            {
            }
        }

        return null;
    }

    /// <summary>Le copie di recupero non servono piu' (salvato, password cambiata, cassaforte tolta).</summary>
    public static void ForgetRescue()
    {
        foreach (string path in RescuePaths)
        {
            SecureFile.Shred(path);
        }
    }

    /// <summary>
    /// La nota torna in chiaro e il contenitore viene distrutto. Prima si scrive la nota in modo
    /// atomico, si rilegge e si confronta byte per byte: se non torna, il contenitore resta
    /// dov'e'. Con lui spariscono la copia di sicurezza, la copia del formato 2 e quelle di recupero.
    /// </summary>
    public bool Disable(byte[] note)
    {
        if (_store is null || note.Length == 0)
        {
            return false;
        }

        try
        {
            AppPaths.Ensure();
            SecureFile.WriteAtomically(AppPaths.Note, note);

            if (!File.ReadAllBytes(AppPaths.Note).AsSpan().SequenceEqual(note))
            {
                return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }

        _store.Dispose();
        _store = null;

        SecureFile.Shred(AppPaths.Store);
        SecureFile.Shred(AppPaths.Store + ".bak");
        SecureFile.Shred(LegacyCopy);
        ForgetRescue();

        return true;
    }

    /// <summary>
    /// Le copie in chiaro rimaste accanto al contenitore vengono coperte e tolte: la nota, la sua
    /// copia di sicurezza, l'ultima scansione, i .tmp di una scrittura interrotta e le copie di
    /// recupero scritte senza cassaforte.
    /// </summary>
    public static void RemoveLeftovers()
    {
        if (!Exists)
        {
            return;
        }

        foreach (string path in (string[])[AppPaths.Note, AppPaths.NoteBackup, AppPaths.LastScan, AppPaths.Note + ".tmp", AppPaths.LastScan + ".tmp",
                     AppPaths.Note + ".recupero", Path.Combine(Path.GetTempPath(), "DuckNote-recupero.dn")])
        {
            if (File.Exists(path))
            {
                SecureFile.Shred(path);
            }
        }
    }

    public void Dispose() => Lock();

    private static byte[]? Bytes(string value) => value.Length == 0 ? null : Encoding.UTF8.GetBytes(value);

    private string Text(VaultSectionId id)
    {
        if (_store?.GetSection(id) is not { } bytes)
        {
            return string.Empty;
        }

        try
        {
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    private void SetText(VaultSectionId id, string value) =>
        _store?.SetSection(id, value.Length == 0 ? null : Encoding.UTF8.GetBytes(value));
}

/// <summary>Com'e' andato uno sblocco.</summary>
public enum UnlockResult
{
    /// <summary>Aperta.</summary>
    Opened,

    /// <summary>Aperta, e una copia di recupero piu' nuova ha preso il posto del contenuto.</summary>
    Recovered,

    /// <summary>La password non apre il contenitore.</summary>
    WrongPassword,

    /// <summary>La password e' giusta ma il contenuto e' danneggiato: niente si scrive e niente si toglie.</summary>
    Damaged
}
