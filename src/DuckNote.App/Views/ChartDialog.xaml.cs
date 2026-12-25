using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Charts;

namespace DuckNote.App.Views;

/// <summary>
/// Il wizard del grafico: 1 Tipo (sei tessere), 2 Dati (una riga per valore, si incolla da un
/// foglio, o tutto come testo), 3 Aspetto (titolo, unita', colore, valori). A destra il grafico
/// com'e' adesso, lo stesso che va nella nota. Un grafico nuovo parte dal tipo e passa da solo
/// ai dati; uno da modificare parte dai dati. Si salva da qualsiasi passo, con almeno un valore.
/// </summary>
public partial class ChartDialog : Window
{
    private static readonly (ChartShape Shape, string Name, string Hint)[] Kinds =
    [
        (ChartShape.Bars, L.T("Colonne"), L.T("Confronta pochi valori")),
        (ChartShape.HBars, L.T("Barre"), L.T("Nomi lunghi, classifiche")),
        (ChartShape.Line, L.T("Linea"), L.T("Come cambia nel tempo")),
        (ChartShape.Area, "Area", L.T("L'andamento, col volume")),
        (ChartShape.Pie, L.T("Torta"), L.T("Le parti di un totale")),
        (ChartShape.Donut, L.T("Ciambella"), L.T("Le parti, col totale in mezzo"))
    ];

    private readonly ChartDraft _draft;
    private readonly bool _fresh;
    private readonly StackPanel _rows = new();
    private int _step = -1;
    private bool _asText;
    private bool _picked;

    private ChartDialog(string? written)
    {
        InitializeComponent();

        // due posti per i passi, uno sopra l'altro: al cambio di passo il vecchio scivola via e il
        // nuovo arriva dal lato verso cui si va (Fx.Carousel, come la procedura della cassaforte)
        Grid stage = new() { ClipToBounds = true };
        stage.Children.Add(_slots[0]);
        stage.Children.Add(_slots[1]);
        _slots[1].Visibility = Visibility.Collapsed;
        StepHost.Content = stage;
        _fresh = string.IsNullOrWhiteSpace(written);
        _draft = _fresh ? ChartDraft.Blank() : ChartDraft.From(written);
        Head.Text = _fresh ? L.T("Nuovo grafico") : L.T("Modifica il grafico");
        BtnSave.Content = _fresh ? L.T("Inserisci il grafico") : L.T("Salva il grafico");

        Loaded += (_, _) =>
        {
            Motion.OpenDialog(Root);
            Go(_fresh ? 0 : 1);
        };

        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                try
                {
                    DragMove();
                }
                catch (InvalidOperationException)
                {
                }
            }
        };

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                e.Handled = true;
                Save();
            }
        };

        Refresh();
    }

    /// <summary>Il wizard: <paramref name="written"/> e' il testo del grafico da modificare, null per uno nuovo. Torna il testo per la nota, o null.</summary>
    public static string? Ask(Window? owner, string? written)
    {
        ChartDialog dialog = new(written);

        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true ? dialog._draft.ToText() : null;
    }

    // ------------------------------------------------------------------ i passi

    private void Go(int step)
    {
        step = Math.Clamp(step, 0, 2);

        if (step == _step)
        {
            return;
        }

        int dir = _step < 0 ? 0 : step > _step ? 1 : -1;
        _step = step;
        StepType.IsChecked = step == 0;
        StepData.IsChecked = step == 1;
        StepLook.IsChecked = step == 2;
        Place(step switch
        {
            0 => TypeStep(),
            1 => DataStep(),
            _ => LookStep()
        }, dir);
        BtnBack.Visibility = step > 0 ? Visibility.Visible : Visibility.Collapsed;
        BtnNext.Visibility = step < 2 ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    private readonly ContentControl[] _slots = [new() { Focusable = false }, new() { Focusable = false }];
    private int _front;

    /// <summary>
    /// Mette un passo in vista: dir 1 (avanti) e -1 (indietro) scorrono come un carosello, 0 lo
    /// cambia sul posto (lo stesso passo rifatto, o il primo all'apertura).
    /// </summary>
    private void Place(UIElement content, int dir)
    {
        if (dir == 0)
        {
            _slots[_front].Content = content;
            Fx.Reset(_slots[_front]);
            _slots[_front].Visibility = Visibility.Visible;
            return;
        }

        ContentControl leaving = _slots[_front];
        _front = 1 - _front;
        ContentControl coming = _slots[_front];
        coming.Content = content;
        Fx.Carousel(leaving, coming, dir > 0);
    }

    private void OnStep(object sender, RoutedEventArgs e) => Go(sender == StepType ? 0 : sender == StepData ? 1 : 2);

    private void OnBack(object sender, RoutedEventArgs e) => Go(_step - 1);

    private void OnNext(object sender, RoutedEventArgs e) => Go(_step + 1);

    private void OnSave(object sender, RoutedEventArgs e) => Save();

    private void OnCancel(object sender, RoutedEventArgs e) => Motion.CloseDialog(this, Root, false);

    private void Save()
    {
        if (_draft.Ready == 0)
        {
            Go(1);
            Hint.Text = L.T("Metti almeno un valore: un'etichetta e un numero.");
            return;
        }

        Motion.CloseDialog(this, Root, true);
    }

    /// <summary>Il grafico a destra, il pulsante per salvare e la riga d'aiuto in fondo.</summary>
    private void Refresh()
    {
        ChartSpec spec = _draft.ToSpec();
        Preview.Spec = spec;
        int ready = _draft.Ready;
        int wrong = _draft.Rows.Count(row => row.IsWrong);
        BtnSave.IsEnabled = ready > 0;
        Hint.Text = wrong > 0
            ? wrong == 1 ? L.T("Un valore non è un numero: resta fuori finché non lo correggi.") : L.F($"{wrong} valori non sono numeri: restano fuori finché non li correggi.")
            : ready == 0 ? L.T("Metti almeno un valore: un'etichetta e un numero.")
            : spec.IsParts && spec.Points.Count(point => point.Value > 0) > ChartPalette.MostSlices ? L.F($"Oltre {ChartPalette.MostSlices} fette le più piccole vanno insieme in «Altro».")
            : string.Empty;
    }

    // ------------------------------------------------------------------ 1 tipo

    private FrameworkElement TypeStep()
    {
        StackPanel panel = new();
        panel.Children.Add(Heading(L.T("Che grafico?"), L.T("Si cambia quando vuoi: i dati restano.")));
        UniformGrid grid = new() { Columns = 2 };
        bool dark = ThemeManager.Effective == "dark";

        foreach ((ChartShape shape, string name, string hint) in Kinds)
        {
            Grid content = new();
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Border glyph = new()
            {
                Width = 40,
                Height = 40,
                CornerRadius = new CornerRadius(9),
                Child = new Viewbox { Width = 26, Height = 26, Child = Glyph(shape, dark) }
            };
            glyph.SetResourceReference(Border.BackgroundProperty, "BgFieldAlt");
            StackPanel words = new() { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            TextBlock title = new() { Text = name, FontWeight = FontWeights.SemiBold, FontSize = 13 };
            title.SetResourceReference(TextBlock.ForegroundProperty, "Label");
            TextBlock sub = new() { Text = hint, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            sub.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
            words.Children.Add(title);
            words.Children.Add(sub);
            Grid.SetColumn(words, 1);
            content.Children.Add(glyph);
            content.Children.Add(words);

            RadioButton tile = new()
            {
                Style = (Style)FindResource("ShapeTile"),
                GroupName = "shape",
                IsChecked = _draft.Shape == shape,
                Content = content
            };
            tile.Checked += (_, _) =>
            {
                _draft.Shape = shape;
                Refresh();

                // un grafico nuovo: scelto il tipo, si passa da soli ai dati
                if (_fresh && !_picked)
                {
                    _picked = true;
                    DispatcherTimer later = new() { Interval = TimeSpan.FromMilliseconds(260) };
                    later.Tick += (_, _) =>
                    {
                        later.Stop();
                        Go(1);
                    };
                    later.Start();
                }
            };
            grid.Children.Add(tile);
        }

        panel.Children.Add(grid);
        return panel;
    }

    /// <summary>Il disegnino del tipo, nei colori dei grafici (24 x 24).</summary>
    private static Canvas Glyph(ChartShape shape, bool dark)
    {
        Brush one = Swatch(ChartPalette.Hex("s1", dark)!);
        Brush two = Swatch(ChartPalette.Hex("s2", dark)!);
        Canvas canvas = new() { Width = 24, Height = 24 };

        void Fill(string data, Brush ink, double opacity = 1) =>
            canvas.Children.Add(new Path { Data = Geometry.Parse(data), Fill = ink, Opacity = opacity });

        void Stroke(string data, Brush ink, double width) =>
            canvas.Children.Add(new Path { Data = Geometry.Parse(data), Stroke = ink, StrokeThickness = width, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round });

        switch (shape)
        {
            case ChartShape.HBars:
                Fill("M3,4 L14,4 Q16,4 16,6 L16,6 Q16,8 14,8 L3,8 Z M3,10 L19,10 Q21,10 21,12 Q21,14 19,14 L3,14 Z M3,16 L9,16 Q11,16 11,18 Q11,20 9,20 L3,20 Z", one);
                break;
            case ChartShape.Line:
                Stroke("M3,17 L9,10 L14,13 L21,5", one, 2);
                break;
            case ChartShape.Area:
                Fill("M3,17 L9,10 L14,13 L21,5 L21,21 L3,21 Z", one, 0.22);
                Stroke("M3,17 L9,10 L14,13 L21,5", one, 2);
                break;
            case ChartShape.Pie:
                Fill("M12,12 L12,3 A9,9 0 1 1 3.44,14.78 Z", one);
                Fill("M12,12 L3.44,14.78 A9,9 0 0 1 12,3 Z", two);
                break;
            case ChartShape.Donut:
                Stroke("M12,4 A8,8 0 1 1 4.39,14.47", one, 4.5);
                Stroke("M4.39,14.47 A8,8 0 0 1 12,4", two, 4.5);
                break;
            default:
                Fill("M3,21 L3,13 Q3,11 5,11 Q7,11 7,13 L7,21 Z M10,21 L10,7 Q10,5 12,5 Q14,5 14,7 L14,21 Z M17,21 L17,15 Q17,13 19,13 Q21,13 21,15 L21,21 Z", one);
                break;
        }

        return canvas;
    }

    private static SolidColorBrush Swatch(string hex)
    {
        SolidColorBrush brush = new((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }

    // ------------------------------------------------------------------ 2 dati

    private FrameworkElement DataStep()
    {
        DockPanel dock = new();
        Grid head = new();
        head.Children.Add(Heading(L.T("I dati"), _asText
            ? L.T("Come testo: tipo, titolo e poi una riga per valore, etichetta e numero.")
            : L.T("Un'etichetta e un numero per riga. Invio va alla riga dopo.")));
        StackPanel tools = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        tools.Children.Add(Small("", L.T("Incolla"), L.T("Incolla due colonne da Excel, Numbers o da una tabella della nota"), PasteRows));
        tools.Children.Add(Small(_asText ? "" : "", _asText ? L.T("Righe") : L.T("Testo"), _asText ? L.T("Torna alle righe") : L.T("Scrivi il grafico come testo"), () =>
        {
            _asText = !_asText;
            Place(DataStep(), 0);
        }));
        head.Children.Add(tools);
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);

        if (_asText)
        {
            TextBox text = new()
            {
                Style = (Style)FindResource("HintArea"),
                FontFamily = (FontFamily)FindResource("FMono"),
                AcceptsReturn = true,
                TextWrapping = TextWrapping.NoWrap,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Text = _draft.ToText(),
                Tag = "gateway 3"
            };
            text.TextChanged += (_, _) =>
            {
                ChartDraft parsed = ChartDraft.From(text.Text);
                _draft.Shape = parsed.Shape;
                _draft.Title = parsed.Title;
                _draft.Unit = parsed.Unit;
                _draft.Color = parsed.Color;
                _draft.ShowValues = parsed.ShowValues;
                _draft.Rows.Clear();
                _draft.Rows.AddRange(parsed.Rows);
                Refresh();
            };
            dock.Children.Add(text);
            return dock;
        }

        Grid columns = Pair(Header(L.T("ETICHETTA")), Header(L.T("VALORE")), null);
        columns.Margin = new Thickness(0, 0, 0, 4);
        DockPanel.SetDock(columns, Dock.Top);
        dock.Children.Add(columns);

        Button add = new() { Style = (Style)FindResource("GhostBtn"), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Content = IconText("", L.T("Aggiungi una riga")) };
        add.Click += (_, _) =>
        {
            _draft.Rows.Add(new ChartDraftRow());
            FillRows(focus: _draft.Rows.Count - 1);
        };
        DockPanel.SetDock(add, Dock.Bottom);
        dock.Children.Add(add);

        // il pannello delle righe e' sempre lo stesso: si stacca dalla pagina di prima
        if (_rows.Parent is ContentControl before)
        {
            before.Content = null;
        }

        dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _rows, Focusable = false });
        FillRows(focus: _draft.Rows.FindIndex(row => row.IsEmpty));
        return dock;
    }

    private void FillRows(int focus = -1)
    {
        _rows.Children.Clear();
        TextBox? first = null;

        for (int i = 0; i < _draft.Rows.Count; i++)
        {
            ChartDraftRow row = _draft.Rows[i];
            int index = i;
            TextBox label = new() { Style = (Style)FindResource("HintField"), Text = row.Label, Tag = i == 0 ? L.T("es. gateway") : string.Empty, MaxLength = 80 };
            TextBox number = new() { Style = (Style)FindResource("HintMono"), Text = row.Value, Tag = i == 0 ? L.T("es. 3") : string.Empty, MaxLength = 24 };
            Button drop = new() { Style = (Style)FindResource("Toolbtn"), ToolTip = L.T("Togli la riga"), Content = Glyph(""), Margin = new Thickness(4, 0, 0, 0) };

            label.TextChanged += (_, _) =>
            {
                row.Label = label.Text;
                Refresh();
            };
            number.TextChanged += (_, _) =>
            {
                row.Value = number.Text;
                Wrong(number, row);
                Refresh();
            };
            number.PreviewKeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None)
                {
                    return;
                }

                e.Handled = true;

                if (index == _draft.Rows.Count - 1)
                {
                    _draft.Rows.Add(new ChartDraftRow());
                }

                FillRows(focus: index + 1);
            };
            drop.Click += (_, _) =>
            {
                _draft.Rows.RemoveAt(index);

                if (_draft.Rows.Count == 0)
                {
                    _draft.Rows.Add(new ChartDraftRow());
                }

                FillRows();
                Refresh();
            };
            DataObject.AddPastingHandler(label, Pasting);
            DataObject.AddPastingHandler(number, Pasting);
            Wrong(number, row);

            Grid line = Pair(label, number, drop);
            line.Margin = new Thickness(0, 0, 0, 6);
            _rows.Children.Add(line);

            if (i == focus)
            {
                first = label;
            }
        }

        if (first is not null)
        {
            Dispatcher.BeginInvoke(() =>
            {
                first.Focus();
                first.BringIntoView();
            }, DispatcherPriority.Input);
        }
    }

    /// <summary>Un valore che non e' un numero si scrive in rosso.</summary>
    private static void Wrong(TextBox box, ChartDraftRow row)
    {
        box.SetResourceReference(ForegroundProperty, row.IsWrong ? "Red" : "Label");
        box.ToolTip = row.IsWrong ? L.T("Non è un numero: si scrive come 12, 12,5 o 1.200") : null;
    }

    /// <summary>Incollare piu' righe (da un foglio) in un campo le mette tutte nei dati.</summary>
    private void Pasting(object sender, DataObjectPastingEventArgs e)
    {
        if (e.DataObject.GetData(DataFormats.UnicodeText) is string text && (text.Contains('\n') || text.Contains('\t')))
        {
            e.CancelCommand();

            if (_draft.Paste(text) > 0)
            {
                FillRows();
                Refresh();
            }
        }
    }

    private void PasteRows()
    {
        string text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
        int added = _draft.Paste(text);

        if (added == 0)
        {
            Hint.Text = L.T("Negli appunti non ci sono righe con un numero: copia due colonne, etichetta e valore.");
            return;
        }

        if (_asText)
        {
            _asText = false;
            Place(DataStep(), 0);
        }
        else
        {
            FillRows();
        }

        Refresh();
    }

    // ------------------------------------------------------------------ 3 aspetto

    private FrameworkElement LookStep()
    {
        StackPanel panel = new();
        panel.Children.Add(Heading(L.T("Aspetto"), L.T("Il titolo e l'unita' si leggono sul grafico.")));

        panel.Children.Add(Header(L.T("TITOLO")));
        TextBox title = new() { Style = (Style)FindResource("HintField"), Text = _draft.Title, Tag = L.T("es. Tempo di risposta"), MaxLength = 120, Margin = new Thickness(0, 4, 0, 12) };
        title.TextChanged += (_, _) =>
        {
            _draft.Title = title.Text;
            Refresh();
        };
        panel.Children.Add(title);

        panel.Children.Add(Header(L.T("UNITA'")));
        TextBox unit = new() { Style = (Style)FindResource("HintField"), Text = _draft.Unit, Tag = "ms, GB, %", MaxLength = 16, Width = 160, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 4, 0, 12) };
        unit.TextChanged += (_, _) =>
        {
            _draft.Unit = unit.Text;
            Refresh();
        };
        panel.Children.Add(unit);

        bool dark = ThemeManager.Effective == "dark";

        if (_draft.ToSpec().IsParts)
        {
            panel.Children.Add(Header(L.T("COLORI")));
            panel.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("GroupFooter"),
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 4, 0, 12),
                Text = L.F($"Le fette prendono {ChartPalette.MostSlices} colori in ordine, scelti perché si distinguano anche per chi non vede bene i colori; oltre, le più piccole vanno insieme in «Altro», grigio.")
            });
        }
        else
        {
            panel.Children.Add(Header(L.T("COLORE")));
            StackPanel dots = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 12) };

            for (int i = 0; i < ChartPalette.Hues.Length; i++)
            {
                string hue = ChartPalette.Hues[i];
                RadioButton dot = new()
                {
                    Style = (Style)FindResource("ColorDot"),
                    GroupName = "tint",
                    Background = Swatch(dark ? ChartPalette.Dark[i] : ChartPalette.Light[i]),
                    ToolTip = ChartPalette.Names[i],
                    IsChecked = _draft.Color == hue
                };
                dot.Checked += (_, _) =>
                {
                    _draft.Color = hue;
                    Refresh();
                };
                dots.Children.Add(dot);
            }

            panel.Children.Add(dots);
        }

        Grid values = new() { Margin = new Thickness(0, 4, 0, 0) };
        values.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        values.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel words = new();
        TextBlock what = new() { Text = L.T("Scrivi i valori sul grafico"), FontWeight = FontWeights.SemiBold };
        what.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        words.Children.Add(what);
        words.Children.Add(new TextBlock
        {
            Style = (Style)FindResource("GroupFooter"),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0),
            Text = _draft.ToSpec().IsParts ? L.T("Accanto alle percentuali, nella legenda.") : L.T("Spenti, i numeri li dice l'asse a sinistra.")
        });
        CheckBox shown = new() { Style = (Style)FindResource("Switch"), IsChecked = _draft.ShowValues, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        shown.Click += (_, _) =>
        {
            _draft.ShowValues = shown.IsChecked == true;
            Refresh();
        };
        Grid.SetColumn(shown, 1);
        values.Children.Add(words);
        values.Children.Add(shown);
        panel.Children.Add(values);

        return panel;
    }

    // ------------------------------------------------------------------ pezzi

    private StackPanel Heading(string title, string text)
    {
        StackPanel head = new() { Margin = new Thickness(0, 0, 0, 12) };
        TextBlock big = new() { Text = title, FontSize = 15, FontWeight = FontWeights.SemiBold };
        big.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        head.Children.Add(big);
        head.Children.Add(new TextBlock { Text = text, Style = (Style)FindResource("GroupFooter"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 120, 0) });
        return head;
    }

    private TextBlock Header(string text) => new() { Text = text, Style = (Style)FindResource("GroupHeader") };

    /// <summary>Una riga dei dati: etichetta larga, valore stretto, la croce in fondo.</summary>
    private static Grid Pair(UIElement left, UIElement right, UIElement? tail)
    {
        Grid line = new();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
        Grid.SetColumn(right, 2);
        line.Children.Add(left);
        line.Children.Add(right);

        if (tail is not null)
        {
            Grid.SetColumn(tail, 3);
            line.Children.Add(tail);
        }

        return line;
    }

    private Button Small(string icon, string text, string tip, Action run)
    {
        Button button = new() { Style = (Style)FindResource("GhostBtn"), ToolTip = tip, Content = IconText(icon, text), Margin = new Thickness(4, 0, 0, 0) };
        button.Click += (_, _) => run();
        return button;
    }

    private StackPanel IconText(string icon, string text)
    {
        StackPanel content = new() { Orientation = Orientation.Horizontal };
        content.Children.Add(Glyph(icon));
        content.Children.Add(new TextBlock { Text = text, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return content;
    }

    private TextBlock Glyph(string icon) => new() { Text = icon, Style = (Style)FindResource("Icon"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
}
