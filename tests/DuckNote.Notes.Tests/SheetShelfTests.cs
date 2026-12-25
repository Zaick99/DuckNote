using DuckNote.Notes.Outline;

namespace DuckNote.Notes.Tests;

public sealed class SheetShelfTests
{
    [Fact]
    public void Recent_keeps_the_last_opened_first_and_no_doubles()
    {
        List<string> recent = [];
        Assert.True(SheetShelf.Visit(recent, "a"));
        Assert.True(SheetShelf.Visit(recent, "b"));
        Assert.False(SheetShelf.Visit(recent, "b"));
        Assert.True(SheetShelf.Visit(recent, "a"));
        Assert.Equal(["a", "b"], recent);

        for (int i = 0; i < 20; i++)
        {
            SheetShelf.Visit(recent, "s" + i);
        }

        Assert.Equal(SheetShelf.MostRecent, recent.Count);
        Assert.Equal("s19", recent[0]);
    }

    [Fact]
    public void The_app_starts_again_from_the_last_page_that_still_exists()
    {
        HashSet<string> exist = ["a", "b"];
        Assert.Equal("b", SheetShelf.Last(["gone", "b", "a"], exist.Contains));
        Assert.Equal(string.Empty, SheetShelf.Last(["gone"], exist.Contains));
        Assert.Equal(string.Empty, SheetShelf.Last([], exist.Contains));
    }

    [Fact]
    public void Favorites_toggle_and_what_is_shown_skips_gone_current_and_pinned()
    {
        List<string> favorites = [];
        Assert.True(SheetShelf.Toggle(favorites, "a"));
        Assert.True(SheetShelf.Toggle(favorites, "c"));
        Assert.False(SheetShelf.Toggle(favorites, "c"));
        Assert.Equal(["a"], favorites);

        HashSet<string> exist = ["a", "b", "c", "d", "e", "f"];
        (IReadOnlyList<string> pinned, IReadOnlyList<string> last) = SheetShelf.Shown(["a", "gone"], ["b", "a", "gone", "c", "d", "e", "f"], exist.Contains, current: "c", recentShown: 3);
        Assert.Equal(["a"], pinned);
        Assert.Equal(["b", "d", "e"], last);
    }
}
