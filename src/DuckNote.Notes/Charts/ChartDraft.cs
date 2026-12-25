using System.Globalization;
using System.Text.RegularExpressions;

namespace DuckNote.Notes.Charts;

/// <summary>Una riga dei dati nel wizard: l'etichetta e il valore come li scrive chi lo usa.</summary>
public sealed class ChartDraftRow
{
    public string Label { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    /// <summary>Il numero del valore, o null se non lo e' (o e' vuoto).</summary>
    public double? Number => ChartDraft.ParseNumber(Value);

    /// <summary>Il valore c'e' ma non e' un numero: il wizard lo segna in rosso.</summary>
    public bool IsWrong => Value.Trim().Length > 0 && Number is null;

    public bool IsEmpty => Label.Trim().Length == 0 && Value.Trim().Length == 0;
}

/// <summary>
/// Il grafico mentre lo si prepara nel wizard: il tipo, le righe dei dati (come testo, anche a
/// meta'), titolo, unita', colore e valori. Niente interfaccia qui: lo usano le due app. Da qui
/// viene il <see cref="ChartSpec"/> dell'anteprima e il testo che va nella nota.
/// </summary>
public sealed partial class ChartDraft
{
    public ChartShape Shape { get; set; } = ChartShape.Bars;

    public string Title { get; set; } = string.Empty;

    public string Unit { get; set; } = string.Empty;

    public string Color { get; set; } = ChartPalette.Hues[0];

    public bool ShowValues { get; set; } = true;

    public List<ChartDraftRow> Rows { get; } = [];

    /// <summary>Il wizard di un grafico nuovo: tre righe da riempire e niente altro.</summary>
    public static ChartDraft Blank()
    {
        ChartDraft draft = new();

        for (int i = 0; i < 3; i++)
        {
            draft.Rows.Add(new ChartDraftRow());
        }

        return draft;
    }

    /// <summary>Il wizard di un grafico che c'e' gia' (il suo testo nella nota).</summary>
    public static ChartDraft From(string? text)
    {
        ChartSpec spec = ChartSpec.Read(text);
        ChartDraft draft = new()
        {
            Shape = spec.Shape,
            Title = spec.Title,
            Unit = spec.Unit,
            Color = spec.Color,
            ShowValues = spec.ShowValues
        };

        foreach (ChartPoint point in spec.Points)
        {
            draft.Rows.Add(new ChartDraftRow { Label = point.Label, Value = Show(point.Value) });
        }

        if (draft.Rows.Count == 0)
        {
            draft.Rows.Add(new ChartDraftRow());
        }

        return draft;
    }

    /// <summary>Il grafico delle righe con un numero (le altre non entrano).</summary>
    public ChartSpec ToSpec() => ChartSpec.Create(Shape, Title, Unit, Color, ShowValues,
        Rows.Where(row => row.Number is not null).Select(row => new ChartPoint(row.Label.Trim(), row.Number!.Value)));

    /// <summary>Il testo per la nota.</summary>
    public string ToText() => ToSpec().Write();

    /// <summary>Quante righe hanno un numero: senza, il grafico non si inserisce.</summary>
    public int Ready => Rows.Count(row => row.Number is not null);

    /// <summary>
    /// Le righe incollate da un foglio (Excel, Numbers, una tabella della nota) o da un testo:
    /// etichetta e numero separati da tabulazione, punto e virgola, virgola o spazio. Una prima
    /// riga di titoli di colonna si salta. Prendono il posto delle righe vuote in fondo; torna
    /// quante ne sono arrivate.
    /// </summary>
    public int Paste(string? text)
    {
        List<ChartDraftRow> found = [];

        foreach (string raw in (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Split('\n'))
        {
            string line = raw.Trim();

            if (line.Length == 0)
            {
                continue;
            }

            if (Split(line) is { } pair)
            {
                found.Add(new ChartDraftRow { Label = pair.Label, Value = pair.Value });
            }
        }

        if (found.Count == 0)
        {
            return 0;
        }

        while (Rows.Count > 0 && Rows[^1].IsEmpty)
        {
            Rows.RemoveAt(Rows.Count - 1);
        }

        Rows.AddRange(found);
        return found.Count;
    }

    /// <summary>
    /// Un numero come lo scrive una persona: "12", "12,5", "12.5", "1.200,5",
    /// "45%", "12 ms". Null se non e' un numero.
    /// </summary>
    public static double? ParseNumber(string? text)
    {
        string value = (text ?? string.Empty).Trim().Replace(" ", string.Empty).Replace(" ", string.Empty);
        Match lead = Leading().Match(value);

        if (!lead.Success)
        {
            return null;
        }

        string number = lead.Value;

        if (number.Contains('.') && number.Contains(','))
        {
            // 1.200,5 (italiano) o 1,200.5 (inglese): l'ultimo separatore e' quello dei decimali
            number = number.LastIndexOf(',') > number.LastIndexOf('.')
                ? number.Replace(".", string.Empty).Replace(',', '.')
                : number.Replace(",", string.Empty);
        }
        else if (number.Contains(',') || number.Contains('.'))
        {
            // un segno solo: 1.200 e' milleduecento in italiano e uno virgola due in inglese (e
            // 1,200 il contrario); ripetuto (1.200.000) separa le migliaia in tutte e due
            char mark = number.Contains(',') ? ',' : '.';
            bool thousands = Thousands().IsMatch(number.TrimStart('-', '+').Replace('.', ','))
                && (mark == L.Thousands || number.Count(c => c == mark) > 1);
            number = thousands ? number.Replace(mark.ToString(), string.Empty) : number.Replace(',', '.');
        }

        return double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed)
            ? parsed
            : null;
    }

    /// <summary>Un numero come lo mostra il wizard: il segno dei decimali della lingua scelta, niente migliaia.</summary>
    public static string Show(double value) => value.ToString("0.##########", CultureInfo.InvariantCulture).Replace('.', L.Comma);

    private static (string Label, string Value)? Split(string line)
    {
        foreach (char separator in new[] { '\t', ';' })
        {
            if (line.Contains(separator))
            {
                string[] cells = [.. line.Split(separator).Select(cell => cell.Trim())];
                // la prima cella con un numero, dopo l'etichetta
                for (int i = 1; i < cells.Length; i++)
                {
                    if (ParseNumber(cells[i]) is not null)
                    {
                        return (cells[0], cells[i]);
                    }
                }

                return null;
            }
        }

        int comma = line.LastIndexOf(',');

        if (comma > 0 && ParseNumber(line[(comma + 1)..]) is not null && !char.IsDigit(line[comma - 1]))
        {
            return (line[..comma].Trim(), line[(comma + 1)..].Trim());
        }

        int gap = line.LastIndexOf(' ');

        return gap > 0 && ParseNumber(line[(gap + 1)..]) is not null ? (line[..gap].Trim(), line[(gap + 1)..].Trim()) : null;
    }

    [GeneratedRegex(@"^[-+]?(\d[\d.,]*)")]
    private static partial Regex Leading();

    [GeneratedRegex(@"^\d{1,3}(,\d{3})+$")]
    private static partial Regex Thousands();
}
