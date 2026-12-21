using System.Text.Json.Nodes;
using DuckNote.Notes.Calendar;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Sheets;
using MacNotebook = DuckNote.Desktop.Notes.Notebook;

namespace DuckNote.Notes.Tests;

public sealed class InterventionTests
{
    private static readonly DateOnly Today = new(2026, 12, 21);

    private static readonly AgendaLink Nas = new(AgendaLink.NodeKind, "10.0.0.5", "m1", "n1", "NAS");

    [Fact]
    public void The_sheet_starts_from_a_template_with_who_when_and_the_four_parts()
    {
        SheetDoc doc = Intervention.Template("NAS", Nas, Today, "Rinnovo del certificato", "Portare il cavo\nChiamare prima");
        List<string> lines = [.. doc.Lines().Select(line => string.Concat(line.Pieces.OfType<TextPiece>().Select(piece => piece.Text)))];

        Assert.Equal("Intervento su NAS", lines[0]);
        Assert.Contains("Data: 21/12/2026", lines);
        Assert.Contains("Apparato: NAS (10.0.0.5)", lines);
        Assert.Contains("Rinnovo del certificato", lines);
        Assert.Contains("Chiamare prima", lines);
        Assert.Equal(["Motivo", "Procedura", "Esito", "Prossimo controllo"],
            doc.Lines().Where(line => line.Kind == LineKind.Heading2).Select(line => ((TextPiece)line.Pieces[0]).Text));
        Assert.Contains(doc.Lines(), line => line.Kind == LineKind.Todo);

        // e' un foglio come gli altri: lo XAML si rilegge uguale
        SheetDoc back = SheetXaml.Read(SheetXaml.Write(doc), out bool readable);
        Assert.True(readable);
        Assert.Equal(doc.Lines().Select(line => line.Kind), back.Lines().Select(line => line.Kind));
        Assert.Equal("NAS · 21/12/2026", Intervention.SheetName("NAS", Today));
    }

    [Fact]
    public void The_item_keeps_its_sheet_by_id_in_the_file()
    {
        AgendaItem item = new() { Id = "e01", Kind = AgendaKinds.Todo, Title = "Intervento su NAS", Date = Today, Link = Nas, Sheet = "abc123def456" };
        JsonObject written = Agenda.WriteItem(item);
        Assert.Equal("abc123def456", written["sheet"]?.GetValue<string>());

        AgendaItem back = Agenda.ReadItem(written)!;
        Assert.Equal("abc123def456", back.Sheet);

        // un id che non e' un id di foglio non si legge
        written["sheet"] = "../fuori";
        Assert.Equal(string.Empty, Agenda.ReadItem(written)!.Sheet);

        Agenda agenda = new();
        agenda.Items.Add(back);
        Assert.Same(back, Intervention.Of(agenda, "abc123def456"));
        Assert.Null(Intervention.Of(agenda, string.Empty));
    }

    [Fact]
    public void A_renamed_device_is_found_with_its_new_name_and_a_removed_one_says_so()
    {
        List<Dictionary<string, string>> devices =
        [
            new() { ["map"] = "m1", ["node"] = "n1", ["name"] = "NAS ufficio", ["host"] = "10.0.0.6" }
        ];

        AgendaLink now = Intervention.Current(Nas, devices)!;
        Assert.Equal("NAS ufficio", now.Shown);
        Assert.Equal("10.0.0.6", now.Host);
        Assert.True(Intervention.Exists(Nas, devices));

        Assert.False(Intervention.Exists(Nas, []));
        Assert.Equal("NAS", Intervention.Current(Nas, [])!.Shown);
        Assert.Equal("intervento", Intervention.Subject(null));
        Assert.Equal("Backup", Intervention.Subject(null, "Backup"));
    }

    [Fact]
    public void Conclude_marks_the_open_time_and_the_strip_says_when()
    {
        AgendaItem once = new() { Id = "e02", Kind = AgendaKinds.Todo, Title = "Intervento su NAS", Date = Today.AddDays(-2), Link = Nas, Sheet = "s1" };
        Assert.Equal(Today.AddDays(-2), Intervention.Pending(once, Today));
        Assert.Equal(Today.AddDays(-2), Intervention.Strip(once, Nas, false, Today).Pending);

        once.Done.Add(once.Date);
        Assert.Null(Intervention.Pending(once, Today));
        InterventionStrip closed = Intervention.Strip(once, Nas, false, Today);
        Assert.Null(closed.Pending);
        Assert.Equal("Concluso il 19/12", closed.Closed);
        Assert.True(closed.IsNode);
        Assert.Equal("Intervento su NAS · 19/12", closed.Item);

        // una voce che si ripete: la prima volta non fatta
        AgendaItem weekly = new() { Id = "e03", Kind = AgendaKinds.Todo, Title = "Backup", Date = Today.AddDays(-14), Repeat = "week" };
        weekly.Done.Add(Today.AddDays(-14));
        Assert.Equal(Today.AddDays(-7), Intervention.Pending(weekly, Today));

        Assert.Contains("Non c", Intervention.Strip(once, Nas, true, Today).DeviceTip);
    }

    [Fact]
    public void The_sheet_goes_into_the_Interventi_book_made_once()
    {
        MacNotebook book = MacNotebook.Of(SheetDoc.Blank());
        int before = book.Volumes.Count;

        var first = book.Insert(Intervention.VolumeName, Intervention.Template("NAS", Nas, Today), Intervention.SheetName("NAS", Today));
        var second = book.Insert(Intervention.VolumeName, Intervention.Template("Switch", null, Today), Intervention.SheetName("Switch", Today));

        Assert.Equal(before + 1, book.Volumes.Count);
        NoteVolume shelf = book.Volumes[^1];
        Assert.Equal("Interventi", shelf.Name);
        Assert.Equal([first.Id, second.Id], book.SheetsOf(shelf).Select(sheet => sheet.Id));
        Assert.True(PageIds.IsValid(first.Id));
    }
}
