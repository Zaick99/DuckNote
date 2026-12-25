using System.Text;
using DuckNote.App.Vault;
using DuckNote.Core.Crypto;
using DuckNote.Core.Vault;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

/// <summary>I test che usano la cartella dei dati vera dei test (DUCKNOTE_HOME): uno alla volta.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class DataFolder
{
    public const string Name = "Cartella dei dati";
}

/// <summary>
/// La nota su disco con la cassaforte: la cartella dei libri accanto alla copia intera, la
/// cifratura che la trasforma (e la toglie), il cambio di password che cambia anche la chiave dei
/// libri, una cartella che non si scrive.
/// </summary>
[Collection(DataFolder.Name)]
public sealed class NoteStoreTests : IDisposable
{
    private static readonly KdfParameters Cheap = new(MemoryKib: 64, Passes: 1, Lanes: 1, Pbkdf2Iterations: 1000);
    private static readonly byte[] Salt = Encoding.ASCII.GetBytes("sale-per-i-test");

    private readonly string _root = Path.Combine(AppPaths.Folder, "Libri");

    public NoteStoreTests() => Clean();

    public void Dispose() => Clean();

    private static void Clean()
    {
        if (!Directory.Exists(AppPaths.Folder))
        {
            return;
        }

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

    private static byte[] Key(string password) => KeyDerivation.DeriveKeyEncryptionKey(Encoding.UTF8.GetBytes(password), Salt, Cheap);

    private static byte[] Xaml(string text) => Encoding.UTF8.GetBytes($"<Section xmlns=\"x\"><Paragraph>{text}</Paragraph></Section>");

    private static NoteArchive Note(params string[] pages)
    {
        NoteArchive archive = new();
        archive.Volumes.Add(new ArchivedVolume("vol001", "Lavoro"));

        for (int i = 0; i < pages.Length; i++)
        {
            archive.Pages.Add(new ArchivedPage($"pag00{i}", pages[i], Xaml(pages[i]), "vol001"));
        }

        return archive;
    }

    /// <summary>Una nota in chiaro come la lascia la versione di prima: note.xaml e basta.</summary>
    private static void OldNote(NoteArchive archive)
    {
        AppPaths.Ensure();
        archive.Volumes.Clear();
        File.WriteAllBytes(AppPaths.Note, archive.Save());
    }

    private (VaultSession Vault, NoteStore Store) Sealed(NoteArchive note)
    {
        VaultSession vault = new();
        NoteStore store = new(vault, _root);
        store.Open();
        store.Seal(note, (bytes, library) => vault.Create(Key("anatra"), Cheap, Salt, bytes, "[]", string.Empty, string.Empty, library));
        return (vault, store);
    }

    private (VaultSession Vault, NoteStore Store, LibraryOpened Opened) Unlocked(string password = "anatra")
    {
        VaultSession vault = new();
        Assert.Equal(UnlockResult.Opened, vault.Unlock(Key(password)));
        NoteStore store = new(vault, _root);
        return (vault, store, store.Open());
    }

    private string[] Tree() =>
        Directory.Exists(_root) ? [.. Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Select(path => Path.GetRelativePath(_root, path)).Order()] : [];

    [Fact]
    public void The_old_note_becomes_books_and_the_full_copy_is_written_only_now_and_then()
    {
        OldNote(Note("Rete", "Server"));
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);

        LibraryOpened opened = store.Open();

        Assert.Equal(LibraryStart.Migrated, opened.Start);
        Assert.Contains(Path.Combine("Note", "Rete.xaml"), Tree());
        byte[] copy = File.ReadAllBytes(AppPaths.Note);

        NoteArchive edited = opened.Archive!;
        edited.Pages[0] = edited.Pages[0] with { Xaml = Xaml("rete nuova") };
        store.Write(edited);

        Assert.Equal(Xaml("rete nuova"), File.ReadAllBytes(Path.Combine(_root, "Note", "Rete.xaml")));
        Assert.Equal(copy, File.ReadAllBytes(AppPaths.Note));

        store.Write(edited, full: true);

        Assert.NotEqual(copy, File.ReadAllBytes(AppPaths.Note));
        Assert.Equal(LibraryFolder.StampOf(File.ReadAllBytes(AppPaths.Note)), new LibraryFolder(_root).Read().Stamp);
    }

    [Fact]
    public void Encryption_turns_the_plain_books_into_sealed_ones_and_leaves_nothing_readable()
    {
        OldNote(Note("Rete segreta", "Server"));
        (VaultSession vault, NoteStore store) = Sealed(Note("Rete segreta", "Server"));
        store.Dispose();
        vault.Dispose();

        Assert.True(VaultSession.Exists);
        Assert.False(File.Exists(AppPaths.Note));
        Assert.False(LibraryFolder.HasPlain(_root));
        Assert.True(LibraryFolder.HasSealed(_root));
        Assert.All(Tree(), file => Assert.EndsWith(".dn", file));
        Assert.All(Tree(), file => Assert.DoesNotContain("segreta", Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(_root, file)))));

        (VaultSession again, NoteStore reopened, LibraryOpened opened) = Unlocked();

        Assert.Equal(LibraryStart.Tree, opened.Start);
        Assert.Equal(["Rete segreta", "Server"], opened.Archive!.Pages.Select(page => page.Name));
        reopened.Dispose();
        again.Dispose();
    }

    [Fact]
    public void Encryption_leaves_no_file_set_aside_in_clear_and_keeps_its_text_among_the_versions()
    {
        AppPaths.Ensure();

        using (VaultSession plain = new())
        using (NoteStore first = new(plain, _root))
        {
            first.Open();
            first.Write(Note("Rete segreta", "Server"), full: true);
        }

        string page = Path.Combine(_root, "Lavoro", "Rete segreta.xaml");
        File.WriteAllBytes(page + ".rovinato", Xaml("segreta, ma tagliata"));
        File.WriteAllBytes(page + ".2.rovinato", [0, 0, 0]);
        (VaultSession vault, NoteStore store) = Sealed(Note("Rete segreta", "Server"));

        Assert.All(Tree(), file => Assert.EndsWith(".dn", file));
        Assert.Contains(store.Versions("pag000"), version => store.Version("pag000", version.Key)!.Xaml.AsSpan().SequenceEqual(Xaml("segreta, ma tagliata")));
        store.Dispose();
        vault.Dispose();
    }

    [Fact]
    public void Encryption_that_fails_leaves_the_plain_books_as_they_were()
    {
        OldNote(Note("Rete"));
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);
        store.Open();
        string[] before = Tree();

        Assert.Throws<IOException>(() => store.Seal(Note("Rete"), (_, _) => throw new IOException("disco pieno")));

        Assert.Equal(before, Tree());
        Assert.True(LibraryFolder.HasPlain(_root));
        Assert.False(LibraryFolder.HasSealed(_root));
        Assert.True(File.Exists(AppPaths.Note));
    }

    [Fact]
    public void A_new_password_moves_every_book_file_to_a_new_key_and_the_backup_follows()
    {
        OldNote(Note("Rete"));
        (VaultSession vault, NoteStore store) = Sealed(Note("Rete"));
        File.Copy(AppPaths.Store, VaultSession.Backup, overwrite: true);
        byte[] oldKeys = vault.Library!;

        store.ChangePassword(Note("Rete"), () => vault.ChangePassword(Key("oca"), Cheap, Salt));
        store.Dispose();
        vault.Dispose();

        using (LibraryKeys old = LibraryKeys.Read(oldKeys)!)
        {
            Assert.True(new LibraryFolder(_root, new LibrarySeal(old.Seal, old.Open)).Read().Unreadable);
        }

        (VaultSession again, NoteStore reopened, LibraryOpened opened) = Unlocked("oca");
        Assert.Equal(LibraryStart.Tree, opened.Start);
        Assert.Equal("Rete", Assert.Single(opened.Archive!.Pages).Name);
        reopened.Dispose();
        again.Dispose();

        using VaultStore backup = VaultStore.Open(VaultSession.Backup, Key("oca"))!;
        using LibraryKeys kept = LibraryKeys.Read(backup.GetSection(VaultSectionId.Library))!;
        Assert.Equal(1, kept.Count);
        Assert.False(new LibraryFolder(_root, new LibrarySeal(kept.Seal, kept.Open)).Read().Unreadable);
    }

    [Fact]
    public void A_key_change_cut_short_is_finished_at_the_next_opening()
    {
        OldNote(Note("Rete", "Server"));
        (VaultSession vault, NoteStore store) = Sealed(Note("Rete", "Server"));
        using (LibraryKeys keys = LibraryKeys.Read(vault.Library)!)
        {
            keys.AddFresh();
            vault.Library = keys.Serialise();
            vault.Save();
        }

        store.Dispose();
        vault.Dispose();

        (VaultSession again, NoteStore reopened, LibraryOpened opened) = Unlocked();

        Assert.Equal(2, opened.Archive!.Pages.Count);
        using (LibraryKeys after = LibraryKeys.Read(again.Library)!)
        {
            Assert.Equal(1, after.Count);
            Assert.All(Tree(), file => Assert.True(after.IsCurrent(File.ReadAllBytes(Path.Combine(_root, file)))));
        }

        reopened.Dispose();
        again.Dispose();
    }

    [Fact]
    public void Removing_encryption_brings_the_books_back_in_plain_and_drops_the_sealed_files()
    {
        OldNote(Note("Rete"));
        (VaultSession vault, NoteStore store) = Sealed(Note("Rete"));

        Assert.True(store.Unseal(Note("Rete")));
        store.Dispose();
        vault.Dispose();

        Assert.False(VaultSession.Exists);
        Assert.True(File.Exists(AppPaths.Note));
        Assert.True(File.Exists(Path.Combine(_root, "Lavoro", "Rete.xaml")));
        Assert.False(LibraryFolder.HasSealed(_root));
        Assert.DoesNotContain(Tree(), file => file.EndsWith(".dn", StringComparison.Ordinal));

        using VaultSession plain = new();
        using NoteStore reopened = new(plain, _root);
        Assert.Equal(LibraryStart.Tree, reopened.Open().Start);
    }

    [Fact]
    public void A_library_folder_that_cannot_be_written_falls_back_to_the_full_copy_at_every_save()
    {
        OldNote(Note("Rete"));
        File.WriteAllText(_root, "un file al posto della cartella");
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);

        LibraryOpened opened = store.Open();

        Assert.NotNull(opened.WriteError);
        Assert.NotNull(store.TreeProblem);
        Assert.Contains(store.Notices(opened), notice => notice.Title.Contains("non si scrive", StringComparison.Ordinal));

        NoteArchive edited = opened.Archive!;
        edited.Pages[0] = edited.Pages[0] with { Xaml = Xaml("salvata lo stesso") };
        store.Write(edited);

        Assert.Equal(Xaml("salvata lo stesso"), NoteArchive.Load(File.ReadAllBytes(AppPaths.Note))!.Pages[0].Xaml);
        File.Delete(_root);
    }
}
