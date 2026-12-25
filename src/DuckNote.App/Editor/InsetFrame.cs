using System.ComponentModel;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DuckNote.Notes.Charts;
using DuckNote.Notes.Notebook;

namespace DuckNote.App.Editor;

/// <summary>
/// La cornice di un riquadro nel testo: il nome, i suoi attrezzi, la croce per toglierlo, e i
/// bordi in basso e a destra da trascinare per altezza e larghezza. Dentro: un foglio da
/// disegno, un'immagine o un grafico. Il bordo destro portato fino in fondo mette il riquadro a
/// tutta larghezza: la colonna intera, con il testo sopra e sotto e mai accanto.
/// </summary>
public sealed class InsetFrame : Border
{
    /// <summary>Lo stacco fra una cornice e la parola o la cornice che segue.</summary>
    public const double Apart = 8;

    private const double Grip = 7;

    private readonly SketchPad? _pad;
    private readonly ChartPainter? _chart;
    private Image? _picture;
    private Grid? _bar;
    private bool _chosen;
    private double _heightAtGrip;
    private bool _fitted;

    public InsetFrame(Inset inset)
    {
        Inset = inset;
        CornerRadius = new CornerRadius(8);
        BorderThickness = new Thickness(1);
        SnapsToDevicePixels = true;
        Height = inset.Address.Height;
        SetResourceReference(BorderBrushProperty, "TableBorder");
        SetResourceReference(BackgroundProperty, "BgContent");

        Grid frame = new();
        frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frame.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        frame.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        frame.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        frame.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        FrameworkElement body = inset.Kind switch
        {
            InsetKind.Drawing => _pad = new SketchPad(inset.Bytes),
            InsetKind.Chart => _chart = new ChartPainter { Spec = ChartSpec.Read(ChartText(inset)) },
            _ => _picture = Picture(inset.Bytes)
        };

        if (_pad is not null)
        {
            _pad.Changed += () => Changed?.Invoke();
        }

        Grid.SetRow(body, 1);
        frame.Children.Add(Header());
        frame.Children.Add(body);
        frame.Children.Add(Taller());
        frame.Children.Add(Wider());

        Child = frame;

        // Un clic sul riquadro resta al riquadro: il foglio non lo prende per l'inizio di una
        // selezione, che coprirebbe tutta la cornice del colore della selezione. I tasti, le
        // maniglie e il disegno il clic lo usano da se' e qui non arriva.
        MouseLeftButtonDown += (_, e) => e.Handled = true;
    }

    /// <summary>
    /// Nascosta alla serializzazione: togliere un oggetto da un RichTextBox vivo fa passare
    /// l'oggetto a XamlWriter per l'annullamento, e una proprieta' piena di un tipo qualsiasi lo
    /// farebbe saltare a meta' modifica.
    /// </summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Inset Inset { get; }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Func<string, string?>? AskForChart { get; set; }

    public event Action? Changed;

    public event Action<InsetFrame>? Removed;

    /// <summary>La zattera che tiene la cornice nel testo, se e' in pagina.</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public Floater? Raft => Parent is BlockUIContainer holder ? holder.Parent as Floater : null;

    /// <summary>
    /// Dentro la selezione: lo dice con un anello invece di finire sotto il velo della
    /// selezione, che sta sopra a tutto e coprirebbe proprio il disegno che si guarda.
    /// </summary>
    public bool Chosen
    {
        get => _chosen;
        set
        {
            if (_chosen == value)
            {
                return;
            }

            _chosen = value;
            SetResourceReference(BorderBrushProperty, value ? "Accent" : "TableBorder");
            BorderThickness = new Thickness(value ? 2 : 1);
        }
    }

    /// <summary>A tutta larghezza: la zattera prende la colonna intera e non lascia testo accanto.</summary>
    public bool Full => Raft is { } raft ? InsetRafts.IsFull(raft) : Inset.Address.Full;

    /// <summary>
    /// Porta nel riquadro i byte e la misura che ha adesso. A tutta larghezza la misura scritta e'
    /// quella vera di adesso: serve alle versioni che non conoscono la tutta larghezza.
    /// </summary>
    public void Harvest()
    {
        if (_pad is not null)
        {
            Inset.Bytes = _pad.Save();
        }

        bool full = Full;
        double width = full
            ? ActualWidth > 0 ? Math.Clamp(Math.Round(ActualWidth), InsetAddress.LeastWidth, InsetAddress.MostWidth) : Inset.Address.Width
            : Raft is { Width: var wide } && !double.IsNaN(wide) ? Math.Round(wide) : Inset.Address.Width;

        Inset.Address = Inset.Address with { Height = Math.Round(Height), Width = width, Full = full };
    }

    private Grid Header()
    {
        Grid bar = new();
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        TextBlock name = new()
        {
            Text = Inset.Title,
            FontSize = 10.5,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(10, 6, 0, 4),
            VerticalAlignment = VerticalAlignment.Center
        };
        name.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");

        StackPanel tools = new()
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 2, 4, 0)
        };

        if (_chart is not null)
        {
            tools.Children.Add(Chips.Icon("", L.T("Modifica i numeri del grafico"), EditChart));
        }

        tools.Children.Add(Chips.Icon("", L.T("Togli il riquadro dalla nota"), () => Removed?.Invoke(this), "Red"));

        Grid.SetColumn(tools, 1);
        bar.Children.Add(name);
        bar.Children.Add(tools);
        _bar = bar;

        return bar;
    }

    private static Image Picture(byte[] bytes)
    {
        Image shown = new() { Stretch = Stretch.Uniform, Margin = new Thickness(6, 0, 6, 6) };

        if (bytes.Length == 0)
        {
            return shown;
        }

        try
        {
            BitmapImage picture = new();
            picture.BeginInit();
            picture.CacheOption = BitmapCacheOption.OnLoad;
            picture.StreamSource = new MemoryStream(bytes, writable: false);
            picture.EndInit();
            picture.Freeze();
            shown.Source = picture;
        }
        catch (Exception problem) when (problem is NotSupportedException or IOException or ArgumentException)
        {
            shown.ToolTip = L.T("Immagine non leggibile");
        }

        return shown;
    }

    private Thumb Taller()
    {
        Thumb grip = Handle(Cursors.SizeNS, L.T("Trascina per cambiare l'altezza"), wide: false);
        grip.Height = Grip;

        grip.DragDelta += (_, drag) =>
        {
            double wanted = Math.Clamp(Height + drag.VerticalChange, InsetAddress.LeastHeight, InsetAddress.MostHeight);

            if (Math.Abs(wanted - Height) >= 0.5)
            {
                Height = wanted;
                Changed?.Invoke();
            }
        };

        Grid.SetRow(grip, 2);
        Grid.SetColumnSpan(grip, 2);

        return grip;
    }

    /// <summary>
    /// La larghezza e' della zattera, non della cornice: e' lei che decide il posto per le parole
    /// accanto. Fino in fondo (accanto resterebbe una striscia in cui il testo non si legge) la
    /// zattera va a tutta larghezza; tornando indietro si stacca e torna di fianco al testo.
    /// </summary>
    private Thumb Wider()
    {
        Thumb grip = Handle(Cursors.SizeWE, L.T("Trascina per cambiare la larghezza (fino in fondo: tutta la riga)"), wide: true);
        grip.Width = Grip;

        grip.DragStarted += (_, _) =>
        {
            _heightAtGrip = Height;
            _fitted = false;
        };

        grip.DragDelta += (_, drag) =>
        {
            if (Raft is not { } raft)
            {
                return;
            }

            bool wasFull = InsetRafts.IsFull(raft);
            double now = wasFull || double.IsNaN(raft.Width) ? ActualWidth : raft.Width;
            double line = Page() is { } page ? Line(page) : double.PositiveInfinity;
            double wanted = now + drag.HorizontalChange;

            if (wanted + Apart + InsetAddress.LeastText > line)
            {
                if (!wasFull)
                {
                    // la misura di un riquadro non entra nella cronologia, come la sua altezza
                    Unrecorded.Run(raft, () => InsetRafts.Fill(raft));
                    FitPicture(line);
                    Changed?.Invoke();
                }

                return;
            }

            double narrow = Math.Clamp(wanted, InsetAddress.LeastWidth, InsetAddress.MostWidth);

            if (wasFull || Math.Abs(narrow - now) >= 0.5)
            {
                Unrecorded.Run(raft, () => InsetRafts.Float(raft, narrow));

                if (wasFull && _fitted)
                {
                    // la stessa presa la riporta indietro: l'altezza torna quella di prima
                    Height = _heightAtGrip;
                    _fitted = false;
                }

                Changed?.Invoke();
            }
        };

        Grid.SetRow(grip, 1);
        Grid.SetColumn(grip, 1);

        return grip;
    }

    /// <summary>
    /// Un'immagine portata a tutta larghezza si allunga quanto serve per riempirla davvero, senza
    /// le bande vuote ai lati (l'altezza torna com'era se la stessa presa la riporta indietro).
    /// </summary>
    private void FitPicture(double line)
    {
        if (_picture?.Source is not BitmapSource { PixelWidth: > 0, PixelHeight: > 0 } shown || double.IsInfinity(line))
        {
            return;
        }

        // la cornice (1 + 1), i margini dell'immagine (6 ai lati, 6 sotto), il titolo e la presa sotto
        double inside = line - 2 - 12;
        double wanted = (_bar?.ActualHeight ?? 26) + (inside * shown.PixelHeight / shown.PixelWidth) + 6 + Grip + 2;

        Height = Math.Round(Math.Clamp(wanted, InsetAddress.LeastHeight, InsetAddress.MostHeight));
        _fitted = true;
    }

    /// <summary>
    /// Quanto e' larga una riga nel controllo che mostra la nota: oltre, la cornice sborderebbe.
    /// I margini della pagina stanno nel documento, quindi si tolgono dalla larghezza visibile.
    /// </summary>
    public static double Room(FrameworkElement page) => Math.Max(InsetAddress.LeastWidth * 2, Line(page) - 14);

    /// <summary>La riga intera, quella che prende un riquadro a tutta larghezza.</summary>
    public static double Line(FrameworkElement page)
    {
        double margins = page is RichTextBox { Document: { } document }
            ? document.PagePadding.Left + document.PagePadding.Right
            : 0;

        return (Doc.Column(page) ?? page.ActualWidth - 46) - margins;
    }

    private FrameworkElement? Page()
    {
        for (DependencyObject? step = this; step is not null; step = VisualTreeHelper.GetParent(step))
        {
            if (step is RichTextBox page)
            {
                return page;
            }
        }

        return null;
    }

    private static Thumb Handle(Cursor pointer, string tip, bool wide)
    {
        FrameworkElementFactory line = new(typeof(Rectangle));
        line.SetValue(Rectangle.WidthProperty, wide ? 2d : 34d);
        line.SetValue(Rectangle.HeightProperty, wide ? 34d : 2d);
        line.SetValue(Rectangle.RadiusXProperty, 1d);
        line.SetValue(Rectangle.RadiusYProperty, 1d);
        line.SetResourceReference(Shape.FillProperty, "LabelQuaternary");
        line.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        line.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);

        FrameworkElementFactory band = new(typeof(Border));
        band.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        band.AppendChild(line);

        return new Thumb
        {
            Cursor = pointer,
            ToolTip = tip,
            Template = new ControlTemplate(typeof(Thumb)) { VisualTree = band }
        };
    }

    private void EditChart()
    {
        if (AskForChart?.Invoke(ChartText(Inset)) is not { } written)
        {
            return;
        }

        Inset.Bytes = Encoding.UTF8.GetBytes(written);
        _chart!.Spec = ChartSpec.Read(written);
        Changed?.Invoke();
    }

    private static string ChartText(Inset inset) =>
        inset.Bytes.Length == 0 ? ChartSpec.Example : Encoding.UTF8.GetString(inset.Bytes);
}
