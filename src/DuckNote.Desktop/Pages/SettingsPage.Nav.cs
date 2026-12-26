using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DuckNote.Desktop.Theme;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Status;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// L'elenco delle sezioni e la ricerca. Le voci stanno a gruppi, con la tessera colorata davanti;
/// l'evidenza e' una sola e scivola sulla voce scelta, e la sezione entra dalla parte da cui si
/// arriva. Dove lo spazio e' poco l'elenco si stringe alle sole tessere. Scrivendo nella casella in
/// cima, al posto dell'elenco compaiono le impostazioni trovate: un clic apre la sezione e la
/// indica.
/// </summary>
public sealed partial class SettingsPage
{
    private const double ColumnWide = 720;
    private const double ListWide = 212;
    private const double ListNarrow = 58;

    private static readonly IReadOnlyList<SettingsSection> Sections = SettingsSections.All(SystemName);

    private readonly Dictionary<string, Control> _panels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, RadioButton> _items = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _icons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Border> _dots = new(StringComparer.Ordinal);
    private readonly List<Control> _wideOnly = [];
    private readonly StackPanel _list = new();
    private readonly StackPanel _found = new() { IsVisible = false, Spacing = 1 };
    private readonly Border _plate = new() { CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Top, Opacity = 0, IsHitTestVisible = false };
    private readonly TranslateTransform _plateShift = new();
    private readonly TextBox _search = new() { PlaceholderText = L.T("Cerca"), Height = 30, MinHeight = 0, FontSize = 12.5, Padding = new Thickness(9, 3), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 0, 10) };
    private readonly Border _side = new() { Width = ListWide, Padding = new Thickness(10, 14, 10, 10), BorderThickness = new Thickness(0, 0, 1, 0) };
    private readonly Image _art = new() { Width = 44, Height = 44, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { FontSize = 19, FontWeight = FontWeight.Bold };
    private readonly TextBlock _sub = new() { TextWrapping = TextWrapping.Wrap };
    private readonly Panel _host = new() { ClipToBounds = true };
    private string _section = string.Empty;
    private string? _plateKey;
    private readonly Button _find = new() { Width = 36, Height = 30, Focusable = true, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 10), Content = new Glyph { Kind = "search", Width = 13, Height = 13 } };
    private bool _narrow;
    private bool _small;
    private bool _finding;
    private bool _picking;

    /// <summary>Una sezione: i suoi gruppi in una colonna sola, al centro.</summary>
    private void Add(string key, string icon, params Control[] rows)
    {
        StackPanel column = Kit.Stack(rows);
        column.MaxWidth = ColumnWide;
        column.Margin = new Thickness(24, 0, 24, 24);
        AddPanel(key, icon, new ScrollViewer { Content = column, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
    }

    private void AddPanel(string key, string icon, Control panel)
    {
        panel.IsVisible = false;
        _panels[key] = panel;
        _icons[key] = icon;
        _host.Children.Add(panel);
    }

    private Control BuildPage()
    {
        string group = string.Empty;

        foreach (SettingsSection section in Sections)
        {
            if (section.Group != group)
            {
                TextBlock head = new() { Text = section.Group, FontSize = 11, FontWeight = FontWeight.SemiBold, Margin = new Thickness(9, group.Length == 0 ? 0 : 14, 0, 4) };
                head.Bind(TextBlock.ForegroundProperty, head.GetResourceObservable("LabelTertiary"));
                _list.Children.Add(head);
                _wideOnly.Add(head);
                group = section.Group;
            }

            _list.Children.Add(Item(section));
        }

        _plate.Bind(Border.BackgroundProperty, _plate.GetResourceObservable("AccentSoft"));
        _plate.RenderTransform = _plateShift;
        _list.LayoutUpdated += (_, _) => PlacePlate();
        _list.AddHandler(KeyDownEvent, OnListKey, RoutingStrategies.Tunnel);

        _search.InnerLeftContent = new Glyph { Kind = "search", Width = 12, Height = 12, Margin = new Thickness(0, 0, 7, 0), Opacity = 0.6 };
        Avalonia.Automation.AutomationProperties.SetName(_search, L.T("Cerca un'impostazione"));
        _search.TextChanged += (_, _) => ShowFound();
        _search.KeyDown += OnSearchKey;

        _side.PropertyChanged += (_, e) =>
        {
            if (_finding && e.Property == IsKeyboardFocusWithinProperty && !_side.IsKeyboardFocusWithin)
            {
                Dispatcher.UIThread.Post(CloseFind, DispatcherPriority.Background);
            }
        };
        _find.Theme = Themes.Of("Tool");
        _find.Click += (_, _) => Find();
        ToolTip.SetTip(_find, L.T("Cerca un'impostazione"));
        Avalonia.Automation.AutomationProperties.SetName(_find, L.T("Cerca un'impostazione"));
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.F && e.KeyModifiers == (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control))
            {
                Find();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);

        DockPanel side = new();
        DockPanel.SetDock(_find, Dock.Top);
        DockPanel.SetDock(_search, Dock.Top);
        side.Children.Add(_find);
        side.Children.Add(_search);
        side.Children.Add(new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Content = new Panel { Children = { new Panel { Children = { _plate, _list } }, _found } }
        });
        _side.Child = side;
        _side.Bind(Border.BorderBrushProperty, _side.GetResourceObservable("SeparatorSoft"));

        _title.Bind(TextBlock.ForegroundProperty, _title.GetResourceObservable("Label"));
        _sub.Classes.Add("muted");
        RenderOptions.SetBitmapInterpolationMode(_art, Avalonia.Media.Imaging.BitmapInterpolationMode.HighQuality);
        StackPanel words = new() { Margin = new Thickness(14, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Spacing = 2, Children = { _title, _sub } };
        Grid head2 = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), MaxWidth = ColumnWide, Margin = new Thickness(24, 14, 24, 8), Children = { _art, words } };
        Grid.SetColumn(words, 1);

        Grid right = new() { RowDefinitions = new RowDefinitions("Auto,*"), Children = { head2, _host } };
        Grid.SetRow(_host, 1);
        Grid page = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { _side, right } };
        Grid.SetColumn(right, 1);
        page.SizeChanged += (_, e) =>
        {
            _small = WorkspaceLayout.StackSettings(e.NewSize.Width);
            Narrow(_small && !_finding);
        };
        return page;
    }

    private RadioButton Item(SettingsSection section)
    {
        Border tile = Kit.Tile(_icons[section.Key], section.Tone, 22);
        TextBlock name = new() { Text = section.Title, Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        Border dot = new() { Width = 7, Height = 7, CornerRadius = new CornerRadius(3.5), IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
        dot.Bind(Border.BackgroundProperty, dot.GetResourceObservable("Accent"));
        Grid line = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { tile, name, dot } };
        Grid.SetColumn(name, 1);
        Grid.SetColumn(dot, 2);
        _wideOnly.Add(name);
        _dots[section.Key] = dot;

        RadioButton item = new() { Theme = Themes.Of("SectionItem"), GroupName = "section", Content = line, Margin = new Thickness(0, 0, 0, 1), Tag = section.Key };
        Avalonia.Automation.AutomationProperties.SetName(item, section.Title);
        item.IsCheckedChanged += (_, _) =>
        {
            if (item.IsChecked == true && !_picking)
            {
                Open(section.Key);
                StopFinding();
            }
        };
        _items[section.Key] = item;
        return item;
    }

    /// <summary>Un pallino d'accento in fondo alla voce: li' c'e' qualcosa di nuovo.</summary>
    private void ShowDot(string key, bool on)
    {
        if (!_dots.TryGetValue(key, out Border? dot) || dot.IsVisible == on)
        {
            return;
        }

        dot.IsVisible = on;

        if (on)
        {
            Motion.Pop(dot);
        }
    }

    // ------------------------------------------------------------------ una sezione

    /// <summary>Le sezioni, per nome: le usa chi porta qui da un'altra pagina.</summary>
    public void ShowSection(string key) => Open(key);

    private void Open(string key, bool animate = true)
    {
        if (!_panels.TryGetValue(key, out Control? coming))
        {
            return;
        }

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
        _art.Source = Art.Of($"art/{section.Art}.png");
        _title.Text = section.Title;
        _sub.Text = key == SettingsSections.Vault ? _vault.Summary : section.About;

        foreach ((string name, Control panel) in _panels)
        {
            panel.IsVisible = name == key;
        }

        if (key == SettingsSections.Vault)
        {
            _vault.OnShown();
        }

        if (!animate || before.Length == 0)
        {
            return;
        }

        // l'elenco va in verticale: la sezione entra da sotto se sta piu' in basso, da sopra se no
        double from = at > IndexOf(before) ? 26 : -26;
        Motion.Pop(_art);
        Motion.Show(_title, rise: from / 4, ms: 220);
        Motion.Show(_sub, rise: from / 4, ms: 260);
        Motion.Show(coming, rise: from, ms: 280);

        if (coming is ScrollViewer { Content: StackPanel column } view)
        {
            view.Offset = default;
            Motion.Cascade(column.Children.OfType<Border>(), step: 34, ms: 280, slide: 0);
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
        if (_section.Length == 0 || _items[_section] is not { Bounds.Height: > 0 } item)
        {
            return;
        }

        if (_plateKey == _section)
        {
            if (!Motion.IsRunning((_plate, "slide")) && (Math.Abs(_plateShift.Y - item.Bounds.Y) > 0.1 || Math.Abs(_plate.Height - item.Bounds.Height) > 0.1))
            {
                _plateShift.Y = item.Bounds.Y;
                _plate.Height = item.Bounds.Height;
            }

            return;
        }

        bool first = _plateKey is null;
        double from = _plateShift.Y;
        double to = item.Bounds.Y;
        _plateKey = _section;
        _plate.Height = item.Bounds.Height;

        if (first)
        {
            _plateShift.Y = to;
            _plate.Opacity = 1;
            return;
        }

        Motion.Tween((_plate, "slide"), from, to, 340, y => _plateShift.Y = y, null, Curves.BackOut(0.28));
    }

    /// <summary>Con poco spazio restano le tessere; i nomi passano nei suggerimenti.</summary>
    private void Narrow(bool narrow)
    {
        if (_narrow == narrow)
        {
            return;
        }

        _narrow = narrow;
        _search.IsVisible = !narrow;
        _find.IsVisible = narrow;

        if (narrow)
        {
            _search.Clear();
        }

        foreach (Control text in _wideOnly)
        {
            Motion.Appear(text, !narrow, 0, 220);
        }

        foreach (SettingsSection section in Sections)
        {
            ToolTip.SetTip(_items[section.Key], narrow ? section.Title : null);
            _items[section.Key].Padding = new Thickness(narrow ? 7 : 8, 0);
        }

        Motion.Tween((_side, "wide"), _side.Width, narrow ? ListNarrow : ListWide, 240, wide => _side.Width = wide, null, Curves.CubicOut);
    }

    private void OnListKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None || (e.Source as Visual)?.FindAncestorOfType<RadioButton>(includeSelf: true)?.Tag is not string key)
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
        _items[Sections[next].Key].Focus(NavigationMethod.Directional);
    }

    // ------------------------------------------------------------------ la ricerca

    /// <summary>La casella della ricerca; con l'elenco stretto si allarga finche' si cerca.</summary>
    private void Find()
    {
        _finding = true;
        Narrow(false);
        _search.Focus();
        _search.SelectAll();
    }

    private void StopFinding()
    {
        _finding = false;
        Narrow(_small);
    }

    /// <summary>Il fuoco e' uscito dall'elenco: con poco spazio torna stretto.</summary>
    private void CloseFind()
    {
        if (_finding && !_side.IsKeyboardFocusWithin)
        {
            StopFinding();
        }
    }

    /// <summary>Le righe di tutte le sezioni che si possono trovare adesso (quelle nascoste no).</summary>
    private List<(SettingEntry Entry, Control? Row)> Entries()
    {
        List<(SettingEntry, Control?)> entries = [];

        foreach (SettingsSection section in Sections)
        {
            entries.Add((new SettingEntry(section.Key, section.Title, section.About), null));

            foreach (Control row in _panels[section.Key].GetLogicalDescendants().OfType<Control>())
            {
                if (row.Tag is Kit.Named named && Reachable(row, _panels[section.Key]))
                {
                    entries.Add((new SettingEntry(section.Key, named.Label, named.Note), row));
                }
            }
        }

        return entries;
    }

    private static bool Reachable(Control row, Control panel)
    {
        for (ILogical? at = row; at is Control control && !ReferenceEquals(control, panel); at = at.LogicalParent)
        {
            if (!control.IsVisible)
            {
                return false;
            }
        }

        return true;
    }

    private void ShowFound()
    {
        string wanted = _search.Text ?? string.Empty;
        bool searching = !string.IsNullOrWhiteSpace(wanted);
        Control list = (Control)_list.Parent!;
        list.IsVisible = !searching;
        _found.IsVisible = searching;
        _found.Children.Clear();

        if (!searching)
        {
            return;
        }

        List<(SettingEntry Entry, Control? Row)> entries = Entries();

        foreach (int hit in SettingsSections.Find([.. entries.Select(entry => entry.Entry)], Sections, wanted))
        {
            _found.Children.Add(Found(entries[hit].Entry, entries[hit].Row));
        }

        if (_found.Children.Count == 0)
        {
            TextBlock none = new() { Text = L.T("Nessuna impostazione con queste parole."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(9, 6) };
            none.Classes.Add("caption");
            _found.Children.Add(none);
        }

        Motion.Cascade(_found.Children, step: 18, ms: 220, slide: 8);
    }

    private Button Found(SettingEntry entry, Control? row)
    {
        SettingsSection section = Sections[IndexOf(entry.Section)];
        Border tile = Kit.Tile(_icons[section.Key], section.Tone, 22);
        TextBlock name = new() { Text = entry.Label, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        TextBlock where = new() { Text = row is null ? L.T("Sezione") : section.Title, FontSize = 11 };
        where.Bind(TextBlock.ForegroundProperty, where.GetResourceObservable("LabelTertiary"));
        StackPanel words = new() { Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { name, where } };
        Grid line = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { tile, words } };
        Grid.SetColumn(words, 1);
        Button found = new() { Theme = Themes.Of("MenuRow"), Focusable = true, Padding = new Thickness(8, 6), HorizontalContentAlignment = HorizontalAlignment.Stretch, Content = line };
        Avalonia.Automation.AutomationProperties.SetName(found, $"{entry.Label}, {section.Title}");
        found.Click += (_, _) => Reach(section.Key, row);
        found.KeyDown += (_, e) =>
        {
            int at = _found.Children.IndexOf(found) + (e.Key == Key.Down ? 1 : e.Key == Key.Up ? -1 : 0);

            if (e.Key is not (Key.Down or Key.Up))
            {
                return;
            }

            (at < 0 ? _search : _found.Children[Math.Min(at, _found.Children.Count - 1)]).Focus(NavigationMethod.Directional);
            e.Handled = true;
        };
        return found;
    }

    /// <summary>Apre la sezione, porta la riga in vista, la indica e mette il fuoco sul suo controllo.</summary>
    private void Reach(string key, Control? row)
    {
        _search.Clear();
        StopFinding();
        Open(key);

        if (row is null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (row.FindAncestorOfType<ScrollViewer>() is { Content: Visual content } view && row.TranslatePoint(default, content) is { } spot)
            {
                double most = Math.Max(0, view.Extent.Height - view.Viewport.Height);
                double to = Math.Clamp(spot.Y - (view.Viewport.Height / 3), 0, most);
                Motion.Tween((view, "scroll"), view.Offset.Y, to, 420, y => view.Offset = new Vector(0, y), null, Curves.CubicOut);
            }

            Kit.Spot(row);
            (row as RadioButton ?? row.GetVisualDescendants().OfType<InputElement>().FirstOrDefault(one => one is { Focusable: true, IsEffectivelyEnabled: true, IsEffectivelyVisible: true }))?.Focus();
        }, DispatcherPriority.Background);
    }

    private void OnSearchKey(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape when !string.IsNullOrEmpty(_search.Text) || _finding:
                _search.Clear();
                StopFinding();
                e.Handled = true;
                break;
            case Key.Enter when _found.Children.OfType<Button>().FirstOrDefault() is { } first:
                first.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                e.Handled = true;
                break;
            case Key.Down when _found.Children.OfType<Button>().FirstOrDefault() is { } first:
                first.Focus(NavigationMethod.Directional);
                e.Handled = true;
                break;
        }
    }

    // ------------------------------------------------------------------ le anteprime del tema

    /// <summary>Una scelta del tema con la finestra in piccolo; con due temi, meta' per uno.</summary>
    private static RadioButton Picture(string title, params string[] themes)
    {
        const double Wide = 148;
        const double Tall = 94;
        Panel picture = new() { Width = Wide, Height = Tall };

        for (int i = 0; i < themes.Length; i++)
        {
            Control window = Sketch(themes[i], Wide, Tall);

            if (i > 0)
            {
                window.Clip = new RectangleGeometry(new Rect(Wide / 2, 0, Wide / 2, Tall));
            }

            picture.Children.Add(window);
        }

        Border frame = new() { CornerRadius = new CornerRadius(8), ClipToBounds = true, BorderThickness = new Thickness(1), Child = picture };
        frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable("Separator"));
        RadioButton radio = new() { Theme = Themes.Of("PictureChoice"), GroupName = "theme", Content = frame, Tag = title, Margin = new Thickness(0, 0, 10, 0) };
        Avalonia.Automation.AutomationProperties.SetName(radio, L.F($"Tema: {title}"));
        return radio;
    }

    /// <summary>DuckNote in piccolo: barra laterale col menu e le righe, il foglio col testo.</summary>
    private static Control Sketch(string theme, double wide, double tall)
    {
        IReadOnlyDictionary<string, Color> colours = Palette.Of(theme);
        IBrush Paint(string token) => new SolidColorBrush(colours[token]);
        Canvas canvas = new() { Width = wide, Height = tall, Background = Paint("BgContent") };

        void Block(double x, double y, double w, double h, IBrush paint, double radius = 2)
        {
            Border block = new() { Width = w, Height = h, Background = paint, CornerRadius = new CornerRadius(radius) };
            Canvas.SetLeft(block, x);
            Canvas.SetTop(block, y);
            canvas.Children.Add(block);
        }

        Block(0, 0, 46, tall, Paint("BgSidebar"), 0);
        Block(46, 0, 1, tall, Paint("Separator"), 0);

        if (OperatingSystem.IsMacOS())
        {
            Block(6, 7, 4, 4, Paint("TLClose"));
            Block(12, 7, 4, 4, Paint("TLMin"));
            Block(18, 7, 4, 4, Paint("TLZoom"));
        }
        else
        {
            // altrove i tasti stanno sulla cornice del sistema: qui il marchio, come nella finestra
            Block(6, 6, 6, 6, Paint("Accent"), 3);
            Block(15, 7.5, 20, 3, Paint("Label"), 1.5);
        }

        Block(6, 17, 34, 10, Paint("BgPressed"), 3);
        Block(6, 17, 11, 10, Paint("Accent"), 3);

        for (int i = 0; i < 4; i++)
        {
            Block(6, 34 + (i * 11), 6, 6, Paint(i < 2 ? "Blue" : "Green"));
            Block(15, 35.5 + (i * 11), i % 2 == 0 ? 24 : 18, 3, Paint("LabelTertiary"), 1.5);
        }

        Block(56, 14, 44, 6, Paint("Label"), 2);

        for (int i = 0; i < 5; i++)
        {
            Block(56, 30 + (i * 10), new[] { 78d, 66, 72, 40, 60 }[i], 3, Paint(i == 3 ? "Accent" : "LabelTertiary"), 1.5);
        }

        return canvas;
    }
}
