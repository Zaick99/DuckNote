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
        WireNav();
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
        _pages.Add(new("notes", L.T("Pagine"), () => new NotesPage(_ws) { SidebarShown = _side == Side.Docked }));
        _pages.Add(new("network", L.T("Rete"), CreateNetwork));
        _pages.Add(new("map", L.T("Mappa"), CreateMap));
        _pages.Add(new("calendar", L.T("Calendario"), CreateCalendar));
        _pages.Add(new("settings", L.T("Impostazioni"), () => new SettingsPage(_ws)));
    }

    private void OnPalette(object? sender, RoutedEventArgs e) => OpenPalette();

    private bool _compactTitle;

    private void FitTitle()
    {
        bool compact = ActualWidth < 1100;
        if (compact == _compactTitle) return;
        _compactTitle = compact;
        StatusRight.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        ShowSaved();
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
        ShowNav(key);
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
    /// Costruisce e misura fuori schermo le pagine non ancora aperte: la prima apertura non paga la
    /// creazione del XAML durante l'animazione. Ognuna tiene occupata la finestra per un attimo:
    /// una per volta, e solo quando mouse e tastiera sono fermi da un secondo, cosi' DuckNote
    /// appena aperto risponde subito.
    /// </summary>
    private void Prewarm()
    {
        const int pause = 1000;
        var pending = _pages.Select(p => p.Key).Where(k => !_cache.ContainsKey(k)).ToList();
        var touched = Environment.TickCount64;
        var where = new Point(double.NaN, double.NaN);
        void Touched(object sender, InputEventArgs e)
        {
            // WPF ripete il movimento anche a mouse fermo, quando cambia quello che ci sta sotto
            if (e is MouseEventArgs mouse and not (MouseButtonEventArgs or MouseWheelEventArgs))
            {
                var now = mouse.GetPosition(this);
                if (now == where) return;
                where = now;
            }
            touched = Environment.TickCount64;
        }
        PreviewMouseMove += Touched;
        PreviewMouseDown += Touched;
        PreviewMouseWheel += Touched;
        PreviewKeyDown += Touched;
        var pace = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = TimeSpan.FromMilliseconds(250) };
        void Next()
        {
            if (_closed || pending.Count == 0)
            {
                pace.Stop();
                PreviewMouseMove -= Touched;
                PreviewMouseDown -= Touched;
                PreviewMouseWheel -= Touched;
                PreviewKeyDown -= Touched;
                return;
            }
            if (Environment.TickCount64 - touched < pause) return;
            var key = pending[0];
            pending.RemoveAt(0);
            if (!_cache.ContainsKey(key))
            {
                try
                {
                    var page = Open(key);
                    page.Measure(new Size(PageHost.ActualWidth, PageHost.ActualHeight));
                    page.Arrange(new Rect(0, 0, PageHost.ActualWidth, PageHost.ActualHeight));

                    // le pagine web: il motore parte adesso, nascosto, e la prima apertura trova la
                    // pagina gia' disegnata invece di aspettarlo a schermo vuoto
                    if ((page is MapPage ? MapHost : page is CalendarPage ? CalendarHost : null) is { Content: null, Visibility: Visibility.Collapsed } host)
                    {
                        host.Content = page;
                        host.Visibility = Visibility.Hidden;
                    }
                }
                catch (Exception ex)
                {
                    // mai bloccare l'avvio: la pagina verra' ricostruita al primo clic
                    _cache.Remove(key);
                    System.Diagnostics.Debug.WriteLine($"Prewarm '{key}': {ex}");
                }
            }
        }
        pace.Tick += (_, _) => Next();
        pace.Start();
    }

    // ---------------------------------------------------------------- stato, account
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

                if (!DuckDialog.Confirm(this, L.T("La pagina non è salvata"), L.T("L'ultima modifica non si è potuta scrivere") + (problem is null ? "." : $" ({problem}).") + (DuckNote.App.Vault.VaultSession.Exists
                ? L.T(" Se chiudi, resta in una copia di recupero cifrata che torna da sola al prossimo sblocco.")
                : L.T(" Se chiudi, resta in una copia di recupero accanto alla nota.")) + L.T(" Puoi anche annullare, liberare spazio o controllare la cartella dei dati, e chiudere di nuovo."), L.T("Chiudi comunque"), danger: true))
                {
                    e.Cancel = true;
                    _saveChecked = false;
                    _mapFlushed = false;
                    DuckNote.Notes.Settings.Relaunch.Wanted = false;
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

        // i tasti di Windows: ingrandita, quello di mezzo la riporta com'era; Chiudi segue l'angolo
        BtnClose.Tag = new CornerRadius(0, Math.Max(0, Corners.TopRight - 1), 0, 0);
        BtnMax.Content = full ? "\uE923" : "\uE922";
        string says = full ? L.T("Ripristina") : L.T("Ingrandisci");
        BtnMax.ToolTip = says;
        System.Windows.Automation.AutomationProperties.SetName(BtnMax, says);
    }
}
