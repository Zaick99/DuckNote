using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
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

    private const int Depth = 100;
    private static readonly string[] NibNames = [L.T("fine"), L.T("medio"), L.T("grosso")];

    private readonly InkCanvas _sheet = new() { EditingMode = InkCanvasEditingMode.Ink };
    private readonly List<StrokeCollection> _undo = [];
    private readonly List<StrokeCollection> _redo = [];
    private readonly List<(Border Dot, Color Colour)> _swatches = [];
    private readonly byte[] _original;
    private StrokeCollection _last = [];
    private Button? _nibChip;
    private Ellipse? _nibDot;
    private Button? _markerChip;
    private Button? _eraserChip;
    private Button? _undoChip;
    private Button? _redoChip;
    private Button? _wipeChip;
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
        _last = _sheet.Strokes.Clone();
        _sheet.Strokes.StrokesChanged += OnStrokes;

        StackPanel tools = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 8, 4) };

        if (_readable)
        {
            foreach (string ink in Inks)
            {
                tools.Children.Add(Swatch(Fixed(ink)));
            }

            tools.Children.Add(Gap());
            tools.Children.Add(_nibChip = NibChip());
            tools.Children.Add(_markerChip = Chips.Icon("\uE7E6", L.T("Evidenziatore (di nuovo: torna la penna)"), Marker));
            tools.Children.Add(_eraserChip = Chips.Icon("\uE75C", L.T("Gomma: tocca un tratto per toglierlo (di nuovo: torna la penna)"), Erase));
            tools.Children.Add(Gap());
            tools.Children.Add(_undoChip = Chips.Icon("\uE7A7", L.T("Annulla (Ctrl+Z)"), Undo));
            tools.Children.Add(_redoChip = Chips.Icon("\uE7A6", L.T("Ripeti (Ctrl+Y)"), Redo));
            tools.Children.Add(_wipeChip = Chips.Icon("\uE74D", L.T("Svuota il disegno (si può annullare)"), Wipe));
            ShowTools();

            // un clic nel disegno (o sui suoi tasti) e Ctrl+Z / Ctrl+Y vanno ai suoi tratti
            PreviewMouseDown += (_, _) => Active = this;
            Unloaded += (_, _) =>
            {
                if (ReferenceEquals(Active, this))
                {
                    Active = null;
                }
            };
        }
        else
        {
            // non e' un disegno leggibile: resta com'e', e lo si dice
            _sheet.EditingMode = InkCanvasEditingMode.None;
            _sheet.Children.Add(new TextBlock
            {
                Text = L.T("Questo disegno non si sa leggere: resta nella nota com'è, intatto."),
                Margin = new Thickness(10),
                TextWrapping = TextWrapping.Wrap,
                Foreground = new SolidColorBrush(Fixed("LabelSecondary"))
            });
        }

        SetRow(_sheet, 1);
        Children.Add(tools);
        Children.Add(_sheet);
        System.Windows.Automation.AutomationProperties.SetName(_sheet, L.T("Disegno a mano libera"));
    }

    public event Action? Changed;

    /// <summary>
    /// Il disegno su cui si sta lavorando: l'ultimo toccato col mouse, finche' non si torna al
    /// testo (un clic fuori, o si scrive). Annulla e Ripeti della nota vanno ai suoi tratti.
    /// </summary>
    public static SketchPad? Active { get; private set; }

    /// <summary>Si torna al testo: Annulla e Ripeti tornano alla nota.</summary>
    public static void Leave() => Active = null;

    /// <summary>Il disegno che contiene questo elemento (un clic, un tasto), se c'e'.</summary>
    public static SketchPad? Owning(DependencyObject? element)
    {
        for (DependencyObject? at = element; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is SketchPad pad)
            {
                return pad;
            }
        }

        return null;
    }

    public bool CanUndo => _undo.Count > 0;

    public bool CanRedo => _redo.Count > 0;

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

    /// <summary>Un disegno della versione di prima (inchiostro ISF) nel formato unico; null se non lo e'.</summary>
    public static byte[]? Unified(byte[] bytes)
    {
        try
        {
            using MemoryStream stream = new(bytes, writable: false);
            return Write(new StrokeCollection(stream));
        }
        catch (Exception problem) when (problem is ArgumentException or IOException or InvalidOperationException)
        {
            return null;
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

        // ogni modifica si puo' annullare: si tiene la fotografia di prima (nell'ordine di prima,
        // cosi' un tratto annullato torna sopra o sotto agli altri com'era)
        Push(_undo, _last);
        _redo.Clear();
        _last = _sheet.Strokes.Clone();
        _touched = true;
        ShowTools();
        Changed?.Invoke();
    }

    /// <summary>Toglie l'ultima modifica ai tratti (un tratto, una gomma, lo svuotamento).</summary>
    public void Undo() => Step(_undo, _redo);

    /// <summary>Rimette l'ultima modifica annullata.</summary>
    public void Redo() => Step(_redo, _undo);

    private void Step(List<StrokeCollection> from, List<StrokeCollection> to)
    {
        if (from.Count == 0)
        {
            return;
        }

        StrokeCollection target = from[^1];
        from.RemoveAt(from.Count - 1);
        Push(to, _last);
        _restoring = true;

        try
        {
            _sheet.Strokes.Clear();
            _sheet.Strokes.Add(target.Clone());
        }
        finally
        {
            _restoring = false;
        }

        _last = _sheet.Strokes.Clone();
        _touched = true;
        ShowTools();
        Changed?.Invoke();
    }

    private static void Push(List<StrokeCollection> stack, StrokeCollection shot)
    {
        stack.Add(shot);

        if (stack.Count > Depth)
        {
            stack.RemoveAt(0);
        }
    }

    private void Wipe()
    {
        if (_sheet.Strokes.Count > 0)
        {
            _sheet.Strokes.Clear();
        }
    }

    /// <summary>I tasti dicono lo stato: colore e strumento scelti accesi, Annulla e Ripeti quando servono.</summary>
    private void ShowTools()
    {
        bool erasing = _sheet.EditingMode == InkCanvasEditingMode.EraseByStroke;

        foreach ((Border dot, Color colour) in _swatches)
        {
            bool chosen = !erasing && !_marker && colour == _ink;
            dot.BorderThickness = new Thickness(chosen ? 2 : 1);
            dot.SetResourceReference(Border.BorderBrushProperty, chosen ? "Accent" : "BorderControl");
        }

        Light(_markerChip, _marker && !erasing);
        Light(_eraserChip, erasing);

        if (_nibChip is not null && _nibDot is not null)
        {
            double size = Math.Max(3, DrawingDoc.Nibs[_nib] + 2);
            _nibDot.Width = size;
            _nibDot.Height = size;
            _nibChip.ToolTip = L.F($"Spessore della penna: {NibNames[Math.Min(_nib, NibNames.Length - 1)]} (clic: il prossimo)");
        }

        if (_undoChip is not null)
        {
            _undoChip.IsEnabled = CanUndo;
        }

        if (_redoChip is not null)
        {
            _redoChip.IsEnabled = CanRedo;
        }

        if (_wipeChip is not null)
        {
            _wipeChip.IsEnabled = _sheet.Strokes.Count > 0;
        }
    }

    private static void Light(Button? chip, bool on)
    {
        if (chip is null)
        {
            return;
        }

        if (on)
        {
            chip.SetResourceReference(Control.BackgroundProperty, "AccentSoft");
            chip.SetResourceReference(Control.ForegroundProperty, "AccentInk");
        }
        else
        {
            chip.ClearValue(Control.BackgroundProperty);
            chip.ClearValue(Control.ForegroundProperty);
        }

        if (chip.Content is TextBlock glyph)
        {
            if (on)
            {
                glyph.SetResourceReference(TextBlock.ForegroundProperty, "AccentInk");
            }
            else
            {
                glyph.ClearValue(TextBlock.ForegroundProperty);
            }
        }
    }

    /// <summary>Lo spessore si vede: un punto grande quanto il tratto.</summary>
    private Button NibChip()
    {
        Button chip = Chips.Icon(string.Empty, L.T("Spessore della penna"), Thicker);
        _nibDot = new Ellipse { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        _nibDot.SetResourceReference(Shape.FillProperty, "Label");
        chip.Content = _nibDot;
        return chip;
    }

    private static Border Gap()
    {
        Border line = new() { Width = 1, Height = 14, Margin = new Thickness(4, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        line.SetResourceReference(Border.BackgroundProperty, "Separator");
        return line;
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
        ShowTools();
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

    private void Erase()
    {
        _sheet.EditingMode = _sheet.EditingMode == InkCanvasEditingMode.EraseByStroke
            ? InkCanvasEditingMode.Ink
            : InkCanvasEditingMode.EraseByStroke;
        ShowTools();
    }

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
            ToolTip = L.T("Colore del tratto"),
            VerticalAlignment = VerticalAlignment.Center
        };

        dot.SetResourceReference(Border.BorderBrushProperty, "BorderControl");
        dot.BorderThickness = new Thickness(1);
        _swatches.Add((dot, colour));
        dot.MouseLeftButtonUp += (_, _) =>
        {
            _ink = colour;
            _marker = false;
            Pen();
        };

        return dot;
    }
}
