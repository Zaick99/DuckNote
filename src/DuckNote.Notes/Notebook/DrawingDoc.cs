using System.Globalization;
using System.Text;
using System.Text.Json;

namespace DuckNote.Notes.Notebook;

/// <summary>
/// Un tratto del disegno: il colore per nome del tema (cosi' segue chiaro e scuro), lo spessore,
/// se e' un evidenziatore, i punti come x, y, x, y... nello spazio del riquadro.
/// </summary>
public sealed record DrawingStroke(string Colour, double Width, bool Highlighter, IReadOnlyList<double> Points);

/// <summary>
/// Il disegno a mano libera di DuckNote, uguale su Windows e sul Mac: tratti in JSON,
/// <c>{"v":1,"strokes":[{"c":"Label","w":2.2,"p":[x,y,x,y]},{"c":"Yellow","w":12,"h":1,"p":[...]}]}</c>.
/// I disegni della versione per Windows di prima (inchiostro ISF) li legge solo Windows; chi non
/// sa leggere un disegno lo lascia com'e', byte per byte, e lo stesso fa chi lo apre senza
/// toccarlo. Si riscrive in questo formato solo un disegno modificato.
/// </summary>
public sealed class DrawingDoc
{
    public const int Version = 1;

    /// <summary>I colori dei tratti (nomi del tema Duck).</summary>
    public static readonly IReadOnlyList<string> Colours = ["Label", "Blue", "Green", "Red", "Orange", "Purple", "Yellow"];

    /// <summary>Gli spessori delle penne: fine, media, grossa; l'evidenziatore e' largo.</summary>
    public static readonly IReadOnlyList<double> Nibs = [1.6, 3.2, 7];

    public const double HighlighterWidth = 12;

    /// <summary>Un disegno resta un disegno: oltre questi limiti il resto non si legge.</summary>
    public const int MaxStrokes = 5000;

    public const int MaxCoordinates = 40000;

    private const double Far = 100_000;

    public List<DrawingStroke> Strokes { get; } = [];

    /// <summary>
    /// Il disegno dai byte del riquadro, o null se non e' in questo formato (un disegno ISF della
    /// versione per Windows di prima, byte rovinati): chi lo riceve non lo deve riscrivere.
    /// </summary>
    public static DrawingDoc? Read(byte[] bytes)
    {
        if (bytes.Length == 0 || bytes[0] is not (byte)'{' and not (byte)' ' and not (byte)'\n' and not (byte)'\r' and not (byte)'\t' and not 0xEF)
        {
            return null;
        }

        try
        {
            using JsonDocument json = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });

            if (json.RootElement.ValueKind != JsonValueKind.Object
                || !json.RootElement.TryGetProperty("strokes", out JsonElement strokes)
                || strokes.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            DrawingDoc drawing = new();

            foreach (JsonElement stroke in strokes.EnumerateArray())
            {
                if (drawing.Strokes.Count >= MaxStrokes)
                {
                    break;
                }

                if (Stroke(stroke) is { } read)
                {
                    drawing.Strokes.Add(read);
                }
            }

            return drawing;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static DrawingStroke? Stroke(JsonElement stroke)
    {
        if (stroke.ValueKind != JsonValueKind.Object || !stroke.TryGetProperty("p", out JsonElement points) || points.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        List<double> read = [];

        foreach (JsonElement value in points.EnumerateArray())
        {
            if (read.Count >= MaxCoordinates || value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out double number) || !double.IsFinite(number))
            {
                break;
            }

            read.Add(Math.Clamp(number, -Far, Far));
        }

        if (read.Count % 2 == 1)
        {
            read.RemoveAt(read.Count - 1);
        }

        if (read.Count < 2)
        {
            return null;
        }

        string colour = stroke.TryGetProperty("c", out JsonElement c) && c.ValueKind == JsonValueKind.String && Colours.Contains(c.GetString()) ? c.GetString()! : "Label";
        bool highlighter = stroke.TryGetProperty("h", out JsonElement h) && (h.ValueKind == JsonValueKind.True || (h.ValueKind == JsonValueKind.Number && h.GetDouble() != 0));
        double width = stroke.TryGetProperty("w", out JsonElement w) && w.ValueKind == JsonValueKind.Number && w.TryGetDouble(out double given) && double.IsFinite(given)
            ? Math.Clamp(given, 0.5, 40)
            : highlighter ? HighlighterWidth : 2.2;

        return new DrawingStroke(colour, width, highlighter, read);
    }

    /// <summary>Il disegno in byte (JSON compatto, punti a un decimale).</summary>
    public byte[] Write()
    {
        StringBuilder text = new("{\"v\":1,\"strokes\":[");

        for (int i = 0; i < Strokes.Count; i++)
        {
            DrawingStroke stroke = Strokes[i];

            if (i > 0)
            {
                text.Append(',');
            }

            text.Append("{\"c\":\"").Append(Colours.Contains(stroke.Colour) ? stroke.Colour : "Label").Append("\",\"w\":").Append(Number(stroke.Width));

            if (stroke.Highlighter)
            {
                text.Append(",\"h\":1");
            }

            text.Append(",\"p\":[");

            for (int j = 0; j < stroke.Points.Count; j++)
            {
                if (j > 0)
                {
                    text.Append(',');
                }

                text.Append(Number(stroke.Points[j]));
            }

            text.Append("]}");
        }

        text.Append("]}");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static string Number(double value) => Math.Round(value, 1).ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>Il nome del tema piu' vicino a un colore (per i tratti disegnati su Windows).</summary>
    public static string NearestColour(byte r, byte g, byte b, Func<string, (byte R, byte G, byte B)> palette, bool highlighter = false)
    {
        string best = highlighter ? "Yellow" : "Label";
        double bestDistance = double.MaxValue;

        foreach (string token in Colours)
        {
            (byte R, byte G, byte B) colour = palette(token);
            double distance = Math.Pow(colour.R - r, 2) + Math.Pow(colour.G - g, 2) + Math.Pow(colour.B - b, 2);

            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = token;
            }
        }

        return best;
    }
}
