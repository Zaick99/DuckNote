using DuckNote.Notes.Outline;

namespace DuckNote.Notes.Tests;

public sealed class BookOutlineTests
{
    private static readonly Dictionary<string, bool> Open = [];

    private static OutlineVolume[] Shelf() =>
    [
        new("v1", "Rete", [new OutlinePage("p1", "Switch", [new Heading("Porte", 1, 0)], "vlan 10"), new OutlinePage("p2", "Router", [], "")]),
        new("v2", "Casa", [new OutlinePage("p3", "Wi-Fi", [], "il router di casa")])
    ];

    [Fact]
    public void Books_sit_on_top_with_their_pages_and_headings_below()
    {
        IReadOnlyList<OutlineRow> rows = OutlineTree.Build(Shelf(), "p2", null, Open);

        Assert.Equal(["Rete", "Switch", "Porte", "Router", "Casa", "Wi-Fi"], rows.Select(r => r.Title));
        Assert.Equal([0, 1, 2, 1, 0, 1], rows.Select(r => r.Depth));
        Assert.Equal([true, false, false, false, true, false], rows.Select(r => r.IsVolume));
        Assert.Equal(["v1", "v1", "v1", "v1", "v2", "v2"], rows.Select(r => r.VolumeId));
        Assert.Equal(["v:v1", "p:p1"], rows.Take(2).Select(r => r.Key));
        Assert.Equal(string.Empty, rows[0].PageId);
        Assert.False(rows[0].IsPage);
        Assert.True(rows[3].IsCurrent);
        Assert.True(rows[3].IsLast);
        Assert.True(rows[4].IsLast);
    }

    [Fact]
    public void A_closed_book_hides_its_pages()
    {
        IReadOnlyList<OutlineRow> rows = OutlineTree.Build(Shelf(), null, null, new Dictionary<string, bool> { ["v:v1"] = false });

        Assert.Equal(["Rete", "Casa", "Wi-Fi"], rows.Select(r => r.Title));
        Assert.True(rows[0].HasChildren);
        Assert.False(rows[0].IsOpen);
    }

    [Fact]
    public void The_filter_keeps_only_books_with_something_found()
    {
        IReadOnlyList<OutlineRow> rows = OutlineTree.Build(Shelf(), null, "router", Open);

        Assert.Equal(["Rete", "Router", "Casa", "Wi-Fi"], rows.Select(r => r.Title));
        Assert.Equal(1, rows[3].Hits);

        Assert.Empty(OutlineTree.Build(Shelf(), null, "stampante", Open));
    }

    [Fact]
    public void A_book_found_by_name_shows_all_its_pages()
    {
        IReadOnlyList<OutlineRow> rows = OutlineTree.Build(Shelf(), null, "rete", Open);

        Assert.Equal(["Rete", "Switch", "Porte", "Router"], rows.Select(r => r.Title));
    }

    [Fact]
    public void A_book_without_a_name_is_called_book()
    {
        OutlineVolume[] shelf = [new("v1", "", [new OutlinePage("p1", "", [], "")])];
        IReadOnlyList<OutlineRow> rows = OutlineTree.Build(shelf, null, null, Open);

        Assert.Equal(["Libro", "Senza titolo"], rows.Select(r => r.Title));
    }

    [Fact]
    public void Each_book_has_its_own_colour_and_its_pages_share_it()
    {
        IReadOnlyList<OutlineRow> rows = OutlineTree.Build(Shelf(), null, null, Open);
        int rete = rows[0].Colour;
        int casa = rows[4].Colour;

        Assert.NotEqual(rete, casa);
        Assert.All(rows.Where(r => r.VolumeId == "v1"), r => Assert.Equal(rete, r.Colour));
        Assert.All(rows.Where(r => r.VolumeId == "v2"), r => Assert.Equal(casa, r.Colour));
        Assert.All(rows, r => Assert.InRange(r.Colour, 0, OutlineTree.Palette - 1));
    }

    [Fact]
    public void Up_to_nine_books_never_share_a_colour()
    {
        string[] ids = [.. Enumerable.Range(0, OutlineTree.Palette).Select(i => Guid.NewGuid().ToString("N"))];
        IReadOnlyDictionary<string, int> colours = OutlineTree.Colours(ids);

        Assert.Equal(OutlineTree.Palette, colours.Values.Distinct().Count());
    }

    [Fact]
    public void A_book_keeps_its_colour_when_others_are_added_after_it()
    {
        string[] ids = ["alfa", "beta", "gamma"];
        IReadOnlyDictionary<string, int> before = OutlineTree.Colours(ids);
        IReadOnlyDictionary<string, int> after = OutlineTree.Colours([.. ids, "delta", "epsilon"]);

        Assert.All(ids, id => Assert.Equal(before[id], after[id]));
        Assert.Equal(before["alfa"], OutlineTree.Colours(["alfa"])["alfa"]);
    }
}

public sealed class BookNameTests
{
    [Fact]
    public void A_new_book_takes_the_first_free_number()
    {
        Assert.Equal("Libro 2", Notebook.NoteVolume.NextName([new Notebook.NoteVolume("a", "Note")]));
        Assert.Equal("Libro 4", Notebook.NoteVolume.NextName([new Notebook.NoteVolume("a", "Note"), new Notebook.NoteVolume("b", "libro 3"), new Notebook.NoteVolume("c", "Casa")]));
    }
}

public sealed class OutlineFoldTests
{
    private static OutlineVolume[] Shelf() =>
    [
        new("v1", "Rete", [new OutlinePage("p1", "Switch", [new Heading("Porte", 1, 0)], "")]),
        new("v2", "Casa", [new OutlinePage("p3", "Wi-Fi", [], "")])
    ];

    [Fact]
    public void Only_closed_branches_of_what_still_exists_are_kept()
    {
        Dictionary<string, bool> open = new()
        {
            ["v:v2"] = false,
            ["p:p1"] = false,
            ["h:p1:0"] = false,
            ["v:v1"] = true,
            ["v:gone"] = false,
            ["p:gone"] = false,
            ["h:gone:3"] = false,
            ["x"] = false
        };

        Assert.Equal(["h:p1:0", "p:p1", "v:v2"], OutlineTree.Closed(open, Shelf()));
    }

    [Fact]
    public void Restored_branches_come_back_closed_and_the_rest_open()
    {
        Dictionary<string, bool> open = new() { ["v:v1"] = false };
        OutlineTree.Restore(["v:v2", "", "p:p3"], open);

        Assert.Equal(new Dictionary<string, bool> { ["v:v2"] = false, ["p:p3"] = false }, open);

        IReadOnlyList<OutlineRow> rows = OutlineTree.Build(Shelf(), null, null, open);
        Assert.Equal(["Rete", "Switch", "Porte", "Casa"], rows.Select(r => r.Title));
    }

    [Fact]
    public void Closed_branches_survive_a_save_and_a_load_of_the_settings()
    {
        string path = Path.Combine(Path.GetTempPath(), $"dn-folds-{Guid.NewGuid():N}.json");

        try
        {
            DuckNote.Notes.Settings.AppSettings settings = new() { ClosedOutline = ["v:v2", "p:p1"] };
            Assert.True(settings.Save(path));

            Assert.Equal(["v:v2", "p:p1"], DuckNote.Notes.Settings.AppSettings.Load(path).ClosedOutline);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
