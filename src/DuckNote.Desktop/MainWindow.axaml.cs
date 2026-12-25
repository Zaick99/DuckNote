using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using Avalonia.Threading;
using DuckNote.App.Storage;
using DuckNote.App.Vault;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Status;
using DuckNote.Desktop.Pages;
using DuckNote.Desktop.Theme;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Calendar;

namespace DuckNote.Desktop;

/// <summary>
/// La finestra: sidebar, fascia del titolo, pagine, blocco. Le pagine sono create una volta e
/// restano vive (la nota e' un WebView: ricrearlo vorrebbe dire ricaricare l'editor); si
/// mostra solo quella in primo piano.
/// </summary>
public sealed partial class MainWindow : Window
{
    private const double SideWidth = 266;

    // sul Mac: il primo semaforo a 14 punti dal bordo, i nostri pulsanti dopo il terzo; a tutto
    // schermo i semafori spariscono e i pulsanti scivolano al loro posto
    private const double TitleHeight = 46;
    private const double MacLightsLeft = 14;
    private const double MacTitleLeft = 78;
    private const double MacTitleLeftFull = 10;

    private readonly Workspace _ws;
    private readonly NotesPage _notes;
    private readonly NetworkPage _network;
    private readonly MapPage _map;
    private readonly Pages.CalendarPage _calendar;
    private readonly SettingsPage _settings;
    private readonly Notices _notices;
    private readonly Dictionary<string, Control> _pages;
    private readonly StackPanel _lockedTitle;

    private string _current = string.Empty;
    private string _beforeSettings = "notes";
    private bool _sidebarShown = true;
    private bool _closing;

    public MainWindow(Workspace ws)
    {
        _ws = ws;
        InitializeComponent();
        Chrome();
        WatchMacWindow();

        _notes = new NotesPage(ws);
        _network = new NetworkPage(ws);
        _map = new MapPage(ws);
        _calendar = new Pages.CalendarPage(ws);
        _settings = new SettingsPage(ws, FlushAll, LockNow, () => Navigate("notes"));
        _pages = new Dictionary<string, Control>(StringComparer.Ordinal)
        {
            ["notes"] = _notes,
            ["network"] = _network,
            ["map"] = _map,
            ["calendar"] = _calendar,
            ["settings"] = _settings
        };

        // il foglio per ultimo: la sua vista web sta sopra a quelle che si preparano (Warm), e i
        // clic restano suoi
        foreach (Control page in _pages.Values.Where(page => page != _notes).Append(_notes))
        {
            page.IsVisible = false;
            PageHost.Children.Add(page);
        }

        WireWarm();

        NavigatorHost.Content = _notes.Navigator;
        ToolbarHost.Content = _notes.Toolbar;

        _notices = new Notices((Panel)Content!, PageHost);
        _lockedTitle = LockedTitle();
        ShowSpace();
        ((Panel)Content!).Children.Add(_lockedTitle);

        Wire();
        Lock.Attach(ws);

        Version? version = typeof(MainWindow).Assembly.GetName().Version;
        Version.Text = version is null ? string.Empty : $"v{version.ToString(3)}";
        ToolTip.SetTip(Version, $"DuckNote {Version.Text}");

        Palette.Changed += _ => ShowTheme();
        ShowTheme();
        WireNav();
        ToolTip.SetTip(BtnPalette, OperatingSystem.IsMacOS() ? L.T("Vai a una pagina o a un comando (⌘P)") : L.T("Vai a una pagina o a un comando (Ctrl+P)"));
        SizeChanged += (_, _) => FitTitle();
        AppMenu();

        Opened += (_, _) => Start();
        Closing += OnClosing;
    }

    // ------------------------------------------------------------------ la cornice della finestra

    /// <summary>
    /// Sul Mac i semafori sono quelli del sistema, sopra al contenuto; su Windows i pulsanti del
    /// sistema stanno a destra; su Linux DuckNote disegna i suoi.
    /// </summary>
    private void Chrome()
    {
        if (OperatingSystem.IsMacOS())
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = 46;
            Lights.IsVisible = false;
            TitleLeft.Margin = new Thickness(MacTitleLeft, 0, 0, 0);
        }
        else if (OperatingSystem.IsWindows())
        {
            ExtendClientAreaToDecorationsHint = true;
            ExtendClientAreaTitleBarHeightHint = 46;
            Lights.IsVisible = false;
            TitleLeft.Margin = new Thickness(12, 0, 0, 0);
            TitleRight.Margin = new Thickness(0, 0, 150, 0);
        }
        else
        {
            WindowDecorations = WindowDecorations.None;
        }
    }

    private bool _fullScreen;

    /// <summary>I semafori del Mac al loro posto, e la fascia del titolo che segue il tutto schermo.</summary>
    private void WatchMacWindow()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        Opened += (_, _) => LightsSoon();
        Activated += (_, _) => LightsSoon();
        Resized += (_, _) => PlaceLights();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == WindowStateProperty)
            {
                OnWindowState();
            }
        };
    }

    private void PlaceLights() => TrafficLights.Place(this, TitleHeight, MacLightsLeft);

    /// <summary>AppKit ridispone la barra del titolo anche dopo di noi: si ripassa per un attimo.</summary>
    private void LightsSoon()
    {
        PlaceLights();

        foreach (int ms in (int[])[60, 250, 600])
        {
            DispatcherTimer.RunOnce(PlaceLights, TimeSpan.FromMilliseconds(ms));
        }
    }

    /// <summary>
    /// A tutto schermo il sistema toglie i semafori: i pulsanti in alto scivolano a sinistra a
    /// prendersi lo spazio; usciti, tornano a destra a farglielo.
    /// </summary>
    private void OnWindowState()
    {
        bool full = WindowState == WindowState.FullScreen;

        if (full != _fullScreen)
        {
            _fullScreen = full;
            double from = TitleLeft.Margin.Left;
            double to = full ? MacTitleLeftFull : MacTitleLeft;

            Motion.Tween((this, "title-left"), from, to, 320, x =>
            {
                TitleLeft.Margin = new Thickness(x, 0, 0, 0);
            }, null, Curves.CubicOut);
        }

        if (!full)
        {
            LightsSoon();
        }
    }

    private static bool TitleButton(object? source) =>
        source is Visual v && (v is Button || v.FindAncestorOfType<Button>() is not null);

    private void OnTitleDrag(object? sender, PointerPressedEventArgs e)
    {
        if (!TitleButton(e.Source) && e.ClickCount == 1 && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnTitleDouble(object? sender, TappedEventArgs e)
    {
        if (!TitleButton(e.Source)) OnMaximize(sender, new RoutedEventArgs());
    }

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    private void OnMinimize(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object? sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    /// <summary>Prima di chiudere: il foglio com'e' nell'editor va salvato.</summary>
    private async void OnClosing(object? sender, WindowClosingEventArgs e)
    {
        if (_closing)
        {
            return;
        }

        e.Cancel = true;
        _closing = true;
        _notices.Close();
        await FlushAll();

        // l'ultima modifica deve essere sul disco: se non ci va, chi chiude lo sa e decide
        if (!_ws.SaveBeforeClosing())
        {
            string? problem = _ws.SaveProblem?.Message;

            if (!await Views.Message.Ask(this, L.T("La pagina non è salvata"), L.T("L'ultima modifica non si è potuta scrivere") + (problem is null ? "." : $" ({problem}).") + (DuckNote.App.Vault.VaultSession.Exists
                ? L.T(" Se chiudi, resta in una copia di recupero cifrata che torna da sola al prossimo sblocco.")
                : L.T(" Se chiudi, resta in una copia di recupero accanto alla nota.")) + L.T(" Puoi anche annullare, liberare spazio o controllare la cartella dei dati, e chiudere di nuovo."), L.T("Chiudi comunque"), danger: true))
            {
                _closing = false;
                DuckNote.Notes.Settings.Relaunch.Wanted = false;
                return;
            }
        }

        Close();
    }

    /// <summary>Quello che sta ancora nelle pagine web (il foglio, la mappa), dentro la nota.</summary>
    private async Task FlushAll()
    {
        await _notes.Flush();
        await _map.Flush();
    }

    // ------------------------------------------------------------------ avvio

    private void Wire()
    {
        _settings.Changed += ShowMonitor;
        // un interruttore dei gruppi in Rete cambia quello che il monitoraggio controlla
        _ws.MonitorChanged += ShowMonitor;
        StatusCard.Toggled += on => _ws.SetMonitor(DuckNote.App.Scanning.GroupViews.All, on);
        StatusCard.Stopped += () => _ws.Session.Stop();
        StatusCard.Asked += async () => await _ws.CheckNow();
        StatusCard.Paced += _ws.SetPace;
        _ws.Status += message => Dispatcher.UIThread.Post(() => _notices.Status(message));
        _ws.Locked += () => Dispatcher.UIThread.Post(ShowLock);
        // a nota bloccata la palette se ne va col suo indice, e non si torna indietro
        _ws.Locked += () => Dispatcher.UIThread.Post(() =>
        {
            _palette?.Close();
            _digest?.Close();
            _beforeJump = null;
        });
        // il blocco automatico passa dall'editor: il testo appena scritto entra nella nota prima
        _ws.LockRequested += reason => Dispatcher.UIThread.Post(async () =>
        {
            await FlushAll();
            _ws.Lock(reason);
        });
        _ws.VaultChanged += () => Dispatcher.UIThread.Post(() =>
        {
            ShowVault();
            ShowSaved();
        });
        _ws.HostsChanged += () =>
        {
            ShowMonitor();
            ShowHosts();
            ShowMapCount();
        };
        _ws.Unsaved += () => Dispatcher.UIThread.Post(ShowMapCount);
        _ws.NoteReplaced += () => Dispatcher.UIThread.Post(() =>
        {
            ShowMapCount();
            ShowCalendarCount();
        });
        _ws.CalendarChanged += () => Dispatcher.UIThread.Post(() =>
        {
            ShowCalendarCount();
            // un promemoria la cui volta e' stata fatta o tolta non resta sullo schermo
            _notices.Withdraw(_ws.IsSettled);
        });
        _ws.CalendarTick += ShowCalendarCount;
        _ws.RemindersDue += alerts => Dispatcher.UIThread.Post(() => Remind(alerts));
        _ws.CalendarOpened += summary => Dispatcher.UIThread.Post(() => Summarize(summary));
        _ws.Trashed += items => Dispatcher.UIThread.Post(() => AnnounceTrash(items));
        _ws.Staying += notice => Dispatcher.UIThread.Post(() => Stay(notice));
        _ws.Settling = FlushAll;
        // un altro computer puo' aver scritto nella cartella dei libri mentre si era altrove
        Activated += (_, _) => _ws.CheckOutside();
        _ws.Session.Finished += (end, message) =>
        {
            if (!_ws.ScanIsAutomatic)
            {
                Dispatcher.UIThread.Post(() => Announce(end, message));
            }
        };
        _ws.HostRequested += host => Dispatcher.UIThread.Post(() =>
        {
            Navigate("network");
            _network.Reveal(host);
        });
        _ws.TableToNote += (header, rows) => Dispatcher.UIThread.Post(() =>
        {
            Navigate("notes");
            _notes.InsertTable(header, rows);
        });
        _ws.Unsaved += () => Dispatcher.UIThread.Post(ShowSaved);
        _ws.Saved += () => Dispatcher.UIThread.Post(ShowSaved);
        _ws.Saving += () => Dispatcher.UIThread.Post(ShowSaved);

        _notes.Wanted += () =>
        {
            if (_current != "notes")
            {
                Navigate("notes");
            }
        };
        _notes.WindowKey += OnWindowKey;
        _notes.SidebarWanted += () => SetSidebar(true);
        // dalla fascia di un foglio d'intervento: il suo apparato (o host) e la sua voce
        _notes.InterventionLinkWanted += link =>
        {
            if (link.Kind == DuckNote.Notes.Calendar.AgendaLink.NodeKind)
            {
                Navigate("map");
                _map.Reveal(link.Node);
            }
            else
            {
                Navigate("network");
                _network.Reveal(link.Host);
            }
        };
        _notes.InterventionItemWanted += (item, day) =>
        {
            Navigate("calendar");
            _calendar.Show(day, item + "@" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        };
        _map.WindowKey += OnWindowKey;
        _map.NetworkWanted += host =>
        {
            Navigate("network");

            if (host is not null)
            {
                _network.Reveal(host);
            }
        };
        _map.ReminderWanted += Compose;
        _map.InterventionWanted += link => _notes.OpenIntervention(link, null);
        _map.SheetWanted += _notes.ShowSheet;
        // l'avviso della fine di un'esplorazione: si torna sulla mappa, sull'apparato di partenza
        _map.ShowWanted += host =>
        {
            Navigate("map");
            _map.Reveal(host);
        };
        // «Gestisci accessi…» dalla scheda di un apparato: Impostazioni › Accessi
        _map.AccessesWanted += () =>
        {
            Navigate("settings");
            _settings.ShowAccesses();
        };
        _network.ReminderWanted += Compose;
        _network.InterventionWanted += link => _notes.OpenIntervention(link, null);
        _network.MapWanted += host =>
        {
            Navigate("map");
            _map.Reveal(host);
        };
        _calendar.WindowKey += OnWindowKey;
        _calendar.HostWanted += host =>
        {
            Navigate("network");
            _network.Reveal(host);
        };
        _calendar.DeviceWanted += device =>
        {
            Navigate("map");
            _map.Reveal(device);
        };
        _calendar.InterventionWanted += item => _notes.OpenIntervention(null, item);
        _calendar.RowWanted += _notes.ShowRow;
        // ⌘+clic su una riga diventata attivita': la sua voce nel calendario, nel giorno da fare
        _notes.TaskWanted += task =>
        {
            if (_ws.TaskById(task) is not { } item)
            {
                return;
            }

            DateOnly day = DuckNote.Notes.Calendar.Intervention.Pending(item, DateOnly.FromDateTime(DateTime.Now)) ?? item.Date;
            Navigate("calendar");
            _calendar.Show(day, item.Id + "@" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        };

        Lock.Opened += () =>
        {
            _lockedTitle.IsVisible = false;
            ShowVault();
            Navigate("notes");
            _notices.Status(L.F($"Riaperta alle {DateTime.Now:HH:mm}."));
            AskFirst();
        };

        KeyDown += OnKey;
        // anche nelle finestre aperte sopra: chi scrive in una finestra non e' fermo
        PointerPressedEvent.AddClassHandler<Window>((_, _) => _ws.Activity(), RoutingStrategies.Tunnel);
        PointerMovedEvent.AddClassHandler<Window>((_, _) => _ws.Activity(), RoutingStrategies.Tunnel);
        PointerWheelChangedEvent.AddClassHandler<Window>((_, _) => _ws.Activity(), RoutingStrategies.Tunnel);
        KeyDownEvent.AddClassHandler<Window>((_, _) => _ws.Activity(), RoutingStrategies.Tunnel);
    }

    private void Start()
    {
        CheckUpdatesSoon();
        _ws.Start();
        WarnUnreadableSecrets();
        _ws.WorkModeChanged += () =>
        {
            AskFirst();
            ShowMonitor();
        };
        ShowHosts();
        ShowMonitor();
        ShowSaved();
        ShowVault();
        SetSidebar(!_ws.Settings.SidebarHidden, animate: false);

        if (_ws.IsLocked)
        {
            ShowLock();
            return;
        }

        Navigate("notes");
        AskFirst();
    }

    // ------------------------------------------------------------------ aggiornamenti

    private string? _updateTold;
    private readonly DispatcherTimer _updateClock = new() { Interval = TimeSpan.FromHours(6) };

    /// <summary>
    /// Pochi secondi dopo l'avvio si chiede a GitHub se c'e' una versione nuova, e poi ogni sei
    /// ore: anche DuckNote lasciata aperta per giorni si aggiorna.
    /// </summary>
    private void CheckUpdatesSoon()
    {
        Updates.AppUpdates.Session.Changed += () => Dispatcher.UIThread.Post(OnUpdate);
        _updateClock.Tick += (_, _) =>
        {
            if (_ws.Settings.CheckUpdates && !Updates.AppUpdates.Session.IsReady)
            {
                _ = Updates.AppUpdates.Session.CheckAsync();
            }
        };
        _updateClock.Start();

        if (_ws.Settings.CheckUpdates)
        {
            DispatcherTimer.RunOnce(() => _ = Updates.AppUpdates.Session.CheckAsync(), TimeSpan.FromSeconds(4));
        }
    }

    /// <summary>Una volta per versione: pronta (si installa alla chiusura, o subito), da aprire a mano, oppure il link alla release.</summary>
    private void OnUpdate()
    {
        DuckNote.Notes.Updates.UpdateSession updates = Updates.AppUpdates.Session;

        if (updates.IsChecking || updates.Available is not { } release)
        {
            return;
        }

        string version = DuckNote.Notes.Updates.UpdateFeed.Describe(release.Version);
        string told = $"{version}{(updates.IsReady ? "+" : updates.CanOpenDownloaded ? "~" : string.Empty)}";

        if (_updateTold == told)
        {
            return;
        }

        _updateTold = told;

        if (updates.IsReady)
        {
            // un clic porta alle Impostazioni, dove "Riavvia e aggiorna" lo installa subito
            _notices.Toast("check", "Green", L.F($"DuckNote {version} è pronta"), L.T("Si installa quando chiudi DuckNote; dalle Impostazioni anche adesso."),
                () => Navigate("settings"), tab: L.T("Aggiornamento"));
            return;
        }

        if (updates.CanOpenDownloaded)
        {
            // aperto il disco, DuckNote si chiude (salvando): l'app si puo' trascinare al posto di quella vecchia
            _notices.Toast("info", "Blue", L.F($"È uscita DuckNote {version}"), updates.Message, () =>
            {
                if (updates.OpenDownloaded())
                {
                    Close();
                }
            }, tab: L.T("Aggiornamento"));
            return;
        }

        _notices.Toast("info", "Blue", L.F($"È uscita DuckNote {version}"), updates.Blocker ?? updates.Message, () => _ = Launcher.LaunchUriAsync(release.Page), tab: L.T("Aggiornamento"));
    }

    // ------------------------------------------------------------------ navigazione

    public void Navigate(string key)
    {
        if (!_pages.TryGetValue(key, out Control? page) || _ws.IsLocked)
        {
            return;
        }

        if (key == "settings" && _current is { Length: > 0 } and not "settings")
        {
            _beforeSettings = _current;
        }

        if (_current == key)
        {
            (page as IDuckPage)?.OnShown();
            return;
        }

        Rouse(key);

        if (_pages.GetValueOrDefault(_current) is { } leaving)
        {
            leaving.IsVisible = false;
            (leaving as IDuckPage)?.OnHidden();
        }

        UpdateWelcome(key);
        _current = key;
        string caption = key switch
        {
            "network" => "DuckNote - " + L.T("Rete"),
            "map" => "DuckNote - " + L.T("Mappa"),
            "calendar" => "DuckNote - " + L.T("Calendario"),
            "settings" => "DuckNote - " + L.T("Impostazioni"),
            _ => "DuckNote"
        };
        // lo spazio di lavoro si legge sempre, anche nel titolo
        Title = DuckNote.Notes.Settings.AppPaths.SpaceName.Length > 0 ? $"{caption} · {DuckNote.Notes.Settings.AppPaths.SpaceName}" : caption;

        // la nota, la mappa e il calendario sono WebView: si mostrano e basta (un controllo nativo non sfuma)
        if (key is "notes" or "map" or "calendar")
        {
            page.IsVisible = true;
        }
        else
        {
            Motion.Show(page, 10, 260);
        }

        ShowNav(key);
        BtnSettings.Classes.Set("current", key == "settings");
        ShowToolbar(key == "notes");
        (page as IDuckPage)?.OnShown();
    }

    private void ShowToolbar(bool on)
    {
        if (on) Motion.Show(ToolbarHost, -3, 160);
        else ToolbarHost.IsVisible = false;
    }

    private void OnPalette(object? sender, RoutedEventArgs e) => OpenPalette();

    private bool _compactTitle;

    private void FitTitle()
    {
        bool compact = Bounds.Width < 1100;
        if (compact == _compactTitle) return;
        _compactTitle = compact;
        Version.IsVisible = !compact;
        ShowSaved();
    }

    private void OnSettings(object? sender, RoutedEventArgs e) =>
        Navigate(_current == "settings" ? _beforeSettings : "settings");

    private void OpenVault()
    {
        Navigate("settings");
        _settings.ShowVault();
    }

    // ------------------------------------------------------------------ la sidebar

    private void OnSidebarToggle(object? sender, RoutedEventArgs e) => SetSidebar(!_sidebarShown);

    /// <summary>
    /// La sidebar entra o esce scorrendo, e il foglio prende tutto il posto (o lo restituisce).
    /// La scelta resta anche al prossimo avvio.
    /// </summary>
    private void SetSidebar(bool shown, bool animate = true)
    {
        if (_ws.IsLocked && shown == _sidebarShown)
        {
            return;
        }

        _sidebarShown = shown;
        _notes.SidebarShown = shown;
        DockNav(shown, animate);
        double from = Shell.ColumnDefinitions[0].ActualWidth;
        double to = shown ? SideWidth : 0;
        Sidebar.IsEnabled = shown;

        Motion.Tween((this, "sidebar"), 0, 1, animate ? 280 : 0, t =>
        {
            Shell.ColumnDefinitions[0].Width = new GridLength(from + (to - from) * t);
        });

        ToolTip.SetTip(BtnSidebar, shown
            ? L.F($"Nascondi la barra laterale: tutto lo spazio alla pagina ({(OperatingSystem.IsMacOS() ? "⌘\\" : "F9")})")
            : L.F($"Mostra la barra laterale ({(OperatingSystem.IsMacOS() ? "⌘\\" : "F9")})"));

        if (_ws.Settings.SidebarHidden == shown)
        {
            _ws.Settings.SidebarHidden = !shown;
            _ws.Settings.Save();
        }
    }

    // ------------------------------------------------------------------ tasti

    private void OnKey(object? sender, KeyEventArgs e)
    {
        _ws.Activity();
        _notices.Typing();
        KeyModifiers command = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;

        if (e.Key == Key.F9 || (e.Key == Key.OemPipe && e.KeyModifiers == command) || (e.Key == Key.Oem5 && e.KeyModifiers == command))
        {
            OnWindowKey("sidebar");
            e.Handled = true;
        }
        else if (e.Key == Key.L && e.KeyModifiers == command)
        {
            OnWindowKey("lock");
            e.Handled = true;
        }
        else if (e.Key == Key.S && e.KeyModifiers == command)
        {
            OnWindowKey("save");
            e.Handled = true;
        }
        else if (e.Key == Key.N && e.KeyModifiers == command && !_ws.IsLocked)
        {
            Navigate("notes");
            _notes.NewSheet();
            e.Handled = true;
        }
        else if (e.Key == Key.F && e.KeyModifiers == (command | KeyModifiers.Shift) && !_ws.IsLocked)
        {
            Navigate("notes");
            _notes.ShowFilter(true);
            e.Handled = true;
        }
        else if (e.Key == Key.OemComma && e.KeyModifiers == command)
        {
            OnWindowKey("settings");
            e.Handled = true;
        }
        else if (e.Key == Key.P && e.KeyModifiers == command)
        {
            OnWindowKey("palette");
            e.Handled = true;
        }
        else if ((e.Key == Key.OemOpenBrackets && e.KeyModifiers == KeyModifiers.Meta) || (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt && !OperatingSystem.IsMacOS()))
        {
            OnWindowKey("back");
            e.Handled = true;
        }
    }

    /// <summary>I tasti della finestra, anche quando arrivano dall'editor della nota.</summary>
    private void OnWindowKey(string key)
    {
        _notices.Typing();

        switch (key)
        {
            case "sidebar" when !_ws.IsLocked:
                SetSidebar(!_sidebarShown);
                break;
            case "lock" when _ws.Vault.IsOpen:
                _ = LockNow();
                break;
            case "save" when !_ws.IsLocked:
                _ = SaveNow();
                break;
            case "settings" when !_ws.IsLocked:
                OnSettings(null, new RoutedEventArgs());
                break;
            case "palette" when !_ws.IsLocked:
                OpenPalette();
                break;
            case "back" when !_ws.IsLocked:
                GoBack();
                break;
        }
    }

    // ------------------------------------------------------------------ palette dei comandi

    private CommandPalette? _palette;

    /// <summary>Dove si era prima dell'ultimo salto dalla palette: la pagina e il foglio (⌘[ ci torna).</summary>
    private (string Page, string? Sheet)? _beforeJump;

    private static readonly (string Title, string Detail, string Target)[] PaletteCommands =
    [
        (L.T("Riepilogo"), L.T("Cosa chiede attenzione oggi"), "digest"),
        (L.T("Modalità scrittura"), L.T("Solo la pagina, in una colonna al centro"), "writing"),
        (L.T("Spazi di lavoro…"), L.T("Un cliente o una sede per spazio"), "spaces"),
        (L.T("Indirizzi di una rete…"), L.T("Usati, muti, non scritti e liberi"), "addresses"),
        (L.T("Nuova pagina"), "⌘N", "new-sheet"),
        (L.T("Nuovo libro"), L.T("Note"), "new-book"),
        (L.T("Esporta la pagina in PDF…"), L.T("La pagina aperta, da stampare o da mandare"), "pdf-page"),
        (L.T("Esporta il libro in PDF…"), L.T("Tutte le pagine del libro aperto, con l'indice, da stampare"), "pdf-book"),
        (L.T("Vai alle note"), L.T("Pagine e libri"), "page:notes"),
        (L.T("Vai a Rete"), L.T("Gli host e le analisi"), "page:network"),
        (L.T("Vai alla mappa"), L.T("Apparati e cavi"), "page:map"),
        (L.T("Vai al calendario"), L.T("Voci e scadenze"), "page:calendar"),
        (L.T("Impostazioni"), "⌘,", "page:settings"),
        (L.T("Torna indietro"), L.T("⌘[ dopo un salto dalla palette"), "back"),
        (L.T("Blocca la nota"), "⌘L", "lock")
    ];

    /// <summary>⌘P: la palette, con un indice in memoria fatto adesso (e buttato quando si chiude o si blocca).</summary>
    private void OpenPalette()
    {
        if (_ws.IsLocked)
        {
            return;
        }

        _palette?.Close();
        IEnumerable<DuckNote.Notes.Search.PaletteEntry> commands = PaletteCommands
            .Where(command => (command.Target != "lock" || _ws.Vault.IsOpen) && (command.Target != "back" || _beforeJump is not null))
            .Select(command => new DuckNote.Notes.Search.PaletteEntry(DuckNote.Notes.Search.PaletteKind.Command, command.Title, command.Detail, string.Empty, command.Target));
        _palette = new CommandPalette(_ws.PaletteFor(commands));
        _palette.Chosen += (entry, query) => Dispatcher.UIThread.Post(() => Go(entry, query));
        _palette.Closed += (_, _) => _palette = null;
        _palette.ShowOver(this);
    }

    private void Go(DuckNote.Notes.Search.PaletteEntry entry, string query)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        if (entry.Target != "back")
        {
            _beforeJump = (_current, _ws.CurrentSheet?.Id);
        }

        switch (entry.Kind)
        {
            case DuckNote.Notes.Search.PaletteKind.Command:
                RunCommand(entry.Target);
                break;

            case DuckNote.Notes.Search.PaletteKind.Sheet:
                _notes.ShowSheet(entry.Target);
                _notes.FindInSheet(query);
                break;

            case DuckNote.Notes.Search.PaletteKind.Device:
                Navigate("map");
                _map.Reveal(entry.Target);
                break;

            case DuckNote.Notes.Search.PaletteKind.Map:
                Navigate("map");
                _map.OpenMap(entry.Target);
                break;

            case DuckNote.Notes.Search.PaletteKind.Item when DuckNote.Notes.Calendar.Agenda.Day(entry.Extra) is { } day:
                Navigate("calendar");
                _calendar.Show(day, entry.Target + "@" + entry.Extra);
                break;

            case DuckNote.Notes.Search.PaletteKind.Host:
                Navigate("network");
                _network.Reveal(entry.Target);
                break;
        }
    }

    private void RunCommand(string target)
    {
        switch (target)
        {
            case "new-sheet":
                Navigate("notes");
                _notes.NewSheet();
                break;
            case "pdf-page" or "pdf-book":
                _ = _notes.ExportPdf(book: target == "pdf-book");
                break;
            case "new-book":
                Navigate("notes");
                _notes.NewBook();
                break;
            case "back":
                GoBack();
                break;
            case "digest":
                OpenDigest();
                break;
            case "writing":
                ToggleWriting();
                break;
            case "spaces":
                OpenSpaces();
                break;
            case "addresses":
                Navigate("network");
                _network.OpenAddresses();
                break;
            case "lock":
                OnWindowKey("lock");
                break;
            case "page:settings":
                OnWindowKey("settings");
                break;
            default:
                if (target.StartsWith("page:", StringComparison.Ordinal))
                {
                    Navigate(target[5..]);
                }

                break;
        }
    }

    private DigestWindow? _digest;

    private bool _writing;
    private bool _sidebarBeforeWriting = true;

    /// <summary>
    /// La modalita' scrittura: la barra laterale si toglie e il testo sta in una colonna comoda
    /// al centro; di nuovo, e tutto torna com'era.
    /// </summary>
    private void ToggleWriting()
    {
        _writing = !_writing;

        if (_writing)
        {
            _sidebarBeforeWriting = _sidebarShown;
            Navigate("notes");
            SetSidebar(false);
        }
        else
        {
            SetSidebar(_sidebarBeforeWriting);
        }

        _notes.Writing(_writing);
        _notices.Status(_writing ? L.T("Modalità scrittura: solo la pagina. Dalla palette (⌘P) o dal menu Vista si torna come prima.") : L.T("Modalità scrittura finita."));
    }

    private void OnSpaceChip(object? sender, RoutedEventArgs e) => OpenSpaces();

    /// <summary>Sotto il marchio, il nome dello spazio di lavoro (solo se non e' il principale).</summary>
    private void ShowSpace()
    {
        string name = DuckNote.Notes.Settings.AppPaths.SpaceName;
        SpaceChip.IsVisible = name.Length > 0;
        SpaceChipText.Text = name;
        ToolTip.SetTip(SpaceChip, L.F($"Spazio di lavoro «{name}»: un clic per cambiarlo"));
    }

    /// <summary>Gli spazi di lavoro: dalla palette, o dal nome dello spazio sotto il marchio.</summary>
    private void OpenSpaces()
    {
        if (DuckNote.Notes.Settings.AppPaths.SpacesRoot is not { } root)
        {
            _notices.Status(L.T("Con DUCKNOTE_HOME c'è una cartella sola: gli spazi di lavoro non valgono."));
            return;
        }

        DuckNote.Notes.Settings.AppSpaces spaces = DuckNote.Notes.Settings.AppSpaces.Read(root);
        SpacesWindow window = new(spaces);
        window.Switch += id => Dispatcher.UIThread.Post(async () => await SwitchSpace(id, null));
        window.Create += name => Dispatcher.UIThread.Post(async () => await SwitchSpace(null, name));
        window.ShowOver(this);
    }

    /// <summary>
    /// Il cambio di spazio: il foglio si salva, il registro dice lo spazio nuovo e DuckNote si
    /// riapre li'. Niente di quello di prima resta in memoria (suggerimenti, avvisi, indici).
    /// </summary>
    private async Task SwitchSpace(string? id, string? create)
    {
        if (DuckNote.Notes.Settings.AppPaths.SpacesRoot is not { } root)
        {
            return;
        }

        DuckNote.Notes.Settings.AppSpaces spaces = DuckNote.Notes.Settings.AppSpaces.Read(root);

        if (create is not null)
        {
            if (spaces.Add(create, root, DuckNote.Notes.Settings.AppPaths.DocumentsFolder) is not { } fresh)
            {
                _notices.Error(L.T("Spazio non creato"), L.T("Ci sono già troppi spazi, o il nome è vuoto."));
                return;
            }

            id = fresh.Id;
            _ws.Settings.Seed(fresh.Folder);
        }

        if (id is null || id == spaces.Current)
        {
            return;
        }

        await FlushAll();

        if (!_ws.IsLocked)
        {
            _ws.SaveNote(force: true, wait: true);
        }

        spaces.Current = id;

        if (!spaces.Write(root))
        {
            _notices.Error(L.T("Spazio non cambiato"), L.T("Il registro degli spazi non si è potuto scrivere."));
            return;
        }

        // dentro un pacchetto .app si riapre il pacchetto (una seconda copia, nell'altro spazio)
        DuckNote.Notes.Settings.Relaunch.Wanted = true;

        if (Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.Shutdown();
        }
    }

    /// <summary>Il riepilogo facoltativo: dalla palette o dall'avviso dell'apertura.</summary>
    private void OpenDigest()
    {
        if (_ws.IsLocked)
        {
            return;
        }

        _digest?.Close();
        _digest = new DigestWindow(_ws.DigestRows(), _ws.Settings.WorkMode != DuckNote.Notes.Settings.WorkModes.Notes);
        _digest.Acted += (row, what) => Dispatcher.UIThread.Post(() => DigestAct(row, what));
        _digest.Finished += rows => _ws.DigestRead(rows);
        _digest.Closed += (_, _) => _digest = null;
        _digest.ShowOver(this);
    }

    private void DigestAct(DigestRow row, string what)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        if (what == "later")
        {
            _ws.DigestLater(row);
            return;
        }

        // il certificato di un host: l'intervento si lega all'host
        DuckNote.Notes.Calendar.AgendaLink? host = row.Kind switch
        {
            DigestKind.Down or DigestKind.Stale => new(DuckNote.Notes.Calendar.AgendaLink.HostKind, row.Target),
            DigestKind.Renewal when row.Target.StartsWith(Agenda.CertificatePrefix, StringComparison.Ordinal) => new(DuckNote.Notes.Calendar.AgendaLink.HostKind, row.Target[Agenda.CertificatePrefix.Length..]),
            _ => null
        };

        if (what == "intervention")
        {
            _notes.OpenIntervention(host, host is null ? row.Target : null);
            return;
        }

        switch (row.Kind)
        {
            case DigestKind.Late or DigestKind.Today or DigestKind.Renewal when Agenda.Day(row.Extra) is { } day:
                Navigate("calendar");
                _calendar.Show(day, row.Target + "@" + row.Extra);
                break;
            case DigestKind.Intervention:
                _notes.ShowSheet(row.Target);
                break;
            case DigestKind.Down or DigestKind.Stale:
                Navigate("network");
                _network.Reveal(row.Target);
                break;
            default:
                Navigate("network");
                break;
        }
    }

    /// <summary>⌘[: la pagina e il foglio di prima dell'ultimo salto dalla palette.</summary>
    private void GoBack()
    {
        if (_beforeJump is not { } before)
        {
            return;
        }

        _beforeJump = null;

        if (before.Sheet is { } sheet && before.Page == "notes")
        {
            _notes.ShowSheet(sheet);
        }
        else
        {
            Navigate(before.Page);
        }
    }

    /// <summary>Blocca: il foglio com'e' nell'editor si salva, poi la cassaforte si chiude.</summary>
    private async Task LockNow()
    {
        await FlushAll();
        _ws.Lock(L.T("a mano"));
    }

    private void AppMenu()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        NativeMenu menu = new();
        NativeMenuItem view = new(L.T("Vista")) { Menu = new NativeMenu() };
        NativeMenuItem sidebar = new(L.T("Mostra o nascondi la barra laterale")) { Gesture = new KeyGesture(Key.Oem5, KeyModifiers.Meta) };
        sidebar.Click += (_, _) => OnWindowKey("sidebar");
        view.Menu!.Add(sidebar);
        NativeMenuItem writing = new(L.T("Modalità scrittura"));
        writing.Click += (_, _) => ToggleWriting();
        view.Menu!.Add(writing);
        NativeMenuItem palette = new(L.T("Vai a…")) { Gesture = new KeyGesture(Key.P, KeyModifiers.Meta) };
        palette.Click += (_, _) => OnWindowKey("palette");
        view.Menu!.Add(palette);
        NativeMenuItem back = new(L.T("Torna indietro")) { Gesture = new KeyGesture(Key.OemOpenBrackets, KeyModifiers.Meta) };
        back.Click += (_, _) => OnWindowKey("back");
        view.Menu!.Add(back);

        NativeMenuItem note = new(L.T("Nota")) { Menu = new NativeMenu() };
        NativeMenuItem lockItem = new(L.T("Blocca la nota")) { Gesture = new KeyGesture(Key.L, KeyModifiers.Meta) };
        lockItem.Click += (_, _) => OnWindowKey("lock");
        NativeMenuItem settings = new(L.T("Impostazioni...")) { Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta) };
        settings.Click += (_, _) => OnWindowKey("settings");
        note.Menu!.Add(lockItem);
        note.Menu.Add(settings);

        // Modifica: senza, nel foglio (un WKWebView) Cmd+C, Cmd+V, Cmd+X e Cmd+A non farebbero
        // nulla, perche' sul Mac quei tasti passano dal menu. Ogni voce va al campo di testo che
        // ha il fuoco, oppure al foglio.
        NativeMenuItem edit = new(L.T("Modifica")) { Menu = new NativeMenu() };

        void Add(string header, Key key, KeyModifiers modifiers, string action)
        {
            NativeMenuItem item = new(header) { Gesture = new KeyGesture(key, modifiers) };
            item.Click += (_, _) => OnEdit(action);
            edit.Menu!.Add(item);
        }

        Add(L.In("undo", "Annulla"), Key.Z, KeyModifiers.Meta, "undo");
        Add(L.T("Ripeti"), Key.Z, KeyModifiers.Meta | KeyModifiers.Shift, "redo");
        edit.Menu!.Add(new NativeMenuItemSeparator());
        Add(L.T("Taglia"), Key.X, KeyModifiers.Meta, "cut");
        Add(L.T("Copia"), Key.C, KeyModifiers.Meta, "copy");
        Add(L.T("Incolla"), Key.V, KeyModifiers.Meta, "paste");
        Add(L.T("Incolla solo testo"), Key.V, KeyModifiers.Meta | KeyModifiers.Shift | KeyModifiers.Alt, "pastePlain");
        Add(L.T("Seleziona tutto"), Key.A, KeyModifiers.Meta, "selectAll");

        menu.Add(note);
        menu.Add(edit);
        menu.Add(view);
        NativeMenu.SetMenu(this, menu);
    }

    /// <summary>Una voce del menu Modifica: al campo di testo col fuoco, o al foglio della nota.</summary>
    private void OnEdit(string action)
    {
        switch (FocusManager?.GetFocusedElement())
        {
            case TextBox box:
                switch (action)
                {
                    case "undo": box.Undo(); break;
                    case "redo": box.Redo(); break;
                    case "cut": box.Cut(); break;
                    case "copy": box.Copy(); break;
                    case "paste" or "pastePlain": box.Paste(); break;
                    case "selectAll": box.SelectAll(); break;
                }

                return;

            case SelectableTextBlock text when action == "copy":
                text.Copy();
                return;

            case SelectableTextBlock text when action == "selectAll":
                text.SelectAll();
                return;
        }

        if (_current == "notes" && !_ws.IsLocked)
        {
            _notes.Edit(action);
        }
        else if (_current == "map" && !_ws.IsLocked)
        {
            _map.Edit(action);
        }
        else if (_current == "calendar" && !_ws.IsLocked)
        {
            _calendar.Edit(action);
        }
    }

    // ------------------------------------------------------------------ blocco

    private void ShowLock()
    {
        // una finestra aperta sopra (le versioni di una pagina, un'importazione) mostra testo della
        // nota: col blocco automatico resterebbe li', leggibile, davanti alla schermata di blocco
        foreach (Window open in OwnedWindows.ToArray())
        {
            open.Close();
        }

        _notes.Forget();
        _map.Forget();
        _calendar.Forget();
        BadgeCalendar.IsVisible = false;

        foreach (Control page in _pages.Values)
        {
            page.IsVisible = false;
        }

        _current = string.Empty;
        _vaultMenu?.Close();
        _notices.Close();
        Lock.Present();
        _lockedTitle.IsVisible = true;
        ShowVault();
        ShowSaved();
    }

    /// <summary>A nota bloccata restano solo la versione e giorno/notte, sopra alla schermata di sblocco.</summary>
    private StackPanel LockedTitle()
    {
        TextBlock version = new() { Classes = { "caption" }, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        version.Bind(TextBlock.TextProperty, Version.GetObservable(TextBlock.TextProperty));
        Glyph glyph = new() { Kind = "moon" };
        Button theme = new() { Width = 30, Content = glyph, Theme = Dialog("Tool") };
        theme.Click += (_, _) => Palette.Toggle();
        Palette.Changed += _ => glyph.Kind = Palette.Effective == "dark" ? "sun" : "moon";

        return new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            Height = 46,
            Margin = TitleRight.Margin,
            IsVisible = false,
            ZIndex = 20,
            Children = { version, theme }
        };
    }

    private static Avalonia.Styling.ControlTheme? Dialog(string key) => Themes.Of(key);

    // ------------------------------------------------------------------ cassaforte e uscita

    private ContextMenu? _vaultMenu;

    private void OnLockButton(object? sender, RoutedEventArgs e)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        bool vault = _ws.Vault.IsOpen;
        ContextMenu menu = new() { Placement = Avalonia.Controls.PlacementMode.BottomEdgeAlignedRight, PlacementTarget = BtnLock };
        MenuItem head = new()
        {
            Header = VaultWords.Of(VaultSession.Exists, vault),
            IsEnabled = false
        };
        menu.Items.Add(head);

        if (vault)
        {
            MenuItem lockNow = new() { Header = L.T("Blocca ora"), InputGesture = new KeyGesture(Key.L, OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control), Icon = new Glyph { Kind = "lock" } };
            lockNow.Click += (_, _) => _ = LockNow();
            menu.Items.Add(lockNow);
        }
        else
        {
            MenuItem setUp = new() { Header = L.T("Proteggi con password…"), Icon = new Glyph { Kind = "shield" } };
            setUp.Click += (_, _) => OpenVault();
            menu.Items.Add(setUp);
        }

        menu.Items.Add(new Separator());
        MenuItem exit = new() { Header = L.T("Esci da DuckNote"), Icon = new Glyph { Kind = "exit" } };
        exit.Click += (_, _) => Close();
        menu.Items.Add(exit);
        _vaultMenu?.Close();
        _vaultMenu = menu;
        menu.Open(BtnLock);
    }

    private void ShowVault()
    {
        Shell.IsEnabled = NavMenu.IsEnabled = BtnSidebar.IsVisible = !_ws.IsLocked;
        string state = VaultWords.Of(VaultSession.Exists, _ws.Vault.IsOpen);
        LockGlyph.Kind = _ws.Vault.IsOpen || _ws.IsLocked ? "lock" : "unlock";
        LockGlyph.Bind(Glyph.ForegroundProperty, LockGlyph.GetResourceObservable(_ws.Vault.IsOpen ? "Orange" : "LabelSecondary"));
        string shortcut = OperatingSystem.IsMacOS() ? "⌘L" : "Ctrl+L";
        ToolTip.SetTip(BtnLock, state + (_ws.Vault.IsOpen ? L.F($" · Blocca ({shortcut}) o esci") : L.T(" · Proteggi con password o esci")));
        Avalonia.Automation.AutomationProperties.SetName(BtnLock, L.F($"Cassaforte e uscita · {state}"));
    }

    private void ShowTheme() => ThemeGlyph.Kind = Palette.Effective == "dark" ? "sun" : "moon";

    private void OnTheme(object? sender, RoutedEventArgs e)
    {
        Palette.Toggle();
        _ws.Settings.Theme = Palette.Effective;
        _ws.Settings.FollowSystemTheme = false;
        _ws.Settings.Save();
    }

    /// <summary>Il pallino accanto alla versione: arancio con modifiche da scrivere, verde quando sono su disco.</summary>
    private SaveTone? _saveTone;

    /// <summary>
    /// Lo stato del salvataggio, in parole accanto alla versione: «Salvataggio…», «Salvato alle
    /// 11.39», «Salvataggio non riuscito · Riprova». L'errore resta finche' una scrittura non
    /// riesce, ed e' anche il pulsante che riprova; lo si legge senza colori (icona e testo).
    /// </summary>
    private void ShowSaved()
    {
        if (_ws.IsLocked)
        {
            SaveBadge.IsVisible = false;
            _saveTone = null;
            return;
        }

        SaveStatus status = SaveStatus.Of(_ws.HasUnsaved || _ws.IsWriting, _ws.LastSaved, _ws.SaveProblem, _ws.Settings.AutosaveEnabled,
            OperatingSystem.IsMacOS() ? "⌘S" : "Ctrl+S");
        (string glyph, string tone) = status.Tone switch
        {
            SaveTone.Failed => ("warning", "Red"),
            SaveTone.Working => ("refresh", "LabelSecondary"),
            SaveTone.Saved => ("check", "Green"),
            _ => ("check", "LabelSecondary")
        };

        SaveText.Text = _compactTitle && status.CanRetry ? L.T("Non salvato · Riprova") : status.Text;
        SaveText.Bind(TextBlock.ForegroundProperty, SaveText.GetResourceObservable(status.Tone == SaveTone.Failed ? "Red" : "LabelSecondary"));
        SaveGlyph.Kind = glyph;
        SaveGlyph.Bind(Glyph.ForegroundProperty, SaveGlyph.GetResourceObservable(tone));
        ToolTip.SetTip(SaveBadge, status.CanRetry ? status.Detail + (OperatingSystem.IsMacOS() ? " (⌘S)" : " (Ctrl+S)") : status.Detail);
        Avalonia.Automation.AutomationProperties.SetName(SaveBadge, status.Spoken);
        Avalonia.Automation.AutomationProperties.SetLiveSetting(SaveBadge, status.CanRetry
            ? Avalonia.Automation.AutomationLiveSetting.Assertive
            : Avalonia.Automation.AutomationLiveSetting.Polite);
        // riprovare si puo' anche da tastiera: con l'errore il pulsante prende il fuoco col Tab
        SaveBadge.Focusable = status.CanRetry;
        SaveBadge.Cursor = status.CanRetry ? new Cursor(StandardCursorType.Hand) : Cursor.Default;

        if (!SaveBadge.IsVisible || _saveTone != status.Tone)
        {
            SaveBadge.IsVisible = true;
            Motion.Tween((SaveBadge, "fade"), 0.35, 1, 260, t => SaveBadge.Opacity = t);
        }

        _saveTone = status.Tone;
    }

    private async void OnSaveBadge(object? sender, RoutedEventArgs e)
    {
        if (_ws.SaveProblem is not null)
        {
            await SaveNow();
        }
    }

    /// <summary>Salva adesso (⌘S, Ctrl+S, «Riprova»): il testo dell'editor entra nella nota, poi si scrive.</summary>
    private async Task SaveNow()
    {
        if (_ws.IsLocked)
        {
            return;
        }

        await FlushAll();
        _ws.SaveNow();
    }

    // ------------------------------------------------------------------ host e monitoraggio

    private void ShowHosts()
    {
        int down = _ws.Session.DownCount;
        Badge(BadgeDown, BadgeDownText, down);
        ShowNetworkTip();
    }

    // ------------------------------------------------------------------ calendario

    /// <summary>Il numero del calendario all'ultimo conteggio (-1: non ancora contato, o nota chiusa).</summary>
    private int _lastCount = -1;

    /// <summary>Il saluto delle feste, una volta per apertura di DuckNote.</summary>
    private bool _greeted;

    private void ShowCalendarCount()
    {
        if (_ws.IsLocked || _ws.IsDamaged)
        {
            Badge(BadgeCalendar, BadgeCalendarText, 0);
            NavTip(NavCalendar, L.T("Agenda e scadenze"));
            _lastCount = -1;
            return;
        }

        AgendaSummary summary = _ws.Calendar.Summary(DateTime.Now);
        int count = summary.Today.Count + summary.Overdue.Count;

        if (DuckNote.Notes.Calendar.DuckMoments.AllDone(_lastCount, count))
        {
            _notices.Status(L.T("Tutto fatto per oggi."));
            Motion.Hop(BrandLogo);
        }

        _lastCount = count;
        string tone = summary.Overdue.Count > 0 ? "Red" : "Orange";
        BadgeCalendar.Bind(Border.BackgroundProperty, BadgeCalendar.GetResourceObservable(tone));
        BadgeCalendarText.Bind(TextBlock.ForegroundProperty, BadgeCalendarText.GetResourceObservable(tone == "Red" ? "LabelOnAccent" : "AccentText"));
        Badge(BadgeCalendar, BadgeCalendarText, count);
        NavTip(NavCalendar, summary.Overdue.Count > 0
            ? L.F($"Oggi {summary.Today.Count}, in ritardo {summary.Overdue.Count}")
            : count == 0 ? L.T("Agenda e scadenze") : summary.Today.Count == 1 ? L.T("1 voce oggi") : L.F($"{summary.Today.Count} voci oggi"));
    }

    /// <summary>Una voce nuova chiesta da Rete o dalla mappa, gia' legata all'host o all'apparato.</summary>
    private void Compose(object seed)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        Navigate("calendar");
        _calendar.Compose(seed);
    }

    private void ShowOccurrence(Occurrence occurrence)
    {
        Navigate("calendar");
        _calendar.Show(occurrence.Date, occurrence.Key);
    }

    /// <summary>
    /// I promemoria scattati: un avviso ciascuno, che resta finche' non si sceglie (Fatto,
    /// Rimanda, Apri). Se DuckNote e' dietro, l'icona nel Dock salta finche' non si torna.
    /// </summary>
    private readonly SummaryGate _summaryGate = new();

    /// <summary>La domanda dei primi avvii che si vede adesso (<see cref="FirstSteps"/>).</summary>
    private FirstStep _asking;

    /// <summary>Le Impostazioni hanno gia' tutte le risposte: finche' sono davanti la domanda si toglie di mezzo.</summary>
    private void UpdateWelcome(string next)
    {
        if (next == "settings")
        {
            _asking = FirstStep.None;
            _notices.Withdraw(key => key.StartsWith(FirstSteps.Key, StringComparison.Ordinal));
        }
        else if (_current == "settings")
        {
            AskFirst(next);
        }
    }

    /// <summary>
    /// Ai primi avvii, sopra la pagina di benvenuto e una alla volta: la lingua, come lavorare, la
    /// password. Rispondere o chiudere con la X e' lo stesso: quella domanda non torna.
    /// </summary>
    private void AskFirst(string? page = null)
    {
        FirstStep step = _ws.IsLocked || Relaunch.Wanted || (page ?? _current) == "settings" ? FirstStep.None : FirstSteps.Next(_ws.Settings, VaultSession.Exists, L.System.TwoLetterISOLanguageName);

        if (step == _asking)
        {
            return;
        }

        _asking = step;
        _notices.Withdraw(key => key.StartsWith(FirstSteps.Key, StringComparison.Ordinal));

        if (step == FirstStep.None)
        {
            return;
        }

        (string title, string text) = FirstSteps.Words(step, _ws.Settings.WorkMode);
        (string Icon, string Tab, Action Open, List<NoticeAction> More) ask = step switch
        {
            FirstStep.Language => ("info", "Lingua", SpeakItalian, [new("Passa all'italiano", SpeakItalian)]),
            FirstStep.WorkMode => ("network", L.T("Benvenuto"), () =>
            {
                Navigate("settings");
                _settings.ShowScan();
            }, [.. WorkModes.All.Select(mode => new NoticeAction(WorkModes.Label(mode), () =>
            {
                _ws.SetWorkMode(mode);
                _ws.Say($"{WorkModes.Label(mode)}: {WorkModes.Describe(mode)}");
            }))]),
            _ => ("lock", L.T("Cassaforte"), () => OpenVault(), [new(L.T("Imposta una password…"), () => OpenVault())])
        };
        _notices.Toast(ask.Icon, "Blue", title, text, ask.Open, sticky: true, tab: ask.Tab, more: ask.More, key: FirstSteps.Key + step, closed: () =>
        {
            FirstSteps.Answer(_ws.Settings, step);
            _ws.Settings.Save();
            AskFirst();
        }, choices: true);
    }

    /// <summary>L'italiano proposto al primo avvio, accettato: si salva, si chiude e si riapre (un aggiornamento pronto s'installa intanto).</summary>
    private void SpeakItalian()
    {
        _ws.Settings.Language = L.Italian;
        _ws.Settings.LanguageAsked = true;
        _ws.Settings.Save();

        if (!Updates.AppUpdates.Session.IsReady || !Updates.AppUpdates.Session.InstallNow())
        {
            Relaunch.Wanted = true;
        }

        Close();
    }

    /// <summary>Un avviso serio: resta finche' non lo si chiude, e porta dove serve.</summary>
    private void Stay(StayingNotice notice)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        Action? go = notice.Goal switch
        {
            NoticeGoals.Folder => () => _ = OpenBooks(),
            NoticeGoals.Versions => () => _ = Views.VersionsDialog.Open(this, _ws, notice.Argument),
            NoticeGoals.Rescue => () => _ws.TakeRescue(),
            NoticeGoals.KeepFound => () => _ws.SetKeepFound(true),
            _ => null
        };
        List<NoticeAction> more = [];

        if (go is not null)
        {
            more.Add(new NoticeAction(NoticeGoals.Label(notice.Goal), go));
        }

        if (notice.Goal == NoticeGoals.Rescue)
        {
            more.Add(new NoticeAction(L.T("Scarta la copia"), _ws.DropRescue));
        }

        // una domanda sulla rete non e' un allarme sulla nota: ha la risposta in vista, e se nessuno
        // risponde se ne va da sola invece di stare sopra all'elenco (si ritrova nel gruppo Ricerca)
        bool ask = notice.Goal == NoticeGoals.KeepFound;
        _notices.Toast(ask ? "history" : "warning", ask ? "Blue" : "Orange", notice.Title, notice.Text, ask ? null : go, sticky: !ask, tab: ask ? L.T("Rete") : L.T("Nota"), more: more, key: "nota/" + notice.Key, choices: ask, seconds: ask ? 20 : 0);
    }

    private async Task OpenBooks()
    {
        string folder = _ws.Disk.Root;

        if (!Directory.Exists(folder) || !await Avalonia.Platform.Storage.LauncherExtensions.LaunchDirectoryInfoAsync(Launcher, new DirectoryInfo(folder)))
        {
            _ws.Say(L.T("La cartella non si apre: ") + folder);
        }
    }

    /// <summary>Qualcosa e' entrato nel cestino: lo si dice, e un clic lo rimette nella nota.</summary>
    private void AnnounceTrash(IReadOnlyList<DuckNote.Notes.Notebook.TrashedItem> items)
    {
        if (_ws.IsLocked || items.Count == 0)
        {
            return;
        }

        DuckNote.Notes.Notebook.TrashedItem first = items[0];
        string title = items.Count == 1 ? DuckNote.Notes.Notebook.NoteTrash.Arrived(first) : L.F($"{items.Count} voci nel Cestino");
        _notices.Toast("trash", "Orange", title,
            L.T("Un clic lo rimette nella nota, come copia. Il cestino tiene quello che togli per 30 giorni: tasto destro su una pagina › Cestino."),
            () =>
            {
                if (_ws.RestoreFromTrash(first.Id))
                {
                    _ws.Say(L.T("Di nuovo nella nota."));
                }
            }, tab: L.T("Nota"));
    }

    /// <summary>
    /// Qualche password o chiave degli accessi, sigillata su un altro computer (o con il Portachiavi
    /// che non risponde), qui non si apre: resta scritta com'era, ma va riscritta per usarla.
    /// </summary>
    private void WarnUnreadableSecrets()
    {
        if (!_ws.Settings.SecretsUnreadable)
        {
            return;
        }

        _notices.Toast("lock", "Orange", L.T("Password degli accessi da riscrivere"),
            L.T("Alcune password o chiavi sono state salvate su un altro computer e qui non si aprono: restano com'erano, riscrivile in Impostazioni › Accessi."),
            () =>
            {
                Navigate("settings");
                _settings.ShowAccesses();
            }, sticky: true, tab: L.T("Impostazioni"));
    }

    private void Remind(IReadOnlyList<AgendaAlert> alerts)
    {
        if (_ws.IsLocked || alerts.Count == 0)
        {
            return;
        }

        DateTime now = DateTime.Now;

        if (alerts.Count > 3)
        {
            // dopo una pausa lunga (il Mac addormentato) ne arrivano tanti: uno che li racconta
            _notices.Toast("bell", "Orange", L.F($"{alerts.Count} promemoria"),
                string.Join(", ", alerts.Take(3).Select(alert => AgendaText.Alert(alert, now).Title)) + L.T(" e altri."),
                () => Navigate("calendar"), sticky: true);
        }
        else
        {
            foreach (AgendaAlert alert in alerts)
            {
                Occurrence occurrence = alert.Occurrence;
                (string title, string text) = AgendaText.Alert(alert, now);
                string tone = occurrence.Item.Tone;

        // Le altre azioni sono disponibili anche nel menu della notifica.
                _notices.Toast("bell", tone, title, text, () => ShowOccurrence(occurrence), sticky: true, more:
                [
                    new NoticeAction(L.T("Fatto"), () => _ws.MarkDone(occurrence)),
                    new NoticeAction(L.T("Rimanda di 10 minuti"), () => _ws.Snooze(occurrence, DateTime.Now.AddMinutes(10))),
                    new NoticeAction(L.T("Rimanda di un'ora"), () => _ws.Snooze(occurrence, DateTime.Now.AddHours(1))),
                    new NoticeAction(L.T("Rimanda a domani alle 9"), () => _ws.Snooze(occurrence, DateTime.Today.AddDays(1).AddHours(9)))
                ], key: occurrence.Key);
            }
        }

        Attention.Request(this, insist: true);
    }

    /// <summary>All'apertura della nota: cosa c'e' oggi, cosa e' rimasto indietro, cosa arriva.</summary>
    private void Summarize(AgendaSummary summary)
    {
        // aperta la nota il numero si conta da capo: non e' «tutto fatto»
        _lastCount = -1;
        ShowCalendarCount();
        DateOnly today = DateOnly.FromDateTime(DateTime.Now);

        if (!_greeted && DuckNote.Notes.Calendar.DuckMoments.Greeting(today) is { } greeting)
        {
            _greeted = true;
            _notices.Status(greeting);
            Motion.Hop(BrandLogo);
        }

        // una volta al giorno: dopo uno sblocco, o fatta una delle cose, torna solo con qualcosa di nuovo
        if (summary.IsEmpty || (summary.Today.Count == 0 && summary.Overdue.Count == 0 && summary.Certificates.Count == 0)
            || !_summaryGate.Pass(summary, today))
        {
            return;
        }

        string tone = summary.Overdue.Count > 0 ? "Red" : "Orange";

        // un attimo dopo l'apertura: la finestra (o lo sblocco) prima, poi il riepilogo
        DispatcherTimer later = new() { Interval = TimeSpan.FromSeconds(1.2) };
        later.Tick += (_, _) =>
        {
            later.Stop();

            if (_ws.IsLocked)
            {
                return;
            }

            // un clic apre il riepilogo: cosa chiede attenzione, con Apri, Crea intervento e Rimanda
            _notices.Toast("calendar", tone, AgendaText.SummaryTitle(summary), AgendaText.SummaryText(summary, today),
                OpenDigest);
            Attention.Request(this, insist: false);
        };
        later.Start();
    }

    private void ShowMapCount()
    {
        int devices = _ws.IsLocked ? 0 : DuckNote.Notes.Maps.NetworkMap.Devices(_ws.Book.Map);
        NavTip(NavMap, devices == 0 ? L.T("Apri la mappa di rete") : devices == 1 ? L.T("1 apparato sulla mappa") : L.F($"{devices} apparati sulla mappa"));
    }

    /// <summary>La scheda in fondo alla sidebar: monitoraggio a riposo, oppure la scansione in corso.</summary>
    private void ShowMonitor()
    {
        var session = _ws.Session;

        // Solo appunti: la barra resta per scrivere, il riquadro torna solo con un'analisi chiesta a mano
        bool shown = session.IsRunning || _ws.IsLocked || _ws.Settings.WorkMode != DuckNote.Notes.Settings.WorkModes.Notes;
        Motion.Reveal(StatusCard, shown);
        ShowScan(session.IsRunning ? session.Progress : null);

        if (!shown)
        {
            return;
        }

        // gli host di un gruppo spento non si controllano, e non si contano
        (int all, int up, int down, _) = DuckNote.App.Scanning.GroupViews.Followed(session.Rows, _ws.Groups);
        MonitorFace face = MonitorFace.From(new MonitorFacts
        {
            Locked = _ws.IsLocked,
            Mode = _ws.Settings.WorkMode,
            Enabled = _ws.Settings.MonitorEnabled,
            Running = session.IsRunning,
            Automatic = _ws.ScanIsAutomatic,
            Progress = session.Progress,
            IntervalSec = _ws.Settings.MonitorIntervalSec,
            // gli host che il monitoraggio controlla davvero: quelli dei gruppi col loro interruttore acceso
            Hosts = session.IsRunning ? 0 : _ws.MonitoredCount,
            Reach = session.IsRunning ? 0 : _ws.Reachable().Count,
            Up = up,
            Down = down,
            Total = all
        });
        StatusCard.Show(session.IsRunning ? face with { Tip = session.Message } : face, _ws.NextCheck, Math.Max(10, _ws.Settings.MonitorIntervalSec), session.Progress);
    }

    private void Announce(DuckNote.App.Scanning.ScanEnd end, string message)
    {
        if (end == DuckNote.App.Scanning.ScanEnd.Failed)
        {
            _notices.Toast("error", "Red", L.T("Analisi non riuscita"), message, () => Navigate("network"), tab: L.T("Rete"));
        }
        else if (end == DuckNote.App.Scanning.ScanEnd.Stopped)
        {
            _notices.Toast("info", "Blue", L.T("Analisi fermata"), message, () => Navigate("network"), tab: L.T("Rete"));
        }
        else
        {
            _notices.Toast("check", "Green", L.T("Analisi finita"), message, () => Navigate("network"), tab: L.T("Rete"));
        }
    }
}
