using DuckNote.Notes.Outline;

namespace DuckNote.Notes.Tests;

public sealed class OutlinePreviewTests
{
    [Theory]
    [InlineData("Router", "Router\n\n192.168.1.1   gateway", "", "192.168.1.1 gateway")]
    [InlineData("Router", "  router \nRegole", "", "Regole")]
    [InlineData("Vuoto", "", "", "")]
    [InlineData("Titolo", "Titolo", "", "")]
    [InlineData("Righe", "-----\n\uFFFC\nTesto", "", "Testo")]
    [InlineData("Righe", "prima\nseconda con nas", "NAS", "seconda con nas")]
    [InlineData("Righe", "una riga molto lunga che finisce con stampante", "stampante", "…finisce con stampante")]
    [InlineData("Righe", "niente", "altro", "")]
    public void The_line_under_a_sheet_says_something_new(string title, string body, string wanted, string preview) =>
        Assert.Equal(preview, OutlineTree.Preview(title, body, wanted));

    [Fact]
    public void A_long_line_is_cut() => Assert.Equal(120, OutlineTree.Preview("t", new string('a', 5000)).Length);

    [Fact]
    public void Rows_carry_the_preview_and_the_sheet_count()
    {
        OutlineVolume book = new("v1", "Ufficio", [new("p1", "Router", [new("Rete", 1, 0)], "Router\nRete\n192.168.1.1"), new("p2", "NAS", [], "un disco")]);
        IReadOnlyList<OutlineRow> rows = OutlineTree.Build([book], null, null, new Dictionary<string, bool>());
        Assert.Equal(2, rows[0].Pages);
        Assert.Equal(["192.168.1.1", "un disco"], rows.Where(row => row.IsPage).Select(row => row.Preview));

        rows = OutlineTree.Build([book], null, "disco", new Dictionary<string, bool>());
        Assert.Equal(2, rows[0].Pages);
        Assert.Equal((1, "un disco"), (Assert.Single(rows, row => row.IsPage).Hits, rows[1].Preview));
    }

    [Fact]
    public void Folded_sections_are_remembered()
    {
        Dictionary<string, bool> open = new() { [OutlineTree.RecentKey] = false, [OutlineTree.FavoritesKey] = true, ["q:other"] = false };
        List<string> closed = OutlineTree.Closed(open, []);
        Assert.Equal([OutlineTree.RecentKey], closed);
        OutlineTree.Restore(closed, open);
        Assert.False(open[OutlineTree.RecentKey]);
        Assert.False(open.ContainsKey(OutlineTree.FavoritesKey));
    }
}
