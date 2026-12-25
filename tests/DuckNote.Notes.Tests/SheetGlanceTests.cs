using System.Text;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Sheets;
using Xunit;

namespace DuckNote.Notes.Tests;

/// <summary>Lo sguardo a un foglio non aperto: deve dire le stesse cose del documento di Windows.</summary>
public sealed class SheetGlanceTests
{
    private static SheetDoc Doc(params SheetBlock[] blocks)
    {
        SheetDoc doc = new();
        doc.Blocks.AddRange(blocks);
        return doc;
    }

    private static SheetGlance Glance(SheetDoc doc) => SheetGlance.Of(SheetXaml.Write(doc))!;

    [Fact]
    public void Text_keeps_the_marks_of_the_lists_as_windows_does()
    {
        SheetGlance glance = Glance(Doc(
            SheetLine.Of(LineKind.Bullet, "switch"),
            SheetLine.Of(LineKind.Number, "first"),
            SheetLine.Of(LineKind.Number, "second"),
            SheetLine.Of(LineKind.Text, "between"),
            SheetLine.Of(LineKind.Number, "again"),
            new SheetLine(LineKind.Todo, [new TextPiece("done")], Done: true),
            SheetLine.Of(LineKind.Todo, "open")));

        Assert.Equal("● switch\n1. first\n2. second\nbetween\n1. again\n☑ done\n☐ open", glance.Text);
    }

    [Fact]
    public void Headings_say_the_row_they_are_in_also_after_a_table()
    {
        SheetTable table = new([[[SheetLine.Of(LineKind.Text, "a")], [SheetLine.Of(LineKind.Text, "b"), SheetLine.Of(LineKind.Text, "c")]]]);
        SheetGlance glance = Glance(Doc(SheetLine.Of(LineKind.Heading1, "Top"), table, SheetLine.Of(LineKind.Heading2, " Below ")));

        Assert.Equal([("Top", 1, 0), ("Below", 2, 4)], glance.Headings.Select(heading => (heading.Text, heading.Level, heading.Index)));
        Assert.Equal("Below", glance.Text.Split('\n')[4].Trim());
    }

    [Fact]
    public void Addresses_and_links_are_found_but_not_inside_code()
    {
        SheetGlance glance = Glance(Doc(
            new SheetLine(LineKind.Text, [new TextPiece("gateway 192.168.1.1, "), new TextPiece("rack", Link: "ducknote://foglio/one")]),
            SheetLine.Of(LineKind.Code, "ping 10.9.9.9"),
            new SheetLine(LineKind.Quote, [new TextPiece("rack again", Link: "ducknote://foglio/one")])));

        Assert.Equal(["192.168.1.1"], glance.Hosts.Select(token => token.Value));
        Assert.Equal(["ducknote://foglio/one"], glance.Links);
    }

    [Fact]
    public void Every_picture_the_file_names_is_known_even_inside_code()
    {
        InsetAddress drawing = InsetAddress.Fresh(InsetKind.Drawing);
        InsetAddress picture = InsetAddress.Fresh(InsetKind.Picture);
        string link(InsetAddress inset) => $"<Hyperlink NavigateUri=\"{inset.ToUri().ToString().Replace("&", "&amp;")}\"><Run>x</Run></Hyperlink>";
        byte[] xaml = Encoding.UTF8.GetBytes(
            "<Section xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Paragraph>" + link(drawing)
            + "</Paragraph><Paragraph Background=\"#FF202020\"><Span>" + link(picture) + "</Span></Paragraph></Section>");

        Assert.Equal([drawing.Entry, picture.Entry], SheetGlance.Of(xaml)!.Insets.Select(inset => inset.Entry));
        Assert.Equal([drawing.Entry, picture.Entry], SheetGlance.InsetsIn(xaml).Select(inset => inset.Entry));
    }

    [Theory]
    [InlineData("not a page")]
    [InlineData("<html><p>hello</p></html>")]
    [InlineData("<Section><Paragraph>no namespace</Paragraph></Section>")]
    [InlineData("<Section xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><Button>x</Button></Section>")]
    [InlineData("<Section xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"><List><ListItem><Paragraph>old</Paragraph></ListItem></List></Section>")]
    public void What_is_not_made_like_our_pages_is_left_to_the_real_reader(string xaml) =>
        Assert.Null(SheetGlance.Of(Encoding.UTF8.GetBytes(xaml)));

    [Fact]
    public void A_page_without_pictures_does_not_need_to_be_valid_to_say_so() =>
        Assert.Empty(SheetGlance.InsetsIn("<broken"u8.ToArray()));
}
