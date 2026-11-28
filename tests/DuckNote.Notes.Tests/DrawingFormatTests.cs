using System.Text;
using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Tests;

/// <summary>
/// Il disegno unico per Windows e Mac: si legge quello del Mac, si riscrive uguale, e quello che
/// non e' in questo formato (inchiostro ISF della versione per Windows di prima) non si tocca.
/// </summary>
public class DrawingFormatTests
{
    // un disegno com'e' scritto dall'editor del Mac (insets.js)
    private const string FromMac = "{\"v\":1,\"strokes\":[{\"c\":\"Red\",\"w\":2.2,\"p\":[10,10,20.5,30,40,12.3]},{\"c\":\"Yellow\",\"w\":12,\"h\":1,\"p\":[5,5,60,5]}]}";

    [Fact]
    public void A_drawing_from_the_mac_is_read_with_colours_widths_and_points()
    {
        DrawingDoc drawing = DrawingDoc.Read(Encoding.UTF8.GetBytes(FromMac))!;

        Assert.Equal(2, drawing.Strokes.Count);
        Assert.Equal("Red", drawing.Strokes[0].Colour);
        Assert.Equal(2.2, drawing.Strokes[0].Width);
        Assert.Equal([10, 10, 20.5, 30, 40, 12.3], drawing.Strokes[0].Points);
        Assert.True(drawing.Strokes[1].Highlighter);
        Assert.Equal("Yellow", drawing.Strokes[1].Colour);
    }

    [Fact]
    public void Writing_and_reading_again_keeps_the_same_bytes()
    {
        byte[] once = DrawingDoc.Read(Encoding.UTF8.GetBytes(FromMac))!.Write();
        byte[] twice = DrawingDoc.Read(once)!.Write();

        Assert.Equal(FromMac, Encoding.UTF8.GetString(once));
        Assert.Equal(once, twice);
    }

    [Fact]
    public void Ink_from_the_old_windows_version_is_not_this_format()
    {
        // un ISF comincia con un byte di versione (0x00), non con una graffa
        Assert.Null(DrawingDoc.Read([0x00, 0x8B, 0x01, 0x03, 0x1D, 0x04]));
        Assert.Null(DrawingDoc.Read([]));
        Assert.Null(DrawingDoc.Read(Encoding.UTF8.GetBytes("{\"altro\":1}")));
        Assert.Null(DrawingDoc.Read(Encoding.UTF8.GetBytes("{\"strokes\":[")));
    }

    [Fact]
    public void Strange_values_are_tamed_and_unknown_colours_become_the_label_colour()
    {
        string odd = "{\"strokes\":[{\"c\":\"<script>\",\"w\":900,\"p\":[1,2,3]},{\"p\":[\"x\"]},{\"c\":\"Blue\",\"p\":[1e300,2,3,4]}]}";
        DrawingDoc drawing = DrawingDoc.Read(Encoding.UTF8.GetBytes(odd))!;

        Assert.Equal(2, drawing.Strokes.Count);
        Assert.Equal("Label", drawing.Strokes[0].Colour);
        Assert.Equal(40, drawing.Strokes[0].Width);
        Assert.Equal([1, 2], drawing.Strokes[0].Points);
        Assert.Equal(100_000, drawing.Strokes[1].Points[0]);
    }

    [Fact]
    public void A_windows_colour_goes_back_to_the_nearest_theme_name()
    {
        (byte, byte, byte) Palette(string token) => token switch
        {
            "Red" => (255, 59, 48),
            "Blue" => (0, 122, 255),
            "Yellow" => (255, 204, 0),
            _ => (29, 29, 31)
        };

        Assert.Equal("Red", DrawingDoc.NearestColour(250, 60, 50, Palette));
        Assert.Equal("Blue", DrawingDoc.NearestColour(10, 120, 250, Palette));
        Assert.Equal("Label", DrawingDoc.NearestColour(0, 0, 0, Palette));
    }
}
