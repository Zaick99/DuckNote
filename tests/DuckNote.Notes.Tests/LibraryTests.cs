using System.Text;
using DuckNote.Core.Vault;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Tests;

public sealed class LibraryTests : IDisposable
{
    private readonly string _root = Path.Combine(TestHome.Folder, "libri-" + Guid.NewGuid().ToString("n")[..8]);

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static byte[] Xaml(string text, string? inset = null) => Encoding.UTF8.GetBytes(
        $"<Section xmlns=\"x\"><Paragraph>{text}</Paragraph>"
        + (inset is null ? string.Empty : $"<Paragraph><Hyperlink NavigateUri=\"ducknote://riquadro/{inset}?t=disegno&amp;h=230&amp;w=360\"/></Paragraph>")
        + "</Section>");

    /// <summary>Due libri: Lavoro (Rete con un disegno, Server) e Casa (Wi-Fi), con una mappa.</summary>
    private static NoteArchive Sample()
    {
        NoteArchive archive = new();
        archive.Volumes.Add(new ArchivedVolume("vol001", "Lavoro"));
        archive.Volumes.Add(new ArchivedVolume("vol002", "Casa"));
        archive.Pages.Add(new ArchivedPage("pag001", "Rete", Xaml("rete", "ins001"), "vol001"));
        archive.Pages.Add(new ArchivedPage("pag002", "Server", Xaml("server"), "vol001"));
        archive.Pages.Add(new ArchivedPage("pag003", "Wi-Fi", Xaml("wifi"), "vol002"));
        archive.Insets["riquadri/ins001.disegno"] = [1, 2, 3];
        archive.Map = Encoding.UTF8.GetBytes("{\"maps\":[]}");
        return archive;
    }

    private static LibraryKeys Keys() => LibraryKeys.Fresh();

    private static LibrarySeal Seal(LibraryKeys keys) => new(keys.Seal, keys.Open);

    private string At(params string[] parts) => Path.Combine([_root, .. parts]);

    // ------------------------------------------------------------------ zip della nota

    [Fact]
    public void A_note_that_would_not_open_again_is_not_written()
    {
        NoteArchive archive = Sample();
        archive.Insets["riquadri/ins001.disegno"] = new byte[NoteArchive.MaxEntryBytes];

        NoteTooLargeException tooLarge = Assert.Throws<NoteTooLargeException>(() => archive.Save());
        Assert.Contains("riquadro", tooLarge.Message, StringComparison.Ordinal);
        Assert.IsAssignableFrom<IOException>(tooLarge);
    }

    [Fact]
    public void The_books_folder_keeps_what_it_had_when_the_note_grows_too_large()
    {
        LibraryFolder folder = new(_root);
        folder.Write(Sample());
        string[] before = [.. Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Order().Select(path => path + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))))];

        NoteArchive grown = Sample();
        grown.Pages.Add(new ArchivedPage("pag004", "Foto enorme", new byte[NoteArchive.MaxEntryBytes], "vol002"));
        NoteTooLargeException tooLarge = Assert.Throws<NoteTooLargeException>(() => new LibraryFolder(_root).Write(grown));
        Assert.Contains("«Foto enorme»", tooLarge.Message, StringComparison.Ordinal);

        string[] after = [.. Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Order().Select(path => path + ":" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path))))];
        Assert.Equal(before, after);
        Assert.Equal(3, new LibraryFolder(_root).Read().Archive!.Pages.Count);
    }

    [Fact]
    public void An_archive_keeps_its_books_and_which_pages_they_hold()
    {
        NoteArchive back = NoteArchive.Load(Sample().Save())!;

        Assert.Equal(["Lavoro", "Casa"], back.Volumes.Select(volume => volume.Name));
        Assert.Equal(["vol001", "vol001", "vol002"], back.Pages.Select(page => page.VolumeId));
    }

    [Fact]
    public void A_note_from_before_books_has_all_its_pages_in_one_book()
    {
        NoteArchive old = new();
        old.Pages.Add(new ArchivedPage("pag001", "Uno", Xaml("1")));
        old.Pages.Add(new ArchivedPage("pag002", "Due", Xaml("2")));
        old.Volumes.Clear();
        byte[] zip = old.Save();

        NoteArchive back = NoteArchive.Load(zip)!;

        ArchivedVolume volume = Assert.Single(back.Volumes);
        Assert.Equal(NoteArchive.FirstVolumeName, volume.Name);
        Assert.All(back.Pages, page => Assert.Equal(volume.Id, page.VolumeId));
    }

    [Fact]
    public void The_page_index_keeps_two_columns_for_older_versions()
    {
        using System.IO.Compression.ZipArchive zip = new(new MemoryStream(Sample().Save()));
        string index = new StreamReader(zip.GetEntry(NoteArchive.IndexEntry)!.Open()).ReadToEnd();

        Assert.All(index.Split('\n', StringSplitOptions.RemoveEmptyEntries), line => Assert.Equal(2, line.Split('\t').Length));
        Assert.NotNull(zip.GetEntry(NoteArchive.VolumesEntry));
    }

    // ------------------------------------------------------------------ nomi

    [Theory]
    [InlineData("Rete: 10.0.0.0/24", "Rete- 10.0.0.0-24")]
    [InlineData("  .nascosta", "nascosta")]
    [InlineData("fine. ", "fine")]
    [InlineData("CON", "_CON")]
    [InlineData("nul.txt", "_nul.txt")]
    [InlineData("", "Senza titolo")]
    [InlineData("a?b*c\"d<e>f|g\\h", "a-b-c-d-e-f-g-h")]
    public void Page_names_become_file_names_that_work_everywhere(string name, string file) =>
        Assert.Equal(file, LibraryNames.Page(name));

    [Fact]
    public void Long_names_are_cut()
    {
        Assert.Equal(LibraryNames.MostLength, LibraryNames.Page(new string('a', 200)).Length);
        Assert.Equal("Libro", LibraryNames.Volume("..."));
    }

    [Fact]
    public void The_same_name_twice_gets_a_number_whatever_the_case()
    {
        NameTable table = new();

        Assert.Equal("Rete", table.Take("Rete"));
        Assert.Equal("rete (2)", table.Take("rete"));
        Assert.True(LibraryNames.Fits("Rete (3)", "Rete"));
        Assert.False(LibraryNames.Fits("Rete (1)", "Rete"));
        Assert.False(LibraryNames.Fits("Rete (x)", "Rete"));
    }

    // ------------------------------------------------------------------ in chiaro

    [Fact]
    public void A_plain_library_is_a_folder_per_book_and_a_file_per_page()
    {
        LibraryFolder folder = new(_root);
        folder.Write(Sample());

        Assert.True(File.Exists(At("Lavoro", "Rete.xaml")));
        Assert.True(File.Exists(At("Lavoro", "Server.xaml")));
        Assert.True(File.Exists(At("Casa", "Wi-Fi.xaml")));
        Assert.Equal([1, 2, 3], File.ReadAllBytes(At("Lavoro", "riquadri", "ins001.disegno")));
        Assert.True(File.Exists(At(".ducknote", "libri.json")));
        Assert.True(File.Exists(At(".ducknote", "mappa.json")));
        Assert.Equal(Xaml("rete", "ins001"), File.ReadAllBytes(At("Lavoro", "Rete.xaml")));

        LibraryRead read = new LibraryFolder(_root).Read();

        Assert.True(read.HadManifest);
        Assert.Empty(read.Adopted);
        Assert.True(read.Archive!.SameContent(LibraryFolder.Grouped(Sample())));
        Assert.True(folder.Verify(Sample()));
    }

    [Fact]
    public void Only_changed_pages_are_written_again()
    {
        LibraryFolder folder = new(_root);
        folder.Write(Sample());
        DateTime old = new(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            File.SetLastWriteTimeUtc(file, old);
        }

        NoteArchive changed = Sample();
        changed.Pages[1] = changed.Pages[1] with { Xaml = Xaml("server nuovo") };
        folder.Write(changed);

        Assert.Equal(old, File.GetLastWriteTimeUtc(At("Lavoro", "Rete.xaml")));
        Assert.Equal(old, File.GetLastWriteTimeUtc(At("Casa", "Wi-Fi.xaml")));
        Assert.Equal(old, File.GetLastWriteTimeUtc(At(".ducknote", "libri.json")));
        Assert.NotEqual(old, File.GetLastWriteTimeUtc(At("Lavoro", "Server.xaml")));
    }

    [Fact]
    public void Renaming_a_page_or_a_book_renames_the_file_or_the_folder()
    {
        LibraryFolder folder = new(_root);
        folder.Write(Sample());

        NoteArchive renamed = Sample();
        renamed.Pages[0] = renamed.Pages[0] with { Name = "Rete: ufficio" };
        renamed.Volumes[1] = renamed.Volumes[1] with { Name = "Casa mia" };
        renamed.Pages[2] = renamed.Pages[2] with { Name = "wi-fi" };
        folder.Write(renamed);

        Assert.False(File.Exists(At("Lavoro", "Rete.xaml")));
        Assert.True(File.Exists(At("Lavoro", "Rete- ufficio.xaml")));
        Assert.False(Directory.Exists(At("Casa")));
        Assert.True(File.Exists(At("Casa mia", "wi-fi.xaml")));
        Assert.False(File.Exists(At("Casa mia", "Wi-Fi.xaml")));

        LibraryRead read = new LibraryFolder(_root).Read();
        Assert.Equal("Rete: ufficio", read.Archive!.Pages[0].Name);
        Assert.Empty(read.Adopted);
    }

    [Fact]
    public void Books_put_in_another_order_keep_their_folders_and_the_order()
    {
        foreach (LibraryFolder folder in new[] { new LibraryFolder(_root), new LibraryFolder(_root + "-cifrata", Seal(Keys())) })
        {
            folder.Write(Sample());
            string[] before = [.. Directory.EnumerateFiles(folder.Root, "*", SearchOption.AllDirectories).Where(path => !path.Contains(".ducknote")).Order()];

            NoteArchive swapped = Sample();
            swapped.Volumes.Reverse();
            folder.Write(swapped);

            Assert.Equal(before, Directory.EnumerateFiles(folder.Root, "*", SearchOption.AllDirectories).Where(path => !path.Contains(".ducknote")).Order());
            NoteArchive back = folder.Read().Archive!;
            Assert.Equal(["Casa", "Lavoro"], back.Volumes.Select(volume => volume.Name));
        }

        Directory.Delete(_root + "-cifrata", recursive: true);
    }

    [Fact]
    public void A_page_moved_to_another_book_moves_its_file()
    {
        LibraryFolder folder = new(_root);
        folder.Write(Sample());

        NoteArchive moved = Sample();
        moved.Pages[1] = moved.Pages[1] with { VolumeId = "vol002" };
        folder.Write(moved);

        Assert.False(File.Exists(At("Lavoro", "Server.xaml")));
        Assert.True(File.Exists(At("Casa", "Server.xaml")));
        Assert.Equal(["pag001", "pag002", "pag003"], new LibraryFolder(_root).Read().Archive!.Pages.Select(page => page.Id).Order());
    }

    [Fact]
    public void Two_pages_with_the_same_name_get_two_files_and_keep_them()
    {
        LibraryFolder folder = new(_root);
        NoteArchive archive = Sample();
        archive.Pages.Add(new ArchivedPage("pag004", "rete", Xaml("altra rete"), "vol001"));
        folder.Write(archive);

        Assert.True(File.Exists(At("Lavoro", "rete (2).xaml")));

        // una pagina nuova con lo stesso nome messa prima non sposta i file delle altre
        archive.Pages.Insert(0, new ArchivedPage("pag005", "Rete", Xaml("terza"), "vol001"));
        folder.Write(archive);

        Assert.Equal(Xaml("rete", "ins001"), File.ReadAllBytes(At("Lavoro", "Rete.xaml")));
        Assert.Equal(Xaml("altra rete"), File.ReadAllBytes(At("Lavoro", "rete (2).xaml")));
        Assert.Equal(Xaml("terza"), File.ReadAllBytes(At("Lavoro", "Rete (3).xaml")));
    }

    [Fact]
    public void Removing_pages_and_books_removes_their_files_but_not_what_duck_note_does_not_know()
    {
        LibraryFolder folder = new(_root);
        folder.Write(Sample());
        File.WriteAllText(At("Lavoro", "contratto.pdf"), "pdf");

        NoteArchive smaller = Sample();
        smaller.Pages.RemoveAt(2);
        smaller.Volumes.RemoveAt(1);
        smaller.Pages.RemoveAt(0);
        smaller.Insets.Clear();
        folder.Write(smaller);

        Assert.False(Directory.Exists(At("Casa")));
        Assert.False(File.Exists(At("Lavoro", "Rete.xaml")));
        Assert.False(Directory.Exists(At("Lavoro", "riquadri")));
        Assert.True(File.Exists(At("Lavoro", "contratto.pdf")));
        Assert.True(File.Exists(At("Lavoro", "Server.xaml")));
    }

    [Fact]
    public void The_folder_decides_pages_put_in_by_hand_come_in_and_deleted_ones_go()
    {
        new LibraryFolder(_root).Write(Sample());
        File.WriteAllBytes(At("Lavoro", "Appunti.xaml"), Xaml("appunti"));
        Directory.CreateDirectory(At("Progetti"));
        File.WriteAllBytes(At("Progetti", "Idea.xaml"), Xaml("idea"));
        File.Delete(At("Casa", "Wi-Fi.xaml"));
        File.WriteAllBytes(At("Lavoro", ".nascosto.xaml"), Xaml("no"));
        File.WriteAllBytes(At("Lavoro", "mezzo.xaml.tmp"), Xaml("no"));
        Directory.CreateDirectory(At("Vuota"));
        File.WriteAllText(At("Vuota", "nota.txt"), "no");

        LibraryFolder folder = new(_root);
        LibraryRead read = folder.Read();
        NoteArchive archive = read.Archive!;

        Assert.Equal(2, read.Adopted.Count);
        Assert.Equal(1, read.Lost);
        Assert.Equal(["Rete", "Server", "Appunti", "Idea"], archive.Pages.Select(page => page.Name));
        Assert.Equal(["Lavoro", "Casa", "Progetti"], archive.Volumes.Select(volume => volume.Name));

        // scritte, restano con il loro id
        folder.Write(archive);
        LibraryRead again = new LibraryFolder(_root).Read();
        Assert.Empty(again.Adopted);
        Assert.Equal(archive.Pages.Select(page => page.Id), again.Archive!.Pages.Select(page => page.Id));
        Assert.True(File.Exists(At("Progetti", "Idea.xaml")));
    }

    [Fact]
    public void A_manifest_written_by_hand_cannot_reach_outside_the_library()
    {
        Directory.CreateDirectory(At(".ducknote"));
        string outside = Path.Combine(TestHome.Folder, "fuori-" + Guid.NewGuid().ToString("n")[..6]);
        Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(outside, "segreto.xaml"), Xaml("segreto"));
        string escape = Path.GetRelativePath(_root, outside).Replace('\\', '/');
        File.WriteAllText(At(".ducknote", "libri.json"),
            $$"""{"formato":1,"libri":[{"id":"vol001","nome":"x","cartella":"{{escape}}","pagine":[{"id":"pag001","nome":"s","file":"segreto.xaml"}]},{"id":"vol002","nome":"y","cartella":"Buono","pagine":[{"id":"pag002","nome":"z","file":"../../z.xaml"}]}]}""");

        LibraryFolder folder = new(_root);
        LibraryRead read = folder.Read();

        Assert.Empty(read.Archive!.Pages);
        folder.Write(Sample());
        Assert.True(File.Exists(Path.Combine(outside, "segreto.xaml")));
        Directory.Delete(outside, recursive: true);
    }

    [Fact]
    public void Unknown_entries_and_data_come_back()
    {
        NoteArchive archive = Sample();
        archive.Extras["futuro/voce.json"] = [7, 7];
        archive.Calendar = Encoding.UTF8.GetBytes("{\"items\":[]}");
        new LibraryFolder(_root).Write(archive);

        NoteArchive back = new LibraryFolder(_root).Read().Archive!;

        Assert.Equal([7, 7], back.Extras["futuro/voce.json"]);
        Assert.Equal(archive.Calendar, back.Calendar);
        Assert.Equal(archive.Map, back.Map);
    }

    [Fact]
    public void An_inset_shown_in_two_books_is_in_both_and_one_shown_nowhere_goes_in_the_first()
    {
        NoteArchive archive = Sample();
        archive.Pages[2] = archive.Pages[2] with { Xaml = Xaml("wifi", "ins001") };
        archive.Insets["riquadri/ins002.immagine"] = [5];
        new LibraryFolder(_root).Write(archive);

        Assert.True(File.Exists(At("Lavoro", "riquadri", "ins001.disegno")));
        Assert.True(File.Exists(At("Casa", "riquadri", "ins001.disegno")));
        Assert.True(File.Exists(At("Lavoro", "riquadri", "ins002.immagine")));
        Assert.Equal(2, new LibraryFolder(_root).Read().Archive!.Insets.Count);
    }

    // ------------------------------------------------------------------ cifrata

    [Fact]
    public void A_sealed_library_hides_contents_and_names()
    {
        using LibraryKeys keys = Keys();
        LibraryFolder folder = new(_root, Seal(keys));
        folder.Write(Sample());

        string[] folders = [.. Directory.EnumerateDirectories(_root).Select(Path.GetFileName).Where(name => name != ".ducknote")!];
        Assert.Equal(2, folders.Length);
        Assert.All(folders, name => Assert.True(LibraryFolder.IsCode(name!)));

        foreach (string file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
        {
            string text = Encoding.Latin1.GetString(File.ReadAllBytes(file));
            Assert.DoesNotContain("Lavoro", text);
            Assert.DoesNotContain("rete", text);
            Assert.DoesNotContain("maps", text);
            Assert.EndsWith(".dn", file);
            Assert.DoesNotContain("Rete", Path.GetFileName(file));
        }

        Assert.False(LibraryFolder.HasPlain(_root));
        Assert.True(LibraryFolder.HasSealed(_root));

        LibraryRead read = new LibraryFolder(_root, Seal(keys)).Read();
        Assert.True(read.Archive!.SameContent(LibraryFolder.Grouped(Sample())));
        Assert.True(folder.Verify(Sample()));
    }

    [Fact]
    public void A_sealed_library_does_not_open_with_another_key()
    {
        using LibraryKeys keys = Keys();
        new LibraryFolder(_root, Seal(keys)).Write(Sample());
        using LibraryKeys other = Keys();

        LibraryRead read = new LibraryFolder(_root, Seal(other)).Read();

        Assert.True(read.Unreadable);
        Assert.Null(read.Archive);
    }

    [Fact]
    public void Swapping_two_sealed_pages_does_not_show_one_in_place_of_the_other()
    {
        using LibraryKeys keys = Keys();
        new LibraryFolder(_root, Seal(keys)).Write(Sample());

        string book = Directory.EnumerateDirectories(_root).Where(dir => LibraryFolder.IsCode(Path.GetFileName(dir)))
            .First(dir => Directory.EnumerateFiles(dir).Count() == 3);
        string[] files = [.. Directory.EnumerateFiles(book)];
        byte[] first = File.ReadAllBytes(files[0]);
        File.WriteAllBytes(files[0], File.ReadAllBytes(files[1]));
        File.WriteAllBytes(files[1], first);

        LibraryRead read = new LibraryFolder(_root, Seal(keys)).Read();

        Assert.True(read.Held.Count >= 1);
        Assert.DoesNotContain(read.Archive!.Pages, page => page.Id == "pag001" && page.Xaml.AsSpan().SequenceEqual(Xaml("server")));
    }

    [Fact]
    public void A_sealed_library_moves_to_a_new_key_file_by_file()
    {
        using LibraryKeys keys = Keys();
        LibraryFolder folder = new(_root, Seal(keys));
        folder.Write(Sample());
        string[] before = [.. Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Order()];

        keys.AddFresh();
        folder.Rewrite(Sample());

        Assert.Equal(before, Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Order());
        Assert.All(before, file => Assert.True(keys.IsCurrent(File.ReadAllBytes(file))));

        keys.KeepOnlyCurrent();
        LibraryKeys? copy = LibraryKeys.Read(keys.Serialise());
        Assert.True(new LibraryFolder(_root, Seal(copy!)).Read().Archive!.SameContent(LibraryFolder.Grouped(Sample())));
        copy!.Dispose();
    }

    [Fact]
    public void Library_keys_survive_the_vault_section_and_garbage_is_not_keys()
    {
        using LibraryKeys keys = Keys();
        keys.AddFresh();
        byte[] sealedBytes = keys.Seal([1, 2, 3]);

        using LibraryKeys back = LibraryKeys.Read(keys.Serialise())!;

        Assert.Equal(2, back.Count);
        Assert.Equal([1, 2, 3], back.Open(sealedBytes));
        Assert.Null(LibraryKeys.Read([1, 2, 3]));
        Assert.Null(LibraryKeys.Read(null));

        sealedBytes[^1] ^= 1;
        Assert.Null(back.Open(sealedBytes));
    }

    [Fact]
    public void Sealed_files_nobody_names_any_more_are_swept()
    {
        using LibraryKeys keys = Keys();
        LibraryFolder folder = new(_root, Seal(keys));
        folder.Write(Sample());
        string book = Directory.EnumerateDirectories(_root).First(dir => LibraryFolder.IsCode(Path.GetFileName(dir)));
        string stray = Path.Combine(book, "0123456789abcdef.dn");
        File.WriteAllBytes(stray, [1]);
        File.WriteAllText(Path.Combine(book, "mio.txt"), "resta");

        folder.Sweep();

        Assert.False(File.Exists(stray));
        Assert.True(File.Exists(Path.Combine(book, "mio.txt")));
    }

    // ------------------------------------------------------------------ apertura

    private static readonly Action<string> Delete = File.Delete;

    [Fact]
    public void The_first_time_the_old_note_becomes_the_library()
    {
        NoteArchive old = new();
        old.Pages.Add(new ArchivedPage("pag001", "Rete", Xaml("rete")));
        old.Pages.Add(new ArchivedPage("pag002", string.Empty, Xaml("senza nome")));
        old.Volumes.Clear();
        byte[] snapshot = old.Save();

        LibraryFolder folder = new(_root);
        LibraryOpened opened = LibraryStartup.Open(folder, snapshot, Delete);

        Assert.Equal(LibraryStart.Migrated, opened.Start);
        Assert.Null(opened.WriteError);
        Assert.True(File.Exists(At("Note", "Rete.xaml")));
        Assert.True(File.Exists(At("Note", "Senza titolo.xaml")));
        Assert.Equal(LibraryFolder.StampOf(snapshot), new LibraryFolder(_root).Read().Stamp);

        LibraryOpened again = LibraryStartup.Open(new LibraryFolder(_root), snapshot, Delete);
        Assert.Equal(LibraryStart.Tree, again.Start);
        Assert.Equal(["pag001", "pag002"], again.Archive!.Pages.Select(page => page.Id));
    }

    [Fact]
    public void Pages_put_in_the_folder_before_the_first_time_are_kept()
    {
        Directory.CreateDirectory(At("Progetti"));
        File.WriteAllBytes(At("Progetti", "Idea.xaml"), Xaml("idea"));

        LibraryOpened opened = LibraryStartup.Open(new LibraryFolder(_root), Sample().Save(), Delete);

        Assert.Equal(LibraryStart.Migrated, opened.Start);
        Assert.Contains(opened.Archive!.Pages, page => page.Name == "Idea");
        Assert.Contains(opened.Archive.Volumes, volume => volume.Name == "Progetti");
    }

    [Fact]
    public void The_tree_wins_when_the_copy_is_the_one_it_knows()
    {
        byte[] snapshot = Sample().Save();
        LibraryFolder folder = new(_root);
        LibraryStartup.Open(folder, snapshot, Delete);

        NoteArchive edited = Sample();
        edited.Pages[0] = edited.Pages[0] with { Xaml = Xaml("modificata dopo la copia") };
        folder.Write(edited);

        LibraryOpened opened = LibraryStartup.Open(new LibraryFolder(_root), snapshot, Delete);

        Assert.Equal(LibraryStart.Tree, opened.Start);
        Assert.Equal(Xaml("modificata dopo la copia"), opened.Archive!.Pages[0].Xaml);
    }

    [Fact]
    public void A_copy_written_by_an_older_version_wins_and_the_tree_follows_it()
    {
        LibraryStartup.Open(new LibraryFolder(_root), Sample().Save(), Delete);

        // una versione di prima legge la copia, toglie "Server" e aggiunge una pagina
        NoteArchive older = NoteArchive.Load(Sample().Save())!;
        older.Pages.RemoveAt(1);
        older.Pages.Add(new ArchivedPage("pag009", "Nuova", Xaml("nuova"), string.Empty));
        byte[] written = older.Save();

        LibraryOpened opened = LibraryStartup.Open(new LibraryFolder(_root), written, Delete);

        Assert.Equal(LibraryStart.Newer, opened.Start);
        Assert.DoesNotContain(opened.Archive!.Pages, page => page.Id == "pag002");
        Assert.False(File.Exists(At("Lavoro", "Server.xaml")));
        // ma "Server" non e' perso: e' nel cestino, da riprendere
        TrashedItem kept = Assert.Single(NoteTrash.Read(opened.Archive.Trash).Items);
        Assert.Equal("Server", kept.Name);
        Assert.Equal(Encoding.UTF8.GetString(Xaml("server")), Encoding.UTF8.GetString(Assert.Single(kept.Pages).Xaml));
        Assert.True(File.Exists(At("Lavoro", "Nuova.xaml")));
        Assert.Equal(LibraryFolder.StampOf(written), new LibraryFolder(_root).Read().Stamp);
    }

    [Fact]
    public void A_missing_tree_is_rebuilt_from_the_copy()
    {
        byte[] snapshot = Sample().Save();
        LibraryStartup.Open(new LibraryFolder(_root), snapshot, Delete);
        Directory.Delete(At("Lavoro"), recursive: true);
        Directory.Delete(At("Casa"), recursive: true);

        LibraryOpened opened = LibraryStartup.Open(new LibraryFolder(_root), snapshot, Delete);

        Assert.Equal(LibraryStart.Restored, opened.Start);
        Assert.True(File.Exists(At("Lavoro", "Rete.xaml")));
    }

    [Fact]
    public void Nothing_anywhere_is_an_empty_note()
    {
        LibraryOpened opened = LibraryStartup.Open(new LibraryFolder(_root), null, Delete);

        Assert.Equal(LibraryStart.Empty, opened.Start);
        Assert.Null(opened.Archive);
    }

    [Fact]
    public void A_sealed_library_takes_in_and_removes_the_plain_one_left_by_an_interruption()
    {
        new LibraryFolder(_root).Write(Sample());
        using LibraryKeys keys = Keys();
        LibraryFolder sealedFolder = new(_root, Seal(keys));
        NoteArchive partial = Sample();
        partial.Pages.RemoveAt(2);
        sealedFolder.Write(partial, LibraryFolder.StampOf(Sample().Save()));
        List<string> shredded = [];

        LibraryOpened opened = LibraryStartup.Open(new LibraryFolder(_root, Seal(keys)), Sample().Save(), path => { shredded.Add(path); File.Delete(path); });

        Assert.Null(opened.WriteError);
        Assert.Contains(opened.Archive!.Pages, page => page.Id == "pag003");
        Assert.False(LibraryFolder.HasPlain(_root));
        Assert.False(Directory.Exists(At("Lavoro")));
        Assert.Contains(shredded, path => path.EndsWith("Rete.xaml", StringComparison.Ordinal));
    }

    [Fact]
    public void A_plain_library_drops_sealed_files_that_can_no_longer_open()
    {
        using (LibraryKeys keys = Keys())
        {
            new LibraryFolder(_root, Seal(keys)).Write(Sample());
        }

        // la decifratura si e' fermata dopo aver scritto la cartella in chiaro e la copia
        byte[] copy = Sample().Save();
        new LibraryFolder(_root).Write(Sample(), LibraryFolder.StampOf(copy));
        File.WriteAllText(Path.Combine(_root, "mio.txt"), "resta");

        LibraryOpened opened = LibraryStartup.Open(new LibraryFolder(_root), copy, Delete, dropSealed: true);

        Assert.Equal(LibraryStart.Tree, opened.Start);
        Assert.False(LibraryFolder.HasSealed(_root));
        Assert.DoesNotContain(Directory.EnumerateDirectories(_root), dir => LibraryFolder.IsCode(Path.GetFileName(dir)));
        Assert.True(File.Exists(Path.Combine(_root, "mio.txt")));
    }
}
