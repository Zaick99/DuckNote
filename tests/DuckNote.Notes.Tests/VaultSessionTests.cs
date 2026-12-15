using System.Text;
using DuckNote.App.Vault;
using DuckNote.Core.Crypto;
using DuckNote.Core.Vault;
using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

/// <summary>
/// La cassaforte nei momenti in cui ci si fida dell'app, su copie sacrificabili nella cartella
/// temporanea dei test (DUCKNOTE_HOME): attivazione tutta-o-niente, sblocco di un contenuto
/// danneggiato, copia di recupero al blocco, cambio password con backup e copie, disattivazione
/// verificata. Una classe sola: i test usano gli stessi file e vanno uno alla volta.
/// </summary>
[Collection(DataFolder.Name)]
public sealed class VaultSessionTests : IDisposable
{
    private static readonly KdfParameters Cheap = new(MemoryKib: 64, Passes: 1, Lanes: 1, Pbkdf2Iterations: 1000);
    private static readonly byte[] Salt = Encoding.ASCII.GetBytes("sale-per-i-test");

    public VaultSessionTests() => Clean();

    public void Dispose() => Clean();

    private static void Clean()
    {
        if (Directory.Exists(AppPaths.Folder))
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(AppPaths.Folder))
            {
                if (Directory.Exists(entry))
                {
                    Directory.Delete(entry, recursive: true);
                }
                else
                {
                    File.Delete(entry);
                }
            }
        }

        foreach (string path in VaultSession.RescuePaths)
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }

    private static byte[] Key(string password) => KeyDerivation.DeriveKeyEncryptionKey(Encoding.UTF8.GetBytes(password), Salt, Cheap);

    private static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static string Text(byte[]? bytes) => bytes is null ? string.Empty : Encoding.UTF8.GetString(bytes);

    /// <summary>Una nota in chiaro com'e' prima di attivare la cassaforte.</summary>
    private static void PlainNote(string text)
    {
        AppPaths.Ensure();
        File.WriteAllText(AppPaths.Note, text);
    }

    private static VaultSession Created(string password = "anatra", string note = "Sopralluogo: checklist")
    {
        PlainNote(note);
        VaultSession vault = new();
        vault.Create(Key(password), Cheap, Salt, Bytes(note), "[]", "10.0.0.99", "{\"LastRange\":\"10.0.0.0/24\"}");
        return vault;
    }

    /// <summary>Il disco rifiuta: IOException o UnauthorizedAccessException, secondo il sistema e il caso.</summary>
    private static void Refused(Action write)
    {
        Exception thrown = Assert.ThrowsAny<Exception>(write);
        Assert.True(thrown is IOException or UnauthorizedAccessException, thrown.GetType().Name);
    }

    [Fact]
    public void Activation_writes_everything_at_once_and_only_then_removes_the_plain_note()
    {
        using VaultSession vault = Created(note: "MARCATORE-NOTA");

        Assert.True(VaultSession.Exists);
        Assert.False(File.Exists(AppPaths.Note));
        Assert.True(vault.IsOpen);

        using VaultStore reopened = VaultStore.Open(AppPaths.Store, Key("anatra"))!;
        Assert.Equal("MARCATORE-NOTA", Text(reopened.GetSection(VaultSectionId.Note)));
        Assert.Equal("10.0.0.99", Text(reopened.GetSection(VaultSectionId.Private)));
        Assert.Contains("10.0.0.0/24", Text(reopened.GetSection(VaultSectionId.Settings)));
        Assert.DoesNotContain("MARCATORE-NOTA", Encoding.Latin1.GetString(File.ReadAllBytes(AppPaths.Store)));
    }

    [Fact]
    public void An_activation_that_cannot_write_leaves_the_plain_note_and_no_vault()
    {
        PlainNote("la nota da non perdere");
        // il disco rifiuta la scrittura del contenitore
        Directory.CreateDirectory(AppPaths.Store + ".tmp");
        using VaultSession vault = new();

        Refused(() => vault.Create(Key("anatra"), Cheap, Salt, Bytes("la nota da non perdere"), "[]", string.Empty));

        Assert.False(VaultSession.Exists);
        Assert.False(vault.IsOpen);
        Assert.Equal("la nota da non perdere", File.ReadAllText(AppPaths.Note));
    }

    [Fact]
    public void A_vault_is_never_written_empty_before_its_sections()
    {
        // quello che faceva VaultStore.Create: ora resta in memoria finche' non c'e' tutto
        using VaultStore store = VaultStore.Create(AppPaths.Store, Key("anatra"), Cheap, Salt);
        Assert.False(File.Exists(AppPaths.Store));
    }

    [Fact]
    public void Unlocking_damaged_content_removes_nothing_and_writes_nothing()
    {
        using (Created())
        {
        }

        byte[] raw = File.ReadAllBytes(AppPaths.Store);
        raw[^7] ^= 0x40;
        File.WriteAllBytes(AppPaths.Store, raw);
        // una copia in chiaro rimasta accanto (una disattivazione a meta', una versione vecchia)
        PlainNote("ultima copia buona");

        using VaultSession vault = new();
        Assert.Equal(UnlockResult.Damaged, vault.Unlock(Key("anatra")));
        Assert.True(vault.IsDamaged);
        Assert.Equal("ultima copia buona", File.ReadAllText(AppPaths.Note));
        Assert.Throws<InvalidOperationException>(() => vault.WriteNote(Bytes("sopra il danno")));
        Assert.Equal(raw, File.ReadAllBytes(AppPaths.Store));
    }

    [Fact]
    public void A_damaged_vault_comes_back_from_its_backup_and_stays_aside()
    {
        using (VaultSession first = Created(note: "versione uno"))
        {
            // il salvataggio mette la versione di prima in store.bin.bak
            first.WriteNote(Bytes("versione due"));
        }

        byte[] raw = File.ReadAllBytes(AppPaths.Store);
        raw[^7] ^= 0x40;
        File.WriteAllBytes(AppPaths.Store, raw);

        using VaultSession vault = new();
        Assert.Equal(UnlockResult.Damaged, vault.Unlock(Key("anatra")));

        // la copia con un'altra password non va: niente si tocca
        Assert.False(vault.RestoreBackup(Key("sbagliata")));
        Assert.Equal(raw, File.ReadAllBytes(AppPaths.Store));
        Assert.False(File.Exists(VaultSession.DamagedCopy));

        byte[] key = Key("anatra");
        Assert.True(vault.RestoreBackup(key));
        Assert.All(key, b => Assert.Equal(0, b));
        Assert.True(vault.IsOpen);
        Assert.False(vault.IsDamaged);
        Assert.Equal("versione uno", Text(vault.Note));

        // il danneggiato resta accanto, il ripristinato e' sul disco e si scrive di nuovo
        Assert.Equal(raw, File.ReadAllBytes(VaultSession.DamagedCopy));
        vault.WriteNote(Bytes("versione tre"));
        using VaultStore onDisk = VaultStore.Open(AppPaths.Store, Key("anatra"))!;
        Assert.Equal("versione tre", Text(onDisk.GetSection(VaultSectionId.Note)));
    }

    [Fact]
    public void Without_a_backup_a_damaged_vault_restores_nothing()
    {
        using (Created())
        {
        }

        byte[] raw = File.ReadAllBytes(AppPaths.Store);
        raw[^7] ^= 0x40;
        File.WriteAllBytes(AppPaths.Store, raw);
        File.Delete(VaultSession.Backup);

        using VaultSession vault = new();
        Assert.Equal(UnlockResult.Damaged, vault.Unlock(Key("anatra")));
        Assert.Null(VaultSession.BackupHeader());
        Assert.False(vault.RestoreBackup(Key("anatra")));
        Assert.Equal(raw, File.ReadAllBytes(AppPaths.Store));
    }

    [Fact]
    public void The_legacy_copy_can_be_forgotten()
    {
        using VaultSession vault = Created();
        File.Copy(AppPaths.Store, VaultSession.LegacyCopy, overwrite: true);
        VaultSession.ForgetLegacyCopy();
        Assert.False(File.Exists(VaultSession.LegacyCopy));
        Assert.True(VaultSession.Exists);
    }

    [Fact]
    public void A_healthy_unlock_removes_the_plain_leftovers()
    {
        using (Created())
        {
        }

        PlainNote("rimasta in chiaro");
        using VaultSession vault = new();

        Assert.Equal(UnlockResult.Opened, vault.Unlock(Key("anatra")));
        Assert.False(File.Exists(AppPaths.Note));
        Assert.Equal(UnlockResult.WrongPassword, new VaultSession().Unlock(Key("sbagliata")));
    }

    [Fact]
    public void When_the_disk_refuses_the_last_edit_a_sealed_rescue_brings_it_back_at_unlock()
    {
        using VaultSession vault = Created(note: "prima");
        Directory.CreateDirectory(AppPaths.Store + ".tmp");

        // la scrittura fallisce: l'errore arriva a chi salva, la modifica resta in memoria
        Refused(() => vault.WriteNote(Bytes("ultima modifica")));
        byte[] image = vault.SealedImage()!;
        string? kept = VaultSession.KeepRescue(image);
        Assert.NotNull(kept);
        Assert.DoesNotContain("ultima modifica", Encoding.Latin1.GetString(File.ReadAllBytes(kept!)));
        vault.Lock();
        Assert.False(vault.IsOpen);

        // il disco torna a posto; allo sblocco la copia di recupero prende il posto e si scrive
        Directory.Delete(AppPaths.Store + ".tmp");
        Assert.Equal(UnlockResult.Recovered, vault.Unlock(Key("anatra")));
        Assert.Equal("ultima modifica", Text(vault.Note));
        Assert.All(VaultSession.RescuePaths, path => Assert.False(File.Exists(path)));

        using VaultStore onDisk = VaultStore.Open(AppPaths.Store, Key("anatra"))!;
        Assert.Equal("ultima modifica", Text(onDisk.GetSection(VaultSectionId.Note)));
    }

    [Fact]
    public void A_rescue_kept_in_memory_comes_back_even_when_no_file_could_be_written()
    {
        using VaultSession vault = Created(note: "prima");
        Directory.CreateDirectory(AppPaths.Store + ".tmp");
        Refused(() => vault.WriteNote(Bytes("solo in memoria")));
        byte[] image = vault.SealedImage()!;
        vault.Lock();
        Directory.Delete(AppPaths.Store + ".tmp");

        Assert.Equal(UnlockResult.Recovered, vault.Unlock(Key("anatra"), image));
        Assert.Equal("solo in memoria", Text(vault.Note));
    }

    [Fact]
    public void Changing_the_password_leaves_nothing_the_old_one_can_open()
    {
        using VaultSession vault = Created(note: "segreta");
        vault.WriteNote(Bytes("segreta due"));
        File.Copy(AppPaths.Store, AppPaths.Store + ".bak", overwrite: true);
        File.Copy(AppPaths.Store, VaultSession.LegacyCopy, overwrite: true);
        VaultSession.KeepRescue(vault.SealedImage()!);
        byte[] before = File.ReadAllBytes(AppPaths.Store);

        byte[] fresh = KeyDerivation.DeriveKeyEncryptionKey(Bytes("nuova"), Salt, Cheap);
        vault.ChangePassword(fresh, Cheap, Salt);

        Assert.Null(VaultStore.Open(AppPaths.Store, Key("anatra")));
        Assert.NotNull(VaultStore.Open(AppPaths.Store, Key("nuova")));
        Assert.False(File.Exists(VaultSession.LegacyCopy));
        Assert.All(VaultSession.RescuePaths, path => Assert.False(File.Exists(path)));

        // la copia di sicurezza passa alla nuova password, col contenuto che aveva
        Assert.Null(VaultStore.Open(AppPaths.Store + ".bak", Key("anatra")));
        using VaultStore backup = VaultStore.Open(AppPaths.Store + ".bak", Key("nuova"))!;
        Assert.False(backup.IsDamaged);
        Assert.Equal("segreta due", Text(backup.GetSection(VaultSectionId.Note)));

        // e la chiave dei dati e' nuova: la vecchia password con una copia vecchia non apre il contenuto nuovo
        VaultHeader old = VaultHeader.Parse(before)!;
        VaultHeader now = VaultStore.ReadHeader(AppPaths.Store)!;
        using VaultStore? mixed = VaultStore.OpenImage(AppPaths.Store, (old with { Payload = now.Payload }).Serialise(), Key("anatra"));
        Assert.NotNull(mixed);
        Assert.True(mixed!.IsDamaged);
    }

    [Fact]
    public void A_password_change_that_cannot_write_keeps_the_old_password()
    {
        using VaultSession vault = Created();
        Directory.CreateDirectory(AppPaths.Store + ".tmp");

        Refused(() => vault.ChangePassword(Key("nuova"), Cheap, Salt));

        Directory.Delete(AppPaths.Store + ".tmp");
        Assert.NotNull(VaultStore.Open(AppPaths.Store, Key("anatra")));
        vault.WriteNote(Bytes("si scrive ancora con la vecchia"));
        Assert.NotNull(VaultStore.Open(AppPaths.Store, Key("anatra")));
    }

    [Fact]
    public void Disabling_checks_the_plain_note_before_destroying_the_vault()
    {
        using VaultSession vault = Created(note: "torna in chiaro");
        File.Copy(AppPaths.Store, AppPaths.Store + ".bak", overwrite: true);
        File.Copy(AppPaths.Store, VaultSession.LegacyCopy, overwrite: true);

        Assert.True(vault.Disable(Bytes("torna in chiaro")));

        Assert.Equal("torna in chiaro", File.ReadAllText(AppPaths.Note));
        Assert.False(VaultSession.Exists);
        Assert.False(File.Exists(AppPaths.Store + ".bak"));
        Assert.False(File.Exists(VaultSession.LegacyCopy));
    }

    [Fact]
    public void A_disable_that_cannot_write_the_plain_note_keeps_the_vault()
    {
        using VaultSession vault = Created(note: "resta cifrata");
        Directory.CreateDirectory(AppPaths.Note + ".tmp");

        Assert.False(vault.Disable(Bytes("resta cifrata")));
        Assert.True(VaultSession.Exists);
        Assert.True(vault.IsOpen);
    }
}
