using System.Diagnostics;
using DuckNote.Notes.Outline;
using DuckNote.Notes.Search;

namespace DuckNote.Notes.Tests;

/// <summary>Le due ricerche (barra laterale e palette) rispondono allo stesso modo.</summary>
public sealed class WordSearchTests
{
    private static readonly OutlineVolume[] Shelf =
    [
        new("v1", "Fornitori", [
            new("p1", "Contatti", [new("Centralino", 1, 1)], "Contatti\nCentralino\nTelefonica Rossi, manutentore del centralino\nPasserà venerdì"),
            new("p2", "Contratti", [], "Assistenza stampanti fino a giugno")]),
        new("v2", "Casa", [new("p3", "Router", [], "Il router sta a 192.168.1.1, la stampante a 192.168.1.40")])
    ];

    private static string[] Side(string query) =>
        [.. OutlineTree.Build(Shelf, null, query, new Dictionary<string, bool>()).Where(row => row.IsPage).Select(row => row.PageId)];

    private static string[] Palette(string query)
    {
        PaletteIndex index = new();

        foreach (OutlineVolume volume in Shelf)
        {
            foreach (OutlinePage page in volume.Pages)
            {
                index.Add(new PaletteEntry(PaletteKind.Sheet, page.Title, volume.Title, page.Body, page.Id));
            }
        }

        return [.. index.Find(query).Select(hit => hit.Entry.Target).Order()];
    }

    [Theory]
    [InlineData("telefonica", "p1")]
    [InlineData("rossi manutentore", "p1")]
    [InlineData("MANUTENTORE   rossi", "p1")]
    [InlineData("venerdi", "p1")]
    [InlineData("contatti rossi", "p1")]           // una parola nel nome, una nel testo
    [InlineData("casa stampante", "p3")]           // una nel nome del libro
    [InlineData("192.168.1.40", "p3")]
    // niente di uguale: quello che somiglia
    [InlineData("telefonia", "p1")]
    [InlineData("telefonia rosi", "p1")]
    [InlineData("ruoter", "p3")]
    [InlineData("asistenza", "p2")]
    // indirizzi, parole corte e parole lontane non si indovinano
    [InlineData("192.168.1.41", null)]
    [InlineData("rosso scuro", null)]
    [InlineData("xyz", null)]
    [InlineData("ferrovia", null)]
    public void Both_searches_find_the_same_pages(string query, string? page)
    {
        string[] expected = page is null ? [] : [page];
        Assert.Equal(expected, Side(query));
        Assert.Equal(expected, Palette(query));
    }

    [Fact]
    public void Close_words_are_said_to_be_close_and_only_when_nothing_is_equal()
    {
        IReadOnlyList<OutlineRow> near = OutlineTree.Build(Shelf, null, "telefonia", new Dictionary<string, bool>());
        Assert.All(near, row => Assert.True(row.Near));
        Assert.Equal("Telefonica Rossi, manutentore del centralino", near.Single(row => row.IsPage).Preview);

        IReadOnlyList<OutlineRow> equal = OutlineTree.Build(Shelf, null, "stampante", new Dictionary<string, bool>());
        // «stampanti» somiglia, ma «stampante» c'è: basta quella
        Assert.Equal("p3", Assert.Single(equal, row => row.IsPage).PageId);
        Assert.All(equal, row => Assert.False(row.Near));
    }

    [Theory]
    [InlineData("rossi manutentore", "manutentore")]
    [InlineData("rossi, manutentore", "Rossi, manutentore")]
    [InlineData("VENERDI", "venerdì")]
    [InlineData("telefonia", "Telefonica")]
    [InlineData("contatti rossi", "Contatti")]
    [InlineData("fornitori", "")]
    [InlineData("  ", "")]
    public void The_word_to_show_in_the_page_is_the_one_written_there(string query, string term) =>
        Assert.Equal(term, WordSearch.Term(Shelf[0].Pages[0].Body, query));

    [Fact]
    public void A_heading_is_found_with_its_words_in_any_order_and_closed_pages_say_how_many()
    {
        OutlineVolume book = new("v", "Libro", [new("p", "Pagina", [new("Backup del server", 1, 0)], "Backup del server\nil server, poi il server ancora")]);
        IReadOnlyList<OutlineRow> rows = OutlineTree.Build([book], null, "server backup", new Dictionary<string, bool>());
        Assert.Equal(["Libro", "Pagina", "Backup del server"], rows.Select(row => row.Title));

        rows = OutlineTree.Build([book], null, "server ancora", new Dictionary<string, bool>());
        Assert.Equal(4, rows.Single(row => row.IsPage).Hits);
    }

    [Fact]
    public void A_big_note_is_searched_while_typing()
    {
        string line = string.Join(' ', Enumerable.Range(0, 40).Select(i => "parola" + (char)('a' + (i % 26)) + " serverfarm-" + i)) + "\n";
        OutlineVolume book = new("v", "Libro", [.. Enumerable.Range(0, 200).Select(i => new OutlinePage("p" + i, "Pagina " + i, [], string.Concat(Enumerable.Repeat(line, 20))))]);
        Stopwatch clock = Stopwatch.StartNew();
        Assert.Empty(OutlineTree.Build([book], null, "quadrifoglio serverfram", new Dictionary<string, bool>()));
        Assert.True(clock.ElapsedMilliseconds < 2500, $"{clock.ElapsedMilliseconds} ms");
    }
}
