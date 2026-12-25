using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Status;

namespace DuckNote.App.Pages;

/// <summary>
/// L'elenco delle sezioni e la ricerca. Le voci stanno a gruppi, con la tessera colorata davanti;
/// l'evidenza e' una sola e scivola sulla voce scelta, e la sezione entra dalla parte da cui si
/// arriva. Dove lo spazio e' poco l'elenco si stringe alle sole tessere. Scrivendo nella casella in
/// cima, al posto dell'elenco compaiono le impostazioni trovate: un clic apre la sezione e la
/// indica.
/// </summary>
public partial class SettingsPage
{
    private const double ListWide = 212;
    private const double ListNarrow = 58;

    /// <summary>Le righe che la ricerca sa trovare (lo stile SetRow, e i riquadri che lo dicono da se').</summary>
    private const string Findable = "voce";

    private static readonly IReadOnlyList<SettingsSection> Sections = SettingsSections.All("Windows", ducks: true);

    private static readonly Dictionary<string, string> Icons = new(StringComparer.Ordinal)
    {
        [SettingsSections.Look] = "\uE708",
        [SettingsSections.Note] = "\uE70F",
        [SettingsSections.Monitor] = "\uE9D9",
        [SettingsSections.Scan] = "\uE81D",
        [SettingsSections.Probe] = "\uE896",
        [SettingsSections.Access] = "\uE8D7",
        [SettingsSections.Vault] = "\uE72E",
        [SettingsSections.Updates] = "\uE72C",
        [SettingsSections.System] = "\uE946"
    };

    private readonly Dictionary<string, RadioButton> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, FrameworkElement> _dots = new(StringComparer.Ordinal);
    private readonly List<FrameworkElement> _wideOnly = [];
    private readonly TranslateTransform _plateShift = new();
    private string _section = string.Empty;
    private string? _plateKey;
    private bool _plateSliding;
    private int _plateTurn;
    private bool _narrow;
    private bool _small;
    private bool _finding;
    private bool _picking;

    private FrameworkElement PanelOf(string key) => key switch
    {
        SettingsSections.Look => PanelLook,
        SettingsSections.Note => PanelNote,
        SettingsSections.Monitor => PanelMonitor,
        SettingsSections.Scan => PanelScan,
        SettingsSections.Probe => PanelProbe,
        SettingsSections.Access => PanelAccess,
        SettingsSections.Vault => PanelVault,
        SettingsSections.Updates => PanelUpdates,
        _ => PanelSystem
    };

    private void BuildList()
    {
        string group = string.Empty;

        foreach (SettingsSection section in Sections)
        {
            if (section.Group != group)
            {
                TextBlock head = new() { Text = section.Group, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(9, group.Length == 0 ? 0 : 14, 0, 4) };
                head.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
                SectionList.Children.Add(head);
                _wideOnly.Add(head);
                group = section.Group;
            }

            SectionList.Children.Add(Item(section));
        }

        Plate.RenderTransform = _plateShift;
        SectionList.LayoutUpdated += (_, _) => PlacePlate();
    }

    private RadioButton Item(SettingsSection section)
    {
        TextBlock name = new() { Text = section.Title, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Border dot = new() { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), Visibility = Visibility.Collapsed, VerticalAlignment = VerticalAlignment.Center };
        dot.SetResourceReference(Border.BackgroundProperty, "Accent");
        Grid line = Line(Tile(Icons[section.Key], section.Tone, 22), name);
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(dot, 2);
        line.Children.Add(dot);
        _wideOnly.Add(name);
        _dots[section.Key] = dot;

        RadioButton item = new() { Style = (Style)FindResource("SectionItem"), GroupName = "section", Content = line, Margin = new Thickness(0, 0, 0, 1), Tag = section.Key, IsTabStop = false };
        System.Windows.Automation.AutomationProperties.SetName(item, section.Title);
        item.Checked += (_, _) =>
        {
            if (!_picking)
            {
                Open(section.Key);
                StopFinding();
            }
        };
        _items[section.Key] = item;
        return item;
    }

    private static Grid Line(UIElement tile, UIElement words)
    {
        Grid line = new();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        Grid.SetColumn(words, 1);
        line.Children.Add(tile);
        line.Children.Add(words);
        return line;
    }

    /// <summary>L'icona su una tessera colorata, piena (l'elenco delle sezioni) o tenue (le scelte).</summary>
    private Border Tile(string glyph, string tone, double side, bool soft = false)
    {
        TextBlock icon = new() { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = Math.Round(side * 0.54), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, soft ? tone : "LabelOnAccent");
        Border tile = new() { Width = side, Height = side, CornerRadius = new CornerRadius(side * 0.27), Child = icon, VerticalAlignment = VerticalAlignment.Center };
        tile.SetResourceReference(Border.BackgroundProperty, soft ? tone + "Soft" : tone);
        return tile;
    }

    /// <summary>Un modo di lavorare: l'icona, il nome e cosa comporta. Uno sotto l'altro dicono da soli la differenza.</summary>
    private void Work(RadioButton radio, string glyph, string tone, string mode)
    {
        Border tile = Tile(glyph, tone, 30, soft: true);
        tile.Margin = new Thickness(0, 0, 12, 0);
        StackPanel words = new() { Style = (Style)FindResource("SetText") };
        words.Children.Add(new TextBlock { Text = WorkModes.Label(mode), Style = (Style)FindResource("SetLabel") });
        words.Children.Add(new TextBlock { Text = WorkModes.Describe(mode), Style = (Style)FindResource("SetNote") });
        radio.Content = Line(tile, words);
        System.Windows.Automation.AutomationProperties.SetName(radio, WorkModes.Label(mode));
        System.Windows.Automation.AutomationProperties.SetHelpText(radio, WorkModes.Describe(mode));
    }

    /// <summary>Un pallino d'accento in fondo alla voce: li' c'e' qualcosa di nuovo.</summary>
    private void ShowDot(string key, bool on)
    {
        if (!_dots.TryGetValue(key, out FrameworkElement? dot) || dot.Visibility == Visibility.Visible == on)
        {
            return;
        }

        dot.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

        if (on)
        {
            Fx.Pop(dot);
        }
    }

    /// <summary>Una riga che vale solo se un'altra e' accesa: spenta si attenua e non si tocca.</summary>
    private void Follow(FrameworkElement row, bool on)
    {
        if (row.IsEnabled == on)
        {
            return;
        }

        row.IsEnabled = on;

        // la casella si attenua gia' con la sua riga: due volte non si leggerebbe piu'
        foreach (TextBox box in Below<TextBox>(row))
        {
            box.Opacity = 1;
        }

        row.BeginAnimation(OpacityProperty, Motion.Slide(row.Opacity, on ? 1 : 0.45, IsLoaded ? 200 : 0, Motion.Ease()));
    }

    // ------------------------------------------------------------------ una sezione

    private void Open(string key, bool animate = true)
    {
        int at = IndexOf(key);
        SettingsSection section = Sections[at];

        _picking = true;
        _items[key].IsChecked = true;
        _picking = false;

        string before = _section;

        if (before == key)
        {
            return;
        }

        _section = key;
        SectionArt.Source = new BitmapImage(new Uri($"pack://application:,,,/Assets/art/{section.Art}.png"));
        SectionTitle.Text = section.Title;
        SectionSub.Text = key == SettingsSections.Vault ? Vault.Summary : section.About;

        foreach (SettingsSection one in Sections)
        {
            // una voce sola si raggiunge con Tab: fra le altre si va con le frecce
            _items[one.Key].IsTabStop = one.Key == key;
            PanelOf(one.Key).Visibility = one.Key == key ? Visibility.Visible : Visibility.Collapsed;
        }

        if (key == SettingsSections.Vault)
        {
            Vault.OnShown();
        }

        if (!animate || before.Length == 0 || !IsLoaded)
        {
            return;
        }

        // l'elenco va in verticale: la sezione entra da sotto se sta piu' in basso, da sopra se no
        double from = at > IndexOf(before) ? 26 : -26;
        FrameworkElement coming = PanelOf(key);
        Fx.Pop(SectionArt);
        Fx.Rise(SectionTitle, from / 4, 220);
        Fx.Rise(SectionSub, from / 4, 260);

        if (coming is not ScrollViewer { Content: StackPanel column } view)
        {
            Fx.Rise(coming, from);
            return;
        }

        view.BeginAnimation(Motion.OffsetProperty, null);
        view.ScrollToTop();

        for (int i = 0; i < column.Children.Count; i++)
        {
            Fx.Rise((FrameworkElement)column.Children[i], from, 280, Math.Min(i, 8) * 18);
        }
    }

    private static int IndexOf(string key)
    {
        for (int i = 0; i < Sections.Count; i++)
        {
            if (Sections[i].Key == key)
            {
                return i;
            }
        }

        return 0;
    }

    /// <summary>L'evidenza sotto la voce scelta: cambiando sezione ci scivola, come nella barra dei fogli.</summary>
    private void PlacePlate()
    {
        if (_section.Length == 0 || _items[_section] is not { IsVisible: true, ActualHeight: > 0 } item)
        {
            return;
        }

        double at = VisualTreeHelper.GetOffset(item).Y;

        if (_plateKey == _section)
        {
            if (!_plateSliding && (Math.Abs(_plateShift.Y - at) > 0.1 || Math.Abs(Plate.Height - item.ActualHeight) > 0.1))
            {
                _plateShift.BeginAnimation(TranslateTransform.YProperty, null);
                _plateShift.Y = at;
                Plate.Height = item.ActualHeight;
            }

            return;
        }

        bool first = _plateKey is null;
        double from = _plateShift.Y;
        _plateKey = _section;
        Plate.Height = item.ActualHeight;

        if (first || Motion.Still)
        {
            _plateShift.BeginAnimation(TranslateTransform.YProperty, null);
            _plateShift.Y = at;
            Plate.BeginAnimation(OpacityProperty, Motion.Slide(Plate.Opacity, 1, 200, Motion.Ease()));
            return;
        }

        int turn = ++_plateTurn;
        _plateSliding = true;
        DoubleAnimation slide = Motion.Slide(from, at, 340, Motion.Ease("Back", EasingMode.EaseOut, 0.28));
        slide.Completed += (_, _) =>
        {
            if (turn == _plateTurn)
            {
                _plateSliding = false;
                PlacePlate();
            }
        };
        _plateShift.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    private void OnPageSize(object sender, SizeChangedEventArgs e)
    {
        _small = WorkspaceLayout.StackSettings(e.NewSize.Width);
        Narrow(_small && !_finding);
    }

    /// <summary>Con poco spazio restano le tessere; i nomi passano nei suggerimenti.</summary>
    private void Narrow(bool narrow)
    {
        if (_narrow == narrow)
        {
            return;
        }

        _narrow = narrow;
        Search.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        BtnFind.Visibility = narrow ? Visibility.Visible : Visibility.Collapsed;

        if (narrow)
        {
            Search.Clear();
        }

        foreach (FrameworkElement text in _wideOnly)
        {
            Fx.Appear(text, !narrow, 0, 220);
        }

        foreach (SettingsSection section in Sections)
        {
            _items[section.Key].ToolTip = narrow ? section.Title : null;
        }

        double from = Side.ActualWidth > 0 ? Side.ActualWidth : Side.Width;
        Side.BeginAnimation(WidthProperty, Motion.Slide(from, narrow ? ListNarrow : ListWide, IsLoaded ? 240 : 0, Motion.Ease()));
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.OriginalSource is not RadioButton { Tag: string key })
        {
            return;
        }

        int at = IndexOf(key);
        int next = e.Key switch
        {
            Key.Up => Math.Max(0, at - 1),
            Key.Down => Math.Min(Sections.Count - 1, at + 1),
            Key.Home => 0,
            Key.End => Sections.Count - 1,
            _ => -1
        };

        if (next < 0)
        {
            return;
        }

        e.Handled = true;
        Open(Sections[next].Key);
        _items[Sections[next].Key].Focus();
    }

    // ------------------------------------------------------------------ la ricerca

    /// <summary>La casella della ricerca; con l'elenco stretto si allarga finche' si cerca.</summary>
    public void Find()
    {
        _finding = true;
        Narrow(false);
        Search.Focus();
        Search.SelectAll();
    }

    private void OnFind(object sender, RoutedEventArgs e) => Find();

    private void StopFinding()
    {
        _finding = false;
        Narrow(_small);
    }

    /// <summary>Il fuoco e' uscito dall'elenco: con poco spazio torna stretto.</summary>
    private void OnSideFocus(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (_finding && e.NewValue is false)
        {
            Dispatcher.BeginInvoke(() =>
            {
                if (_finding && !Side.IsKeyboardFocusWithin)
                {
                    StopFinding();
                }
            }, DispatcherPriority.Background);
        }
    }

    /// <summary>Le righe di tutte le sezioni che si possono trovare adesso (quelle nascoste no).</summary>
    private List<(SettingEntry Entry, FrameworkElement? Row)> Entries()
    {
        List<(SettingEntry, FrameworkElement?)> entries = [];

        foreach (SettingsSection section in Sections)
        {
            entries.Add((new SettingEntry(section.Key, section.Title, section.About), null));

            foreach (object child in LogicalTreeHelper.GetChildren(PanelOf(section.Key)))
            {
                Gather(section.Key, child, entries);
            }
        }

        return entries;
    }

    private static void Gather(string section, object at, List<(SettingEntry, FrameworkElement?)> entries)
    {
        if (at is not FrameworkElement element || element.Visibility != Visibility.Visible)
        {
            return;
        }

        if (element.Tag is Findable)
        {
            // la prima scritta e' il nome, le altre spiegano
            List<string> texts = [.. Below<TextBlock>(element).Where(text => !IsGlyph(text) && text.Text.Length > 0).Select(text => text.Text)];

            if (texts.Count > 0)
            {
                entries.Add((new SettingEntry(section, texts[0], string.Join(' ', texts.Skip(1))), element));
            }

            return;
        }

        foreach (object child in LogicalTreeHelper.GetChildren(element))
        {
            Gather(section, child, entries);
        }
    }

    private static bool IsGlyph(TextBlock text) => text.Text.Length == 1 && char.GetUnicodeCategory(text.Text[0]) == System.Globalization.UnicodeCategory.PrivateUse;

    private static IEnumerable<T> Below<T>(DependencyObject at) where T : DependencyObject
    {
        foreach (object child in LogicalTreeHelper.GetChildren(at))
        {
            if (child is T found)
            {
                yield return found;
            }
            else if (child is DependencyObject deeper)
            {
                foreach (T one in Below<T>(deeper))
                {
                    yield return one;
                }
            }
        }
    }

    private void OnSearch(object sender, TextChangedEventArgs e)
    {
        // parte anche durante InitializeComponent, quando l'elenco non c'e' ancora
        if (FoundList is null || ListHost is null)
        {
            return;
        }

        bool searching = !string.IsNullOrWhiteSpace(Search.Text);
        ListHost.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
        FoundList.Visibility = searching ? Visibility.Visible : Visibility.Collapsed;
        FoundList.Children.Clear();

        if (!searching)
        {
            return;
        }

        List<(SettingEntry Entry, FrameworkElement? Row)> entries = Entries();

        foreach (int hit in SettingsSections.Find([.. entries.Select(entry => entry.Entry)], Sections, Search.Text))
        {
            FoundList.Children.Add(Found(entries[hit].Entry, entries[hit].Row));
        }

        if (FoundList.Children.Count == 0)
        {
            FoundList.Children.Add(new TextBlock { Text = L.T("Nessuna impostazione con queste parole."), Style = (Style)FindResource("SetNote"), Margin = new Thickness(9, 6, 9, 6) });
        }

        for (int i = 0; i < FoundList.Children.Count; i++)
        {
            Fx.Glance((FrameworkElement)FoundList.Children[i], i * 18);
        }
    }

    private Button Found(SettingEntry entry, FrameworkElement? row)
    {
        SettingsSection section = Sections[IndexOf(entry.Section)];
        TextBlock name = new() { Text = entry.Label, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        TextBlock where = new() { Text = row is null ? L.T("Sezione") : section.Title, FontSize = 11 };
        where.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
        StackPanel words = new() { Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(name);
        words.Children.Add(where);
        Button found = new() { Style = (Style)FindResource("QuickRow"), Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 1), Content = Line(Tile(Icons[section.Key], section.Tone, 22), words) };
        System.Windows.Automation.AutomationProperties.SetName(found, $"{entry.Label}, {section.Title}");
        found.Click += (_, _) => Reach(section.Key, row);
        found.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Down or Key.Up))
            {
                return;
            }

            int at = FoundList.Children.IndexOf(found) + (e.Key == Key.Down ? 1 : -1);
            (at < 0 ? Search : FoundList.Children[Math.Min(at, FoundList.Children.Count - 1)]).Focus();
            e.Handled = true;
        };
        return found;
    }

    /// <summary>Apre la sezione, porta la riga in vista, la indica e mette il fuoco sul suo controllo.</summary>
    private void Reach(string key, FrameworkElement? row)
    {
        Search.Clear();
        StopFinding();
        Open(key);

        if (row is null)
        {
            _items[key].Focus();
            return;
        }

        Dispatcher.BeginInvoke(() =>
        {
            if (Scroller(row) is { Content: UIElement content } view)
            {
                double spot = row.TranslatePoint(new Point(), content).Y;
                Motion.ScrollTo(view, Math.Clamp(spot - (view.ViewportHeight / 3), 0, view.ScrollableHeight));
            }

            Spotlight.On(row);
            Control? control = row as RadioButton ?? Below<Control>(row).FirstOrDefault(one => one is { Focusable: true, IsEnabled: true, IsVisible: true });

            // l'elenco si e' gia' mosso: il fuoco non deve portarlo altrove
            if (control is not null)
            {
                RequestBringIntoViewEventHandler hold = (_, e) => e.Handled = true;
                control.RequestBringIntoView += hold;
                control.Focus();
                Dispatcher.BeginInvoke(() => control.RequestBringIntoView -= hold, DispatcherPriority.Background);
            }
        }, DispatcherPriority.Loaded);
    }

    private static ScrollViewer? Scroller(DependencyObject? at)
    {
        while (at is not null and not ScrollViewer)
        {
            at = VisualTreeHelper.GetParent(at);
        }

        return at as ScrollViewer;
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when Search.Text.Length > 0 || _finding:
                Search.Clear();
                StopFinding();
                e.Handled = true;
                break;
            case Key.Enter when FoundList.Children.OfType<Button>().FirstOrDefault() is { } first:
                first.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                e.Handled = true;
                break;
            case Key.Down when FoundList.Children.OfType<Button>().FirstOrDefault() is { } first:
                first.Focus();
                e.Handled = true;
                break;
        }
    }

    // ------------------------------------------------------------------ le anteprime del tema

    /// <summary>La finestra di DuckNote in piccolo; con due temi, meta' per uno.</summary>
    private static Grid Picture(params string[] themes)
    {
        const double Wide = 148;
        const double Tall = 94;
        Grid picture = new() { Width = Wide, Height = Tall, Clip = new RectangleGeometry(new Rect(0, 0, Wide, Tall), 8, 8) };

        for (int i = 0; i < themes.Length; i++)
        {
            Canvas window = Sketch(themes[i], Wide, Tall);

            if (i > 0)
            {
                window.Clip = new RectangleGeometry(new Rect(Wide / 2, 0, Wide / 2, Tall));
            }

            picture.Children.Add(window);
        }

        Border frame = new() { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), IsHitTestVisible = false };
        frame.SetResourceReference(Border.BorderBrushProperty, "Separator");
        picture.Children.Add(frame);
        return picture;
    }

    /// <summary>Barra laterale col menu e le righe, il foglio col testo.</summary>
    private static Canvas Sketch(string theme, double wide, double tall)
    {
        SolidColorBrush Paint(string token) => new(ThemeManager.Color(theme, token));
        Canvas canvas = new() { Width = wide, Height = tall, Background = Paint("BgContent") };

        void Block(double x, double y, double w, double h, Brush paint, double radius = 2)
        {
            Border block = new() { Width = w, Height = h, Background = paint, CornerRadius = new CornerRadius(radius) };
            Canvas.SetLeft(block, x);
            Canvas.SetTop(block, y);
            canvas.Children.Add(block);
        }

        Block(0, 0, 46, tall, Paint("BgSidebar"), 0);
        Block(46, 0, 1, tall, Paint("Separator"), 0);
        Block(6, 6, 6, 6, Paint("Accent"), 3);
        Block(15, 7.5, 20, 3, Paint("Label"), 1.5);
        Block(6, 17, 34, 10, Paint("BgPressed"), 3);
        Block(6, 17, 11, 10, Paint("Accent"), 3);

        for (int i = 0; i < 4; i++)
        {
            Block(6, 34 + (i * 11), 6, 6, Paint(i < 2 ? "Blue" : "Green"));
            Block(15, 35.5 + (i * 11), i % 2 == 0 ? 24 : 18, 3, Paint("LabelTertiary"), 1.5);
        }

        double[] lines = [78, 66, 72, 40, 60];
        Block(56, 14, 44, 6, Paint("Label"));

        for (int i = 0; i < lines.Length; i++)
        {
            Block(56, 30 + (i * 10), lines[i], 3, Paint(i == 3 ? "Accent" : "LabelTertiary"), 1.5);
        }

        return canvas;
    }
}
