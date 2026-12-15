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
