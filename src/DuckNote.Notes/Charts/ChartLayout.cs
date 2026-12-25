using System.Globalization;

namespace DuckNote.Notes.Charts;

public enum ChartAnchor
{
    Start,
    Middle,
    End
}

/// <summary>Il capo arrotondato di una barra (quello del dato): in alto le colonne, a destra le barre.</summary>
public enum ChartEnd
{
    Top,
    Right
}

public readonly record struct ChartXY(double X, double Y);

/// <summary>
/// Un segno del grafico, gia' al suo posto. I colori sono ruoli, non tinte: "s1".."s6" e
/// "other" le serie (<see cref="ChartPalette"/>), "label", "secondary", "tertiary" i testi,
/// "grid" e "axis" le righe, "surface" il foglio (lo stacco fra le fette, l'anello dei punti).
/// Chi disegna (WPF, Avalonia, l'SVG dell'editor) li traduce coi colori del suo tema.
/// </summary>
public abstract record ChartMark;

/// <summary>Una barra: il capo del dato (<see cref="End"/>) arrotondato di 4, quello sulla base dritto.</summary>
public sealed record ChartBar(double X, double Y, double Width, double Height, string Ink, ChartEnd End, string Tip) : ChartMark;

/// <summary>La linea di una serie: 2 di spessore, giunte e capi tondi.</summary>
public sealed record ChartLine(IReadOnlyList<ChartXY> Points, string Ink, double Width) : ChartMark;

/// <summary>L'area sotto la linea, fino alla base: la tinta della serie appena accennata.</summary>
public sealed record ChartArea(IReadOnlyList<ChartXY> Points, double Floor, string Ink, double Opacity) : ChartMark;

/// <summary>Un punto della linea, con l'anello di 2 del colore del foglio attorno.</summary>
public sealed record ChartDot(double X, double Y, double Radius, string Ink, string Tip) : ChartMark;

/// <summary>
/// Una fetta: centro, raggio, foro (0 nella torta), inizio e ampiezza in radianti, contati in
/// senso orario dalle ore 12. Fra una fetta e l'altra uno stacco di 2 del colore del foglio.
/// </summary>
public sealed record ChartSlice(double X, double Y, double Radius, double Inner, double Start, double Sweep, string Ink, string Tip) : ChartMark;

/// <summary>Una riga sottile: la griglia o la base.</summary>
public sealed record ChartRule(double X1, double Y1, double X2, double Y2, string Ink) : ChartMark;

/// <summary>
/// Un testo: Y e' il centro della riga, X il punto d'appoggio (inizio, centro o fine). Oltre
/// Room si accorcia coi puntini, non si taglia.
/// </summary>
public sealed record ChartText(double X, double Y, string Text, string Ink, double Size, bool Bold, ChartAnchor Anchor, double Room) : ChartMark;

/// <summary>Il quadretto colorato della legenda accanto al nome della fetta.</summary>
public sealed record ChartSwatch(double X, double Y, double Size, string Ink) : ChartMark;

public sealed record ChartPicture(double Width, double Height, IReadOnlyList<ChartMark> Marks);

/// <summary>
/// Dove va ogni segno di un grafico in uno spazio dato. Le regole sono quelle della guida ai
/// grafici: una serie ha un colore solo; barre sottili (al massimo 24) con il capo del dato
/// arrotondato e la base dritta; griglia a filo e discreta, solo quando i valori non sono gia'
/// scritti sulle barre; sulle linee i numeri solo dove servono (l'ultimo e il massimo); al massimo
/// sei fette, le altre in "Altro", con una legenda; i testi nei colori del testo, mai della serie.
/// Lo stesso calcolo e' in JavaScript nell'editor del Mac (insets.js): si tengono uguali.
/// </summary>
public static class ChartLayout
{
    public const double Pad = 12;

    /// <summary>La barra piu' spessa: oltre, la banda resta aria.</summary>
    public const double MostColumn = 24;

    public const double MostBar = 20;

    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static ChartPicture Build(ChartSpec spec, double width, double height)
    {
        double w = Math.Max(120, width);
        double h = Math.Max(80, height);
        List<ChartMark> marks = [];
        double top = Pad;

        if (spec.Title.Length > 0)
        {
            marks.Add(new ChartText(Pad, Pad + 8, spec.Title, "label", 13, true, ChartAnchor.Start, w - 2 * Pad));
            top += 26;
        }

        Room room = new(Pad, top, w - Pad, h - Pad);

        if (spec.Points.Count == 0)
        {
            marks.Add(new ChartText(w / 2, (room.Top + room.Bottom) / 2, L.T("Nessun valore: aggiungi i dati"), "tertiary", 12, false, ChartAnchor.Middle, w - 2 * Pad));
            return new ChartPicture(w, h, marks);
        }

        switch (spec.Shape)
        {
            case ChartShape.HBars:
                Bars(marks, spec, room);
                break;
            case ChartShape.Line:
            case ChartShape.Area:
                Lines(marks, spec, room);
                break;
            case ChartShape.Pie:
            case ChartShape.Donut:
                Slices(marks, spec, room);
                break;
            default:
                Columns(marks, spec, room);
                break;
        }

        return new ChartPicture(w, h, marks);
    }

    // ------------------------------------------------------------------ colonne

    private static void Columns(List<ChartMark> marks, ChartSpec spec, Room room)
    {
        IReadOnlyList<ChartPoint> points = spec.Points;
        string ink = ChartPalette.KeyOf(spec.Color);
        double max = Math.Max(0, points.Max(point => point.Value));
        Axis axis = Axis.Of(max);
        bool values = spec.ShowValues;
        double left = room.Left + (values ? 0 : TickRoom(axis, spec.Unit) + 6);
        double right = room.Right;
        double bottom = room.Bottom - 18;
        double top = room.Top + (values ? 16 : 6);
        double scale = values ? Math.Max(max, 1e-9) : axis.Top;

        if (!values)
        {
            Grid(marks, axis, spec.Unit, left, right, top, bottom, across: false);
        }

        marks.Add(new ChartRule(left, bottom, right, bottom, "axis"));

        double band = (right - left) / points.Count;
        double thick = Math.Min(MostColumn, band * 0.62);
        int every = Every(points.Select(point => point.Label), band, 11);
        // tutti i numeri se ci stanno; se no solo il piu' alto
        bool all = band >= points.Max(point => Estimate(Format(point.Value, spec.Unit), 11)) + 4;
        int highest = IndexOfMax(points);

        for (int i = 0; i < points.Count; i++)
        {
            double tall = Math.Max(0, points[i].Value) / scale * (bottom - top);
            double x = left + band * i + (band - thick) / 2;
            marks.Add(new ChartBar(x, bottom - tall, thick, tall, ink, ChartEnd.Top, Tip(points[i], spec.Unit)));

            if (values && (all || i == highest))
            {
                marks.Add(new ChartText(x + thick / 2, bottom - tall - 9, Format(points[i].Value, spec.Unit), "secondary", 11, false, ChartAnchor.Middle, Math.Max(band, 36)));
            }

            if (i % every == 0)
            {
                marks.Add(new ChartText(x + thick / 2, bottom + 10, points[i].Label, "secondary", 11, false, ChartAnchor.Middle, band * every - 4));
            }
        }
    }

    // ------------------------------------------------------------------ barre orizzontali

    private static void Bars(List<ChartMark> marks, ChartSpec spec, Room room)
    {
        IReadOnlyList<ChartPoint> points = spec.Points;
        string ink = ChartPalette.KeyOf(spec.Color);
        double max = Math.Max(0, points.Max(point => point.Value));
        Axis axis = Axis.Of(max);
        bool values = spec.ShowValues;
        double labels = Math.Clamp(points.Max(point => Estimate(point.Label, 11.5)) + 12, 40, (room.Right - room.Left) * 0.4);
        double tail = values ? points.Max(point => Estimate(Format(point.Value, spec.Unit), 11)) + 10 : 8;
        double left = room.Left + labels;
        double right = Math.Max(left + 20, room.Right - tail);
        double top = room.Top + 2;
        double bottom = room.Bottom - (values ? 0 : 18);
        double scale = values ? Math.Max(max, 1e-9) : axis.Top;

        if (!values)
        {
            Grid(marks, axis, spec.Unit, left, right, top, bottom, across: true);
        }

        marks.Add(new ChartRule(left, top, left, bottom, "axis"));

        double band = (bottom - top) / points.Count;
        double thick = Math.Min(MostBar, band * 0.62);
        int every = band >= 14 ? 1 : (int)Math.Ceiling(14 / Math.Max(band, 0.1));

        for (int i = 0; i < points.Count; i++)
        {
            double y = top + band * i + (band - thick) / 2;
            double length = Math.Max(0, points[i].Value) / scale * (right - left);
            marks.Add(new ChartBar(left, y, length, thick, ink, ChartEnd.Right, Tip(points[i], spec.Unit)));

            if (i % every == 0)
            {
                marks.Add(new ChartText(left - 8, y + thick / 2, points[i].Label, "secondary", 11.5, false, ChartAnchor.End, labels - 14));

                if (values)
                {
                    marks.Add(new ChartText(left + length + 6, y + thick / 2, Format(points[i].Value, spec.Unit), "secondary", 11, false, ChartAnchor.Start, tail));
                }
            }
        }
    }

    // ------------------------------------------------------------------ linea e area

    private static void Lines(List<ChartMark> marks, ChartSpec spec, Room room)
    {
        IReadOnlyList<ChartPoint> points = spec.Points;
        string ink = ChartPalette.KeyOf(spec.Color);
        double max = Math.Max(0, points.Max(point => point.Value));
        Axis axis = Axis.Of(max);
        double left = room.Left + TickRoom(axis, spec.Unit) + 6;
        double right = room.Right - 4;
        double top = room.Top + 16;
        double bottom = room.Bottom - 18;

        Grid(marks, axis, spec.Unit, left, right, top, bottom, across: false);
        marks.Add(new ChartRule(left, bottom, right, bottom, "axis"));

        int count = points.Count;
        double inner = right - left - 16;
        List<ChartXY> places = [];

        for (int i = 0; i < count; i++)
        {
            double x = count == 1 ? (left + right) / 2 : left + 8 + inner * i / (count - 1);
            places.Add(new ChartXY(x, bottom - Math.Max(0, points[i].Value) / axis.Top * (bottom - top)));
        }

        if (spec.Shape == ChartShape.Area && count > 1)
        {
            marks.Add(new ChartArea(places, bottom, ink, 0.14));
        }

        if (count > 1)
        {
            marks.Add(new ChartLine(places, ink, 2));
        }

        // i punti se sono pochi; se sono tanti solo l'ultimo
        for (int i = 0; i < count; i++)
        {
            if (count <= 24 || i == count - 1)
            {
                marks.Add(new ChartDot(places[i].X, places[i].Y, 4, ink, Tip(points[i], spec.Unit)));
            }
        }

        if (spec.ShowValues)
        {
            int highest = IndexOfMax(points);

            foreach (int i in new[] { count - 1, highest }.Distinct())
            {
                marks.Add(new ChartText(places[i].X, places[i].Y - 13, Format(points[i].Value, spec.Unit), "label", 11, i == count - 1, ChartAnchor.Middle, 90));
            }
        }

        double band = count == 1 ? right - left : inner / (count - 1);
        int every = Every(points.Select(point => point.Label), band, 11);

        for (int i = 0; i < count; i += every)
        {
            marks.Add(new ChartText(places[i].X, bottom + 10, points[i].Label, "secondary", 11, false, ChartAnchor.Middle, Math.Max(24, band * every - 4)));
        }
    }

    // ------------------------------------------------------------------ torta e ciambella

    private static void Slices(List<ChartMark> marks, ChartSpec spec, Room room)
    {
        List<(string Label, double Value, string Ink)> parts = Parts(spec.Points);
        double total = parts.Sum(part => part.Value);

        if (total <= 0)
        {
            marks.Add(new ChartText((room.Left + room.Right) / 2, (room.Top + room.Bottom) / 2, L.T("Valori a zero: niente da dividere"), "tertiary", 12, false, ChartAnchor.Middle, room.Right - room.Left));
            return;
        }

        bool donut = spec.Shape == ChartShape.Donut;
        double wide = room.Right - room.Left;
        double tall = room.Bottom - room.Top;
        List<string> numbers = [.. parts.Select(part => Legend(part.Value, total, spec))];
        double numberRoom = numbers.Max(text => Estimate(text, 11.5)) + 4;
        double nameRoom = Math.Min(parts.Max(part => Estimate(part.Label, 11.5)) + 8, 160);
        double legend = 16 + nameRoom + 10 + numberRoom;
        const double row = 20;
        bool side = wide - legend - 18 >= Math.Min(tall, 90);
        double diameter;
        double cx;
        double cy;
        double x0;
        double y0;

        if (side)
        {
            diameter = Math.Max(40, Math.Min(tall, wide - legend - 18));
            cx = room.Left + diameter / 2;
            cy = room.Top + tall / 2;
            x0 = room.Left + diameter + 18;
            y0 = cy - (parts.Count - 1) * row / 2;
        }
        else
        {
            double rows = parts.Count * row;
            diameter = Math.Max(40, Math.Min(wide, tall - rows - 8));
            cx = room.Left + wide / 2;
            cy = room.Top + diameter / 2;
            x0 = room.Left + Math.Max(0, (wide - legend) / 2);
            y0 = room.Top + diameter + 8 + row / 2;
        }

        double radius = diameter / 2;
        double hole = donut ? radius * 0.62 : 0;
        double start = 0;

        foreach ((string label, double value, string ink) in parts)
        {
            double sweep = value / total * Math.PI * 2;
            marks.Add(new ChartSlice(cx, cy, radius, hole, start, sweep, ink, $"{label}: {Format(value, spec.Unit)} ({Percent(value, total)})"));
            start += sweep;
        }

        if (donut && hole >= 22)
        {
            marks.Add(new ChartText(cx, cy - 6, Format(total, spec.Unit), "label", Math.Clamp(hole / 2.6, 12, 20), true, ChartAnchor.Middle, hole * 2 - 10));
            marks.Add(new ChartText(cx, cy + Math.Clamp(hole / 2.6, 12, 20) / 2 + 5, L.T("Totale"), "tertiary", 10.5, false, ChartAnchor.Middle, hole * 2 - 10));
        }

        double right = x0 + legend;

        for (int i = 0; i < parts.Count; i++)
        {
            double y = y0 + i * row;
            marks.Add(new ChartSwatch(x0, y - 5, 10, parts[i].Ink));
            marks.Add(new ChartText(x0 + 16, y, parts[i].Label, "secondary", 11.5, false, ChartAnchor.Start, nameRoom));
            marks.Add(new ChartText(right, y, numbers[i], "label", 11.5, false, ChartAnchor.End, numberRoom));
        }
    }

    /// <summary>
    /// Le fette: quelle positive, nell'ordine scritto; se sono piu' di sei restano le cinque piu'
    /// grandi e le altre insieme in "Altro", grigio. I colori in ordine, mai in giro.
    /// </summary>
    public static List<(string Label, double Value, string Ink)> Parts(IReadOnlyList<ChartPoint> points)
    {
        List<ChartPoint> positive = [.. points.Where(point => point.Value > 0)];

        if (positive.Count <= ChartPalette.MostSlices)
        {
            return [.. positive.Select((point, i) => (point.Label, point.Value, $"s{i + 1}"))];
        }

        List<ChartPoint> biggest = [.. positive.OrderByDescending(point => point.Value).Take(ChartPalette.MostSlices - 1)];
        double rest = positive.Except(biggest).Sum(point => point.Value);
        List<(string, double, string)> parts = [.. biggest.Select((point, i) => (point.Label, point.Value, $"s{i + 1}"))];
        parts.Add((L.T("Altro"), rest, "other"));
        return parts;
    }

    // ------------------------------------------------------------------ assi e numeri

    /// <summary>Una scala con numeri tondi: 1, 2, 2,5 o 5 per una potenza di dieci, quattro o cinque tacche.</summary>
    public readonly record struct Axis(double Top, double Step, int Count)
    {
        public static Axis Of(double max)
        {
            if (max <= 0 || !double.IsFinite(max))
            {
                return new Axis(1, 0.25, 4);
            }

            // fra i passi tondi quello che chiude piu' vicino al massimo con tre, quattro o cinque tacche
            double magnitude = Math.Pow(10, Math.Floor(Math.Log10(max / 4)));
            Axis? best = null;

            foreach (double n in new[] { 1, 2, 2.5, 5, 10, 20, 25, 50 })
            {
                double step = n * magnitude;
                int count = (int)Math.Ceiling(max / step - 1e-9);

                if (count is < 3 or > 5)
                {
                    continue;
                }

                Axis axis = new(step * count, step, count);

                if (best is not { } known || axis.Top < known.Top - 1e-9 || (Math.Abs(axis.Top - known.Top) < 1e-9 && axis.Count < known.Count))
                {
                    best = axis;
                }
            }

            if (best is { } found)
            {
                return found;
            }

            double fallback = new[] { 1, 2, 2.5, 5, 10 }.Select(n => n * magnitude).First(s => s >= max / 4 * (1 - 1e-9));
            int many = (int)Math.Ceiling(max / fallback - 1e-9);
            return new Axis(fallback * many, fallback, many);
        }
    }

    private static void Grid(List<ChartMark> marks, Axis axis, string unit, double left, double right, double top, double bottom, bool across)
    {
        bool compact = axis.Top >= 10_000;

        for (int k = 1; k <= axis.Count; k++)
        {
            double value = axis.Step * k;
            string text = Format(value, unit, compact);

            if (across)
            {
                double x = left + value / axis.Top * (right - left);
                marks.Add(new ChartRule(x, top, x, bottom, "grid"));
                marks.Add(new ChartText(x, bottom + 10, text, "tertiary", 10.5, false, ChartAnchor.Middle, 60));
            }
            else
            {
                double y = bottom - value / axis.Top * (bottom - top);
                marks.Add(new ChartRule(left, y, right, y, "grid"));
                marks.Add(new ChartText(left - 6, y, text, "tertiary", 10.5, false, ChartAnchor.End, left - Pad));
            }
        }

        if (across)
        {
            marks.Add(new ChartText(left, bottom + 10, Format(0, unit), "tertiary", 10.5, false, ChartAnchor.Middle, 40));
        }
        else
        {
            marks.Add(new ChartText(left - 6, bottom, Format(0, unit), "tertiary", 10.5, false, ChartAnchor.End, left - Pad));
        }
    }

    private static double TickRoom(Axis axis, string unit)
    {
        bool compact = axis.Top >= 10_000;
        double most = 0;

        for (int k = 0; k <= axis.Count; k++)
        {
            most = Math.Max(most, Estimate(Format(axis.Step * k, unit, compact), 10.5));
        }

        return most;
    }

    /// <summary>
    /// Un numero come si scrive nella lingua scelta (1.234,5 o 1,234.5), al massimo due decimali,
    /// e l'unita' dopo (attaccata se e' %). compact: 12k, 1,5M per gli assi lunghi.
    /// </summary>
    public static string Format(double value, string unit, bool compact = false)
    {
        string suffix = string.Empty;
        double shown = value;

        if (compact && Math.Abs(value) >= 1_000_000)
        {
            shown = value / 1_000_000;
            suffix = "M";
        }
        else if (compact && Math.Abs(value) >= 10_000)
        {
            shown = value / 1_000;
            suffix = "k";
        }

        double rounded = Math.Round(shown, 2, MidpointRounding.AwayFromZero);

        if (rounded == 0)
        {
            rounded = 0;
        }

        string digits = Math.Abs(rounded).ToString("0.##", Invariant);
        int dot = digits.IndexOf('.');
        string whole = dot < 0 ? digits : digits[..dot];
        string fraction = dot < 0 ? string.Empty : digits[(dot + 1)..];

        for (int i = whole.Length - 3; i > 0; i -= 3)
        {
            whole = whole.Insert(i, L.Thousands.ToString());
        }

        string number = (rounded < 0 ? "-" : string.Empty) + whole + (fraction.Length > 0 ? L.Comma + fraction : string.Empty) + suffix;
        string measure = (unit ?? string.Empty).Trim();
        return measure.Length == 0 ? number : measure == "%" ? number + "%" : $"{number} {measure}";
    }

    public static string Percent(double value, double total)
    {
        double share = total <= 0 ? 0 : value / total * 100;
        return share > 0 && share < 1 ? "<1%" : Math.Round(share, MidpointRounding.AwayFromZero).ToString("0", Invariant) + "%";
    }

    /// <summary>Quanto e' largo un testo, a occhio: per dare lo spazio; chi disegna poi accorcia coi puntini.</summary>
    public static double Estimate(string text, double size, bool bold = false) => (text ?? string.Empty).Length * size * (bold ? 0.6 : 0.56);

    private static string Legend(double value, double total, ChartSpec spec) =>
        spec.ShowValues ? $"{Format(value, spec.Unit)} · {Percent(value, total)}" : Percent(value, total);

    private static string Tip(ChartPoint point, string unit) => $"{point.Label}: {Format(point.Value, unit)}";

    /// <summary>Ogni quante etichette scriverne una perche' non si accavallino.</summary>
    private static int Every(IEnumerable<string> labels, double band, double size)
    {
        double widest = Math.Min(labels.Select(label => Estimate(label, size)).DefaultIfEmpty(0).Max(), 90);
        return band <= 0 ? 1 : Math.Max(1, (int)Math.Ceiling((Math.Min(widest, 46) + 6) / band));
    }

    private static int IndexOfMax(IReadOnlyList<ChartPoint> points)
    {
        int best = 0;

        for (int i = 1; i < points.Count; i++)
        {
            if (points[i].Value > points[best].Value)
            {
                best = i;
            }
        }

        return best;
    }

    private readonly record struct Room(double Left, double Top, double Right, double Bottom);
}
