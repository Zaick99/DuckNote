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
    public void The_only_page_of_a_book_stays_until_the_book_goes()
    {
        MacNotebook book = Two(out NoteVolume first, out NoteVolume second);
        Sheet lone = book.SheetsOf(second).Single();

        Assert.False(book.Remove(lone));
        Assert.False(book.MoveTo(lone, first));
        Assert.Equal(second.Id, lone.VolumeId);

        Assert.Equal([lone], book.RemoveVolume(second));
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
