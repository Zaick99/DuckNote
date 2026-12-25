using System.Text;
using System.Text.Json.Nodes;
using DuckNote.App.Vault;
using DuckNote.Core.Vault;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Tests;

/// <summary>
/// Niente sparisce in silenzio: la cartella dei libri sincronizzata fra due computer, rimessa da
/// un backup, arrivata a meta', con un file che non si legge; e le versioni precedenti.
/// </summary>
public sealed class LibraryKeepingTests : IDisposable
{
    private static readonly DateTime Noon = new(2026, 5, 4, 12, 0, 0, DateTimeKind.Utc);

    private readonly string _base = Path.Combine(TestHome.Folder, "tenere-" + Guid.NewGuid().ToString("n")[..8]);

    public LibraryKeepingTests() => Directory.CreateDirectory(_base);

    public void Dispose() => Directory.Delete(_base, recursive: true);

    private static byte[] Xaml(params string[] lines) => Encoding.UTF8.GetBytes(
        "<Section xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">" + string.Concat(lines.Select(line => $"<Paragraph>{line}</Paragraph>")) + "</Section>");

    private static NoteArchive Note(params (string Id, string Text)[] pages)
    {
        NoteArchive note = new();
        note.Volumes.Add(new ArchivedVolume("vol001", "Lavoro"));
        note.Pages.AddRange(pages.Select(page => new ArchivedPage(page.Id, "Pagina " + page.Id, Xaml(page.Text), "vol001")));
        return note;
    }

    private static NoteArchive With(NoteArchive note, string id, string text)
    {
        NoteArchive changed = NoteArchive.Load(note.Save())!;
        int at = changed.Pages.FindIndex(page => page.Id == id);
        changed.Pages[at] = changed.Pages[at] with { Xaml = Xaml(text) };
        return changed;
    }

    private static string Text(NoteArchive note, string id) => Encoding.UTF8.GetString(note.Pages.Single(page => page.Id == id).Xaml);

    private static void Copy(string from, string to)
    {
        if (Directory.Exists(to))
        {
            Directory.Delete(to, recursive: true);
        }

        foreach (string file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            string there = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(there)!);
            File.Copy(file, there);
            File.SetLastWriteTimeUtc(there, File.GetLastWriteTimeUtc(file));
        }
    }

    /// <summary>Un computer: la sua cartella dei libri e la sua copia intera, scritte come fa l'app.</summary>
    private sealed class Station(string root, string name)
    {
        public string Root { get; } = Path.Combine(root, name);

        public byte[]? Snapshot { get; private set; }

        public LibraryFolder Folder() => new(Root) { Computer = name, Clock = () => Noon };

        public LibraryOpened Open()
        {
            LibraryOpened opened = LibraryStartup.Open(_folder = Folder(), Snapshot, File.Delete, copied: Noon.AddDays(-1));
            _bases = opened.Bases;
            return opened;
        }

        private LibraryFolder? _folder;

        private LibraryBases _bases = new();

        /// <summary>Salva; con <paramref name="full"/> anche la copia intera, come alla chiusura.</summary>
        public void Save(NoteArchive note, bool full = true)
        {
            _folder ??= Folder();
            _folder.Write(note);

            foreach (string entry in NoteArchive.DataEntryNames)
            {
                _bases.Add(entry, _folder.FileHistory(entry), note.DataOf(entry));
            }

            if (full)
            {
                note.Mark = new CopyMark(_folder.History.Copy(), note.Digest()) { Data = _folder.DataHistories(), Bases = _bases }.Write();
                Snapshot = note.Save();
                _folder.Write(note, LibraryFolder.StampOf(Snapshot));
            }
        }
    }

    private static byte[] Json(string text) => Encoding.UTF8.GetBytes(text);

    private static string Manifest(string root) => Path.Combine(root, LibraryFolder.MetaFolder, LibraryFolder.PlainManifest);

    // ------------------------------------------------------------------ l'elenco arriva prima dei file

    [Fact]
    public void A_page_listed_by_another_computer_waits_for_its_file_and_is_never_dropped()
    {
        Station office = new(_base, "ufficio");
        Station home = new(_base, "casa");
        NoteArchive note = Note(("pag001", "uno"), ("pag002", "due"));
        office.Save(note);
        Copy(office.Root, home.Root);
        home.Save(home.Open().Archive!);
        note.Pages.Insert(1, new ArchivedPage("pag009", "Nuova", Xaml("nata in ufficio"), "vol001"));
        note.Volumes.Add(new ArchivedVolume("vol002", "Libro nuovo"));
        note.Pages.Add(new ArchivedPage("pag010", "Altrove", Xaml("in un libro nuovo"), "vol002"));
        office.Save(note);

        // a casa arriva solo l'elenco
        File.Copy(Manifest(office.Root), Manifest(home.Root), overwrite: true);
        LibraryOpened opened = home.Open();

        Assert.Equal(2, opened.Archive!.Pages.Count);
        Assert.Equal(["Nuova", "Altrove"], opened.Missing);
        Assert.Empty(opened.Binned);
        opened.Archive.Pages.Add(new ArchivedPage("pag011", "Nuova", Xaml("nata a casa, con lo stesso nome"), "vol001"));
        home.Save(opened.Archive);

        // e poi i file
        File.Copy(Path.Combine(office.Root, "Lavoro", "Nuova.xaml"), Path.Combine(home.Root, "Lavoro", "Nuova.xaml"));
        Directory.CreateDirectory(Path.Combine(home.Root, "Libro nuovo"));
        File.Copy(Path.Combine(office.Root, "Libro nuovo", "Altrove.xaml"), Path.Combine(home.Root, "Libro nuovo", "Altrove.xaml"));
        LibraryOpened later = home.Open();

        Assert.Equal(["pag001", "pag009", "pag002", "pag011", "pag010"], later.Archive!.Pages.Select(page => page.Id));
        Assert.Contains("nata in ufficio", Text(later.Archive, "pag009"), StringComparison.Ordinal);
        Assert.Contains("nata a casa", Text(later.Archive, "pag011"), StringComparison.Ordinal);
        Assert.Equal(0, later.Adopted);
        Assert.Empty(later.Missing);
    }

    [Fact]
    public void A_page_that_another_computer_had_not_seen_keeps_its_identity_when_the_app_starts_again()
    {
        Station office = new(_base, "ufficio");
        Station home = new(_base, "casa");
        NoteArchive note = Note(("pag001", "uno"), ("pag002", "due"));
        office.Save(note);
        Copy(office.Root, home.Root);
        note.Pages.Add(new ArchivedPage("pag009", "Nuova", Xaml("nata in ufficio"), "vol001"));
        office.Save(note);

        // casa riscrive l'elenco senza averla vista
        home.Save(With(home.Open().Archive!, "pag001", "uno, da casa"));
        File.Copy(Manifest(home.Root), Manifest(office.Root), overwrite: true);
        LibraryOpened opened = office.Open();

        Assert.Contains("nata in ufficio", Text(opened.Archive!, "pag009"), StringComparison.Ordinal);
        Assert.Equal("Nuova", opened.Archive!.Pages.Single(page => page.Id == "pag009").Name);
        Assert.Equal(3, Directory.GetFiles(Path.Combine(office.Root, "Lavoro"), "*.xaml").Length);
    }

    [Fact]
    public void Two_computers_that_moved_different_things_on_the_map_keep_both_moves()
    {
        const string Start = """{"v":1,"nodes":[{"id":"a","x":1},{"id":"b","x":1},{"id":"c","x":1}]}""";
        Station office = new(_base, "ufficio");
        Station home = new(_base, "casa");
        NoteArchive note = Note(("pag001", "uno"));
        note.Map = Json(Start);
        office.Save(note);
        Copy(office.Root, home.Root);
        home.Save(home.Open().Archive!);

        NoteArchive atHome = NoteArchive.Load(home.Snapshot)!;
        atHome.Map = Json(Start.Replace("\"a\",\"x\":1", "\"a\",\"x\":5", StringComparison.Ordinal));
        home.Save(atHome);
        note.Map = Json(Start.Replace("\"b\",\"x\":1", "\"b\",\"x\":7", StringComparison.Ordinal));
        office.Save(note);
        Copy(office.Root, home.Root);

        LibraryOpened opened = home.Open();
        JsonArray nodes = JsonNode.Parse(opened.Archive!.Map!)!["nodes"]!.AsArray();

        Assert.Equal(LibraryStart.Merged, opened.Start);
        Assert.False(opened.DataGuessed);
        Assert.Equal([5, 7, 1], nodes.Select(node => (int)node!["x"]!));
    }

    [Fact]
    public void The_starting_points_of_the_map_stay_few_and_reach_back_in_time()
    {
        LibraryBases bases = new();
        LibraryHistory history = new();

        for (int i = 1; i <= 200; i++)
        {
            history.Bump("ufficio");
            bases.Add(NoteArchive.MapEntry, history, Json($$"""{"n":{{i}}}"""));
            bases.Add(NoteArchive.MapEntry, history, Json($$"""{"n":{{i}}}"""));
        }

        static int At(LibraryBases bases, long seen)
        {
            LibraryHistory other = LibraryHistory.Read(new JsonObject { ["ufficio"] = seen });
            return bases.For(NoteArchive.MapEntry, other) is { } map ? (int)JsonNode.Parse(map)!["n"]! : 0;
        }

        Assert.Equal(24, bases.Count(NoteArchive.MapEntry));
        Assert.Equal(200, At(bases, 200));
        Assert.Equal(199, At(bases, 199));
        Assert.InRange(At(bases, 150), 100, 150);
        Assert.Equal(1, At(bases, 2));
        LibraryBases back = LibraryBases.Read(JsonNode.Parse(bases.Write().ToJsonString()));
        Assert.Equal(6, back.Count(NoteArchive.MapEntry));
        Assert.Equal(200, At(back, 200));
        Assert.Equal(1, At(back, 1));
        Assert.True(LibraryBases.Read(JsonNode.Parse("""{"mappa.json":[{"storia":7},4,{"storia":{"a":1},"dato":"???"}],"altro":[{"storia":{"a":1},"dato":"QQ=="}]}""")).IsEmpty);
    }

    [Fact]
    public void Days_already_done_on_two_computers_add_up_and_a_broken_calendar_does_not_stop_the_merge()
    {
        byte[] common = Json("""{"items":[{"id":"a","done":["2026-05-01"]}]}""");
        byte[] mine = Json("""{"items":[{"id":"a","done":["2026-05-01","2026-05-02"]}]}""");
        byte[] theirs = Json("""{"items":[{"id":"a","done":["2026-05-01","2026-05-03"]}]}""");

        Assert.Equal(["2026-05-01", "2026-05-02", "2026-05-03"],
            JsonNode.Parse(JsonMerge.Merge(common, mine, theirs))!["items"]![0]!["done"]!.AsArray().Select(day => (string)day!));
        Assert.Equal(mine, JsonMerge.Merge(common, mine, Json("""{"items":[],"items":[{"id":"a"}]}""")));
    }

    // ------------------------------------------------------------------ due computer, una cartella

    [Fact]
    public void What_the_other_computer_wrote_wins_over_the_older_copy_here()
    {
        Station office = new(_base, "ufficio");
        Station home = new(_base, "casa");
        NoteArchive note = Note(("pag001", "uno"), ("pag002", "due"));
        office.Save(note);
        Copy(office.Root, home.Root);
        home.Save(home.Open().Archive!);

        // in ufficio si continua, e la sincronizzazione porta la cartella a casa
        office.Save(With(note, "pag002", "due, cambiata in ufficio"));
        Copy(office.Root, home.Root);

        LibraryOpened opened = home.Open();

        Assert.Equal(LibraryStart.Tree, opened.Start);
        Assert.Contains("cambiata in ufficio", Text(opened.Archive!, "pag002"), StringComparison.Ordinal);
        Assert.Empty(opened.Clashes);
    }

    [Fact]
    public void Two_computers_that_went_on_separately_are_merged_and_the_page_both_changed_keeps_the_other_version()
    {
        Station office = new(_base, "ufficio");
        Station home = new(_base, "casa");
        NoteArchive note = Note(("pag001", "uno"), ("pag002", "due"), ("pag003", "tre"));
        office.Save(note);
        Copy(office.Root, home.Root);
        home.Save(home.Open().Archive!);

        NoteArchive atHome = With(With(note, "pag001", "uno, da casa"), "pag003", "tre, da casa");
        home.Save(atHome);
        NoteArchive atOffice = With(note, "pag001", "uno, dall'ufficio");
        atOffice.Pages.Add(new ArchivedPage("pag009", "Nuova", Xaml("nata in ufficio"), "vol001"));
        office.Save(atOffice);
        Copy(office.Root, home.Root);

        LibraryOpened opened = home.Open();

        Assert.Equal(LibraryStart.Merged, opened.Start);
        Assert.Contains(opened.Archive!.Pages, page => page.Id == "pag009");
        Assert.Contains(opened.Clashes, page => page.Id == "pag001");
        LibraryFolder folder = home.Folder();
        folder.Read();
        string[] everything = [.. folder.Versions("pag001").Select(version => Encoding.UTF8.GetString(folder.Version("pag001", version.Key, opened.Archive)!.Xaml)), Text(opened.Archive, "pag001")];
        Assert.Contains(everything, text => text.Contains("da casa", StringComparison.Ordinal));
        Assert.Contains(everything, text => text.Contains("dall'ufficio", StringComparison.Ordinal));
        string[] third = [.. folder.Versions("pag003").Select(version => Encoding.UTF8.GetString(folder.Version("pag003", version.Key, opened.Archive)!.Xaml)), Text(opened.Archive, "pag003")];
        Assert.Contains(third, text => text.Contains("tre, da casa", StringComparison.Ordinal));

        // riaprire non unisce di nuovo
        home.Save(opened.Archive);
        Assert.Equal(LibraryStart.Tree, home.Open().Start);
    }

    [Fact]
    public void A_folder_put_back_from_an_old_backup_does_not_undo_the_note_and_its_pages_go_to_the_trash()
    {
        Station station = new(_base, "ufficio");
        NoteArchive old = Note(("pag001", "uno"), ("pag002", "due"));
        station.Save(old);
        string backup = Path.Combine(_base, "backup");
        Copy(station.Root, backup);

        NoteArchive now = With(old, "pag001", "uno, dopo il backup");
        now.Pages.RemoveAll(page => page.Id == "pag002");
        station.Save(now);
        Copy(backup, station.Root);

        LibraryOpened opened = station.Open();

        Assert.Equal(LibraryStart.Newer, opened.Start);
        Assert.Contains("dopo il backup", Text(opened.Archive!, "pag001"), StringComparison.Ordinal);
        Assert.Contains(NoteTrash.Of(opened.Archive!).Items, item => item.Pages.Any(page => page.Id == "pag002"));
    }

    // ------------------------------------------------------------------ file che mancano o non si leggono

    [Fact]
    public void A_file_replaced_while_the_app_is_closed_counts_and_the_text_of_before_stays_among_the_versions()
    {
        Station one = new(_base, "solo");
        NoteArchive old = Note(("pag001", "com'era a maggio"), ("pag002", "due"));
        one.Save(old);
        string file = Directory.GetFiles(one.Root, "*.xaml", SearchOption.AllDirectories).Single(path => File.ReadAllText(path).Contains("maggio", StringComparison.Ordinal));
        byte[] backup = File.ReadAllBytes(file);
        one.Save(With(old, "pag001", "com'e' adesso"));

        // il file di maggio rimesso a mano sopra a quello di adesso
        File.WriteAllBytes(file, backup);
        LibraryOpened opened = one.Open();

        Assert.Equal(LibraryStart.Tree, opened.Start);
        Assert.Contains("maggio", Text(opened.Archive!, "pag001"), StringComparison.Ordinal);
        LibraryFolder folder = one.Folder();
        folder.Read();
        PageVersion kept = folder.Versions("pag001")[0];
        Assert.Equal(VersionReason.Outside, kept.Reason);
        Assert.True(folder.KnowsVersion("pag001", Xaml("com'e' adesso")));
        Assert.Empty(folder.Versions("pag002"));

        // riaprire non ne aggiunge un'altra
        int before = folder.Versions("pag001").Count;
        one.Open();
        Assert.Equal(before, one.Folder().Versions("pag001").Count);
    }

    [Fact]
    public void One_file_taken_away_goes_to_the_trash_many_at_once_come_back()
    {
        Station station = new(_base, "ufficio");
        station.Save(Note(("pag001", "uno"), ("pag002", "due"), ("pag003", "tre"), ("pag004", "quattro"), ("pag005", "cinque")));
        string[] files = [.. Directory.GetFiles(Path.Combine(station.Root, "Lavoro"), "*.xaml").Order(StringComparer.Ordinal)];
        File.Delete(files[0]);

        LibraryOpened one = station.Open();

        Assert.Equal(4, one.Archive!.Pages.Count);
        Assert.Single(one.Binned);
        Assert.Contains(NoteTrash.Of(one.Archive).Items, item => item.Pages.Any(page => page.Id == "pag001"));

        station.Save(one.Archive);

        foreach (string file in files.Skip(1).Take(3))
        {
            File.Delete(file);
        }

        LibraryOpened half = station.Open();

        Assert.Equal(4, half.Archive!.Pages.Count);
        Assert.Equal(3, half.PutBack.Count);
        Assert.All(files.Skip(1), file => Assert.True(File.Exists(file)));
    }

    [Fact]
    public void A_file_that_cannot_be_read_now_is_shown_from_the_copy_and_left_alone()
    {
        using LibraryKeys keys = LibraryKeys.Fresh();
        LibrarySeal seal = new(keys.Seal, keys.Open);
        string root = Path.Combine(_base, "cifrata");
        NoteArchive note = Note(("pag001", "uno"), ("pag002", "due"));
        byte[] copy = note.Save();
        new LibraryFolder(root, seal).Write(note, LibraryFolder.StampOf(copy));
        string file = Directory.GetFiles(root, "*.dn", SearchOption.AllDirectories).First(path => !path.Contains(LibraryFolder.MetaFolder, StringComparison.Ordinal));
        byte[] half = File.ReadAllBytes(file)[..40];
        File.WriteAllBytes(file, half);

        LibraryFolder folder = new(root, seal);
        LibraryOpened opened = LibraryStartup.Open(folder, copy, File.Delete);

        Assert.Equal(2, opened.Archive!.Pages.Count);
        Assert.Single(opened.Borrowed);

        // si salva altro: il file che non si leggeva resta com'era
        NoteArchive more = opened.Archive;
        more.Pages.Add(new ArchivedPage("pag003", "Altra", Xaml("tre"), "vol001"));
        folder.Write(more);
        Assert.Equal(half, File.ReadAllBytes(file));

        // la si riscrive: il vecchio file non si butta
        string held = more.Pages.First(page => page.Name == opened.Borrowed[0]).Id;
        folder.Write(With(more, held, "scritta di nuovo"));
        Assert.Contains(Directory.GetFiles(root, "*.rovinato", SearchOption.AllDirectories), path => File.ReadAllBytes(path).AsSpan().SequenceEqual(half));
        Assert.Contains("scritta di nuovo", Text(new LibraryFolder(root, seal).Read().Archive!, held), StringComparison.Ordinal);
    }

    [Fact]
    public void Two_pages_and_two_books_can_swap_names()
    {
        string root = Path.Combine(_base, "scambio");
        NoteArchive note = Note(("pag001", "uno"), ("pag002", "due"));
        note.Volumes.Add(new ArchivedVolume("vol002", "Casa"));
        note.Pages.Add(new ArchivedPage("pag003", "Wi-Fi", Xaml("tre"), "vol002"));
        LibraryFolder folder = new(root);
        folder.Write(note);

        NoteArchive swapped = NoteArchive.Load(note.Save())!;
        swapped.Pages[0] = swapped.Pages[0] with { Name = note.Pages[1].Name };
        swapped.Pages[1] = swapped.Pages[1] with { Name = note.Pages[0].Name };
        swapped.Volumes[0] = swapped.Volumes[0] with { Name = "Casa" };
        swapped.Volumes[1] = swapped.Volumes[1] with { Name = "Lavoro" };
        folder.Write(swapped);

        NoteArchive read = new LibraryFolder(root).Read().Archive!;
        Assert.Contains("uno", Text(read, "pag001"), StringComparison.Ordinal);
        Assert.Contains("due", Text(read, "pag002"), StringComparison.Ordinal);
        Assert.Equal("Casa", read.Volumes.Single(volume => volume.Id == "vol001").Name);
        Assert.True(File.Exists(Path.Combine(root, "Lavoro", "Wi-Fi.xaml")));
        Assert.Equal(["Pagina pag001.xaml", "Pagina pag002.xaml"], Directory.GetFiles(Path.Combine(root, "Casa")).Select(path => Path.GetFileName(path)).Order(StringComparer.Ordinal));
        Assert.Contains("due", File.ReadAllText(Path.Combine(root, "Casa", "Pagina pag001.xaml")), StringComparison.Ordinal);
    }

    // ------------------------------------------------------------------ versioni precedenti

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_page_keeps_how_it_was_every_ten_minutes_for_thirty_days(bool closed)
    {
        using LibraryKeys keys = LibraryKeys.Fresh();
        LibrarySeal? seal = closed ? new LibrarySeal(keys.Seal, keys.Open) : null;
        string root = Path.Combine(_base, "versioni");
        DateTime now = Noon;
        LibraryFolder folder = new(root, seal) { Clock = () => now };
        NoteArchive note = Note(("pag001", "prima stesura"));
        folder.Write(note);

        now = now.AddMinutes(20);
        folder.Write(note = With(note, "pag001", "prima stesura, seconda riga"));
        now = now.AddMinutes(1);
        folder.Write(note = With(note, "pag001", "prima stesura, seconda riga, terza"));
        Assert.Single(folder.Versions("pag001"));

        now = now.AddMinutes(20);
        folder.Write(note = With(note, "pag001", "prima stesura, seconda riga, terza, quarta"));
        IReadOnlyList<PageVersion> kept = new LibraryFolder(root, seal).Versions("pag001");
        Assert.Equal(2, kept.Count);
        Assert.True(kept[0].When > kept[1].When);
        Assert.Equal(Xaml("prima stesura"), folder.Version("pag001", kept[1].Key, note)!.Xaml);

        string[] files = Directory.GetFiles(Path.Combine(root, LibraryFolder.MetaFolder, "versioni"));
        Assert.Single(files);
        Assert.Equal(closed, !Encoding.Latin1.GetString(File.ReadAllBytes(files[0])).StartsWith("PK", StringComparison.Ordinal));

        now = now.AddDays(40);
        folder.Write(note = With(note, "pag001", "quaranta giorni dopo"));
        Assert.Single(folder.Versions("pag001"));
    }

    [Fact]
    public void Two_computers_keep_their_versions_side_by_side_and_a_drawing_both_had()
    {
        const string drawing = "riquadri/ins001.disegno";
        string root = Path.Combine(_base, "due");
        DateTime now = Noon;
        LibraryFolder one = new(root) { Computer = "uno", Clock = () => now };
        NoteArchive note = Note(("pag001", "uno"));
        note.Pages[0] = note.Pages[0] with { Xaml = Drawn("uno") };
        note.Insets[drawing] = [1, 2, 3];
        one.Write(note);
        now = now.AddMinutes(20);
        one.Write(note = Next(note, "due", [1, 2, 3]));

        // l'altro computer non ha la versione, ma cambia il disegno che mostrava
        LibraryFolder two = new(root) { Computer = "altro", Clock = () => now };
        two.Read();
        now = now.AddMinutes(1);
        two.Write(note = Next(note, "due", [7, 7]));
        now = now.AddMinutes(20);
        two.Write(note = Next(note, "tre", [7, 7]));

        Assert.Equal(2, Directory.GetFiles(Path.Combine(root, LibraryFolder.MetaFolder, "versioni")).Length);
        LibraryFolder again = new(root) { Computer = "uno", Clock = () => now };
        PageVersion first = again.Versions("pag001").Single(version => again.Version("pag001", version.Key, note)!.Xaml.AsSpan().SequenceEqual(Drawn("uno")));
        Assert.Equal([1, 2, 3], again.Version("pag001", first.Key, note)!.Insets[drawing]);
        Assert.Contains(again.Versions("pag001"), version => again.Version("pag001", version.Key, note)!.Xaml.AsSpan().SequenceEqual(Drawn("due")));

        static byte[] Drawn(string text) => Encoding.UTF8.GetBytes($"<Section xmlns=\"x\"><Paragraph>{text}</Paragraph><Paragraph><Hyperlink NavigateUri=\"ducknote://riquadro/ins001?t=disegno&amp;h=230&amp;w=360\"/></Paragraph></Section>");

        static NoteArchive Next(NoteArchive before, string text, byte[] shown)
        {
            NoteArchive next = NoteArchive.Load(before.Save())!;
            next.Pages[0] = next.Pages[0] with { Xaml = Drawn(text) };
            next.Insets[drawing] = shown;
            return next;
        }
    }

    [Fact]
    public void A_versions_file_that_arrived_broken_is_set_aside_not_overwritten()
    {
        string root = Path.Combine(_base, "rotto");
        string versions = Path.Combine(root, LibraryFolder.MetaFolder, "versioni");
        DateTime now = Noon;
        LibraryFolder folder = new(root) { Computer = "uno", Clock = () => now };
        NoteArchive note = Note(("pag001", "uno"));
        folder.Write(note);

        foreach (string text in (string[])["due", "tre", "quattro"])
        {
            now = now.AddMinutes(20);
            folder.Write(note = With(note, "pag001", text));
            string file = Directory.GetFiles(versions, "*.zip").Single();

            if (text != "quattro")
            {
                File.WriteAllBytes(file, File.ReadAllBytes(file)[..60]);
            }
        }

        Assert.Single(folder.Versions("pag001"));
        string[] aside = Directory.GetFiles(versions, "*.rovinato");
        Assert.Equal(2, aside.Length);
        Assert.All(aside, file => Assert.Equal(60, new FileInfo(file).Length));

        // dopo trenta giorni non servono piu' a nessuno
        now = DateTime.UtcNow.AddDays(31);
        new LibraryFolder(root) { Computer = "uno", Clock = () => now }.Write(With(note, "pag001", "cinque"));
        Assert.Empty(Directory.GetFiles(versions, "*.rovinato"));
    }

    [Fact]
    public void A_big_deletion_keeps_the_page_even_a_minute_after_the_last_version()
    {
        DateTime now = Noon;
        LibraryFolder folder = new(Path.Combine(_base, "taglio")) { Clock = () => now };
        string text = string.Join(" ", Enumerable.Repeat("configurazione del firewall", 200));
        NoteArchive note = Note(("pag001", "x"));
        folder.Write(note);
        now = now.AddMinutes(20);
        folder.Write(note = With(note, "pag001", text));
        now = now.AddMinutes(1);
        folder.Write(note = With(note, "pag001", "vuota"));

        Assert.Contains(folder.Versions("pag001"), version => Encoding.UTF8.GetString(folder.Version("pag001", version.Key, note)!.Xaml).Contains(text, StringComparison.Ordinal));
    }

    [Fact]
    public void A_version_says_which_lines_are_gone_and_which_were_written_later()
    {
        SheetDoc old = SheetXaml.Read(Xaml("gateway 10.0.0.1", "password nel gestore", "riga uguale"));
        SheetDoc now = SheetXaml.Read(Xaml("riga uguale", "gateway 10.0.0.254", "nuova"));

        VersionView view = VersionText.Compare(old, now);

        Assert.Equal([true, true, false], view.Lines.Take(3).Select(line => line.Gone));
        Assert.Equal((2, 2, false), (view.Gone, view.Later, view.Same));
        Assert.True(VersionText.Compare(old, old).Same);
        Assert.Equal(L.T("Lo stesso testo di adesso"), VersionText.Compare(old, old).Summary);
    }

    // ------------------------------------------------------------------ unione

    [Fact]
    public void Merging_the_calendar_and_the_map_keeps_what_each_side_added()
    {
        static byte[] Data(string json) => Encoding.UTF8.GetBytes(json);
        byte[] common = Data("""{"v":1,"items":[{"id":"a","title":"Backup"},{"id":"b","title":"UPS"}]}""");
        byte[] mine = Data("""{"v":1,"items":[{"id":"a","title":"Backup notturno"},{"id":"b","title":"UPS"},{"id":"c","title":"Ferie"}]}""");
        byte[] theirs = Data("""{"v":1,"items":[{"id":"a","title":"Backup"},{"id":"d","title":"Certificato"}]}""");

        JsonArray items = JsonNode.Parse(JsonMerge.Merge(common, mine, theirs))!["items"]!.AsArray();

        Assert.Equal(["a", "c", "d"], items.Select(item => (string)item!["id"]!).Order(StringComparer.Ordinal));
        Assert.Equal("Backup notturno", (string)items.First(item => (string)item!["id"]! == "a")!["title"]!);
    }

    [Fact]
    public void A_history_covers_another_only_when_it_has_all_of_it()
    {
        LibraryHistory one = new();
        one.Bump("ufficio");
        LibraryHistory two = one.Copy();
        two.Bump("casa");
        Assert.True(two.Covers(one));
        Assert.False(one.Covers(two));
        one.Bump("ufficio");
        Assert.False(two.Covers(one));
        one.Take(two);
        Assert.True(one.Covers(two));
        Assert.True(LibraryHistory.Read(JsonNode.Parse(one.Write().ToJsonString())).Covers(one));
    }

    // ------------------------------------------------------------------ cestino pesante

    [Fact]
    public void A_heavy_page_goes_to_the_trash_and_the_note_can_still_be_saved()
    {
        NoteArchive before = Note(("pag001", "uno"), ("pag002", "due"));
        byte[] photo = new byte[40 * 1024 * 1024];
        new Random(7).NextBytes(photo);
        before.Insets["riquadri/foto01.png"] = photo;
        before.Pages[1] = before.Pages[1] with
        {
            Xaml = Encoding.UTF8.GetBytes("<Section xmlns=\"x\"><Paragraph><Hyperlink NavigateUri=\"ducknote://riquadro/foto01?t=immagine&amp;h=230&amp;w=360\"/></Paragraph></Section>")
        };
        NoteArchive after = NoteArchive.Load(before.Save())!;
        after.Pages.RemoveAt(1);
        after.Insets.Clear();

        NoteTrash trash = NoteTrash.Of(after);
        Assert.Equal(1, trash.Collect(before, after, Noon));
        trash.Into(after);
        NoteArchive again = NoteArchive.Load(after.Save())!;

        TrashedItem item = Assert.Single(NoteTrash.Of(again).Items);
        Assert.Equal(photo, item.Pages[0].Insets.Values.Single());
        Assert.True(again.Trash!.Length < 100_000);
    }

    // ------------------------------------------------------------------ caratteri e annidamento

    [Fact]
    public void Text_pasted_from_a_terminal_does_not_make_the_page_unreadable()
    {
        SheetDoc doc = new();
        doc.Blocks.Add(SheetLine.Of(LineKind.Text, "\u001b[32mok\u001b[0m porta 22\u0007 \ud800 fine"));

        SheetDoc read = SheetXaml.Read(SheetXaml.Write(doc), out bool readable);

        Assert.True(readable);
        Assert.Equal("ok porta 22  fine", read.PlainText().Trim());

        // una pagina scritta da una versione di prima, col carattere dentro
        byte[] old = Encoding.UTF8.GetBytes("<Section xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Paragraph>prima &#x1B;[31mrosso\u001b[0m dopo</Paragraph></Section>");
        Assert.Equal("prima rosso dopo", SheetXaml.Read(old, out readable).PlainText().Trim());
        Assert.True(readable);
        byte[] good = Xaml("niente da riparare");
        Assert.Same(good, XmlText.Repair(good));
    }

    [Fact]
    public void A_page_with_endless_nesting_is_refused_instead_of_closing_the_app()
    {
        StringBuilder deep = new("<Section xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\">");
        deep.Insert(deep.Length, "<Section>", 100_000).Insert(deep.Length, "</Section>", 100_000).Append("</Section>");

        SheetXaml.Read(Encoding.UTF8.GetBytes(deep.ToString()), out bool readable);

        Assert.False(readable);
        Assert.True(XmlText.Fits(Xaml("a &lt; b")));
        Assert.True(XmlText.Fits(Encoding.UTF8.GetBytes("<a b='<<<>>>'><!-- <x><y> --><c/></a>")));
    }
}

/// <summary>La stessa cosa dalla parte dell'app: la nota aperta mentre qualcun altro scrive nella cartella.</summary>
[Collection(DataFolder.Name)]
public sealed class NoteStoreOutsideTests : IDisposable
{
    private readonly string _root = Path.Combine(AppPaths.Folder, "Libri");

    public NoteStoreOutsideTests() => Clean();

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
    }

    private static byte[] Xaml(string text) => Encoding.UTF8.GetBytes($"<Section xmlns=\"x\"><Paragraph>{text}</Paragraph></Section>");

    private static NoteArchive Note(string first, string second)
    {
        NoteArchive note = new();
        note.Volumes.Add(new ArchivedVolume("vol001", "Lavoro"));
        note.Pages.Add(new ArchivedPage("pag001", "Rete", Xaml(first), "vol001"));
        note.Pages.Add(new ArchivedPage("pag002", "Server", Xaml(second), "vol001"));
        return note;
    }

    private string File1 => Path.Combine(_root, "Lavoro", "Rete.xaml");

    [Fact]
    public void A_file_changed_by_another_program_while_the_app_is_open_is_taken_in()
    {
        AppPaths.Ensure();
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);
        store.Open();
        store.Write(Note("uno", "due"));
        Assert.Null(store.Refresh());

        File.WriteAllBytes(File1, Xaml("uno, cambiato con un editor"));
        OutsideNews? news = store.Refresh();

        Assert.NotNull(news);
        Assert.Equal(["Rete"], news.Merged.Updated);
        MergeResult merged = LibraryMerge.Combine(news.From, Note("uno", "due, scritto intanto"), news.Theirs);
        Assert.Empty(merged.Clashes);
        Assert.Null(store.Write(merged.Archive, seen: news.Count));
        Assert.Equal(Xaml("uno, cambiato con un editor"), File.ReadAllBytes(File1));
        Assert.Equal(Xaml("due, scritto intanto"), File.ReadAllBytes(Path.Combine(_root, "Lavoro", "Server.xaml")));
        Assert.Null(store.Refresh());
    }

    [Fact]
    public void Saving_over_a_page_changed_outside_keeps_both_texts()
    {
        AppPaths.Ensure();
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);
        store.Open();
        store.Write(Note("uno", "due"));
        File.WriteAllBytes(File1, Xaml("uno, di un altro computer"));

        OutsideNews? news = store.Write(Note("uno, scritto qui", "due"));

        Assert.NotNull(news);
        Assert.Single(news.Merged.Clashes);
        Assert.Equal(Xaml("uno, scritto qui"), File.ReadAllBytes(File1));
        PageVersion kept = Assert.Single(store.Versions("pag001"), version => version.Reason == VersionReason.OtherComputer);
        Assert.Equal(Xaml("uno, di un altro computer"), store.Version("pag001", kept.Key)!.Xaml);
    }

    private string ManifestHere => Path.Combine(_root, LibraryFolder.MetaFolder, LibraryFolder.PlainManifest);

    /// <summary>L'altro computer, con la cartella copiata com'e' adesso.</summary>
    private string Elsewhere()
    {
        string there = Path.Combine(AppPaths.Folder, "Altrove");

        foreach (string file in Directory.GetFiles(_root, "*", SearchOption.AllDirectories))
        {
            string copy = Path.Combine(there, Path.GetRelativePath(_root, file));
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }

        return there;
    }

    private static void Bring(string from, string to, params string[] file)
    {
        string there = Path.Combine([to, .. file]);
        Directory.CreateDirectory(Path.GetDirectoryName(there)!);
        File.Copy(Path.Combine([from, .. file]), there, overwrite: true);
        File.SetLastWriteTimeUtc(there, DateTime.UtcNow.AddSeconds(1));
    }

    [Fact]
    public void A_page_whose_file_is_still_on_its_way_stays_in_the_list_and_shows_up_when_it_arrives()
    {
        AppPaths.Ensure();
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);
        store.Open();
        store.Write(Note("uno", "due"));
        LibraryFolder other = new(Elsewhere()) { Computer = "altro" };
        NoteArchive theirs = other.Read().Archive!;
        theirs.Pages.Add(new ArchivedPage("pag009", "Nuova", Xaml("nata altrove"), "vol001"));
        other.Write(theirs);
        Bring(other.Root, _root, LibraryFolder.MetaFolder, LibraryFolder.PlainManifest);

        Assert.Null(store.Refresh());
        store.Write(Note("uno, scritto qui", "due"));
        Assert.Contains("pag009", File.ReadAllText(ManifestHere), StringComparison.Ordinal);
        Assert.Null(store.Refresh());

        Bring(other.Root, _root, "Lavoro", "Nuova.xaml");
        OutsideNews? news = store.Refresh();

        Assert.Equal(["Nuova"], news!.Merged.Added);
        Assert.Equal("pag009", news.Theirs.Pages[^1].Id);
    }

    [Fact]
    public void A_new_page_is_not_taken_away_by_a_computer_that_had_not_seen_it_yet()
    {
        AppPaths.Ensure();
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);
        store.Open();
        store.Write(Note("uno", "due"));
        LibraryFolder other = new(Elsewhere()) { Computer = "altro" };
        NoteArchive theirs = other.Read().Archive!;
        NoteArchive mine = Note("uno", "due");
        mine.Pages.Insert(1, new ArchivedPage("pag009", "Nuova", Xaml("appena scritta"), "vol001"));
        store.Write(mine);

        // l'altro salva la sua, e qui arriva il suo elenco, che non la nomina
        theirs.Pages[0] = theirs.Pages[0] with { Name = "Rete di casa" };
        other.Write(theirs);
        Bring(other.Root, _root, LibraryFolder.MetaFolder, LibraryFolder.PlainManifest);
        Bring(other.Root, _root, "Lavoro", "Rete di casa.xaml");
        File.Delete(File1);
        OutsideNews? news = store.Refresh();

        Assert.NotNull(news);
        Assert.Empty(news.Merged.Removed);
        Assert.Equal(["pag001", "pag009", "pag002"], news.Merged.Archive.Pages.Select(page => page.Id));
        Assert.Null(store.Write(LibraryMerge.Combine(news.From, mine, news.Theirs).Archive, seen: news.Count));
        Assert.Contains("pag009", File.ReadAllText(ManifestHere), StringComparison.Ordinal);
        Assert.Equal(3, Directory.GetFiles(Path.Combine(_root, "Lavoro"), "*.xaml").Length);
        Assert.Equal(Xaml("appena scritta"), File.ReadAllBytes(Path.Combine(_root, "Lavoro", "Nuova.xaml")));
    }

    [Fact]
    public void A_page_thrown_away_on_another_computer_goes_away_here_whatever_arrives_first()
    {
        AppPaths.Ensure();
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);
        store.Open();
        store.Write(Note("uno", "due"));
        LibraryFolder other = new(Elsewhere()) { Computer = "altro" };
        NoteArchive before = other.Read().Archive!;
        NoteArchive theirs = other.Read().Archive!;
        theirs.Pages.RemoveAt(1);
        NoteTrash trash = new();
        trash.Collect(before, theirs, DateTime.UtcNow);
        trash.Into(theirs);
        other.Write(theirs);

        // prima l'elenco: il file c'e' ancora e il cestino non e' arrivato, quindi non si toglie niente
        Bring(other.Root, _root, LibraryFolder.MetaFolder, LibraryFolder.PlainManifest);
        Assert.Null(store.Refresh());

        // poi il cestino
        Bring(other.Root, _root, LibraryFolder.MetaFolder, NoteArchive.TrashEntry);
        OutsideNews? news = store.Refresh();

        Assert.Equal(["Server"], news!.Merged.Removed);
        Assert.Contains(NoteTrash.Of(news.Merged.Archive).Items, item => item.Pages.Any(page => page.Id == "pag002"));
    }

    [Fact]
    public void A_page_renamed_elsewhere_keeps_its_text_here_until_the_new_file_arrives()
    {
        AppPaths.Ensure();
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);
        store.Open();
        store.Write(Note("uno", "due"));
        LibraryFolder other = new(Elsewhere()) { Computer = "altro" };
        NoteArchive theirs = other.Read().Archive!;
        theirs.Pages[0] = theirs.Pages[0] with { Name = "Rete di casa", Xaml = Xaml("uno, piu' lungo") };
        other.Write(theirs);
        Bring(other.Root, _root, LibraryFolder.MetaFolder, LibraryFolder.PlainManifest);
        File.Delete(File1);

        OutsideNews? news = store.Refresh();
        Assert.Equal(["Rete di casa"], news!.Merged.Updated);
        store.Write(news.Merged.Archive, seen: news.Count);
        string file = Path.Combine(_root, "Lavoro", "Rete di casa.xaml");
        // il testo vecchio non prende il posto di quello che sta arrivando
        Assert.False(File.Exists(file));

        Bring(other.Root, _root, "Lavoro", "Rete di casa.xaml");
        Assert.Equal(["Rete di casa"], store.Refresh()!.Merged.Updated);
        Assert.Equal(Xaml("uno, piu' lungo"), File.ReadAllBytes(file));
    }

    [Fact]
    public void A_map_changed_here_and_there_without_seeing_each_other_keeps_both_changes()
    {
        static NoteArchive WithMap(string map)
        {
            NoteArchive note = Note("uno", "due");
            note.Map = Encoding.UTF8.GetBytes(map);
            return note;
        }

        AppPaths.Ensure();
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);
        store.Open();
        store.Write(WithMap("""{"nodes":[{"id":"a","x":1},{"id":"b","x":1}]}"""));
        LibraryFolder other = new(Elsewhere()) { Computer = "altro" };
        NoteArchive theirs = other.Read().Archive!;
        Bring(other.Root, _root, LibraryFolder.MetaFolder, LibraryFolder.PlainManifest);
        other.Write(theirs);
        Bring(other.Root, _root, LibraryFolder.MetaFolder, LibraryFolder.PlainManifest);
        store.Refresh();

        // qui si sposta A, di la' B, e nessuno dei due ha visto l'altro
        store.Write(WithMap("""{"nodes":[{"id":"a","x":5},{"id":"b","x":1}]}"""));
        theirs.Map = Encoding.UTF8.GetBytes("""{"nodes":[{"id":"a","x":1},{"id":"b","x":7}]}""");
        other.Write(theirs);
        Bring(other.Root, _root, LibraryFolder.MetaFolder, LibraryFolder.PlainManifest);
        Bring(other.Root, _root, LibraryFolder.MetaFolder, NoteArchive.MapEntry);
        OutsideNews? news = store.Refresh();

        Assert.NotNull(news);
        Assert.Equal([5, 7], JsonNode.Parse(news.Merged.Archive.Map!)!["nodes"]!.AsArray().Select(node => (int)node!["x"]!));
    }

    [Fact]
    public void A_new_computer_with_only_the_list_arrived_does_not_empty_the_note_of_the_others()
    {
        AppPaths.Ensure();
        LibraryFolder other = new(Path.Combine(AppPaths.Folder, "Altrove")) { Computer = "altro" };
        NoteArchive theirs = Note("uno", "due");
        theirs.Map = Encoding.UTF8.GetBytes("""{"nodes":[{"id":"a","x":1}]}""");
        other.Write(theirs);
        Bring(other.Root, _root, LibraryFolder.MetaFolder, LibraryFolder.PlainManifest);
        Bring(other.Root, _root, LibraryFolder.MetaFolder, NoteArchive.MapEntry);
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);

        LibraryOpened opened = store.Open();
        Assert.Null(opened.Archive);
        Assert.Contains(store.Notices(opened), notice => notice.Key == "mancanti");
        NoteArchive welcome = new();
        welcome.Volumes.Add(new ArchivedVolume("vol999", "Note"));
        welcome.Pages.Add(new ArchivedPage("pag999", "Benvenuto", Xaml("ciao"), "vol999"));
        OutsideNews? news = store.Write(welcome, seen: 0);

        Assert.Equal(theirs.Map, news!.Merged.Archive.Map);
        Assert.Equal(theirs.Map, DataStory.Split(File.ReadAllBytes(Path.Combine(_root, LibraryFolder.MetaFolder, NoteArchive.MapEntry))).Data);
        Assert.Contains("pag002", File.ReadAllText(ManifestHere), StringComparison.Ordinal);

        Bring(other.Root, _root, "Lavoro", "Rete.xaml");
        Bring(other.Root, _root, "Lavoro", "Server.xaml");
        Assert.Equal(["Rete", "Server"], store.Refresh()!.Merged.Added);
    }

    [Fact]
    public void A_folder_sealed_by_another_computers_vault_is_never_touched()
    {
        AppPaths.Ensure();
        using (LibraryKeys foreign = LibraryKeys.Fresh())
        {
            new LibraryFolder(_root, new LibrarySeal(foreign.Seal, foreign.Open)).Write(Note("segreto", "altro"));
        }

        Dictionary<string, byte[]> before = Directory.GetFiles(_root, "*", SearchOption.AllDirectories).ToDictionary(path => path, File.ReadAllBytes);
        File.WriteAllBytes(AppPaths.Note, Note("mia", "mia").Save());
        using VaultSession vault = new();
        using NoteStore store = new(vault, _root);

        LibraryOpened opened = store.Open();
        store.Write(Note("mia, cambiata", "mia"), full: true);

        Assert.True(opened.Foreign);
        Assert.Contains(store.Notices(opened), notice => notice.Key == "cartella");
        Assert.Equal(before.Keys.Order(), Directory.GetFiles(_root, "*", SearchOption.AllDirectories).Order());
        Assert.All(before, file => Assert.Equal(file.Value, File.ReadAllBytes(file.Key)));
        Assert.Equal(Xaml("mia, cambiata"), NoteArchive.Load(File.ReadAllBytes(AppPaths.Note))!.Pages[0].Xaml);
    }
}
