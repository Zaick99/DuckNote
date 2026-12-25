using System.Text;
using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Tests;

public sealed class NoteTrashTests
{
    private static readonly DateTime Now = new(2027, 4, 14, 9, 0, 0, DateTimeKind.Utc);

    private static byte[] Xaml(string text, string? inset = null) => Encoding.UTF8.GetBytes(
        $"<Section xmlns=\"x\"><Paragraph>{text}</Paragraph>"
        + (inset is null ? string.Empty : $"<Paragraph><Hyperlink NavigateUri=\"ducknote://riquadro/{inset}?t=disegno&amp;h=230&amp;w=360\"/></Paragraph>")
        + "</Section>");

    private static NoteArchive Sample()
    {
        NoteArchive archive = new();
        archive.Volumes.Add(new ArchivedVolume("vol001", "Lavoro"));
        archive.Volumes.Add(new ArchivedVolume("vol002", "Casa"));
        archive.Pages.Add(new ArchivedPage("pag001", "Rete", Xaml("rete", "ins001"), "vol001"));
        archive.Pages.Add(new ArchivedPage("pag002", "Server", Xaml("server"), "vol001"));
        archive.Pages.Add(new ArchivedPage("pag003", "Wi-Fi", Xaml("wifi"), "vol002"));
        archive.Insets["riquadri/ins001.disegno"] = [1, 2, 3];
        return archive;
    }

    private static NoteArchive Without(NoteArchive archive, params string[] pages)
    {
        NoteArchive after = NoteArchive.Load(archive.Save())!;
        after.Pages.RemoveAll(page => pages.Contains(page.Id));
        return after;
    }

    [Fact]
    public void A_removed_sheet_goes_to_the_trash_with_its_frames()
    {
        NoteArchive before = Sample();
        NoteTrash trash = new();

        Assert.Equal(1, trash.Collect(before, Without(before, "pag001"), Now));

        TrashedItem item = Assert.Single(trash.Items);
        Assert.Equal(TrashedItem.PageKind, item.Kind);
        Assert.Equal("Rete", item.Name);
        Assert.Equal("Lavoro", item.BookName);
        Assert.Equal([1, 2, 3], Assert.Single(item.Pages).Insets["riquadri/ins001.disegno"]);
        Assert.Equal(0, trash.Collect(before, Sample(), Now));
    }

    [Fact]
    public void A_removed_book_is_one_item_with_all_its_sheets()
    {
        NoteArchive before = Sample();
        NoteArchive after = Without(before, "pag001", "pag002");
        after.Volumes.RemoveAll(volume => volume.Id == "vol001");
        NoteTrash trash = new();

        Assert.Equal(1, trash.Collect(before, after, Now));
        TrashedItem item = Assert.Single(trash.Items);
        Assert.Equal(TrashedItem.BookKind, item.Kind);
        Assert.Equal(["Rete", "Server"], item.Pages.Select(page => page.Name));
    }

    [Fact]
    public void A_sheet_comes_back_as_a_copy_in_its_book_or_in_a_new_one()
    {
        NoteArchive before = Sample();
        NoteArchive now = Without(before, "pag001");
        NoteTrash trash = new();
        trash.Collect(before, now, Now);

        IReadOnlyList<string> back = trash.Restore(trash.Items[0].Id, now);

        ArchivedPage copy = now.Pages.Single(page => page.Id == Assert.Single(back));
        Assert.Equal("Rete", copy.Name);
        Assert.Equal("vol001", copy.VolumeId);
        // il foglio torna col suo id (i legami per id lo ritrovano), il riquadro con uno nuovo
        Assert.Equal("pag001", copy.Id);
        // il riquadro torna con un id nuovo, e il foglio lo indica
        string newInset = Assert.Single(now.Insets.Keys, key => key != "riquadri/ins001.disegno" && key.EndsWith(".disegno", StringComparison.Ordinal));
        Assert.Equal([1, 2, 3], now.Insets[newInset]);
        string id = newInset["riquadri/".Length..^".disegno".Length];
        Assert.Contains("ducknote://riquadro/" + id, Encoding.UTF8.GetString(copy.Xaml), StringComparison.Ordinal);
        Assert.True(trash.IsEmpty);

        // il libro non c'e' piu': ne nasce uno col suo nome
        NoteArchive other = Without(before, "pag003");
        other.Volumes.RemoveAll(volume => volume.Id == "vol002");
        NoteTrash second = new();
        second.Collect(before, other, Now);
        string restored = Assert.Single(second.Restore(second.Items[0].Id, other));
        ArchivedVolume book = other.Volumes.Single(volume => volume.Id == other.Pages.Single(page => page.Id == restored).VolumeId);
        Assert.Equal("Casa", book.Name);
        Assert.NotEqual("vol002", book.Id);

        // se l'id nel frattempo e' di un altro foglio, il foglio rimesso ne prende uno nuovo
        NoteArchive taken = Without(before, "pag001");
        NoteTrash third = new();
        third.Collect(before, taken, Now);
        taken.Pages.Add(new ArchivedPage("pag001", "Altro", Encoding.UTF8.GetBytes("<FlowDocument/>"), "vol001"));
        string other2 = Assert.Single(third.Restore(third.Items[0].Id, taken));
        Assert.NotEqual("pag001", other2);
        Assert.Equal(2, taken.Pages.Count(page => page.VolumeId == "vol001" && (page.Id == "pag001" || page.Id == other2)));
    }

    [Fact]
    public void The_trash_travels_inside_the_note_and_forgets_after_thirty_days()
    {
        NoteArchive before = Sample();
        NoteTrash trash = new();
        trash.Collect(before, Without(before, "pag002"), Now);
        trash.Collect(before, Without(before, "pag003"), Now.AddDays(-40));

        NoteArchive saved = Sample();
        saved.Trash = trash.Write();
        NoteTrash again = NoteTrash.Read(NoteArchive.Load(saved.Save())!.Trash);
        Assert.Equal(["Server", "Wi-Fi"], again.Items.Select(item => item.Name).Order(StringComparer.Ordinal));
        // all'apertura della nota si ripulisce: quello di 40 giorni fa se ne va
        again.Trim(Now);
        Assert.Equal(["Server"], again.Items.Select(item => item.Name));
        Assert.Equal(Now, again.Items[0].Deleted);

        // vuoto, non si scrive; rovinato, e' vuoto
        Assert.Null(new NoteTrash().Write());
        Assert.True(NoteTrash.Read(Encoding.UTF8.GetBytes("{ rotto")).IsEmpty);
    }

    [Fact]
    public void An_item_of_the_trash_says_what_it_is_and_when()
    {
        DateTime deleted = new(2027, 4, 14, 9, 30, 0, DateTimeKind.Local);
        TrashedPage page = new("pag001", "Rete", [1], new Dictionary<string, byte[]>());
        TrashedItem sheet = new("t1", TrashedItem.PageKind, "Rete", "vol001", "Lavoro", deleted.ToUniversalTime(), [page]);
        TrashedItem book = new("t2", TrashedItem.BookKind, "Casa", "vol002", "Casa", deleted.ToUniversalTime(), [page, page, page]);

        Assert.Equal("«Rete» · Lavoro · 14 apr", NoteTrash.Label(sheet, new DateTime(2027, 4, 20, 10, 0, 0, DateTimeKind.Local)));
        Assert.Equal("«Rete» · Lavoro · oggi alle 09:30", NoteTrash.Label(sheet, new DateTime(2027, 4, 14, 18, 0, 0, DateTimeKind.Local)));
        Assert.Equal("Libro «Casa» · 3 pagine · 14 apr 2027", NoteTrash.Label(book, new DateTime(2028, 1, 2, 9, 0, 0, DateTimeKind.Local)));
        Assert.Equal("«Rete» è nel Cestino", NoteTrash.Arrived(sheet));
        Assert.Equal("Libro «Casa» nel Cestino, con le sue 3 pagine", NoteTrash.Arrived(book));
    }

    private const string Drawing = "riquadri/ins001.disegno";

    [Fact]
    public void Going_back_to_a_version_brings_back_its_drawing_too()
    {
        NoteArchive now = Sample();
        now.Insets[Drawing] = [9, 9];
        TrashedPage old = new("pag001", "Rete di prima", Xaml("com'era", "ins001"), new Dictionary<string, byte[]> { [Drawing] = [1, 2, 3] });

        NoteTrash.PutBack(old, now);

        Assert.Equal("Rete di prima", now.Pages[0].Name);
        Assert.Equal(Xaml("com'era", "ins001"), now.Pages[0].Xaml);
        Assert.Equal([1, 2, 3], now.Insets[Drawing]);
    }

    [Fact]
    public void Another_page_with_the_same_drawing_keeps_the_one_it_shows()
    {
        NoteArchive now = Sample();
        now.Insets[Drawing] = [9, 9];
        now.Pages[1] = now.Pages[1] with { Xaml = Xaml("anche qui", "ins001") };

        NoteTrash.PutBack(new TrashedPage("pag001", "Rete", Xaml("com'era", "ins001"), new Dictionary<string, byte[]> { [Drawing] = [1, 2, 3] }), now);

        Assert.Equal([9, 9], Assert.Single(NoteTrash.InsetsOf(now, now.Pages[1].Xaml)).Value);
        Assert.Equal([1, 2, 3], Assert.Single(NoteTrash.InsetsOf(now, now.Pages[0].Xaml)).Value);
    }

    [Fact]
    public void A_version_opened_as_a_new_page_has_its_own_drawing()
    {
        NoteArchive now = Sample();
        byte[] xaml = NoteTrash.Unpack(new TrashedPage("pag001", "Rete", now.Pages[0].Xaml, NoteTrash.InsetsOf(now, now.Pages[0].Xaml)), now);

        KeyValuePair<string, byte[]> own = Assert.Single(NoteTrash.InsetsOf(now, xaml));
        Assert.NotEqual(Drawing, own.Key);
        Assert.Equal([1, 2, 3], own.Value);
        Assert.Equal(2, now.Insets.Count);
    }
}
