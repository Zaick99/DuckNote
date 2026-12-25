using System.Globalization;
using System.Text;

namespace DuckNote.Notes.Charts;

/// <summary>
/// La forma del grafico. Bars sono le colonne (barre in piedi), come nei file di prima; le altre
/// sono arrivate col wizard.
/// </summary>
public enum ChartShape
{
    Bars,
    Line,
    Pie,
    HBars,
    Area,
    Donut
}

public sealed record ChartPoint(string Label, double Value);

/// <summary>
/// Un grafico scritto come testo: le intestazioni in testa ("tipo:", "titolo:", "unita:",
/// "colore:", "valori:"), poi una coppia "etichetta numero" per riga. Nel file le parole sono
/// sempre queste, qualunque sia la lingua dell'interfaccia; a rileggere vanno bene anche in inglese. Resta testo anche nel
/// file, cosi' si corregge un numero invece di ridisegnare; il wizard lo scrive e lo rilegge.
/// Il numero si cerca in fondo alla riga, perche' le etichette hanno gli spazi dentro. Le
/// intestazioni nuove (unita, colore, valori) un DuckNote di prima le salta senza danni.
/// </summary>
public sealed class ChartSpec
{
    public const string Example =
        """
        tipo: barre
        titolo: Tempo di risposta (ms)

        gateway 3
        nas 12
        dns 27
        """;

    /// <summary>I nomi dei tipi come si scrivono nel testo, nell'ordine del wizard.</summary>
    public static readonly IReadOnlyList<(ChartShape Shape, string Word)> Shapes =
    [
        (ChartShape.Bars, "barre"),
        (ChartShape.HBars, "barre orizzontali"),
        (ChartShape.Line, "linea"),
        (ChartShape.Area, "area"),
        (ChartShape.Pie, "torta"),
        (ChartShape.Donut, "ciambella")
    ];

    public ChartShape Shape { get; private init; }

    public string Title { get; private init; } = string.Empty;

    /// <summary>L'unita' dei valori (ms, GB, %): accanto ai numeri e sull'asse.</summary>
    public string Unit { get; private init; } = string.Empty;

    /// <summary>Il colore di un grafico a una serie: una tinta di <see cref="ChartPalette.Hues"/>.</summary>
    public string Color { get; private init; } = ChartPalette.Hues[0];

    /// <summary>I numeri accanto alle barre e ai punti (di serie si'). Spenti, parla l'asse.</summary>
    public bool ShowValues { get; private init; } = true;

    public IReadOnlyList<ChartPoint> Points { get; private init; } = [];

    public double Tallest => Points.Count == 0 ? 0 : Points.Max(point => point.Value);

    public double Total => Points.Sum(point => Math.Max(0, point.Value));

    /// <summary>Le fette: torta e ciambella dicono le parti di un totale.</summary>
    public bool IsParts => Shape is ChartShape.Pie or ChartShape.Donut;

    public static ChartSpec Create(ChartShape shape, string title, string unit, string color, bool showValues, IEnumerable<ChartPoint> points) => new()
    {
        Shape = shape,
        Title = Clean(title, 120),
        Unit = Clean(unit, 16),
        Color = ChartPalette.HueOf(color) ?? ChartPalette.Hues[0],
        ShowValues = showValues,
        Points = [.. points.Where(point => double.IsFinite(point.Value)).Select(point => point with { Label = Clean(point.Label, 80) })]
    };

    public static ChartSpec Read(string? text)
    {
        ChartShape shape = ChartShape.Bars;
        string title = string.Empty;
        string unit = string.Empty;
        string color = ChartPalette.Hues[0];
        bool values = true;
        List<ChartPoint> points = [];

        foreach (string raw in (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            string line = raw.Trim();

            if (line.Length == 0)
            {
                continue;
            }

            if (Field(line, "tipo", "type") is { } kind)
            {
                shape = ShapeOf(kind);
                continue;
            }

            if (Field(line, "titolo", "title") is { } name)
            {
                title = name;
                continue;
            }

            if (Field(line, "unita", "unità", "unit") is { } measure)
            {
                unit = Clean(measure, 16);
                continue;
            }

            if (Field(line, "colore", "colour", "color") is { } tint)
            {
                color = ChartPalette.HueOf(tint) ?? color;
                continue;
            }

            if (Field(line, "valori", "values") is { } shown)
            {
                values = !shown.Trim().ToLowerInvariant().StartsWith('n');
                continue;
            }

            int gap = line.LastIndexOf(' ');

            if (gap > 0 && double.TryParse(line[(gap + 1)..].Replace(',', '.'), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out double value) && double.IsFinite(value))
            {
                points.Add(new ChartPoint(line[..gap].Trim(), value));
            }
        }

        return new ChartSpec { Shape = shape, Title = title, Unit = unit, Color = color, ShowValues = values, Points = points };
    }

    /// <summary>
    /// Il testo del grafico: le intestazioni che servono (le altre valgono come di serie), una
    /// riga vuota e una riga per valore. Il numero col punto, senza separatori delle migliaia.
    /// </summary>
    public string Write()
    {
        StringBuilder text = new();
        text.Append("tipo: ").Append(WordOf(Shape)).Append('\n');

        if (Title.Length > 0)
        {
            text.Append("titolo: ").Append(Title).Append('\n');
        }

        if (Unit.Length > 0)
        {
            text.Append("unita: ").Append(Unit).Append('\n');
        }

        if (!IsParts && Color != ChartPalette.Hues[0])
        {
            text.Append("colore: ").Append(ChartPalette.WordOf(Color)).Append('\n');
        }

        if (!ShowValues)
        {
            text.Append("valori: no\n");
        }

        text.Append('\n');

        for (int i = 0; i < Points.Count; i++)
        {
            string label = Points[i].Label.Length > 0 ? Points[i].Label : L.F($"Valore {i + 1}");
            text.Append(label).Append(' ').Append(Points[i].Value.ToString("0.##########", CultureInfo.InvariantCulture)).Append('\n');
        }

        return text.ToString();
    }

    public static string WordOf(ChartShape shape) => Shapes.FirstOrDefault(pair => pair.Shape == shape).Word ?? "barre";

    public static ChartShape ShapeOf(string word) => word.Trim().ToLowerInvariant() switch
    {
        "linea" or "linee" or "line" or "lines" => ChartShape.Line,
        "torta" or "pie" => ChartShape.Pie,
        "barre orizzontali" or "orizzontali" or "barre orizzontale" or "horizontal bars" => ChartShape.HBars,
        "area" or "aree" => ChartShape.Area,
        "ciambella" or "anello" or "donut" or "doughnut" => ChartShape.Donut,
        _ => ChartShape.Bars
    };

    /// <summary>Un'intestazione si riconosce solo per nome intero, prima dei due punti.</summary>
    private static string? Field(string line, params string[] names)
    {
        int colon = line.IndexOf(':');

        return colon > 0 && names.Contains(line[..colon].Trim(), StringComparer.OrdinalIgnoreCase)
            ? line[(colon + 1)..].Trim()
            : null;
    }

    private static string Clean(string? text, int most)
    {
        string one = string.Join(' ', (text ?? string.Empty).Split(['\r', '\n', '\t'], StringSplitOptions.RemoveEmptyEntries)).Trim();
        return one.Length <= most ? one : one[..most];
    }
}
