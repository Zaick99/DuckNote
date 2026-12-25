using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DuckNote.App.Dialogs;
using DuckNote.App.Pages;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using Shape = System.Windows.Shapes.Shape;

namespace DuckNote.App;

/// <summary>
/// Le pagine seguono l'ordine delle schede. Si creano una sola volta e si riusano anche
/// quando la barra laterale è nascosta.
/// </summary>
public partial class MainWindow : Window
{
    /// <summary>Il nome nel titolo: con lo spazio di lavoro, se non e' il principale.</summary>
    private static string AppTitle => DuckNote.Notes.Settings.AppPaths.SpaceName.Length > 0 ? $"DuckNote · {DuckNote.Notes.Settings.AppPaths.SpaceName}" : "DuckNote";
    private const string Moon = "M 10,2 A 8,8 0 1 0 18,10 A 6,6 0 1 1 10,2 Z";
    private const string Sun = "M6,10 A4,4 0 1 1 14,10 A4,4 0 1 1 6,10 Z M10,0.8 V3 M10,17 V19.2 M0.8,10 H3 M17,10 H19.2 " +
                               "M3.5,3.5 L5,5 M15,15 L16.5,16.5 M16.5,3.5 L15,5 M5,15 L3.5,16.5";

    private sealed record PageInfo(string Key, string Title, Func<FrameworkElement> Factory);

    private readonly List<PageInfo> _pages = [];
    private readonly Dictionary<string, FrameworkElement> _cache = [];
    private readonly DuckFlock _flock;
    private string? _current;
    private string? _previous;

    /// <summary>La pagina da cui si e' entrati nelle Impostazioni: l'ingranaggio, premuto di nuovo, ci riporta li'.</summary>
    private string _beforeSettings = "notes";

    /// <summary>Chiusura: restituire false per annullarla (es. lavori in corso).</summary>
    public Func<bool>? CanClose { get; set; }

    private readonly Workspace _ws;
    private readonly DispatcherTimer _duckRest = new() { Interval = TimeSpan.FromMilliseconds(900) };

    public MainWindow(Workspace ws)
    {
        _ws = ws;
        InitializeComponent();
        Toast.Attach(ToastHost);
        _flock = new DuckFlock(DuckLayer);
        ThemeManager.Changed += OnThemeChanged;
        OnThemeChanged(ThemeManager.Effective);

        RegisterPages();
        WireWorkspace();
        WireSidebar();
        SizeChanged += (_, _) => FitTitle();

        ThemeManager.TranslucentChanged += _ => ApplyGlass();
        SourceInitialized += (_, _) =>
        {
            WorkArea.Attach(this);
            ApplyGlass();
        };
        Loaded += (_, _) =>
        {
            RebuildDucks();
            Start();
            Prewarm();
        };
    }

    private void RegisterPages()
    {
        _pages.Add(new("notes", "Fogli", () => new NotesPage(_ws) { SidebarShown = _side == Side.Docked }));
        _pages.Add(new("network", "Rete", CreateNetwork));
        _pages.Add(new("map", "Mappa", CreateMap));
        _pages.Add(new("calendar", "Calendario", CreateCalendar));
        _pages.Add(new("settings", "Impostazioni", () => new SettingsPage(_ws)));
    }

    private void OnTab(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string key } && key != _current) Navigate(key);
    }

    private void OnTabKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is not RadioButton current || Keyboard.Modifiers != ModifierKeys.None) return;
        var tabs = MainTabs.Children.OfType<RadioButton>().ToArray();
        int index = Array.IndexOf(tabs, current);
        if (index < 0) return;
        int next = e.Key switch
        {
            Key.Left => (index + tabs.Length - 1) % tabs.Length,
            Key.Right => (index + 1) % tabs.Length,
            Key.Home => 0,
            Key.End => tabs.Length - 1,
            Key.Enter => index,
            _ => -1
        };
        if (next < 0 || tabs[next].Tag is not string key) return;
        e.Handled = true;
        if (key != _current) Navigate(key);
        tabs[next].Focus();
    }

    private void OnPalette(object? sender, RoutedEventArgs e) => OpenPalette();

    private bool _compactTitle;

    private void FitTitle()
    {
        bool compact = ActualWidth < 1100;
        if (compact == _compactTitle) return;
        _compactTitle = compact;
        StatusRight.Visibility = OptionalUp.Visibility = OptionalMap.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ShowSaved();
    }

    private void SetBadge(string key, int count, string tone, string? tooltip = null)
    {
        (Border box, TextBlock text) = (key, tone) switch
        {
            ("network", "Red") => (BadgeDown, BadgeDownText),
            ("network", "Green") => (BadgeUp, BadgeUpText),
            ("map", _) => (BadgeMap, BadgeMapText),
            ("calendar", _) => (BadgeCalendar, BadgeCalendarText),
            _ => throw new ArgumentOutOfRangeException(nameof(key))
        };
        if (box == BadgeCalendar)
        {
            box.SetResourceReference(Border.BackgroundProperty, tone + "Soft");
            text.SetResourceReference(TextBlock.ForegroundProperty, tone);
        }
        box.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        text.Text = count > 999 ? "999+" : count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        box.ToolTip = tooltip;
    }

    // ---------------------------------------------------------------- navigazione
    /// <summary>La pagina per quella chiave, creata alla prima richiesta e poi riusata.</summary>
    private FrameworkElement Open(string key)
    {
        if (!_cache.TryGetValue(key, out var page))
        {
            _cache[key] = page = _pages.First(p => p.Key == key).Factory();
        }

        return page;
    }

    public void Navigate(string key)
    {
        if (_ws.IsLocked || _pages.FirstOrDefault(p => p.Key == key) is not { } info) return;
        if (_current is not null && _current != key && _cache.GetValueOrDefault(_current) is NotesPage leaving) leaving.OnHidden();
        if (_current is not null && _current != key && _cache.GetValueOrDefault(_current) is MapPage leavingMap) leavingMap.OnHidden();
        if (_current is not null && _current != key && _cache.GetValueOrDefault(_current) is CalendarPage leavingCalendar) leavingCalendar.OnHidden();
        if (key == "settings" && _current is not null && _current != "settings") _beforeSettings = _current;

        UpdateWelcome(key);
        _current = key;
        foreach (RadioButton tab in MainTabs.Children.OfType<RadioButton>())
        {
            tab.IsChecked = Equals(tab.Tag, key);
            tab.IsTabStop = tab.IsChecked == true || (key == "settings" && tab == NavNotes);
        }
        SettingsGlyph.SetResourceReference(TextBlock.ForegroundProperty, key == "settings" ? "AccentInk" : "LabelSecondary");
        if (key == "settings") BtnSettings.SetResourceReference(BackgroundProperty, "AccentSoft");
        else BtnSettings.ClearValue(BackgroundProperty);

        var page = Open(key);
        Title = $"{AppTitle} - {info.Title}";

        // le pagine web (mappa, calendario) restano caricate nel loro posto e si nascondono soltanto
        if (page is MapPage)
        {
            MapHost.Content ??= page;
            MapHost.Visibility = Visibility.Visible;
            CalendarHost.Visibility = Visibility.Collapsed;
            PageHost.Content = null;
        }
        else if (page is CalendarPage)
        {
            CalendarHost.Content ??= page;
            CalendarHost.Visibility = Visibility.Visible;
            MapHost.Visibility = Visibility.Collapsed;
            PageHost.Content = null;
        }
        else
        {
            PageHost.Content = page;
            MapHost.Visibility = Visibility.Collapsed;
            CalendarHost.Visibility = Visibility.Collapsed;
        }

        ShowToolbar(page is NotesPage);
        var order = _pages.Select(p => p.Key).ToList();
        // La direzione segue le schede, da sinistra a destra.
        Fx.PageIn(page, _previous is null || order.IndexOf(key) >= order.IndexOf(_previous) ? 1 : -1);
        _previous = key;
        if (page is IDuckPage p2) p2.OnShown();
    }

    /// <summary>
    /// Costruisce e misura fuori schermo le pagine non ancora aperte, una per volta, a priorita'
    /// ApplicationIdle: la prima apertura non paga la creazione del XAML durante l'animazione.
    /// </summary>
    private void Prewarm()
    {
        var pending = _pages.Select(p => p.Key).Where(k => !_cache.ContainsKey(k)).ToList();
        void Next()
        {
            if (pending.Count == 0) return;
            var key = pending[0];
            pending.RemoveAt(0);
            if (!_cache.ContainsKey(key))
            {
                try
                {
                    var page = Open(key);
                    page.Measure(new Size(PageHost.ActualWidth, PageHost.ActualHeight));
                    page.Arrange(new Rect(0, 0, PageHost.ActualWidth, PageHost.ActualHeight));
                }
                catch (Exception ex)
                {
                    // mai bloccare l'avvio: la pagina verra' ricostruita al primo clic
                    _cache.Remove(key);
                    System.Diagnostics.Debug.WriteLine($"Prewarm '{key}': {ex}");
                }
            }
            Dispatcher.BeginInvoke(Next, DispatcherPriority.ApplicationIdle);
        }
        Dispatcher.BeginInvoke(Next, DispatcherPriority.ApplicationIdle);
    }

    // ---------------------------------------------------------------- stato, account
    /// <summary>Scheda in fondo alla sidebar. progress: 0..1 oppure null per nasconderla. dotToken: Green | Blue | Orange | Red.</summary>
    public void SetStatusCard(string title, string text, double? progress, string dotToken = "Green", string right = "", bool pulse = false)
    {
        StatusCard.Visibility = Visibility.Visible;
        CardTitle.Text = title;
        StatusCard.ToolTip = text;
        CardText.Visibility = progress is null ? Visibility.Collapsed : Visibility.Visible;
        CardText.Text = text;
        CardRight.Text = right;
        CardProgress.Visibility = progress is null ? Visibility.Collapsed : Visibility.Visible;
        CardProgress.Value = progress ?? 0;
        CardDot.SetResourceReference(Shape.FillProperty, dotToken);
        Fx.Pulse(CardDot, pulse);
    }


    public bool DucksAnimate { get => _flock.Animate; set => _flock.Animate = value; }

    // ---------------------------------------------------------------- tema
    private void OnTheme(object sender, RoutedEventArgs e) => ThemeManager.Toggle();
    /// <summary>
    /// L'ingranaggio apre le Impostazioni e, premuto di nuovo, torna alla pagina di prima: a
    /// sidebar nascosta e' la strada piu' corta per tornare a scrivere.
    /// </summary>
    private void OnSettings(object sender, RoutedEventArgs e)
    {
        if (!_ws.IsLocked)
        {
            Navigate(_current == "settings" ? _beforeSettings : "settings");
        }
    }
    private void OnThemeSystem(object sender, MouseButtonEventArgs e) { ThemeManager.Set("system"); e.Handled = true; }

    private void OnThemeChanged(string theme)
    {
        if (theme == "dark")
        {
            ThemeGlyph.Data = Geometry.Parse(Sun);
            ThemeGlyph.Fill = null;
            ThemeGlyph.SetResourceReference(Shape.StrokeProperty, "LabelSecondary");
            ThemeGlyph.StrokeThickness = 1.3;
        }
        else
        {
            ThemeGlyph.Data = Geometry.Parse(Moon);
            ThemeGlyph.Stroke = null;
            ThemeGlyph.SetResourceReference(Shape.FillProperty, "LabelSecondary");
        }
    }

    // ---------------------------------------------------------------- finestra
    private void OnClose(object sender, RoutedEventArgs e)
    {
        if (CanClose?.Invoke() == false) return;
        Close();
    }

    private bool _mapFlushed;
    private bool _saveChecked;
    private bool _shutDown;
    private bool _closed;

    protected override async void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        // la mappa e' una pagina web: quello che ci sta ancora dentro va nella nota prima di chiudere.
        // Solo se la pagina e' aperta davvero: quella preparata in anticipo e mai mostrata, o con
        // la nota chiusa a chiave, non ha niente da dare e la finestra si chiude subito
        if (!_mapFlushed && Page("map") is MapPage { CanFlush: true } map)
        {
            e.Cancel = true;
            _mapFlushed = true;

            try
            {
                await map.Flush();
            }
            finally
            {
                // mai Close() dentro Closing: WPF lo vieta ("...while a Window is closing") e Flush
                // puo' finire senza aspettare. Si richiude appena finito questo giro
                _ = Dispatcher.BeginInvoke(() =>
                {
                    if (!_closed)
                    {
                        Close();
                    }
                });
            }

            return;
        }

        // l'ultima modifica deve essere sul disco: se non ci va, chi chiude lo sa e decide
        if (!_saveChecked)
        {
            _saveChecked = true;

            if (!_ws.SaveBeforeClosing())
            {
                string? problem = _ws.SaveProblem?.Message;

                if (!DuckDialog.Confirm(this, "Il foglio non è salvato", "L'ultima modifica non si è potuta scrivere" + (problem is null ? "." : $" ({problem}).") + (DuckNote.App.Vault.VaultSession.Exists
                ? " Se chiudi, resta in una copia di recupero cifrata che torna da sola al prossimo sblocco."
                : " Se chiudi, resta in una copia di recupero accanto alla nota.") + " Puoi anche annullare, liberare spazio o controllare la cartella dei dati, e chiudere di nuovo.", "Chiudi comunque", danger: true))
                {
                    e.Cancel = true;
                    _saveChecked = false;
                    _mapFlushed = false;
                    return;
                }
            }
        }

        // l'evento Closing prima di salvare: quello che vi si scrive (le misure della finestra)
        // entra nelle impostazioni che Shutdown salva
        base.OnClosing(e);

        if (e.Cancel)
        {
            _saveChecked = false;
            _mapFlushed = false;
            return;
        }

        _flock.Animate = false;
        _shutDown = true;
        _ws.Shutdown();
    }

    protected override void OnClosed(EventArgs e)
    {
        _closed = true;

        // una chiusura che non si puo' annullare (Windows che si spegne o esce dall'account) non
        // aspetta la mappa: la nota si salva lo stesso, qui
        if (!_shutDown)
        {
            _shutDown = true;
            _ws.Shutdown();
        }

        base.OnClosed(e);
    }

    private void OnMin(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMax(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>Vetro: sfocatura di Windows dietro la finestra + angoli compatibili con quelli di DWM.</summary>
    private void ApplyGlass()
    {
        var on = ThemeManager.Translucent && Backdrop.Apply(this, true);
        if (!ThemeManager.Translucent) Backdrop.Apply(this, false);
        _glass = on;
        OnStateChanged(EventArgs.Empty);
    }

    private bool _glass;

    /// <summary>Raggio degli angoli: con il vetro segue quelli di Windows (8 su Win11, dritti su Win10).</summary>
    private CornerRadius Corners => WindowState == WindowState.Maximized ? new CornerRadius(0)
        : _glass ? new CornerRadius(Backdrop.IsWindows11 ? 8 : 0) : new CornerRadius(12);

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        // massimizzata: occupa l'area di lavoro esatta (WorkArea), angoli dritti e niente filo attorno
        bool full = WindowState == WindowState.Maximized;
        RootBorder.CornerRadius = Corners;
        Lock.Corners = new CornerRadius(Math.Max(0, Corners.TopLeft - 1));
        RootBorder.Margin = new Thickness(0);
        RootBorder.BorderThickness = new Thickness(full ? 0 : 1);
    }
}
