using DuckNote.Notes.Calendar;
using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Tests;

public sealed class SheetLinksTests
{
    [Fact]
    public void Internal_links_carry_ids_not_titles()
    {
        Assert.Equal("ducknote://foglio/abc123", SheetLinks.ToSheet("abc123"));
        Assert.Equal("abc123", SheetLinks.SheetOf("ducknote://foglio/abc123"));
        Assert.Equal("e01", SheetLinks.TaskOf("ducknote://attivita/e01"));
        Assert.Null(SheetLinks.SheetOf("ducknote://foglio/../segreti"));
        Assert.Null(SheetLinks.SheetOf("https://example.local/foglio/abc"));
        Assert.Null(SheetLinks.TaskOf("ducknote://foglio/abc123"));
        Assert.Null(SheetLinks.SheetOf(null));
    }

    [Fact]
    public void Cited_by_lists_each_citing_sheet_once_and_broken_links_are_found()
    {
        (string, IEnumerable<string>)[] sheets =
        [
            ("a", ["ducknote://foglio/c", "ducknote://foglio/c", "https://example.local"]),
            ("b", ["ducknote://foglio/c", "ducknote://foglio/b", "ducknote://foglio/gone"]),
            ("c", [])
        ];

        Dictionary<string, List<string>> cited = SheetLinks.CitedBy(sheets);
        Assert.Equal(["a", "b"], cited["c"]);
        Assert.False(cited.ContainsKey("b"));
        Assert.Equal(["b"], cited["gone"]);

        IReadOnlyList<string> broken = SheetLinks.Broken(
            ["ducknote://foglio/c", "ducknote://foglio/gone", "ducknote://attivita/e01", "ducknote://attivita/e02", "https://example.local"],
            id => id is "a" or "b" or "c",
            id => id == "e01");
        Assert.Equal(["ducknote://foglio/gone", "ducknote://attivita/e02"], broken);
    }

    [Fact]
    public void A_row_becomes_a_todo_tied_to_its_sheet_and_is_not_an_intervention()
    {
        DateOnly day = new(2026, 12, 22);
        AgendaItem task = Intervention.RowTask("☐ Cambiare il toner della stampante  ", "s1", day);

        Assert.Equal("Cambiare il toner della stampante", task.Title);
        Assert.Equal(AgendaKinds.Todo, task.Kind);
        Assert.Equal(day, task.Date);
        Assert.True(task.Row);
        Assert.Equal("s1", task.Sheet);
        Assert.Equal("Attività", Intervention.RowTask("☑ ", "s1", day).Title);

        AgendaItem back = Agenda.ReadItem(Agenda.WriteItem(task))!;
        Assert.True(back.Row);
        Assert.Equal("s1", back.Sheet);

        Agenda agenda = new();
        agenda.Items.Add(back);
        Assert.Null(Intervention.Of(agenda, "s1"));

        // una riga senza foglio non e' una riga
        var written = Agenda.WriteItem(new AgendaItem { Id = "e09", Title = "X", Date = day, Row = true });
        Assert.Null(written["row"]);
    }
}
