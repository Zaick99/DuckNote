using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using DuckNote.Desktop.Theme;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Charts;

namespace DuckNote.Desktop.Views;

/// <summary>
/// Il wizard del grafico, come nella versione per Windows: 1 Tipo (sei tessere), 2 Dati (una
/// riga per valore, si incolla da un foglio, o tutto come testo), 3 Aspetto (titolo, unita',
/// colore, valori). A destra il grafico com'e' adesso. Un grafico nuovo parte dal tipo e passa
/// da solo ai dati; uno da modificare parte dai dati. Si salva da qualsiasi passo.
/// </summary>
public static class ChartDialog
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

    /// <summary>Il wizard: <paramref name="text"/> e' il grafico da modificare, null per uno nuovo. Torna il testo per la nota, o null.</summary>
    public static async Task<string?> Ask(Window? owner, string? text)
    {
        if (owner is null)
        {
            return null;
        }

        Wizard wizard = new(string.IsNullOrWhiteSpace(text) ? null : text);
        await wizard.Window.ShowDialog(owner);
        return wizard.Result;
    }

    private sealed class Wizard
    {
        private readonly ChartDraft _draft;
        private readonly bool _fresh;
        // due posti per i passi, uno sopra l'altro: al cambio di passo il vecchio scivola via e il
        // nuovo arriva dal lato verso cui si va (Motion.Carousel)
        private readonly Grid _host = new() { ClipToBounds = true };
        private readonly ContentControl[] _slots = [new(), new() { IsVisible = false }];
        private int _front;
        private readonly ChartPreview _preview = new();
        private readonly TextBlock _hint = Dialog.Tinted(new TextBlock { FontSize = 11.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center }, "LabelTertiary");
        private readonly Button _back;
        private readonly Button _next;
        private readonly Button _save;
        private readonly List<Border> _pills = [];
        private readonly StackPanel _rows = new() { Spacing = 6 };
        private int _step = -1;
        private bool _asText;
        private bool _picked;

        public Wizard(string? text)
        {
            _fresh = text is null;
            _draft = _fresh ? ChartDraft.Blank() : ChartDraft.From(text);
            Window = Dialog.Make(_fresh ? L.T("Nuovo grafico") : L.T("Modifica il grafico"), 920);
            Window.SizeToContent = SizeToContent.Manual;
            Window.Height = 600;

            _back = Dialog.Button(L.T("Indietro"), "Soft", () => Go(_step - 1));
            _next = Dialog.Button(L.T("Avanti"), "Soft", () => Go(_step + 1));
            _save = Dialog.Button(_fresh ? L.T("Inserisci il grafico") : L.T("Salva il grafico"), "Primary", Save);

            Grid header = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 0, 0, 16) };
            header.Children.Add(new StackPanel
            {
                Children =
                {
                    Dialog.Heading(_fresh ? L.T("Nuovo grafico") : L.T("Modifica il grafico")),
                    Dialog.Caption(L.T("Scegli il tipo, metti i numeri, dagli un titolo: il grafico a destra è quello che va nella nota."))
                }
            });
            StackPanel steps = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };

            foreach ((string name, int index) in new[] { (L.T("Tipo"), 0), (L.T("Dati"), 1), (L.T("Aspetto"), 2) })
            {
                Border pill = Pill(index + 1, name);
                pill.PointerPressed += (_, _) => Go(index);
                _pills.Add(pill);
                steps.Children.Add(pill);
            }

            Grid.SetColumn(steps, 1);
            header.Children.Add(steps);

            Border card = new()
            {
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(6),
                Child = _preview
            };
            card.Bind(Border.BackgroundProperty, card.GetResourceObservable("BgContent"));
            card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("Separator"));

            Grid body = new() { ColumnDefinitions = new ColumnDefinitions("390,20,*") };
            _host.Children.AddRange(_slots);
            body.Children.Add(_host);
            Grid.SetColumn(card, 2);
            body.Children.Add(card);
            Grid.SetRow(body, 1);

            Grid footer = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 16, 0, 0) };
            _hint.Margin = new Thickness(2, 0, 16, 0);
            footer.Children.Add(_hint);
            StackPanel buttons = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
            buttons.Children.Add(Dialog.Button(L.T("Annulla"), "Quiet", Window.Close));
            buttons.Children.Add(_back);
            buttons.Children.Add(_next);
            buttons.Children.Add(_save);
            Grid.SetColumn(buttons, 1);
            footer.Children.Add(buttons);
            Grid.SetRow(footer, 2);

            Grid root = new() { RowDefinitions = new RowDefinitions("Auto,*,Auto"), Margin = new Thickness(24, 20) };
            root.Children.Add(header);
            root.Children.Add(body);
            root.Children.Add(footer);
            Window.Content = root;

            Window.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && (e.KeyModifiers.HasFlag(KeyModifiers.Meta) || e.KeyModifiers.HasFlag(KeyModifiers.Control)))
                {
                    e.Handled = true;
                    Save();
                }
            };
            Window.Opened += (_, _) => Go(_fresh ? 0 : 1);
            Refresh();
        }

        public Window Window { get; }

        public string? Result { get; private set; }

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

            for (int i = 0; i < _pills.Count; i++)
            {
                Shade(_pills[i], i == step);
            }

            // il pallino del passo nuovo si accende con un piccolo rimbalzo
            if (dir != 0 && _pills[step].Child is StackPanel inside && inside.Children.Count > 0 && inside.Children[0] is Border dot)
            {
                Motion.Pop(dot);
            }

            Place(step switch
            {
                0 => TypeStep(),
                1 => DataStep(),
                _ => LookStep()
            }, dir);
            _back.IsVisible = step > 0;
            _next.IsVisible = step < 2;
            Refresh();
        }

        /// <summary>
        /// Mette un passo in vista: dir 1 (avanti) e -1 (indietro) scorrono come un carosello, 0
        /// lo cambia sul posto (lo stesso passo rifatto, o il primo all'apertura).
        /// </summary>
        private void Place(Control content, int dir)
        {
            if (dir == 0)
            {
                _slots[_front].Content = content;
                Motion.Settle(_slots[_front]);
                _slots[_front].IsVisible = true;
                return;
            }

            ContentControl leaving = _slots[_front];
            _front = 1 - _front;
            ContentControl coming = _slots[_front];
            coming.Content = content;
            Motion.Carousel(leaving, coming, dir);
        }

        private void Save()
        {
            if (_draft.Ready == 0)
            {
                Go(1);
                _hint.Text = L.T("Metti almeno un valore: un'etichetta e un numero.");
                Kit.Shake(_save);
                return;
            }

            Result = _draft.ToText();
            Window.Close();
        }

        private void Refresh()
        {
            ChartSpec spec = _draft.ToSpec();
            _preview.Spec = spec;
            int ready = _draft.Ready;
            int wrong = _draft.Rows.Count(row => row.IsWrong);
            _save.IsEnabled = ready > 0;
            _hint.Text = wrong > 0
                ? wrong == 1 ? L.T("Un valore non è un numero: resta fuori finché non lo correggi.") : L.F($"{wrong} valori non sono numeri: restano fuori finché non li correggi.")
                : ready == 0 ? L.T("Metti almeno un valore: un'etichetta e un numero.")
                : spec.IsParts && spec.Points.Count(point => point.Value > 0) > ChartPalette.MostSlices ? L.F($"Oltre {ChartPalette.MostSlices} fette le più piccole vanno insieme in «Altro».")
                : string.Empty;
        }

        private static Border Pill(int number, string name)
        {
            TextBlock digit = new() { Text = number.ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = 11, FontWeight = FontWeight.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Border dot = new() { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Child = digit };
            TextBlock word = new() { Text = name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0) };
            Border pill = new()
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(4, 3, 12, 3),
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { dot, word } }
            };
            return pill;
        }

        private static void Shade(Border pill, bool on)
        {
            StackPanel inside = (StackPanel)pill.Child!;
            Border dot = (Border)inside.Children[0];
            TextBlock digit = (TextBlock)dot.Child!;
            TextBlock word = (TextBlock)inside.Children[1];
            dot.Bind(Border.BackgroundProperty, dot.GetResourceObservable(on ? "AccentFill" : "BgFieldAlt"));
            digit.Bind(TextBlock.ForegroundProperty, digit.GetResourceObservable(on ? "AccentText" : "LabelSecondary"));
            word.Bind(TextBlock.ForegroundProperty, word.GetResourceObservable(on ? "Label" : "LabelSecondary"));
            word.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
        }

        // ------------------------------------------------------------------ 1 tipo

        private Control TypeStep()
        {
            StackPanel panel = new();
            panel.Children.Add(Heading(L.T("Che grafico?"), L.T("Si cambia quando vuoi: i dati restano.")));
            UniformGrid grid = new() { Columns = 2 };
            bool dark = Palette.Effective == "dark";
            List<(Border Tile, ChartShape Shape)> tiles = [];

            foreach ((ChartShape shape, string name, string hint) in Kinds)
            {
                Border glyph = new()
                {
                    Width = 40,
                    Height = 40,
                    CornerRadius = new CornerRadius(9),
                    Child = new Viewbox { Width = 26, Height = 26, Child = Glyph(shape, dark) }
                };
                glyph.Bind(Border.BackgroundProperty, glyph.GetResourceObservable("BgFieldAlt"));
                StackPanel words = new()
                {
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Children =
                    {
                        Dialog.Tinted(new TextBlock { Text = name, FontWeight = FontWeight.SemiBold, FontSize = 13 }, "Label"),
                        Dialog.Tinted(new TextBlock { Text = hint, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) }, "LabelSecondary")
                    }
                };
                Grid content = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
                content.Children.Add(glyph);
                Grid.SetColumn(words, 1);
                content.Children.Add(words);

                Border tile = new()
                {
                    CornerRadius = new CornerRadius(12),
                    BorderThickness = new Thickness(1.5),
                    Padding = new Thickness(12, 10),
                    Margin = new Thickness(0, 0, 8, 8),
                    Cursor = new Cursor(StandardCursorType.Hand),
                    Child = content
                };
                tiles.Add((tile, shape));
                tile.PointerEntered += (_, _) =>
                {
                    if (_draft.Shape != shape)
                    {
                        tile.Bind(Border.BorderBrushProperty, tile.GetResourceObservable("LabelQuaternary"));
                    }
                };
                tile.PointerExited += (_, _) => Chosen(tile, _draft.Shape == shape);
                tile.PointerPressed += (_, _) =>
                {
                    _draft.Shape = shape;

                    foreach ((Border other, ChartShape kind) in tiles)
                    {
                        Chosen(other, kind == shape);
                    }

                    Refresh();

                    // un grafico nuovo: scelto il tipo, si passa da soli ai dati
                    if (_fresh && !_picked)
                    {
                        _picked = true;
                        DispatcherTimer.RunOnce(() => Go(1), TimeSpan.FromMilliseconds(260));
                    }
                };
                Chosen(tile, _draft.Shape == shape);
                grid.Children.Add(tile);
            }

            panel.Children.Add(grid);
            return panel;
        }

        private static void Chosen(Border tile, bool on)
        {
            tile.Bind(Border.BackgroundProperty, tile.GetResourceObservable(on ? "AccentSoft" : "BgField"));
            tile.Bind(Border.BorderBrushProperty, tile.GetResourceObservable(on ? "Accent" : "Separator"));
        }

        /// <summary>Il disegnino del tipo, nei colori dei grafici (24 x 24).</summary>
        private static Canvas Glyph(ChartShape shape, bool dark)
        {
            IBrush one = new SolidColorBrush(Color.Parse(ChartPalette.Hex("s1", dark)!));
            IBrush two = new SolidColorBrush(Color.Parse(ChartPalette.Hex("s2", dark)!));
            Canvas canvas = new() { Width = 24, Height = 24 };

            void Fill(string data, IBrush ink, double opacity = 1) =>
                canvas.Children.Add(new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(data), Fill = ink, Opacity = opacity });

            void Stroke(string data, IBrush ink, double width) =>
                canvas.Children.Add(new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(data), Stroke = ink, StrokeThickness = width, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round });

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

        // ------------------------------------------------------------------ 2 dati

        private Control DataStep()
        {
            DockPanel dock = new();
            Grid head = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            head.Children.Add(Heading(L.T("I dati"), _asText
                ? L.T("Come testo: tipo, titolo e poi una riga per valore, etichetta e numero.")
                : L.T("Un'etichetta e un numero per riga. Invio va alla riga dopo.")));
            StackPanel tools = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Top };
            tools.Children.Add(Small(L.T("Incolla"), L.T("Incolla due colonne da Numbers, Excel o da una tabella della nota"), PasteRows));
            tools.Children.Add(Small(_asText ? L.T("Righe") : L.T("Testo"), _asText ? L.T("Torna alle righe") : L.T("Scrivi il grafico come testo"), () =>
            {
                _asText = !_asText;
                Place(DataStep(), 0);
            }));
            Grid.SetColumn(tools, 1);
            head.Children.Add(tools);
            DockPanel.SetDock(head, Dock.Top);
            dock.Children.Add(head);

            if (_asText)
            {
                TextBox text = new()
                {
                    Text = _draft.ToText(),
                    AcceptsReturn = true,
                    TextWrapping = TextWrapping.NoWrap,
                    VerticalContentAlignment = VerticalAlignment.Top,
                    Padding = new Thickness(10, 8),
                    FontFamily = Application.Current?.TryFindResource("Mono", out object? mono) == true && mono is FontFamily family ? family : FontFamily.Default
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

            Grid columns = Pair(Dialog.Label(L.T("ETICHETTA")), Dialog.Label(L.T("VALORE")), null);
            DockPanel.SetDock(columns, Dock.Top);
            dock.Children.Add(columns);

            Button add = Dialog.Button(L.T("+ Aggiungi una riga"), "Quiet", () =>
            {
                _draft.Rows.Add(new ChartDraftRow());
                FillRows(_draft.Rows.Count - 1);
            });
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 8, 0, 0);
            DockPanel.SetDock(add, Dock.Bottom);
            dock.Children.Add(add);

            if (_rows.Parent is ContentControl before)
            {
                before.Content = null;
            }

            dock.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _rows });
            FillRows(_draft.Rows.FindIndex(row => row.IsEmpty));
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
                TextBox label = new() { Text = row.Label, PlaceholderText = i == 0 ? L.T("es. gateway") : string.Empty, MaxLength = 80 };
                TextBox number = new()
                {
                    Text = row.Value,
                    PlaceholderText = i == 0 ? L.T("es. 3") : string.Empty,
                    MaxLength = 24,
                    FontFamily = Application.Current?.TryFindResource("Mono", out object? mono) == true && mono is FontFamily family ? family : FontFamily.Default
                };
                Button drop = Dialog.Button("✕", "Tool", () =>
                {
                    _draft.Rows.RemoveAt(index);

                    if (_draft.Rows.Count == 0)
                    {
                        _draft.Rows.Add(new ChartDraftRow());
                    }

                    FillRows();
                    Refresh();
                });
                drop.MinWidth = 0;
                ToolTip.SetTip(drop, L.T("Togli la riga"));

                label.TextChanged += (_, _) =>
                {
                    row.Label = label.Text ?? string.Empty;
                    Refresh();
                };
                number.TextChanged += (_, _) =>
                {
                    row.Value = number.Text ?? string.Empty;
                    number.Classes.Set("error", row.IsWrong);
                    ToolTip.SetTip(number, row.IsWrong ? L.T("Non è un numero: si scrive come 12, 12,5 o 1.200") : null);
                    Refresh();
                };
                number.KeyDown += (_, e) =>
                {
                    if (e.Key != Key.Enter || e.KeyModifiers != KeyModifiers.None)
                    {
                        return;
                    }

                    e.Handled = true;

                    if (index == _draft.Rows.Count - 1)
                    {
                        _draft.Rows.Add(new ChartDraftRow());
                    }

                    FillRows(index + 1);
                };

                // incollare piu' righe (da un foglio) in un campo le mette tutte nei dati
                foreach (TextBox box in new[] { label, number })
                {
                    box.PastingFromClipboard += async (_, e) =>
                    {
                        // gli appunti si leggono con calma: l'incolla normale si ferma subito e
                        // una riga sola si rimette a mano dove c'e' il cursore
                        e.Handled = true;
                        string? text = await ClipboardText();

                        if (string.IsNullOrEmpty(text))
                        {
                            return;
                        }

                        if (text.Contains('\n') || text.Contains('\t'))
                        {
                            if (_draft.Paste(text) > 0)
                            {
                                FillRows();
                                Refresh();
                            }

                            return;
                        }

                        box.SelectedText = text;
                    };
                }

                number.Classes.Set("error", row.IsWrong);
                _rows.Children.Add(Pair(label, number, drop));

                if (i == focus)
                {
                    first = label;
                }
            }

            if (first is not null)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    first.Focus();
                    first.BringIntoView();
                }, DispatcherPriority.Input);
            }
        }

        private async Task<string?> ClipboardText()
        {
            IClipboard? clipboard = TopLevel.GetTopLevel(Window)?.Clipboard;
            return clipboard is null ? null : await clipboard.TryGetTextAsync();
        }

        private async void PasteRows()
        {
            int added = _draft.Paste(await ClipboardText());

            if (added == 0)
            {
                _hint.Text = L.T("Negli appunti non ci sono righe con un numero: copia due colonne, etichetta e valore.");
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

        private Control LookStep()
        {
            StackPanel panel = new();
            panel.Children.Add(Heading(L.T("Aspetto"), L.T("Il titolo e l'unita' si leggono sul grafico.")));

            TextBox title = new() { Text = _draft.Title, PlaceholderText = L.T("es. Tempo di risposta"), MaxLength = 120 };
            title.TextChanged += (_, _) =>
            {
                _draft.Title = title.Text ?? string.Empty;
                Refresh();
            };
            panel.Children.Add(Dialog.Label(L.T("TITOLO")));
            panel.Children.Add(title);

            TextBox unit = new() { Text = _draft.Unit, PlaceholderText = "ms, GB, %", MaxLength = 16, Width = 160, HorizontalAlignment = HorizontalAlignment.Left };
            unit.TextChanged += (_, _) =>
            {
                _draft.Unit = unit.Text ?? string.Empty;
                Refresh();
            };
            panel.Children.Add(Dialog.Label(L.T("UNITA'")));
            panel.Children.Add(unit);

            bool dark = Palette.Effective == "dark";

            if (_draft.ToSpec().IsParts)
            {
                panel.Children.Add(Dialog.Label(L.T("COLORI")));
                panel.Children.Add(Dialog.Caption(L.F($"Le fette prendono {ChartPalette.MostSlices} colori in ordine, scelti perché si distinguano anche per chi non vede bene i colori; oltre, le più piccole vanno insieme in «Altro», grigio.")));
            }
            else
            {
                panel.Children.Add(Dialog.Label(L.T("COLORE")));
                StackPanel dots = new() { Orientation = Orientation.Horizontal, Spacing = 8 };
                List<(Ellipse Ring, string Hue)> rings = [];

                for (int i = 0; i < ChartPalette.Hues.Length; i++)
                {
                    string hue = ChartPalette.Hues[i];
                    Ellipse ring = new() { Width = 30, Height = 30, StrokeThickness = 2 };
                    ring.Bind(Shape.StrokeProperty, ring.GetResourceObservable("Accent"));
                    Ellipse fill = new() { Width = 20, Height = 20, Fill = new SolidColorBrush(Color.Parse(dark ? ChartPalette.Dark[i] : ChartPalette.Light[i])) };
                    Panel dot = new() { Width = 30, Height = 30, Cursor = new Cursor(StandardCursorType.Hand), Background = Brushes.Transparent, Children = { ring, fill } };
                    ToolTip.SetTip(dot, ChartPalette.Names[i]);
                    rings.Add((ring, hue));
                    dot.PointerPressed += (_, _) =>
                    {
                        _draft.Color = hue;

                        foreach ((Ellipse other, string tint) in rings)
                        {
                            other.Opacity = tint == hue ? 1 : 0;
                        }

                        Refresh();
                    };
                    ring.Opacity = _draft.Color == hue ? 1 : 0;
                    dots.Children.Add(dot);
                }

                panel.Children.Add(dots);
            }

            OnOff shown = new() { IsChecked = _draft.ShowValues, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
            shown.IsCheckedChanged += (_, _) =>
            {
                _draft.ShowValues = shown.IsChecked == true;
                Refresh();
            };
            Grid values = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 16, 0, 0) };
            values.Children.Add(new StackPanel
            {
                Children =
                {
                    Dialog.Tinted(new TextBlock { Text = L.T("Scrivi i valori sul grafico"), FontWeight = FontWeight.SemiBold }, "Label"),
                    Dialog.Caption(_draft.ToSpec().IsParts ? L.T("Accanto alle percentuali, nella legenda.") : L.T("Spenti, i numeri li dice l'asse a sinistra."))
                }
            });
            Grid.SetColumn(shown, 1);
            values.Children.Add(shown);
            panel.Children.Add(values);
            return panel;
        }

        // ------------------------------------------------------------------ pezzi

        private static StackPanel Heading(string title, string text) => new()
        {
            Margin = new Thickness(0, 0, 0, 10),
            Children =
            {
                Dialog.Tinted(new TextBlock { Text = title, FontSize = 15, FontWeight = FontWeight.SemiBold }, "Label"),
                Dialog.Caption(text)
            }
        };

        private static Button Small(string text, string tip, Action run)
        {
            Button button = Dialog.Button(text, "Quiet", run);
            button.MinWidth = 0;
            ToolTip.SetTip(button, tip);
            return button;
        }

        /// <summary>Una riga dei dati: etichetta larga, valore stretto, la croce in fondo.</summary>
        private static Grid Pair(Control left, Control right, Control? tail)
        {
            Grid line = new() { ColumnDefinitions = new ColumnDefinitions("*,8,110,36") };
            line.Children.Add(left);
            Grid.SetColumn(right, 2);
            line.Children.Add(right);

            if (tail is not null)
            {
                tail.Margin = new Thickness(4, 0, 0, 0);
                Grid.SetColumn(tail, 3);
                line.Children.Add(tail);
            }

            return line;
        }
    }
}

/// <summary>
/// Il grafico nel wizard: lo stesso <see cref="ChartLayout"/> di Windows e dell'editor, disegnato
/// con Avalonia, nei colori dei grafici del modo (chiaro o scuro).
/// </summary>
public sealed class ChartPreview : Control
{
    private ChartSpec _spec = ChartSpec.Read(string.Empty);

    public ChartPreview()
    {
        Palette.Changed += _ => InvalidateVisual();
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

    private IBrush Ink(string key, bool dark) => key switch
    {
        "label" => Token("Label"),
        "secondary" => Token("LabelSecondary"),
        "tertiary" => Token("LabelTertiary"),
        "grid" => Token("Separator"),
        "axis" => Token("TableBorder"),
        "surface" => Token("BgContent"),
        _ => new SolidColorBrush(Color.Parse(ChartPalette.Hex(key, dark) ?? ChartPalette.OtherLight))
    };

    private IBrush Token(string token) => this.TryFindResource(token, ActualThemeVariant, out object? brush) && brush is IBrush ink ? ink : Brushes.Gray;

    public override void Render(DrawingContext context)
    {
        double w = Bounds.Width;
        double h = Bounds.Height;
        context.FillRectangle(Brushes.Transparent, new Rect(0, 0, w, h));

        if (w < 60 || h < 40)
        {
            return;
        }

        bool dark = ActualThemeVariant == ThemeVariant.Dark;
        IBrush paper = Ink("surface", dark);

        foreach (ChartMark mark in ChartLayout.Build(_spec, w, h).Marks)
        {
            switch (mark)
            {
                case ChartRule rule:
                    bool flat = Math.Abs(rule.Y1 - rule.Y2) < 0.5;
                    Point from = flat ? new Point(rule.X1, Math.Round(rule.Y1) + 0.5) : new Point(Math.Round(rule.X1) + 0.5, rule.Y1);
                    Point to = flat ? new Point(rule.X2, Math.Round(rule.Y2) + 0.5) : new Point(Math.Round(rule.X2) + 0.5, rule.Y2);
                    context.DrawLine(new Pen(Ink(rule.Ink, dark), 1), from, to);
                    break;
                case ChartBar bar when bar.Width > 0.2 && bar.Height > 0.2:
                    context.DrawGeometry(Ink(bar.Ink, dark), null, BarShape(bar));
                    break;
                case ChartArea area when area.Points.Count > 1:
                    List<ChartXY> outline = [.. area.Points, new ChartXY(area.Points[^1].X, area.Floor), new ChartXY(area.Points[0].X, area.Floor)];
                    using (context.PushOpacity(area.Opacity))
                    {
                        context.DrawGeometry(Ink(area.Ink, dark), null, Poly(outline, closed: true));
                    }

                    break;
                case ChartLine line when line.Points.Count > 1:
                    context.DrawGeometry(null, new Pen(Ink(line.Ink, dark), line.Width, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Poly(line.Points, closed: false));
                    break;
                case ChartDot dot:
                    context.DrawEllipse(paper, null, new Point(dot.X, dot.Y), dot.Radius + 2, dot.Radius + 2);
                    context.DrawEllipse(Ink(dot.Ink, dark), null, new Point(dot.X, dot.Y), dot.Radius, dot.Radius);
                    break;
                case ChartSlice slice when slice.Sweep > 0:
                    context.DrawGeometry(Ink(slice.Ink, dark), new Pen(paper, 2, lineJoin: PenLineJoin.Round), SliceShape(slice));
                    break;
                case ChartSwatch swatch:
                    context.DrawRectangle(Ink(swatch.Ink, dark), null, new Rect(swatch.X, swatch.Y, swatch.Size, swatch.Size), 2.5, 2.5);
                    break;
                case ChartText text when text.Text.Length > 0 && text.Room > 4:
                    Write(context, text, dark);
                    break;
            }
        }
    }

    private void Write(DrawingContext context, ChartText text, bool dark)
    {
        Typeface face = new(FontFamily.Default, FontStyle.Normal, text.Bold ? FontWeight.SemiBold : FontWeight.Normal);
        string shown = text.Text;
        FormattedText written = Measure(shown, face, text, dark);

        // oltre lo spazio si accorcia coi puntini, non si taglia
        while (written.Width > text.Room && shown.Length > 1)
        {
            shown = shown[..^2] + "…";
            written = Measure(shown, face, text, dark);
        }

        double x = text.Anchor switch
        {
            ChartAnchor.Middle => text.X - written.Width / 2,
            ChartAnchor.End => text.X - written.Width,
            _ => text.X
        };
        context.DrawText(written, new Point(x, text.Y - written.Height / 2));
    }

    private FormattedText Measure(string shown, Typeface face, ChartText text, bool dark) =>
        new(shown, System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, text.Size, Ink(text.Ink, dark));

    private static StreamGeometry BarShape(ChartBar bar)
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
                draw.BeginFigure(new Point(x, y + h), true);
                draw.LineTo(new Point(x, y + r));
                draw.ArcTo(new Point(x + r, y), new Size(r, r), 0, false, SweepDirection.Clockwise);
                draw.LineTo(new Point(x + w - r, y));
                draw.ArcTo(new Point(x + w, y + r), new Size(r, r), 0, false, SweepDirection.Clockwise);
                draw.LineTo(new Point(x + w, y + h));
            }
            else
            {
                double r = Math.Min(4, Math.Min(w, h / 2));
                draw.BeginFigure(new Point(x, y), true);
                draw.LineTo(new Point(x + w - r, y));
                draw.ArcTo(new Point(x + w, y + r), new Size(r, r), 0, false, SweepDirection.Clockwise);
                draw.LineTo(new Point(x + w, y + h - r));
                draw.ArcTo(new Point(x + w - r, y + h), new Size(r, r), 0, false, SweepDirection.Clockwise);
                draw.LineTo(new Point(x, y + h));
            }

            draw.EndFigure(true);
        }

        return shape;
    }

    private static Geometry SliceShape(ChartSlice slice)
    {
        Point centre = new(slice.X, slice.Y);

        if (slice.Sweep >= Math.PI * 2 - 1e-4)
        {
            Geometry whole = new EllipseGeometry(new Rect(centre.X - slice.Radius, centre.Y - slice.Radius, slice.Radius * 2, slice.Radius * 2));
            return slice.Inner > 0
                ? new CombinedGeometry(GeometryCombineMode.Exclude, whole, new EllipseGeometry(new Rect(centre.X - slice.Inner, centre.Y - slice.Inner, slice.Inner * 2, slice.Inner * 2)))
                : whole;
        }

        StreamGeometry shape = new();
        bool large = slice.Sweep > Math.PI;

        using (StreamGeometryContext draw = shape.Open())
        {
            if (slice.Inner > 0)
            {
                draw.BeginFigure(On(centre, slice.Inner, slice.Start), true);
                draw.LineTo(On(centre, slice.Radius, slice.Start));
                draw.ArcTo(On(centre, slice.Radius, slice.Start + slice.Sweep), new Size(slice.Radius, slice.Radius), 0, large, SweepDirection.Clockwise);
                draw.LineTo(On(centre, slice.Inner, slice.Start + slice.Sweep));
                draw.ArcTo(On(centre, slice.Inner, slice.Start), new Size(slice.Inner, slice.Inner), 0, large, SweepDirection.CounterClockwise);
            }
            else
            {
                draw.BeginFigure(centre, true);
                draw.LineTo(On(centre, slice.Radius, slice.Start));
                draw.ArcTo(On(centre, slice.Radius, slice.Start + slice.Sweep), new Size(slice.Radius, slice.Radius), 0, large, SweepDirection.Clockwise);
            }

            draw.EndFigure(true);
        }

        return shape;
    }

    private static Point On(Point centre, double radius, double angle) =>
        new(centre.X + radius * Math.Sin(angle), centre.Y - radius * Math.Cos(angle));

    private static StreamGeometry Poly(IReadOnlyList<ChartXY> points, bool closed)
    {
        StreamGeometry shape = new();

        using (StreamGeometryContext draw = shape.Open())
        {
            draw.BeginFigure(new Point(points[0].X, points[0].Y), closed);

            for (int i = 1; i < points.Count; i++)
            {
                draw.LineTo(new Point(points[i].X, points[i].Y));
            }

            draw.EndFigure(closed);
        }

        return shape;
    }
}
