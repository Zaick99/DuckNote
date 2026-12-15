using System.Text;
using System.Text.Json.Nodes;
using DuckNote.Notes.Code;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Tests;

/// <summary>
/// La testa di un blocco di codice (lingua scelta, nome dello script, chiuso) nel file della
/// nota e nell'editor del Mac: ci va solo se serve, e torna indietro identica.
/// </summary>
public class CodeHeadTests
{
    private const string Mono = "SF Mono, Cascadia Mono, Consolas, Menlo, Courier New";

    private static string Sheet(string paragraph) =>
        "<Section xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\" xml:space=\"preserve\">" + paragraph + "</Section>";

    private static string CodeParagraph(string inlines) =>
        "<Paragraph Margin=\"0,0,0,0\" Background=\"#FFF1F1F3\" Foreground=\"#FFB4009E\" FontFamily=\"" + Mono + "\" Padding=\"12,8,12,8\">" +
        inlines + "</Paragraph>";

    private static SheetLine Only(SheetDoc doc) => Assert.Single(doc.Blocks.OfType<SheetLine>());

    private static SheetDoc Of(params SheetLine[] lines)
    {
        SheetDoc doc = new();
        doc.Blocks.AddRange(lines);
        return doc;
    }

    private static SheetLine Code(string text, CodeHead? head) => SheetLine.Of(LineKind.Code, text) with { Code = head };

    [Fact]
    public void A_block_without_choices_writes_no_head_and_reads_none()
    {
        string xaml = Encoding.UTF8.GetString(SheetXaml.Write(Of(Code("echo ciao", new CodeHead()))));

        Assert.DoesNotContain("Hyperlink", xaml, StringComparison.Ordinal);
        Assert.Null(Only(SheetXaml.Read(Encoding.UTF8.GetBytes(xaml))).Code);
    }

    [Fact]
    public void Language_name_and_folding_go_into_the_file_and_come_back()
    {
        CodeHead head = new("python", "backup notturno.py", Folded: true);
        byte[] file = SheetXaml.Write(Of(Code("import os\nprint(os.getcwd())", head)));
        string xaml = Encoding.UTF8.GetString(file);

        // una versione di prima vede il nome sopra il codice
        Assert.Contains(">backup notturno.py</Run></Hyperlink><LineBreak />", xaml, StringComparison.Ordinal);

        SheetLine line = Only(SheetXaml.Read(file));
        Assert.Equal(head, line.Code);
        Assert.Equal("import os\nprint(os.getcwd())", line.Text);
    }

    [Fact]
    public void The_head_saved_by_wpf_with_its_dress_is_read_and_taken_out_of_the_code()
    {
        string paragraph = CodeParagraph(
            "<Hyperlink NavigateUri=\"ducknote://codice/?l=ps1&amp;n=Pulizia%20log\" TextDecorations=\"Underline\" Foreground=\"#FF2E6BE6\">" +
            "<Run FontFamily=\"Consolas\">Pulizia log</Run></Hyperlink><LineBreak />" +
            "<Run Foreground=\"#FF2E6BE6\">Get-ChildItem</Run><Run> -Path C:\\Temp</Run>");

        SheetLine line = Only(SheetXaml.Read(Encoding.UTF8.GetBytes(Sheet(paragraph))));

        Assert.Equal(new CodeHead("powershell", "Pulizia log"), line.Code);
        Assert.Equal("Get-ChildItem -Path C:\\Temp", line.Text);
    }

    [Fact]
    public void A_real_link_on_the_first_line_stays_code()
    {
        string paragraph = CodeParagraph(
            "<Hyperlink NavigateUri=\"https://example.com/\"><Run>https://example.com/</Run></Hyperlink><LineBreak /><Run>curl -I</Run>");

        SheetLine line = Only(SheetXaml.Read(Encoding.UTF8.GetBytes(Sheet(paragraph))));

        Assert.Null(line.Code);
        Assert.Equal("https://example.com/\ncurl -I", line.Text);
    }

    [Fact]
    public void Odd_characters_in_the_name_survive_the_address_and_the_file()
    {
        string name = "a & b = \"c\" <d> #1 ?x 100% 🦆";
        CodeHead head = new("bash", name);

        Assert.Equal(head, CodeHead.Parse(head.ToUri()));
        Assert.Equal(head, CodeHead.Parse(head.ToUri().AbsoluteUri));
        Assert.Equal(head, Only(SheetXaml.Read(SheetXaml.Write(Of(Code("ls", head))))).Code);
    }

    [Fact]
    public void The_editor_gets_the_head_as_attributes_and_gives_it_back()
    {
        SheetDoc doc = Of(Code("SELECT 1;", new CodeHead("sql", "conta")), Code("x", null));
        JsonObject json = SheetJson.ToJson(doc);
        JsonNode first = json["content"]![0]!;

        Assert.Equal("sql", (string?)first["attrs"]!["language"]);
        Assert.Equal("conta", (string?)first["attrs"]!["name"]);
        Assert.False((bool)first["attrs"]!["folded"]!);
        Assert.Equal("", (string?)json["content"]![1]!["attrs"]!["language"]);

        SheetDoc back = SheetJson.FromJson(JsonNode.Parse(json.ToJsonString()));
        SheetLine[] lines = [.. back.Blocks.OfType<SheetLine>()];
        Assert.Equal(new CodeHead("sql", "conta"), lines[0].Code);
        Assert.Null(lines[1].Code);
    }

    [Fact]
    public void An_unknown_language_is_automatic_and_aliases_get_their_proper_name()
    {
        Assert.Equal("", new CodeHead("cobol").Tidy().Language);
        Assert.Equal("powershell", new CodeHead("PS1").Tidy().Language);
        Assert.Equal("yaml", CodeHead.Parse("ducknote://codice/?l=yml")!.Language);
        Assert.Equal("text", CodeHead.Parse("ducknote://codice/?l=testo")!.Language);
        Assert.Null(CodeHead.Parse("ducknote://riquadro/aaaaaaaa?t=immagine"));
        Assert.Null(CodeHead.Parse("https://example.com/?l=python"));
    }

    [Fact]
    public void The_name_stays_on_one_line_and_not_too_long()
    {
        Assert.Equal("primo secondo", CodeHead.TidyName("  primo\r\n\tsecondo  "));
        Assert.Equal(CodeHead.MostName, CodeHead.TidyName(new string('x', 500)).Length);
        Assert.Equal("", CodeHead.TidyName(" \n "));
    }

    [Fact]
    public void The_label_is_the_name_or_the_language_or_just_code()
    {
        Assert.Equal("deploy.sh", new CodeHead("bash", "deploy.sh").Label);
        Assert.Equal("Bash", new CodeHead("bash").Label);
        Assert.Equal("Codice", new CodeHead(Folded: true).Label);
    }

    [Fact]
    public void A_folded_block_keeps_all_its_code_in_the_file()
    {
        SheetLine line = Only(SheetXaml.Read(SheetXaml.Write(Of(Code("uno\ndue\ntre", new CodeHead(Folded: true))))));

        Assert.True(line.Code!.Folded);
        Assert.Equal("uno\ndue\ntre", line.Text);
    }
}
