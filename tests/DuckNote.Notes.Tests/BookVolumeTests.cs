using DuckNote.Desktop.Notes;
using MacNotebook = DuckNote.Desktop.Notes.Notebook;
using Sheet = DuckNote.Desktop.Notes.Sheet;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Tests;

/// <summary>I libri della nota in memoria (il Notebook del Mac; il Book di Windows fa lo stesso).</summary>
public sealed class MacNotebookTests
{
    private static MacNotebook Two(out NoteVolume first, out NoteVolume second)
    {
        MacNotebook book = MacNotebook.Of(SheetDoc.Blank());
        first = book.Volumes[0];
        (second, _) = book.AddVolume("Casa");
        return book;
    }

    [Fact]
    public void A_new_page_goes_to_the_end_of_its_book()
    {
        MacNotebook book = Two(out NoteVolume first, out NoteVolume second);
        Sheet added = book.Add(first);

        Assert.Equal(first.Id, added.VolumeId);
        Assert.Equal(1, book.Sheets.ToList().IndexOf(added));
        Assert.Equal(2, book.SheetsOf(first).Count());
        Assert.Single(book.SheetsOf(second));
    }

    [Fact]
    public void The_only_page_of_a_book_can_go_and_a_blank_one_takes_its_place()
    {
        MacNotebook book = Two(out NoteVolume first, out NoteVolume second);
        Sheet lone = book.SheetsOf(second).Single();
        lone.Name = "Rete ufficio";

        // spostata: nel libro di prima resta una pagina bianca
        Assert.True(book.MoveTo(lone, first));
        Assert.Equal(first.Id, lone.VolumeId);
        Sheet blank = book.SheetsOf(second).Single();
        Assert.NotSame(lone, blank);
        Assert.Equal((string.Empty, string.Empty), (blank.Name, blank.Text.Trim()));

        // eliminata: idem, nello stesso posto
        blank.Name = "Un'altra";
        Assert.True(book.Remove(blank));
        Sheet next = book.SheetsOf(second).Single();
        Assert.Equal(string.Empty, next.Name);
        Assert.False(book.Remove(blank));

        Assert.Equal([next], book.RemoveVolume(second));
        Assert.Single(book.Volumes);
        Assert.Empty(book.RemoveVolume(first));
        Assert.Single(book.Volumes);
    }

    [Fact]
    public void A_page_moves_to_the_end_of_another_book()
    {
        MacNotebook book = Two(out NoteVolume first, out NoteVolume second);
        Sheet moving = book.Add(first);

        Assert.True(book.MoveTo(moving, second));
        Assert.Equal(second.Id, moving.VolumeId);
        Assert.Same(moving, book.Sheets[^1]);
        Assert.False(book.MoveTo(moving, second));
    }

    [Fact]
    public void A_dragged_book_takes_its_pages_along()
    {
        MacNotebook book = Two(out NoteVolume first, out NoteVolume second);
        (NoteVolume third, Sheet lab) = book.AddVolume("Laboratorio");
        Sheet router = book.Add(first);
        Sheet[] firsts = [.. book.SheetsOf(first)];

        Assert.True(book.MoveVolume(first, 2));
        Assert.Equal([second, third, first], book.Volumes);
        Assert.Equal([.. book.SheetsOf(second), lab, .. firsts], book.Sheets);
        Assert.Same(router, book.Sheets[^1]);

        Assert.True(book.MoveVolume(first, 0));
        Assert.Equal([first, second, third], book.Volumes);
        Assert.False(book.MoveVolume(first, 0));
        Assert.True(book.MoveVolume(third, 0));
        Assert.Equal([third, first, second], book.Volumes);
        Assert.False(book.MoveVolume(second, 99));
    }

    [Fact]
    public void A_dragged_page_takes_its_place_in_its_book()
    {
        MacNotebook book = Two(out NoteVolume first, out NoteVolume second);
        Sheet a = book.SheetsOf(first).Single();
        Sheet b = book.Add(first);
        Sheet c = book.Add(first);
        Sheet lone = book.SheetsOf(second).Single();

        Assert.True(book.MovePage(c, first, 0));
        Assert.Equal([c, a, b], book.SheetsOf(first));
        Assert.False(book.MovePage(c, first, 0));

        Assert.True(book.MovePage(c, first, 2));
        Assert.Equal([a, b, c], book.SheetsOf(first));
        Assert.True(book.MovePage(a, first, 99));
        Assert.Equal([b, c, a], book.SheetsOf(first));

        // le pagine restano in ordine di libro: prima il primo, poi il secondo
        Assert.Equal([b, c, a, lone], book.Sheets);
    }

    [Fact]
    public void A_dragged_page_goes_into_another_book_where_it_is_dropped()
    {
        MacNotebook book = Two(out NoteVolume first, out NoteVolume second);
        Sheet a = book.SheetsOf(first).Single();
        Sheet b = book.Add(first);
        Sheet lone = book.SheetsOf(second).Single();
        Sheet more = book.Add(second);

        Assert.True(book.MovePage(b, second, 1));
        Assert.Equal(second.Id, b.VolumeId);
        Assert.Equal([lone, b, more], book.SheetsOf(second));
        Assert.Equal([a], book.SheetsOf(first));

        // anche l'unica pagina di un libro si sposta: al suo posto ne resta una bianca
        Assert.True(book.MovePage(a, second, 0));
        Assert.Equal([a, lone, b, more], book.SheetsOf(second));
        Sheet blank = book.SheetsOf(first).Single();
        Assert.Equal(string.Empty, blank.Name);

        Assert.True(book.MovePage(more, first, 0));
        Assert.Equal([more, blank], book.SheetsOf(first));
        Assert.Equal([more, blank, a, lone, b], book.Sheets);
    }

    [Fact]
    public void The_order_of_the_pages_survives_a_save()
    {
        MacNotebook book = Two(out NoteVolume first, out NoteVolume second);
        Sheet a = book.SheetsOf(first).Single();
        a.Name = "Router";
        Sheet b = book.Add(first);
        b.Name = "Switch";
        Sheet c = book.Add(second);
        c.Name = "NAS";
        book.MovePage(b, first, 0);
        book.MovePage(c, first, 1);

        MacNotebook again = MacNotebook.Load(NoteArchive.Load(book.Save()))!;

        Assert.Equal(["Switch", "NAS", "Router"], again.SheetsOf(again.Volumes[0]).Select(sheet => sheet.Title));
        Assert.Equal(book.Sheets.Select(sheet => sheet.Id), again.Sheets.Select(sheet => sheet.Id));
    }

    [Fact]
    public void The_order_of_the_books_survives_a_save()
    {
        MacNotebook book = Two(out NoteVolume first, out NoteVolume second);
        first.Name = "Rete";
        book.MoveVolume(second, 0);

        MacNotebook again = MacNotebook.Load(NoteArchive.Load(book.Save()))!;

        Assert.Equal(["Casa", "Rete"], again.Volumes.Select(volume => volume.Title));
        Assert.Equal(book.Sheets.Select(sheet => sheet.Id), again.Sheets.Select(sheet => sheet.Id));
    }

    [Fact]
    public void Books_and_their_pages_survive_a_save()
    {
        MacNotebook book = Two(out NoteVolume first, out NoteVolume second);
        first.Name = "Rete";
        Sheet router = book.Add(first);
        router.Name = "Router";

        MacNotebook again = MacNotebook.Load(NoteArchive.Load(book.Save()))!;

        Assert.Equal(["Rete", "Casa"], again.Volumes.Select(volume => volume.Title));
        Assert.Equal(book.Sheets.Select(sheet => (sheet.Id, sheet.VolumeId)), again.Sheets.Select(sheet => (sheet.Id, sheet.VolumeId)));
        Assert.Equal("Router", again.ById(router.Id)!.Name);
    }
}
