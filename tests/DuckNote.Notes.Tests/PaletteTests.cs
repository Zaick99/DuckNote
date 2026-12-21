using DuckNote.Notes.Search;

namespace DuckNote.Notes.Tests;

public sealed class PaletteTests
{
    private static PaletteIndex Sample()
    {
        PaletteIndex index = new();
        index.Add(new PaletteEntry(PaletteKind.Command, "Nuovo foglio", "Ctrl+N", string.Empty, "new-sheet"));
        index.Add(new PaletteEntry(PaletteKind.Sheet, "Stampanti", "Ufficio", "Il toner della stampante del primo piano è finito. Ordinare il nero.", "s1"));
        index.Add(new PaletteEntry(PaletteKind.Sheet, "Toner e carta", "Ufficio", "Scorte", "s2"));
        index.Add(new PaletteEntry(PaletteKind.Device, "Stampante piano 1", "Stampante · 10.0.0.40 · Casa", string.Empty, "n1", "m1"));
        index.Add(new PaletteEntry(PaletteKind.Item, "Ordinare il toner", "Da fare · 22/12/2026", string.Empty, "e1", "2026-12-22"));
        index.Add(new PaletteEntry(PaletteKind.Host, "10.0.0.40", "stampante.example.local · attivo", string.Empty, "10.0.0.40"));
        return index;
    }

    [Fact]
    public void One_word_finds_it_everywhere_grouped_and_best_first()
    {
        IReadOnlyList<PaletteHit> hits = Sample().Find("toner");

        Assert.Equal(["Toner e carta", "Stampanti", "Ordinare il toner"], hits.Select(hit => hit.Entry.Title));
        Assert.Equal([PaletteKind.Sheet, PaletteKind.Sheet, PaletteKind.Item], hits.Select(hit => hit.Entry.Kind));
        // trovato nel corpo: il pezzo di testo attorno
        Assert.Equal("Il toner della stampante del primo piano è finito. Ordinare il nero.", hits[1].Snippet);
        Assert.Equal(string.Empty, hits[0].Snippet);
    }

    [Fact]
    public void All_words_count_without_case_or_accents()
    {
        IReadOnlyList<PaletteHit> hits = Sample().Find("STAMPANTE 10.0.0.40");
        Assert.Equal(["Stampante piano 1", "10.0.0.40"], hits.Select(hit => hit.Entry.Title));

        Assert.Single(Sample().Find("piano finito"));
        Assert.Single(Sample().Find("FINITO e"), hit => hit.Entry.Target == "s1");
        Assert.Equal("e", PaletteIndex.Fold("È"));
    }

    [Fact]
    public void No_words_show_the_commands_and_a_cleared_index_finds_nothing()
    {
        PaletteIndex index = Sample();
        Assert.Equal(["Nuovo foglio"], index.Find("  ").Select(hit => hit.Entry.Title));
        Assert.Empty(index.Find("nessuna parola così"));

        index.Clear();
        Assert.Equal(0, index.Count);
        Assert.Empty(index.Find("toner"));
    }

    [Fact]
    public void The_snippet_stays_on_one_line_with_dots()
    {
        string body = "prima riga\n" + new string('x', 80) + " il router di casa ha perso la linea alle tre di notte e non si e' piu' ripreso da solo, serve riavviarlo";
        string snippet = PaletteIndex.Snippet(body, body.IndexOf("router", StringComparison.Ordinal), 6);
        Assert.StartsWith("…", snippet, StringComparison.Ordinal);
        Assert.EndsWith("…", snippet, StringComparison.Ordinal);
        Assert.Contains("router di casa", snippet, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', snippet);
    }
}
