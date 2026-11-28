using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using DuckNote.App.Theme;
using DuckNote.Notes.Notebook;

namespace DuckNote.App.Editor;

/// <summary>
/// Il foglio su cui si disegna col mouse, nel formato unico di DuckNote (<see cref="DrawingDoc"/>):
/// i disegni fatti sul Mac si vedono e si modificano anche qui, e viceversa. I disegni della
/// versione di prima (inchiostro ISF) si leggono ancora. Un disegno aperto e non toccato torna
/// indietro con gli stessi byte; uno modificato si salva nel formato unico. Un disegno che non si
/// sa leggere resta com'e', in sola lettura: niente lo sovrascrive con un foglio vuoto.
/// Carta e inchiostro qui usano la tavolozza chiara; nel file i colori sono nomi del tema.
/// </summary>
public sealed class SketchPad : Grid
{
    private static readonly string[] Inks = ["Label", "Blue", "Green", "Red", "Orange", "Purple"];

    private readonly InkCanvas _sheet = new() { EditingMode = InkCanvasEditingMode.Ink };
    private readonly Stack<StrokeCollection> _undo = new();
    private readonly byte[] _original;
    private readonly bool _readable;
    private bool _touched;
    private bool _restoring;
    private int _nib;
    private bool _marker;
    private Color _ink;

    public SketchPad(byte[] bytes)
    {
        _original = bytes;
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        _sheet.Background = new SolidColorBrush(Fixed("Paper"));
        _ink = Fixed(Inks[0]);
        Pen();

        _readable = Load(bytes);
        _sheet.Strokes.StrokesChanged += OnStrokes;

        StackPanel tools = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 4) };

        if (_readable)
        {
            foreach (string ink in Inks)
            {
                tools.Children.Add(Swatch(Fixed(ink)));
            }

            tools.Children.Add(Chips.Icon("\uE76F", "Spessore del tratto: fine, medio, grosso", Thicker));
            tools.Children.Add(Chips.Icon("\uE7E6", "Evidenziatore", Marker));
            tools.Children.Add(Chips.Icon("\uE75C", "Gomma: tocca un tratto per toglierlo", Erase));
            tools.Children.Add(Chips.Icon("\uE7A7", "Annulla l'ultimo tratto", Undo));
            tools.Children.Add(Chips.Icon("\uE74D", "Svuota il foglio", Wipe));
        }
        else
        {
            // non e' un disegno leggibile: resta com'e', e lo si dice
            _sheet.EditingMode = InkCanvasEditingMode.None;
            _sheet.Children.Add(new TextBlock
            {
                Text = "Questo disegno non si sa leggere: resta nella nota com'è, intatto.",
                Margin = new Thickness(10),
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Fixed("LabelSecondary"))
            });
        }

        SetRow(_sheet, 1);
        Children.Add(tools);
        Children.Add(_sheet);
        System.Windows.Automation.AutomationProperties.SetName(_sheet, "Disegno a mano libera");
    }

    public event Action? Changed;

    /// <summary>
    /// I byte del disegno: quelli di prima se non e' stato toccato (anche un ISF o un formato che
    /// non si sa leggere), altrimenti il formato unico.
    /// </summary>
    public byte[] Save() => _touched && _readable ? Write(_sheet.Strokes) : _original;

    private bool Load(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return true;
        }

        if (DrawingDoc.Read(bytes) is { } drawing)
        {
            StrokeCollection strokes = [];

            foreach (DrawingStroke stroke in drawing.Strokes)
            {
                StylusPointCollection points = [];

                for (int i = 0; i + 1 < stroke.Points.Count; i += 2)
                {
                    points.Add(new StylusPoint(stroke.Points[i], stroke.Points[i + 1]));
                }

                strokes.Add(new Stroke(points, Attributes(Fixed(stroke.Colour), stroke.Width, stroke.Highlighter)));
            }

            _sheet.Strokes = strokes;
            return true;
        }

        // la versione di prima scriveva inchiostro ISF
        try
        {
            using MemoryStream stream = new(bytes, writable: false);
            _sheet.Strokes = new StrokeCollection(stream);
            return true;
        }
        catch (Exception problem) when (problem is ArgumentException or IOException or InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>I tratti di WPF nel formato unico: colori al nome del tema piu' vicino.</summary>
    private static byte[] Write(StrokeCollection strokes)
    {
        DrawingDoc drawing = new();

        foreach (Stroke stroke in strokes)
        {
            List<double> points = new(stroke.StylusPoints.Count * 2);

            foreach (StylusPoint point in stroke.StylusPoints)
            {
                points.Add(point.X);
                points.Add(point.Y);
            }

            Color colour = stroke.DrawingAttributes.Color;
            bool highlighter = stroke.DrawingAttributes.IsHighlighter;
            string token = DrawingDoc.NearestColour(colour.R, colour.G, colour.B, name =>
            {
                Color known = Fixed(name);
                return (known.R, known.G, known.B);
            }, highlighter);

            drawing.Strokes.Add(new DrawingStroke(token, stroke.DrawingAttributes.Width, highlighter, points));
        }

        return drawing.Write();
    }

    private void OnStrokes(object? sender, StrokeCollectionChangedEventArgs e)
    {
        if (_restoring)
        {
            return;
        }

        // ogni modifica si puo' annullare: si tiene la fotografia di prima
        StrokeCollection before = _sheet.Strokes.Clone();

        foreach (Stroke added in e.Added)
        {
            if (before.FirstOrDefault(stroke => stroke.StylusPoints.SequenceEqual(added.StylusPoints)) is { } copy)
            {
                before.Remove(copy);
            }
        }

        foreach (Stroke removed in e.Removed)
        {
            before.Add(removed.Clone());
        }

        _undo.Push(before);
        _touched = true;
        Changed?.Invoke();
    }

    private void Undo()
    {
        if (_undo.Count == 0)
        {
            return;
        }

        _restoring = true;

        try
        {
            _sheet.Strokes.Clear();
            _sheet.Strokes.Add(_undo.Pop());
        }
        finally
        {
            _restoring = false;
        }

        _touched = true;
        Changed?.Invoke();
    }

    private void Wipe()
    {
        if (_sheet.Strokes.Count > 0)
        {
            _sheet.Strokes.Clear();
        }
    }

    private static Color Fixed(string token) => ThemeTokens.Parse(ThemeTokens.Colour("light", token));

    private static DrawingAttributes Attributes(Color colour, double width, bool highlighter) => new()
    {
        Color = highlighter ? Fixed("Yellow") : colour,
        Width = width,
        Height = width,
        FitToCurve = true,
        IsHighlighter = highlighter,
        StylusTip = highlighter ? StylusTip.Rectangle : StylusTip.Ellipse
    };

    private void Pen()
    {
        _sheet.EditingMode = InkCanvasEditingMode.Ink;
        _sheet.DefaultDrawingAttributes = Attributes(_ink, _marker ? DrawingDoc.HighlighterWidth : DrawingDoc.Nibs[_nib], _marker);
    }

    private void Thicker()
    {
        _nib = (_nib + 1) % DrawingDoc.Nibs.Count;
        _marker = false;
        Pen();
    }

    private void Marker()
    {
        _marker = !_marker;
        Pen();
    }

    private void Erase() =>
        _sheet.EditingMode = _sheet.EditingMode == InkCanvasEditingMode.EraseByStroke
            ? InkCanvasEditingMode.Ink
            : InkCanvasEditingMode.EraseByStroke;

    private Border Swatch(Color colour)
    {
        Border dot = new()
        {
            Width = 14,
            Height = 14,
            CornerRadius = new CornerRadius(7),
            Margin = new Thickness(0, 0, 5, 0),
            Background = new SolidColorBrush(colour),
            Cursor = Cursors.Hand,
            ToolTip = "Colore del tratto",
            VerticalAlignment = VerticalAlignment.Center
        };

        dot.SetResourceReference(Border.BorderBrushProperty, "BorderControl");
        dot.BorderThickness = new Thickness(1);
        dot.MouseLeftButtonUp += (_, _) =>
        {
            _ink = colour;
            _marker = false;
            Pen();
        };

        return dot;
    }
}
