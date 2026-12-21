using System.IO.Compression;
using System.Text;
using DuckNote.Notes.Code;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Tests;

public sealed class BookMarkdownTests
{
    private static readonly byte[] Png = [0x89, (byte)'P', (byte)'N', (byte)'G', 13, 10, 26, 10, 0, 0, 0, 13];

    private static NoteArchive Sample(out InsetAddress picture)
    {
        picture = InsetAddress.Fresh(InsetKind.Picture);
        InsetAddress drawing = InsetAddress.Fresh(InsetKind.Drawing);

        SheetDoc nas = new();
        nas.Blocks.Add(SheetLine.Of(LineKind.Heading1, "NAS di casa"));
        nas.Blocks.Add(new SheetLine(LineKind.Text, [new TextPiece("Disco "), new TextPiece("pieno", TextMarks.Bold), new TextPiece(" al 90% *davvero*")]));
        nas.Blocks.Add(SheetLine.Of(LineKind.Todo, "cambiare il disco"));
        nas.Blocks.Add(new SheetLine(LineKind.Todo, [new TextPiece("backup fatto")], Done: true));
        nas.Blocks.Add(new SheetTable([
            [[SheetLine.Of(LineKind.Text, "Host")], [SheetLine.Of(LineKind.Text, "Stato")]],
            [[SheetLine.Of(LineKind.Text, "10.0.0.5")], [SheetLine.Of(LineKind.Text, "su | giù")]]
        ]));
        nas.Blocks.Add(new SheetLine(LineKind.Code, [new TextPiece("Get-Disk"), new BreakPiece(), new TextPiece("Get-Volume")], Code: new CodeHead("powershell", "Dischi")));
        nas.Blocks.Add(new SheetLine(LineKind.Text, [new InsetPiece(picture), new InsetPiece(drawing)]));
        nas.Blocks.Add(new SheetLine(LineKind.Text, [
            new TextPiece("vedi lo switch", Link: SheetLinks.ToSheet("pagsw")),
            new TextPiece(" e la TV", Link: SheetLinks.ToSheet("pagtv")),
            new TextPiece(" e il sito", Link: "https://example.local/doc"),
            new TextPiece(" rosso", Colour: "Red")]));

        NoteArchive archive = new();
        archive.Volumes.Add(new ArchivedVolume("vrete", "Rete"));
        archive.Volumes.Add(new ArchivedVolume("vcasa", "Casa"));
        archive.Pages.Add(new ArchivedPage("pagnas", "NAS", SheetXaml.Write(nas), "vrete"));
        archive.Pages.Add(new ArchivedPage("pagsw", "Switch: piano 1", SheetXaml.Write(SheetDoc.Blank()), "vrete"));
        archive.Pages.Add(new ArchivedPage("pagtv", "TV", SheetXaml.Write(SheetDoc.Blank()), "vcasa"));
        archive.Insets[picture.Entry] = Png;
        archive.Insets[drawing.Entry] = Encoding.UTF8.GetBytes("{\"v\":1,\"strokes\":[{\"c\":\"Red\",\"w\":2,\"p\":[10,10,40,30]}]}");
        return archive;
    }

    [Fact]
    public void A_book_becomes_markdown_with_its_attachments_and_only_its_own_sheets()
    {
        NoteArchive archive = Sample(out InsetAddress picture);
        MarkdownExport export = BookMarkdown.Export(archive, "vrete");

        Assert.Equal("Rete", export.Folder);
        Assert.Equal(2, export.Sheets);
        Assert.DoesNotContain(export.Files.Keys, path => path.Contains("TV", StringComparison.Ordinal));

        string md = Encoding.UTF8.GetString(export.Files["Rete/NAS.md"]);
        Assert.StartsWith("# NAS di casa\n", md, StringComparison.Ordinal);
        Assert.Contains("Disco **pieno** al 90% \\*davvero\\*", md, StringComparison.Ordinal);
        Assert.Contains("- [ ] cambiare il disco\n- [x] backup fatto", md, StringComparison.Ordinal);
        Assert.Contains("| Host | Stato |\n| --- | --- |\n| 10.0.0.5 | su \\| giù |", md, StringComparison.Ordinal);
        Assert.Contains("*Dischi*\n\n```powershell\nGet-Disk\nGet-Volume\n```", md, StringComparison.Ordinal);
        Assert.Contains($"![Immagine](allegati/{picture.Id}.png)", md, StringComparison.Ordinal);
        Assert.Contains("![Disegno](allegati/", md, StringComparison.Ordinal);
        // un foglio dello stesso libro e' un collegamento al suo file; uno di un altro libro resta testo
        Assert.Contains("[vedi lo switch](Switch-%20piano%201.md)", md, StringComparison.Ordinal);
        Assert.Contains(" e la TV", md, StringComparison.Ordinal);
        Assert.DoesNotContain("pagtv", md, StringComparison.Ordinal);
        Assert.Contains("[e il sito](<https://example.local/doc>)", md, StringComparison.Ordinal);

        Assert.Equal("png", BookMarkdown.PictureType(Png));
        Assert.Equal(Png, export.Files[$"Rete/allegati/{picture.Id}.png"]);
        string svg = Encoding.UTF8.GetString(export.Files.Single(pair => pair.Key.EndsWith(".svg", StringComparison.Ordinal)).Value);
        Assert.Contains("<polyline", svg, StringComparison.Ordinal);
        Assert.Contains("points=\"10,10 40,30\"", svg, StringComparison.Ordinal);

        // il riepilogo dice cosa non si e' tradotto bene
        Assert.Contains(export.Notes, note => note.Contains("altro libro", StringComparison.Ordinal));
        Assert.Contains(export.Notes, note => note.Contains("colori", StringComparison.Ordinal));
        string readme = Encoding.UTF8.GetString(export.Files["Rete/README.md"]);
        Assert.Contains("- [NAS](NAS.md)", readme, StringComparison.Ordinal);
        Assert.Contains("## Conversioni da controllare", readme, StringComparison.Ordinal);

        // nello zip, le stesse cartelle
        using ZipArchive zip = new(new MemoryStream(BookMarkdown.Zip(export)));
        Assert.Contains(zip.Entries, entry => entry.FullName == "Rete/NAS.md");
        Assert.Contains(zip.Entries, entry => entry.FullName == $"Rete/allegati/{picture.Id}.png");
    }

    [Fact]
    public void File_names_are_safe_and_unique()
    {
        Assert.Equal("Switch- piano 1", BookMarkdown.FileName("Switch: piano 1"));
        Assert.Equal("Senza titolo", BookMarkdown.FileName(" .. "));
        Assert.Equal("a-b", BookMarkdown.FileName("a/b"));

        NoteArchive archive = new();
        archive.Volumes.Add(new ArchivedVolume("v1", "Libro"));
        archive.Pages.Add(new ArchivedPage("p1", "Note", SheetXaml.Write(SheetDoc.Blank()), "v1"));
        archive.Pages.Add(new ArchivedPage("p2", "Note", SheetXaml.Write(SheetDoc.Blank()), "v1"));
        MarkdownExport export = BookMarkdown.Export(archive, "v1");
        Assert.Contains("Libro/Note.md", export.Files.Keys);
        Assert.Contains("Libro/Note (2).md", export.Files.Keys);
    }
}
