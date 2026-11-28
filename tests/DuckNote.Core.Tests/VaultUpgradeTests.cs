using System.Text;
using System.Text.Json;
using DuckNote.Core.Crypto;
using DuckNote.Core.Vault;

namespace DuckNote.Core.Tests;

/// <summary>
/// La migrazione dal formato 2 (derivazione storica) al 3 (Argon2id RFC 9106), su copie in una
/// cartella temporanea: riuscita, password sbagliata, ritorno indietro, interruzioni, contenuto
/// danneggiato e la copia .v2 che le versioni precedenti sanno aprire.
/// </summary>
public sealed class VaultUpgradeTests : IDisposable
{
    private static readonly KdfParameters Cheap = new(MemoryKib: 64, Passes: 1, Lanes: 1, Pbkdf2Iterations: 1000, KdfAlgorithm.LegacyDuck);
    private readonly string _folder = Directory.CreateTempSubdirectory("ducknote-migrazione-").FullName;
    private readonly string _store;

    public VaultUpgradeTests() => _store = Path.Combine(_folder, "store.bin");

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static byte[] Key(string password, byte[] salt, KdfParameters kdf) =>
        KeyDerivation.DeriveKeyEncryptionKey(Encoding.UTF8.GetBytes(password), salt, kdf);

    /// <summary>Un contenitore del formato 2 con nota, nota precedente, scansione e host da parte.</summary>
    private byte[] LegacyVault(string password)
    {
        byte[] salt = Encoding.ASCII.GetBytes("sale-di-prova-16");
        using VaultStore store = VaultStore.Create(_store, Key(password, salt, Cheap), Cheap, salt);
        store.SetSection(VaultSectionId.Note, Encoding.UTF8.GetBytes("Sopralluogo: controllare 10.0.0.1 e la stampante, perché è spenta"));
        store.SetSection(VaultSectionId.PreviousNote, Encoding.UTF8.GetBytes("versione di prima"));
        store.SetSection(VaultSectionId.LastScan, Encoding.UTF8.GetBytes("[{\"IP\":\"10.0.0.1\"}]"));
        store.SetSection(VaultSectionId.Private, Encoding.UTF8.GetBytes("10.0.0.99"));
        store.Save();
        return File.ReadAllBytes(_store);
    }

    private VaultUpgradeResult Upgrade(VaultStore store, string password, Func<VaultHeader, byte[]>? check = null)
    {
        KdfParameters kdf = store.Kdf.Upgraded();
        byte[] salt = Encoding.ASCII.GetBytes("sale-nuovo-dopo-la-migrazione-32");
        return VaultUpgrade.Run(store, Key(password, salt, kdf), kdf, salt, check ?? (header => Key(password, header.Salt, header.Kdf)));
    }

    [Fact]
    public void A_legacy_vault_moves_to_format_3_and_keeps_an_identical_version_2_copy()
    {
        byte[] original = LegacyVault("anatra-nel-cassetto");
        using VaultStore store = VaultStore.Open(_store, Key("anatra-nel-cassetto", VaultHeader.Parse(original)!.Salt, Cheap))!;

        VaultUpgradeResult result = Upgrade(store, "anatra-nel-cassetto");

        Assert.Equal(VaultUpgradeOutcome.Upgraded, result.Outcome);
        Assert.Equal(3, VaultStore.ReadHeader(_store)!.FormatVersion);
        Assert.Equal(original, File.ReadAllBytes(store.LegacyCopyPath));

        // il formato 3 si riapre con la password, e il contenuto e' quello di prima
        VaultHeader now = VaultStore.ReadHeader(_store)!;
        using VaultStore reopened = VaultStore.Open(_store, Key("anatra-nel-cassetto", now.Salt, now.Kdf))!;
        Assert.True(reopened.SameContent(store));
        Assert.Equal("10.0.0.99", Encoding.UTF8.GetString(reopened.GetSection(VaultSectionId.Private)!));

        // la copia .v2 la apre la derivazione storica, come farebbero le versioni fino alla 0.0.26
        using VaultStore copy = VaultStore.Open(store.LegacyCopyPath, Key("anatra-nel-cassetto", VaultHeader.Parse(original)!.Salt, Cheap))!;
        Assert.True(copy.SameContent(store));

        // e i salvataggi dopo restano nel formato 3
        store.SetSection(VaultSectionId.Note, "nota dopo la migrazione"u8.ToArray());
        store.Save();
        Assert.Equal(3, VaultStore.ReadHeader(_store)!.FormatVersion);
    }

    [Fact]
    public void After_the_upgrade_a_wrong_password_still_opens_nothing()
    {
        byte[] original = LegacyVault("giusta");
        using VaultStore store = VaultStore.Open(_store, Key("giusta", VaultHeader.Parse(original)!.Salt, Cheap))!;
        Assert.Equal(VaultUpgradeOutcome.Upgraded, Upgrade(store, "giusta").Outcome);

        VaultHeader now = VaultStore.ReadHeader(_store)!;
        Assert.Null(VaultStore.Open(_store, Key("sbagliata", now.Salt, now.Kdf)));
        Assert.Null(VaultStore.Open(store.LegacyCopyPath, Key("sbagliata", VaultHeader.Parse(original)!.Salt, Cheap)));
    }

    [Fact]
    public void A_failed_check_puts_the_old_file_back_and_the_session_stays_on_format_2()
    {
        byte[] original = LegacyVault("anatra");
        using VaultStore store = VaultStore.Open(_store, Key("anatra", VaultHeader.Parse(original)!.Salt, Cheap))!;

        // la chiave ricavata dal file riletto non torna: niente deve restare a meta'
        VaultUpgradeResult result = Upgrade(store, "anatra", header => Key("altra", header.Salt, header.Kdf));

        Assert.Equal(VaultUpgradeOutcome.RolledBack, result.Outcome);
        Assert.Equal(original, File.ReadAllBytes(_store));
        Assert.Equal(KdfAlgorithm.LegacyDuck, store.Kdf.Algorithm);
        store.Save();
        Assert.Equal(2, VaultStore.ReadHeader(_store)!.FormatVersion);
        Assert.NotNull(VaultStore.Open(_store, Key("anatra", VaultHeader.Parse(original)!.Salt, Cheap)));
    }

    [Fact]
    public void When_the_safety_copy_cannot_be_written_nothing_is_touched()
    {
        byte[] original = LegacyVault("anatra");
        using VaultStore store = VaultStore.Open(_store, Key("anatra", VaultHeader.Parse(original)!.Salt, Cheap))!;
        Directory.CreateDirectory(store.LegacyCopyPath);

        VaultUpgradeResult result = Upgrade(store, "anatra");

        Assert.Equal(VaultUpgradeOutcome.RolledBack, result.Outcome);
        Assert.Contains("copia di sicurezza", result.Problem);
        Assert.Equal(original, File.ReadAllBytes(_store));
        Assert.Equal(KdfAlgorithm.LegacyDuck, store.Kdf.Algorithm);
    }

    [Fact]
    public void An_interruption_after_writing_format_3_leaves_two_files_that_both_open()
    {
        byte[] original = LegacyVault("anatra");
        byte[] legacyKey = Key("anatra", VaultHeader.Parse(original)!.Salt, Cheap);

        using (VaultStore store = VaultStore.Open(_store, legacyKey)!)
        {
            // i passi 1 e 2 della migrazione, poi l'app si chiude prima della verifica
            File.WriteAllBytes(store.LegacyCopyPath, original);
            KdfParameters kdf = store.Kdf.Upgraded();
            byte[] salt = new byte[32];
            store.Rewrap(Key("anatra", salt, kdf), kdf, salt);
            store.Save();
        }

        VaultHeader now = VaultStore.ReadHeader(_store)!;
        Assert.NotNull(VaultStore.Open(_store, Key("anatra", now.Salt, now.Kdf)));
        Assert.NotNull(VaultStore.Open(_store + ".v2", Key("anatra", VaultHeader.Parse(original)!.Salt, Cheap)));
    }

    [Fact]
    public void An_interruption_while_writing_leaves_the_old_file_whole()
    {
        byte[] original = LegacyVault("anatra");
        // una scrittura rimasta a meta': il .tmp c'e', il file vero no
        File.WriteAllBytes(_store + ".tmp", [1, 2, 3]);

        using VaultStore store = VaultStore.Open(_store, Key("anatra", VaultHeader.Parse(original)!.Salt, Cheap))!;
        Assert.False(store.IsDamaged);
        Assert.Equal(VaultUpgradeOutcome.Upgraded, Upgrade(store, "anatra").Outcome);
        Assert.False(File.Exists(_store + ".tmp"));
    }

    [Fact]
    public void A_vault_with_damaged_content_is_not_migrated()
    {
        byte[] original = LegacyVault("anatra");
        byte[] broken = [.. original];
        broken[^5] ^= 0xFF;
        File.WriteAllBytes(_store, broken);

        using VaultStore store = VaultStore.Open(_store, Key("anatra", VaultHeader.Parse(original)!.Salt, Cheap))!;
        Assert.True(store.IsDamaged);
        Assert.Equal(VaultUpgradeOutcome.Damaged, Upgrade(store, "anatra").Outcome);
        Assert.Equal(broken, File.ReadAllBytes(_store));
        Assert.False(File.Exists(store.LegacyCopyPath));
    }

    [Fact]
    public void The_PowerShell_vault_is_migrated_end_to_end_with_its_real_password()
    {
        string fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures", "PowerShell");
        File.Copy(Path.Combine(fixtures, "store.bin"), _store);
        string password = JsonDocument.Parse(File.ReadAllText(Path.Combine(fixtures, "vault-atteso.json"))).RootElement.GetProperty("Password").GetString()!;
        VaultHeader legacy = VaultStore.ReadHeader(_store)!;
        byte[] original = File.ReadAllBytes(_store);

        using VaultStore store = VaultStore.Open(_store, Key(password, legacy.Salt, legacy.Kdf))!;
        string note = Encoding.UTF8.GetString(store.GetSection(VaultSectionId.Note)!);
        Assert.Equal(VaultUpgradeOutcome.Upgraded, Upgrade(store, password).Outcome);

        VaultHeader now = VaultStore.ReadHeader(_store)!;
        Assert.Equal(legacy.Kdf.Upgraded(), now.Kdf);
        using VaultStore reopened = VaultStore.Open(_store, Key(password, now.Salt, now.Kdf))!;
        Assert.Equal(note, Encoding.UTF8.GetString(reopened.GetSection(VaultSectionId.Note)!));
        Assert.Contains("però", note);
        Assert.Equal(original, File.ReadAllBytes(store.LegacyCopyPath));
    }

    [Fact]
    public void A_format_3_vault_is_already_current()
    {
        byte[] salt = new byte[16];
        KdfParameters kdf = Cheap.Upgraded();
        using VaultStore store = VaultStore.Create(_store, Key("anatra", salt, kdf), kdf, salt);
        Assert.Equal(VaultUpgradeOutcome.AlreadyCurrent, Upgrade(store, "anatra").Outcome);
    }
}
