using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using DuckNote.App.Theme;
using DuckNote.Notes.Charts;

namespace DuckNote.App.Editor;

/// <summary>
/// Disegna un <see cref="ChartSpec"/> come lo impagina <see cref="ChartLayout"/> (lo stesso
/// calcolo del Mac): colonne, barre, linea, area, torta o ciambella. Le serie prendono i colori
/// della <see cref="ChartPalette"/> del modo (chiaro o scuro), i testi quelli del testo del
/// tema; cambiando tema si ridisegna. Col mouse sopra una barra, un punto o una fetta compare
/// il suo valore.
/// </summary>
public sealed class ChartPainter : FrameworkElement
{
    private static readonly Dictionary<string, SolidColorBrush> Tints = [];

    private readonly ToolTip _tip = new() { Placement = PlacementMode.Relative, HasDropShadow = true };
    private ChartSpec _spec = ChartSpec.Read(string.Empty);
    private ChartPicture? _picture;

    public ChartPainter()
    {
        _tip.PlacementTarget = this;
        Loaded += (_, _) => ThemeManager.Changed += Retheme;
        Unloaded += (_, _) =>
        {
            ThemeManager.Changed -= Retheme;
            _tip.IsOpen = false;
        };
        MouseMove += (_, e) => Hover(e.GetPosition(this));
        MouseLeave += (_, _) => _tip.IsOpen = false;
    }

    public ChartSpec Spec
    {
        get => _spec;
        set
        {
            _spec = value;
            InvalidateVisual();
        }
    }

    /// <summary>Il colore del foglio sotto al grafico: fa lo stacco fra le fette e l'anello dei punti.</summary>
    public Brush? Surface { get; set; }

    private void Retheme(string _) => InvalidateVisual();

    protected override void OnRender(DrawingContext paint)
    {
        // trasparente ma pieno: il mouse si sente anche fra una barra e l'altra
        paint.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));

        if (ActualWidth < 60 || ActualHeight < 40)
        {
            _picture = null;
            return;
        }

        bool dark = ThemeManager.Effective == "dark";
        _picture = ChartLayout.Build(_spec, ActualWidth, ActualHeight);

        foreach (ChartMark mark in _picture.Marks)
        {
            Draw(paint, mark, dark);
        }
    }

    private void Draw(DrawingContext paint, ChartMark mark, bool dark)
    {
        switch (mark)
        {
            case ChartRule rule:
                Rule(paint, rule);
                break;
            case ChartBar bar when bar.Width > 0.2 && bar.Height > 0.2:
                paint.DrawGeometry(Ink(bar.Ink, dark), null, BarShape(bar));
                break;
            case ChartArea area when area.Points.Count > 1:
                Brush wash = Ink(area.Ink, dark).CloneCurrentValue();
                wash.Opacity = area.Opacity;
                Still(wash);
                paint.DrawGeometry(wash, null, Polygon([.. area.Points, new ChartXY(area.Points[^1].X, area.Floor), new ChartXY(area.Points[0].X, area.Floor)]));
                break;
            case ChartLine line when line.Points.Count > 1:
                Pen stroke = new(Ink(line.Ink, dark), line.Width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                Still(stroke);
                paint.DrawGeometry(null, stroke, Polyline(line.Points));
                break;
            case ChartDot dot:
                paint.DrawEllipse(Paper(), null, new Point(dot.X, dot.Y), dot.Radius + 2, dot.Radius + 2);
                paint.DrawEllipse(Ink(dot.Ink, dark), null, new Point(dot.X, dot.Y), dot.Radius, dot.Radius);
                break;
            case ChartSlice slice when slice.Sweep > 0:
                Pen gap = new(Paper(), 2) { LineJoin = PenLineJoin.Round };
                Still(gap);
                paint.DrawGeometry(Ink(slice.Ink, dark), gap, SliceShape(slice));
                break;
            case ChartSwatch swatch:
                paint.DrawRoundedRectangle(Ink(swatch.Ink, dark), null, new Rect(swatch.X, swatch.Y, swatch.Size, swatch.Size), 2.5, 2.5);
                break;
            case ChartText text when text.Text.Length > 0 && text.Room > 4:
                Write(paint, text, dark);
                break;
        }
    }

    // ------------------------------------------------------------------ forme

    /// <summary>
    /// Congela quello che si puo'. I pennelli del tema sono vivi (cambiano colore da soli col tema) e
    /// una penna che ne usa uno non si congela: provarci e' un'eccezione, e nel mezzo
    /// dell'impaginazione ferma l'intera nota.
    /// </summary>
    private static void Still(Freezable paint)
    {
        if (paint.CanFreeze)
        {
            paint.Freeze();
        }
    }

    /// <summary>Le righe a filo: sul mezzo pixel, cosi' restano sottili e nette.</summary>
    private static void Rule(DrawingContext paint, ChartRule rule)
    {
        Pen hair = new(rule.Ink == "axis" ? Palette.TableLine : Palette.Hairline, 1);
        Still(hair);
        bool flat = Math.Abs(rule.Y1 - rule.Y2) < 0.5;
        double x1 = flat ? rule.X1 : Math.Round(rule.X1) + 0.5;
        double x2 = flat ? rule.X2 : Math.Round(rule.X2) + 0.5;
        double y1 = flat ? Math.Round(rule.Y1) + 0.5 : rule.Y1;
        double y2 = flat ? Math.Round(rule.Y2) + 0.5 : rule.Y2;
        paint.DrawLine(hair, new Point(x1, y1), new Point(x2, y2));
    }

    /// <summary>La barra col capo del dato arrotondato di 4 e la base dritta.</summary>
    private static Geometry BarShape(ChartBar bar)
    {
        StreamGeometry shape = new();
        double x = bar.X;
        double y = bar.Y;
        double w = bar.Width;
        double h = bar.Height;

        using (StreamGeometryContext draw = shape.Open())
        {
            if (bar.End == ChartEnd.Top)
            {
                double r = Math.Min(4, Math.Min(h, w / 2));
                draw.BeginFigure(new Point(x, y + h), isFilled: true, isClosed: true);
                draw.LineTo(new Point(x, y + r), false, false);
                draw.ArcTo(new Point(x + r, y), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                draw.LineTo(new Point(x + w - r, y), false, false);
                draw.ArcTo(new Point(x + w, y + r), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                draw.LineTo(new Point(x + w, y + h), false, false);
            }
            else
            {
                double r = Math.Min(4, Math.Min(w, h / 2));
                draw.BeginFigure(new Point(x, y), isFilled: true, isClosed: true);
                draw.LineTo(new Point(x + w - r, y), false, false);
                draw.ArcTo(new Point(x + w, y + r), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                draw.LineTo(new Point(x + w, y + h - r), false, false);
                draw.ArcTo(new Point(x + w - r, y + h), new Size(r, r), 0, false, SweepDirection.Clockwise, false, false);
                draw.LineTo(new Point(x, y + h), false, false);
            }
        }

        shape.Freeze();
        return shape;
    }

    private static Geometry SliceShape(ChartSlice slice)
    {
        Point centre = new(slice.X, slice.Y);

        if (slice.Sweep >= Math.PI * 2 - 1e-4)
        {
            Geometry whole = new EllipseGeometry(centre, slice.Radius, slice.Radius);
            return slice.Inner > 0
                ? new CombinedGeometry(GeometryCombineMode.Exclude, whole, new EllipseGeometry(centre, slice.Inner, slice.Inner))
                : whole;
        }

        StreamGeometry shape = new();
        bool large = slice.Sweep > Math.PI;

        using (StreamGeometryContext draw = shape.Open())
        {
            if (slice.Inner > 0)
            {
                draw.BeginFigure(On(centre, slice.Inner, slice.Start), true, true);
                draw.LineTo(On(centre, slice.Radius, slice.Start), true, true);
                draw.ArcTo(On(centre, slice.Radius, slice.Start + slice.Sweep), new Size(slice.Radius, slice.Radius), 0, large, SweepDirection.Clockwise, true, true);
                draw.LineTo(On(centre, slice.Inner, slice.Start + slice.Sweep), true, true);
                draw.ArcTo(On(centre, slice.Inner, slice.Start), new Size(slice.Inner, slice.Inner), 0, large, SweepDirection.Counterclockwise, true, true);
            }
            else
            {
                draw.BeginFigure(centre, true, true);
                draw.LineTo(On(centre, slice.Radius, slice.Start), true, true);
                draw.ArcTo(On(centre, slice.Radius, slice.Start + slice.Sweep), new Size(slice.Radius, slice.Radius), 0, large, SweepDirection.Clockwise, true, true);
            }
        }

        shape.Freeze();
        return shape;
    }

    /// <summary>Un punto sul cerchio: l'angolo conta in senso orario dalle ore 12.</summary>
    private static Point On(Point centre, double radius, double angle) =>
        new(centre.X + radius * Math.Sin(angle), centre.Y - radius * Math.Cos(angle));

    private static Geometry Polyline(IReadOnlyList<ChartXY> points)
    {
        StreamGeometry shape = new();

        using (StreamGeometryContext draw = shape.Open())
        {
            draw.BeginFigure(new Point(points[0].X, points[0].Y), false, false);

            for (int i = 1; i < points.Count; i++)
            {
                draw.LineTo(new Point(points[i].X, points[i].Y), true, true);
            }
        }

        shape.Freeze();
        return shape;
    }

    private static Geometry Polygon(IReadOnlyList<ChartXY> points)
    {
        StreamGeometry shape = new();

        using (StreamGeometryContext draw = shape.Open())
        {
            draw.BeginFigure(new Point(points[0].X, points[0].Y), true, true);

            for (int i = 1; i < points.Count; i++)
            {
                draw.LineTo(new Point(points[i].X, points[i].Y), false, false);
            }
        }

        shape.Freeze();
        return shape;
    }

    private void Write(DrawingContext paint, ChartText text, bool dark)
    {
        FormattedText written = new(text.Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(new FontFamily(Doc.TextFonts), FontStyles.Normal, text.Bold ? FontWeights.SemiBold : FontWeights.Normal, FontStretches.Normal),
            text.Size, Ink(text.Ink, dark), VisualTreeHelper.GetDpi(this).PixelsPerDip)
        {
            MaxTextWidth = Math.Max(4, text.Room),
            MaxLineCount = 1,
            Trimming = TextTrimming.CharacterEllipsis
        };

        double width = written.WidthIncludingTrailingWhitespace;
        double x = text.Anchor switch
        {
            ChartAnchor.Middle => text.X - width / 2,
            ChartAnchor.End => text.X - width,
            _ => text.X
        };

        paint.DrawText(written, new Point(x, text.Y - written.Height / 2));
    }

    // ------------------------------------------------------------------ colori

    private Brush Paper() => Surface ?? Palette.Of("BgContent");

    private static Brush Ink(string key, bool dark) => key switch
    {
        "label" => Palette.Text,
        "secondary" => Palette.Secondary,
        "tertiary" => Palette.Tertiary,
        "grid" => Palette.Hairline,
        "axis" => Palette.TableLine,
        _ => Tint(ChartPalette.Hex(key, dark) ?? ChartPalette.OtherLight)
    };

    private static SolidColorBrush Tint(string hex)
    {
        if (!Tints.TryGetValue(hex, out SolidColorBrush? brush))
        {
            brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            brush.Freeze();
            Tints[hex] = brush;
        }

        return brush;
    }

    // ------------------------------------------------------------------ il valore col mouse sopra

    private void Hover(Point at)
    {
        string tip = _picture is null ? string.Empty : TipAt(_picture, at.X, at.Y);

        if (tip.Length == 0)
        {
            _tip.IsOpen = false;
            return;
        }

        _tip.Content = tip;
        _tip.HorizontalOffset = at.X + 14;
        _tip.VerticalOffset = at.Y + 16;
        _tip.IsOpen = true;
    }

    private static double Distance(double dx, double dy) => Math.Sqrt(dx * dx + dy * dy);

    /// <summary>Il segno sotto al mouse (barre e punti con un margine: non si deve centrare un pixel).</summary>
    public static string TipAt(ChartPicture picture, double x, double y)
    {
        for (int i = picture.Marks.Count - 1; i >= 0; i--)
        {
            switch (picture.Marks[i])
            {
                case ChartDot dot when Distance(x - dot.X, y - dot.Y) <= Math.Max(12, dot.Radius + 6):
                    return dot.Tip;
                case ChartBar bar when bar.End == ChartEnd.Top
                    && x >= bar.X - 4 && x <= bar.X + bar.Width + 4 && y >= Math.Min(bar.Y, bar.Y + bar.Height - 12) && y <= bar.Y + bar.Height:
                    return bar.Tip;
                case ChartBar bar when bar.End == ChartEnd.Right
                    && y >= bar.Y - 3 && y <= bar.Y + bar.Height + 3 && x >= bar.X && x <= Math.Max(bar.X + bar.Width, bar.X + 12):
                    return bar.Tip;
                case ChartSlice slice:
                    double distance = Distance(x - slice.X, y - slice.Y);

                    if (distance <= slice.Radius && distance >= slice.Inner)
                    {
                        double angle = Math.Atan2(x - slice.X, slice.Y - y);
                        angle = angle < 0 ? angle + Math.PI * 2 : angle;

                        if (angle >= slice.Start && angle < slice.Start + slice.Sweep)
                        {
                            return slice.Tip;
                        }
                    }

                    break;
            }
        }

        return string.Empty;
    }
}
