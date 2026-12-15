using System.Text;
using System.Xml.Linq;
using DuckNote.Notes.Code;
using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Tests;

/// <summary>
/// Il salvataggio della versione WPF: la testa del blocco di codice, che nell'editor aperto sta
/// fuori dal testo, torna nel file come la scrive (e la legge) anche il Mac; il vestito
/// dell'editor (spazio per la barra, codice chiuso ridotto a niente) non arriva su disco.
/// </summary>
public class CodeXamlTests
{
    private const string Ns = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
    private const string Mono = "SF Mono, Cascadia Mono, Consolas, Menlo, Courier New";

    // come lo scrive TextRange.Save: una Section con xml:space, i paragrafi uno dopo l'altro
    private static byte[] Saved(params string[] paragraphs) => Encoding.UTF8.GetBytes(
        $"<Section xmlns=\"{Ns}\" xml:space=\"preserve\" TextAlignment=\"Left\" LineHeight=\"21\" FontSize=\"13.5\">" +
        string.Concat(paragraphs) + "</Section>");

    private static string Code(string inlines, string extra = "") =>
        $"<Paragraph Margin=\"0,0,0,0\" Background=\"#FFF1F1F3\" Foreground=\"#FF24292F\" FontFamily=\"{Mono}\" Padding=\"12,37,12,9\"{extra}>{inlines}</Paragraph>";

    private static string Text(string text) => $"<Paragraph Margin=\"0,0,0,0\"><Run>{text}</Run></Paragraph>";

    private static XElement[] Paragraphs(byte[] xaml) =>
        [.. XDocument.Parse(Encoding.UTF8.GetString(xaml).TrimStart('﻿')).Root!.Descendants(XName.Get("Paragraph", Ns))];

    private static SheetLine[] Lines(byte[] xaml) => [.. SheetXaml.Read(xaml).Blocks.OfType<SheetLine>()];

    [Fact]
    public void The_head_goes_on_its_own_block_and_the_mac_reads_it_back()
    {
        byte[] xaml = Saved(
            Code("<Run Foreground=\"#FF8250DF\">echo</Run><Run> ciao</Run>"),
            Text("in mezzo"),
            Code("<Run>SELECT 1</Run>"));

        byte[] wrapped = CodeXaml.Wrap(xaml, [new CodeHead("bash", "saluto.sh"), new CodeHead()]);

        SheetLine[] lines = Lines(wrapped);
        Assert.Equal(3, lines.Length);
        Assert.Equal(new CodeHead("bash", "saluto.sh"), lines[0].Code);
        Assert.Equal("echo ciao", SheetText(lines[0]));
        Assert.Null(lines[2].Code);
        Assert.Equal("SELECT 1", SheetText(lines[2]));

        XElement first = Paragraphs(wrapped)[0];
        XElement link = Assert.IsType<XElement>(first.FirstNode);
        Assert.Equal("Hyperlink", link.Name.LocalName);
        Assert.Equal("saluto.sh", link.Value);
        Assert.Equal("LineBreak", ((XElement)link.NextNode!).Name.LocalName);
    }

    private static string SheetText(SheetLine line) => string.Concat(line.Pieces.OfType<TextPiece>().Select(piece => piece.Text));

    [Fact]
    public void A_folded_block_is_written_full_size_with_its_ink_and_the_fold_in_the_head()
    {
        byte[] xaml = Saved(Code(
            "<Run>Get-Process</Run><LineBreak /><Run>exit</Run>",
            " Foreground=\"#00FFFFFF\" FontSize=\"0.1\" LineHeight=\"0.01\" LineStackingStrategy=\"BlockLineHeight\""));

        // l'attributo Foreground ripetuto non e' XML valido: lo si toglie dalla prova
        xaml = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(xaml).Replace(" Foreground=\"#FF24292F\"", "", StringComparison.Ordinal));

        byte[] wrapped = CodeXaml.Wrap(xaml, [new CodeHead("", "processi.ps1", Folded: true)]);
        XElement block = Paragraphs(wrapped)[0];

        Assert.Equal(CodeXaml.Padding, (string?)block.Attribute("Padding"));
        Assert.Null(block.Attribute("FontSize"));
        Assert.Null(block.Attribute("LineHeight"));
        Assert.Null(block.Attribute("LineStackingStrategy"));
        Assert.Null(block.Attribute("Foreground"));
        Assert.NotNull(block.Attribute("Background"));

        SheetLine line = Assert.Single(Lines(wrapped));
        Assert.Equal(new CodeHead("", "processi.ps1", true), line.Code);
        Assert.Equal("Get-Process\nexit", SheetText(line));
    }

    [Fact]
    public void Every_block_gets_the_usual_padding_even_without_heads()
    {
        byte[] wrapped = CodeXaml.Wrap(Saved(Code("<Run>ls</Run>"), Code("<Run>pwd</Run>")), null);

        Assert.All(Paragraphs(wrapped), block => Assert.Equal(CodeXaml.Padding, (string?)block.Attribute("Padding")));
        Assert.DoesNotContain("Hyperlink", Encoding.UTF8.GetString(wrapped), StringComparison.Ordinal);
    }

    [Fact]
    public void When_the_blocks_do_not_match_the_heads_no_name_lands_on_the_wrong_block()
    {
        byte[] wrapped = CodeXaml.Wrap(Saved(Code("<Run>ls</Run>"), Code("<Run>pwd</Run>")), [new CodeHead("", "uno.sh")]);

        Assert.All(Lines(wrapped), line => Assert.Null(line.Code));
        Assert.All(Paragraphs(wrapped), block => Assert.Equal(CodeXaml.Padding, (string?)block.Attribute("Padding")));
    }

    [Fact]
    public void A_block_that_still_has_its_head_link_does_not_get_a_second_one()
    {
        CodeHead head = new("python", "backup.py");
        string link = $"<Hyperlink NavigateUri=\"{System.Security.SecurityElement.Escape(head.ToUri().AbsoluteUri)}\"><Run>backup.py</Run></Hyperlink><LineBreak />";

        byte[] wrapped = CodeXaml.Wrap(Saved(Code(link + "<Run>print(1)</Run>")), [head]);

        Assert.Single(Paragraphs(wrapped)[0].Elements(XName.Get("Hyperlink", Ns)));
        Assert.Equal("print(1)", SheetText(Assert.Single(Lines(wrapped))));
    }

    [Fact]
    public void Names_with_markup_characters_and_emoji_survive_the_trip()
    {
        const string Name = "a<b> & \"c\" 'd' 🦆.sh";
        byte[] wrapped = CodeXaml.Wrap(Saved(Code("<Run>true</Run>")), [new CodeHead("bash", Name)]);

        Assert.Equal(new CodeHead("bash", Name), Assert.Single(Lines(wrapped)).Code);
    }

    [Fact]
    public void Tables_lists_and_plain_rows_are_left_alone_and_blocks_inside_them_count_in_order()
    {
        byte[] xaml = Saved(
            Text("prima"),
            $"<Table><TableRowGroup><TableRow><TableCell><Paragraph Margin=\"0,0,0,0\"><Run>cella</Run></Paragraph>{Code("<Run>dir</Run>")}</TableCell></TableRow></TableRowGroup></Table>",
            Code("<Run>ls</Run>"));

        byte[] wrapped = CodeXaml.Wrap(xaml, [new CodeHead("batch", "cella.cmd"), new CodeHead("", "fuori.sh")]);
        XElement[] paragraphs = Paragraphs(wrapped);

        Assert.Equal(4, paragraphs.Length);
        Assert.Null(paragraphs[0].Attribute("Padding"));
        Assert.Null(paragraphs[1].Attribute("Padding"));
        Assert.Equal("cella.cmd", paragraphs[2].Elements(XName.Get("Hyperlink", Ns)).Single().Value);
        Assert.Equal("fuori.sh", paragraphs[3].Elements(XName.Get("Hyperlink", Ns)).Single().Value);
    }

    [Fact]
    public void The_byte_order_mark_stays_as_it_was_and_unreadable_xaml_is_returned_untouched()
    {
        byte[] plain = Saved(Code("<Run>ls</Run>"));
        byte[] marked = [0xEF, 0xBB, 0xBF, .. plain];

        byte[] wrapped = CodeXaml.Wrap(marked, [new CodeHead("", "x.sh")]);
        Assert.Equal([0xEF, 0xBB, 0xBF], wrapped[..3]);
        Assert.NotEqual(0xEF, CodeXaml.Wrap(plain, [new CodeHead("", "x.sh")])[0]);

        byte[] broken = Encoding.UTF8.GetBytes("<Section><Paragraph Background=\"#FFF\">");
        Assert.Same(broken, CodeXaml.Wrap(broken, [new CodeHead("", "x.sh")]));
    }

    [Fact]
    public void A_sheet_without_code_is_not_rewritten()
    {
        byte[] xaml = Saved(Text("solo testo"));

        Assert.Same(xaml, CodeXaml.Wrap(xaml, []));
        Assert.Equal(0, CodeXaml.Count(xaml));
        Assert.Equal(2, CodeXaml.Count(Saved(Code("<Run>a</Run>"), Code("<Run>b</Run>"))));
    }

    [Fact]
    public void Whitespace_inside_code_is_kept_exactly()
    {
        byte[] wrapped = CodeXaml.Wrap(Saved(Code("<Run>    indent\tand  spaces  </Run>")), [new CodeHead("", "s.py")]);

        Assert.Equal("    indent\tand  spaces  ", SheetText(Assert.Single(Lines(wrapped))));
    }
}
