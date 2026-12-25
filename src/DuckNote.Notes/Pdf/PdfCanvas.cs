using System.Globalization;
using System.Text;
using static DuckNote.Notes.Pdf.PdfFile;

namespace DuckNote.Notes.Pdf;

/// <summary>
/// Una pagina del PDF su cui si disegna in punti tipografici, con lo zero in alto a sinistra e la
/// y che scende, come sullo schermo (nel PDF sale: la gira chi scrive).
/// </summary>
internal sealed class PdfCanvas(double width, double height)
{
    private const double Curve = 0.5522847498;
    private readonly StringBuilder _ops = new();
    private string _fill = string.Empty;
    private string _stroke = string.Empty;

    /// <summary>I collegamenti della pagina: dove si clicca, e un indirizzo o un foglio del documento.</summary>
    public List<(double X, double Y, double Width, double Height, string Link)> Links { get; } = [];

    /// <summary>Le trasparenze usate, in centesimi: ognuna e' uno stato grafico del documento.</summary>
    public HashSet<int> Veils { get; } = [];

    public double Width { get; } = width;

    public double Height { get; } = height;

    public byte[] Bytes => Encoding.ASCII.GetBytes(_ops.ToString());

    public void Rect(double x, double y, double w, double h, uint fill, double radius = 0) => Shape(fill, null, 0, 1, () => Outline(x, y, w, h, radius));

    public void Frame(double x, double y, double w, double h, uint stroke, double line, double radius = 0) => Shape(null, stroke, line, 1, () => Outline(x, y, w, h, radius));

    public void Line(double x1, double y1, double x2, double y2, uint stroke, double line) =>
        Poly([(x1, y1), (x2, y2)], null, stroke, line, closed: false);

    /// <summary>La barra di un grafico: tondo solo il capo del dato, in alto o a destra.</summary>
    public void Bar(double x, double y, double w, double h, uint fill, double radius, bool upright) => Shape(fill, null, 0, 1, () =>
    {
        double r = Math.Min(radius, upright ? Math.Min(h, w / 2) : Math.Min(w, h / 2)), k = r * (1 - Curve);
        double right = x + w, bottom = y + h;

        if (upright)
        {
            Move(x, bottom);
            To(x, y + r);
            Bend(x, y + k, x + k, y, x + r, y);
            To(right - r, y);
            Bend(right - k, y, right, y + k, right, y + r);
            To(right, bottom);
        }
        else
        {
            Move(x, y);
            To(right - r, y);
            Bend(right - k, y, right, y + k, right, y + r);
            To(right, bottom - r);
            Bend(right, bottom - k, right - k, bottom, right - r, bottom);
            To(x, bottom);
        }

        _ops.Append("h ");
    });

    public void Circle(double x, double y, double radius, uint fill) => Rect(x - radius, y - radius, radius * 2, radius * 2, fill, radius);

    public void Poly(IReadOnlyList<(double X, double Y)> points, uint? fill, uint? stroke, double line, bool closed, double opacity = 1) =>
        Shape(fill, stroke, line, opacity, () =>
        {
            Move(points[0].X, points[0].Y);

            for (int i = 1; i < points.Count; i++)
            {
                To(points[i].X, points[i].Y);
            }

            // un punto solo e' un tocco di penna: una riga lunga niente, con le punte tonde
            if (points.Count == 1)
            {
                To(points[0].X, points[0].Y);
            }

            if (closed)
            {
                _ops.Append("h ");
            }
        });

    /// <summary>Una fetta di torta (o di ciambella): gli angoli in radianti dall'alto, in senso orario.</summary>
    public void Slice(double x, double y, double radius, double inner, double start, double sweep, uint fill, uint edge, double line) =>
        Shape(fill, edge, line, 1, () =>
        {
            bool whole = sweep >= (Math.PI * 2) - 1e-4;
            (double X, double Y) first = On(x, y, radius, start);
            Move(first.X, first.Y);
            Arc(x, y, radius, start, sweep);

            if (inner > 0)
            {
                (double X, double Y) back = On(x, y, inner, start + sweep);

                if (whole)
                {
                    _ops.Append("h ");
                    Move(back.X, back.Y);
                }
                else
                {
                    To(back.X, back.Y);
                }

                Arc(x, y, inner, start + sweep, -sweep);
            }
            else if (!whole)
            {
                To(x, y);
            }

            _ops.Append("h ");
        }, evenOdd: true);

    /// <summary>Una riga di segni di un carattere, dalla base della scrittura.</summary>
    public void Text(PdfFont font, double size, double x, double baseline, IEnumerable<ushort> glyphs, uint colour)
    {
        Fill(colour);
        _ops.Append("BT /").Append(font.Name).Append(' ').Append(N(size)).Append(" Tf ")
            .Append(font.Leaning ? "1 0 0.21 1 " : "1 0 0 1 ").Append(N(x)).Append(' ').Append(N(Height - baseline)).Append(" Tm <");

        foreach (ushort glyph in glyphs)
        {
            _ops.Append(glyph.ToString("X4", CultureInfo.InvariantCulture));
        }

        _ops.Append("> Tj ET\n");
    }

    /// <summary>Un'immagine nel rettangolo dato, girata come dice la foto (EXIF, da 1 a 8).</summary>
    public void Picture(PdfPicture picture, double x, double y, double w, double h)
    {
        double bottom = Height - y - h;
        // dove finiscono l'origine, l'asse x e l'asse y dell'immagine (che nel PDF ha lo zero in basso)
        (double a, double b, double c, double d, double e, double f) = picture.Turn switch
        {
            2 => (-w, 0, 0, h, x + w, bottom),
            3 => (-w, 0, 0, -h, x + w, bottom + h),
            4 => (w, 0, 0, -h, x, bottom + h),
            5 => (0, -h, -w, 0, x + w, bottom + h),
            6 => (0, -h, w, 0, x, bottom + h),
            7 => (0, h, w, 0, x, bottom),
            8 => (0, h, -w, 0, x + w, bottom),
            _ => (w, 0.0, 0.0, h, x, bottom)
        };
        _ops.Append("q ").Append(N(a)).Append(' ').Append(N(b)).Append(' ').Append(N(c)).Append(' ').Append(N(d)).Append(' ').Append(N(e)).Append(' ').Append(N(f))
            .Append(" cm /I").Append(picture.Id).Append(" Do Q\n");
    }

    /// <summary>Quello che si disegna dentro resta nel rettangolo.</summary>
    public void Clipped(double x, double y, double w, double h, Action draw)
    {
        _ops.Append("q ");
        Outline(x, y, w, h, 0);
        _ops.Append("W n\n");
        draw();
        _ops.Append("Q\n");
        // il ripristino riporta anche i colori di prima
        (_fill, _stroke) = (string.Empty, string.Empty);
    }

    private void Shape(uint? fill, uint? stroke, double line, double opacity, Action path, bool evenOdd = false)
    {
        int veil = (int)Math.Round(opacity * 100);

        if (veil < 100)
        {
            Veils.Add(veil);
            _ops.Append("q /G").Append(veil).Append(" gs ");
        }

        if (fill is { } inside)
        {
            Fill(inside);
        }

        if (stroke is { } edge)
        {
            string ink = Ink(edge) + " RG " + N(line) + " w 1 J 1 j ";

            if (ink != _stroke)
            {
                _ops.Append(ink);
                _stroke = ink;
            }
        }

        path();
        _ops.Append((fill, stroke) switch { (not null, not null) => evenOdd ? "B*" : "B", (not null, null) => evenOdd ? "f*" : "f", _ => "S" }).Append('\n');

        if (veil < 100)
        {
            _ops.Append("Q\n");
            (_fill, _stroke) = (string.Empty, string.Empty);
        }
    }

    private void Fill(uint colour)
    {
        string ink = Ink(colour) + " rg ";

        if (ink != _fill)
        {
            _ops.Append(ink);
            _fill = ink;
        }
    }

    private static string Ink(uint colour) => $"{N(((colour >> 16) & 255) / 255.0)} {N(((colour >> 8) & 255) / 255.0)} {N((colour & 255) / 255.0)}";

    private void Outline(double x, double y, double w, double h, double radius)
    {
        double r = Math.Min(radius, Math.Min(w, h) / 2);

        if (r <= 0)
        {
            _ops.Append(N(x)).Append(' ').Append(N(Height - y - h)).Append(' ').Append(N(w)).Append(' ').Append(N(h)).Append(" re ");
            return;
        }

        double k = r * (1 - Curve);
        Move(x + r, y);
        To(x + w - r, y);
        Bend(x + w - k, y, x + w, y + k, x + w, y + r);
        To(x + w, y + h - r);
        Bend(x + w, y + h - k, x + w - k, y + h, x + w - r, y + h);
        To(x + r, y + h);
        Bend(x + k, y + h, x, y + h - k, x, y + h - r);
        To(x, y + r);
        Bend(x, y + k, x + k, y, x + r, y);
        _ops.Append("h ");
    }

    private void Arc(double x, double y, double radius, double start, double sweep)
    {
        int parts = Math.Max(1, (int)Math.Ceiling(Math.Abs(sweep) / (Math.PI / 2)));
        double step = sweep / parts, reach = 4.0 / 3 * Math.Tan(step / 4) * radius;

        for (int i = 0; i < parts; i++)
        {
            double from = start + (i * step), to = from + step;
            (double X, double Y) a = On(x, y, radius, from), b = On(x, y, radius, to);
            Bend(a.X + (Math.Cos(from) * reach), a.Y + (Math.Sin(from) * reach), b.X - (Math.Cos(to) * reach), b.Y - (Math.Sin(to) * reach), b.X, b.Y);
        }
    }

    private static (double X, double Y) On(double x, double y, double radius, double angle) => (x + (radius * Math.Sin(angle)), y - (radius * Math.Cos(angle)));

    private void Move(double x, double y) => _ops.Append(N(x)).Append(' ').Append(N(Height - y)).Append(" m ");

    private void To(double x, double y) => _ops.Append(N(x)).Append(' ').Append(N(Height - y)).Append(" l ");

    private void Bend(double x1, double y1, double x2, double y2, double x, double y) =>
        _ops.Append(N(x1)).Append(' ').Append(N(Height - y1)).Append(' ').Append(N(x2)).Append(' ').Append(N(Height - y2)).Append(' ').Append(N(x)).Append(' ').Append(N(Height - y)).Append(" c ");
}
