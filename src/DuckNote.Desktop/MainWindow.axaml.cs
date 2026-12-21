using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using DuckNote.App.Storage;
using DuckNote.App.Vault;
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

        foreach (Control page in _pages.Values)
        {
            page.IsVisible = false;
            PageHost.Children.Add(page);
        }

        NavigatorHost.Content = _notes.Navigator;
        CommandsHost.Content = _notes.Commands;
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
        ShowUser();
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

                if (!_sidebarShown)
                {
                    TitleGap.Width = TitleLeft.Bounds.Width + x + 6;
                }
            }, null, Curves.CubicOut);
        }

        if (!full)
        {
            LightsSoon();
        }
    }

    private void OnTitleDrag(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is not Button && e.ClickCount == 1)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnTitleDouble(object? sender, TappedEventArgs e) => OnMaximize(sender, new RoutedEventArgs());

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

            if (!await Views.Message.Ask(this, "Il foglio non è salvato", "L'ultima modifica non si è potuta scrivere" + (problem is null ? "." : $" ({problem}).") + (DuckNote.App.Vault.VaultSession.Exists
                ? " Se chiudi, resta in una copia di recupero cifrata che torna da sola al prossimo sblocco."
                : " Se chiudi, resta in una copia di recupero accanto alla nota.") + " Puoi anche annullare, liberare spazio o controllare la cartella dei dati, e chiudere di nuovo.", "Chiudi comunque", danger: true))
            {
                _closing = false;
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
        _ws.Session.Finished += message =>
        {
            if (!_ws.ScanIsAutomatic)
            {
                Dispatcher.UIThread.Post(() => Announce(message));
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
            _notices.Status($"Riaperta alle {DateTime.Now:HH:mm}.");
        };

        KeyDown += OnKey;
        AddHandler(PointerPressedEvent, (_, _) => _ws.Activity(), RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, (_, _) => _ws.Activity(), RoutingStrategies.Tunnel);
    }

    private void Start()
    {
        CheckUpdatesSoon();
        _ws.Start();
        WarnUnreadableSecrets();
        AskWorkMode();
        _ws.WorkModeChanged += () =>
        {
            _notices.Withdraw(key => key == "workmode");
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

        if (!VaultSession.Exists && !_ws.Settings.SecurityPrompted)
        {
            // il primo avvio propone la cifratura: "Piu' tardi" la rimanda per sempre
            _ws.Settings.SecurityPrompted = true;
            _ws.Settings.Save();
            OpenVault();
        }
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
            _notices.Toast("check", "Green", $"DuckNote {version} è pronta", "Si installa quando chiudi DuckNote; dalle Impostazioni anche adesso.",
                () => Navigate("settings"), tab: "Aggiornamento");
            return;
        }

        if (updates.CanOpenDownloaded)
        {
            // aperto il disco, DuckNote si chiude (salvando): l'app si puo' trascinare al posto di quella vecchia
            _notices.Toast("info", "Blue", $"È uscita DuckNote {version}", updates.Message, () =>
            {
                if (updates.OpenDownloaded())
                {
                    Close();
                }
            }, tab: "Aggiornamento");
            return;
        }

        _notices.Toast("info", "Blue", $"È uscita DuckNote {version}", updates.Blocker ?? updates.Message, () => _ = Launcher.LaunchUriAsync(release.Page), tab: "Aggiornamento");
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

        if (_pages.GetValueOrDefault(_current) is { } leaving)
        {
            leaving.IsVisible = false;
            (leaving as IDuckPage)?.OnHidden();
        }

        _current = key;
        string caption = key switch
        {
            "network" => "DuckNote - Rete",
            "map" => "DuckNote - Mappa",
            "calendar" => "DuckNote - Calendario",
            "settings" => "DuckNote - Impostazioni",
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

        NavNetwork.Classes.Set("active", key == "network");
        NavMap.Classes.Set("active", key == "map");
        NavCalendar.Classes.Set("active", key == "calendar");
        ShowToolbar(key == "notes");
        (page as IDuckPage)?.OnShown();
    }

    private void ShowToolbar(bool on)
    {
        if (on)
        {
            Motion.Show(ToolbarHost, -6, 240);
        }
        else
        {
            Motion.Hide(ToolbarHost, -6, 160);
        }
    }

    private void OnNetwork(object? sender, RoutedEventArgs e) => Navigate("network");

    private void OnMap(object? sender, RoutedEventArgs e) => Navigate("map");

    private void OnCalendar(object? sender, RoutedEventArgs e) => Navigate("calendar");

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
        double from = Shell.ColumnDefinitions[0].ActualWidth;
        double to = shown ? SideWidth : 0;
        double gapTo = shown ? 0 : TitleLeft.Bounds.Width + TitleLeft.Margin.Left + 6;
        double gapFrom = TitleGap.Width;

        Motion.Tween((this, "sidebar"), 0, 1, animate ? 280 : 0, t =>
        {
            Shell.ColumnDefinitions[0].Width = new GridLength(from + (to - from) * t);
            TitleGap.Width = Math.Max(0, gapFrom + (gapTo - gapFrom) * t);
        });

        ToolTip.SetTip(BtnSidebar, shown
            ? $"Nascondi la barra laterale: tutto lo spazio al foglio ({(OperatingSystem.IsMacOS() ? "⌘\\" : "F9")})"
            : $"Mostra la barra laterale ({(OperatingSystem.IsMacOS() ? "⌘\\" : "F9")})");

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
        else if (e.Key == Key.F && e.KeyModifiers == (command | KeyModifiers.Shift))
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
        ("Riepilogo", "Cosa chiede attenzione oggi", "digest"),
        ("Modalità scrittura", "Solo il foglio, in una colonna al centro", "writing"),
        ("Spazi di lavoro…", "Un cliente o una sede per spazio", "spaces"),
        ("Nuovo foglio", "⌘N", "new-sheet"),
        ("Nuovo libro", "Note", "new-book"),
        ("Vai alle note", "Fogli e libri", "page:notes"),
        ("Vai a Rete", "Gli host e le analisi", "page:network"),
        ("Vai alla mappa", "Apparati e cavi", "page:map"),
        ("Vai al calendario", "Voci e scadenze", "page:calendar"),
        ("Impostazioni", "⌘,", "page:settings"),
        ("Torna indietro", "⌘[ dopo un salto dalla palette", "back"),
        ("Blocca la nota", "⌘L", "lock")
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
        _notices.Status(_writing ? "Modalità scrittura: solo il foglio. Dalla palette (⌘P) o dal menu Vista si torna come prima." : "Modalità scrittura finita.");
    }

    private void OnSpaceChip(object? sender, RoutedEventArgs e) => OpenSpaces();

    /// <summary>Sotto il marchio, il nome dello spazio di lavoro (solo se non e' il principale).</summary>
    private void ShowSpace()
    {
        string name = DuckNote.Notes.Settings.AppPaths.SpaceName;
        SpaceChip.IsVisible = name.Length > 0;
        SpaceChipText.Text = name;
        ToolTip.SetTip(SpaceChip, $"Spazio di lavoro «{name}»: un clic per cambiarlo");
    }

    /// <summary>Gli spazi di lavoro: dalla palette, o dal nome dello spazio sotto il marchio.</summary>
    private void OpenSpaces()
    {
        if (DuckNote.Notes.Settings.AppPaths.SpacesRoot is not { } root)
        {
            _notices.Status("Con DUCKNOTE_HOME c'è una cartella sola: gli spazi di lavoro non valgono.");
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
                _notices.Error("Spazio non creato", "Ci sono già troppi spazi, o il nome è vuoto.");
                return;
            }

            id = fresh.Id;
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
            _notices.Error("Spazio non cambiato", "Il registro degli spazi non si è potuto scrivere.");
            return;
        }

        string? exe = Environment.ProcessPath;

        if (exe is null)
        {
            return;
        }

        // dentro un pacchetto .app si riapre il pacchetto (una seconda copia, nell'altro spazio)
        int bundle = exe.IndexOf(".app/Contents/MacOS/", StringComparison.Ordinal);
        System.Diagnostics.ProcessStartInfo start = bundle > 0 && OperatingSystem.IsMacOS()
            ? new("/usr/bin/open", ["-n", exe[..(bundle + 4)]])
            : new(exe);
        start.UseShellExecute = false;
        System.Diagnostics.Process.Start(start);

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
        _ws.Lock("a mano");
    }

    private void AppMenu()
    {
        if (!OperatingSystem.IsMacOS())
        {
            return;
        }

        NativeMenu menu = new();
        NativeMenuItem view = new("Vista") { Menu = new NativeMenu() };
        NativeMenuItem sidebar = new("Mostra o nascondi la barra laterale") { Gesture = new KeyGesture(Key.Oem5, KeyModifiers.Meta) };
        sidebar.Click += (_, _) => OnWindowKey("sidebar");
        view.Menu!.Add(sidebar);
        NativeMenuItem writing = new("Modalità scrittura");
        writing.Click += (_, _) => ToggleWriting();
        view.Menu!.Add(writing);
        NativeMenuItem palette = new("Vai a…") { Gesture = new KeyGesture(Key.P, KeyModifiers.Meta) };
        palette.Click += (_, _) => OnWindowKey("palette");
        view.Menu!.Add(palette);
        NativeMenuItem back = new("Torna indietro") { Gesture = new KeyGesture(Key.OemOpenBrackets, KeyModifiers.Meta) };
        back.Click += (_, _) => OnWindowKey("back");
        view.Menu!.Add(back);

        NativeMenuItem note = new("Nota") { Menu = new NativeMenu() };
        NativeMenuItem lockItem = new("Blocca la nota") { Gesture = new KeyGesture(Key.L, KeyModifiers.Meta) };
        lockItem.Click += (_, _) => OnWindowKey("lock");
        NativeMenuItem settings = new("Impostazioni...") { Gesture = new KeyGesture(Key.OemComma, KeyModifiers.Meta) };
        settings.Click += (_, _) => OnWindowKey("settings");
        note.Menu!.Add(lockItem);
        note.Menu.Add(settings);

        // Modifica: senza, nel foglio (un WKWebView) Cmd+C, Cmd+V, Cmd+X e Cmd+A non farebbero
        // nulla, perche' sul Mac quei tasti passano dal menu. Ogni voce va al campo di testo che
        // ha il fuoco, oppure al foglio.
        NativeMenuItem edit = new("Modifica") { Menu = new NativeMenu() };

        void Add(string header, Key key, KeyModifiers modifiers, string action)
        {
            NativeMenuItem item = new(header) { Gesture = new KeyGesture(key, modifiers) };
            item.Click += (_, _) => OnEdit(action);
            edit.Menu!.Add(item);
        }

        Add("Annulla", Key.Z, KeyModifiers.Meta, "undo");
        Add("Ripeti", Key.Z, KeyModifiers.Meta | KeyModifiers.Shift, "redo");
        edit.Menu!.Add(new NativeMenuItemSeparator());
        Add("Taglia", Key.X, KeyModifiers.Meta, "cut");
        Add("Copia", Key.C, KeyModifiers.Meta, "copy");
        Add("Incolla", Key.V, KeyModifiers.Meta, "paste");
        Add("Incolla solo testo", Key.V, KeyModifiers.Meta | KeyModifiers.Shift | KeyModifiers.Alt, "pastePlain");
        Add("Seleziona tutto", Key.A, KeyModifiers.Meta, "selectAll");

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
        _notes.Forget();
        _map.Forget();
        _calendar.Forget();
        BadgeCalendar.IsVisible = false;

        foreach (Control page in _pages.Values)
        {
            page.IsVisible = false;
        }

        _current = string.Empty;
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

    // ------------------------------------------------------------------ utente e cassaforte

    private void OnAccount(object? sender, RoutedEventArgs e) => ShowAccountMenu(BtnAccount, withExit: true);

    private void OnLockButton(object? sender, RoutedEventArgs e)
    {
        if (_ws.Vault.IsOpen)
        {
            _ = LockNow();
            return;
        }

        ShowAccountMenu(BtnLock, withExit: false);
    }

    /// <summary>Con la cifratura attiva propone di bloccare la nota, senza propone di impostarla.</summary>
    private void ShowAccountMenu(Control target, bool withExit)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        bool vault = _ws.Vault.IsOpen;
        ContextMenu menu = new();
        MenuItem head = new()
        {
            Header = VaultWords.Of(VaultSession.Exists, vault),
            IsEnabled = false
        };
        menu.Items.Add(head);

        if (vault)
        {
            MenuItem lockNow = new() { Header = "Blocca ora", InputGesture = new KeyGesture(Key.L, OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control), Icon = new Glyph { Kind = "lock" } };
            lockNow.Click += (_, _) => _ = LockNow();
            menu.Items.Add(lockNow);
        }
        else
        {
            MenuItem setUp = new() { Header = "Proteggi con password…", Icon = new Glyph { Kind = "shield" } };
            setUp.Click += (_, _) => OpenVault();
            menu.Items.Add(setUp);
        }

        if (withExit)
        {
            menu.Items.Add(new Separator());
            MenuItem exit = new() { Header = "Esci da DuckNote", Icon = new Glyph { Kind = "exit" } };
            exit.Click += (_, _) => Close();
            menu.Items.Add(exit);
        }

        menu.Open(target);
    }

    private void ShowUser()
    {
        string name = CurrentUser.DisplayName;
        AccountName.Text = name;
        AccountSub.Text = CurrentUser.Where;

        try
        {
            Bitmap duck = new(AssetLoader.Open(new Uri($"avares://DuckNote/Assets/avatars/duck{CurrentUser.DuckIndex(name):00}.png")));
            AccountPhoto.Fill = new ImageBrush(duck) { Stretch = Stretch.UniformToFill };
        }
        catch (Exception problem) when (problem is IOException or FileNotFoundException)
        {
            AccountPhoto.Fill = Palette.Brush("AccentSoft");
        }
    }

    private void ShowVault()
    {
        // tre stati, con le stesse parole dappertutto: In chiaro, Cifrata e aperta, Bloccata
        bool exists = VaultSession.Exists;
        bool open = _ws.Vault.IsOpen;
        string text = VaultWords.Of(exists, open);
        (string token, string glyph, string tip) = open
            ? ("Green", "lock", VaultWords.Explain(true, true) + " Clic: Blocca ora o esci.")
            : _ws.IsLocked
                ? ("Orange", "lock", VaultWords.Explain(true, false))
                : ("LabelTertiary", "unlock", VaultWords.Explain(false, false) + " Clic: proteggi con password o esci.");

        AccountBadge.Bind(Border.BackgroundProperty, AccountBadge.GetResourceObservable(token));
        AccountBadgeGlyph.Kind = glyph;
        AccountVault.Text = text;
        AccountVault.Bind(TextBlock.ForegroundProperty, AccountVault.GetResourceObservable(token));
        ToolTip.SetTip(BtnAccount, tip);
        Avalonia.Automation.AutomationProperties.SetName(BtnAccount, $"{CurrentUser.DisplayName}, nota {text.ToLowerInvariant()}");

        LockGlyph.Kind = _ws.Vault.IsOpen || _ws.IsLocked ? "lock" : "unlock";
        LockGlyph.Bind(Glyph.ForegroundProperty, LockGlyph.GetResourceObservable(_ws.Vault.IsOpen ? "Orange" : "LabelSecondary"));
        string lockTip = _ws.Vault.IsOpen
            ? (OperatingSystem.IsMacOS() ? "Blocca ora (⌘L)" : "Blocca ora (Ctrl+L)")
            : "In chiaro: clic per proteggere la nota con una password";
        ToolTip.SetTip(BtnLock, lockTip);
        Avalonia.Automation.AutomationProperties.SetName(BtnLock, _ws.Vault.IsOpen ? "Blocca ora" : "Proteggi con password");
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

        SaveText.Text = status.Text;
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
        int down = _ws.Session.DownCount, up = _ws.Session.UpCount;
        BadgeDown.IsVisible = down > 0;
        BadgeDownText.Text = down > 999 ? "999+" : down.ToString(CultureInfo.CurrentCulture);
        ToolTip.SetTip(BadgeDown, down == 1 ? "1 host spento" : $"{down} host spenti");
        BadgeUp.IsVisible = up > 0;
        BadgeUpText.Text = up > 999 ? "999+" : up.ToString(CultureInfo.CurrentCulture);
        ToolTip.SetTip(BadgeUp, up == 1 ? "1 host attivo" : $"{up} host attivi");
    }

    /// <summary>Accanto a Mappa: quanti apparati ci sono disegnati, e quanti sono spenti.</summary>
    // ------------------------------------------------------------------ calendario

    /// <summary>Il numero accanto a Calendario: le voci di oggi e quelle rimaste indietro (rosso se ce n'e').</summary>
    /// <summary>Il numero del calendario all'ultimo conteggio (-1: non ancora contato, o nota chiusa).</summary>
    private int _lastCount = -1;

    /// <summary>Il saluto delle feste, una volta per apertura di DuckNote.</summary>
    private bool _greeted;

    private void ShowCalendarCount()
    {
        if (_ws.IsLocked || _ws.IsDamaged)
        {
            BadgeCalendar.IsVisible = false;
            _lastCount = -1;
            return;
        }

        AgendaSummary summary = _ws.Calendar.Summary(DateTime.Now);
        int count = summary.Today.Count + summary.Overdue.Count;

        // l'ultima cosa di oggi (o in ritardo) appena spuntata: la papera fa un saltello
        if (DuckNote.Notes.Calendar.DuckMoments.AllDone(_lastCount, count))
        {
            Motion.Hop(BrandLogo);
            _notices.Status("Tutto fatto per oggi: niente in ritardo, niente da fare. La papera approva.");
        }

        _lastCount = count;
        BadgeCalendar.IsVisible = count > 0;
        BadgeCalendarText.Text = count > 99 ? "99+" : count.ToString(CultureInfo.CurrentCulture);
        string tone = summary.Overdue.Count > 0 ? "Red" : "Orange";
        BadgeCalendar.Bind(Border.BackgroundProperty, BadgeCalendar.GetResourceObservable(tone + "Soft"));
        BadgeCalendarText.Bind(TextBlock.ForegroundProperty, BadgeCalendarText.GetResourceObservable(tone));
        ToolTip.SetTip(BadgeCalendar, summary.Overdue.Count > 0
            ? $"Oggi {summary.Today.Count}, in ritardo {summary.Overdue.Count}"
            : summary.Today.Count == 1 ? "1 voce oggi" : $"{summary.Today.Count} voci oggi");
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

    /// <summary>
    /// Al primo avvio (e finche' non si sceglie): come si vuole lavorare. Col tasto destro si
    /// sceglie subito, con un clic si aprono le Impostazioni, Scansione.
    /// </summary>
    private void AskWorkMode()
    {
        if (_ws.Settings.WorkModeChosen || _ws.IsLocked)
        {
            return;
        }

        string now = _ws.Settings.WorkMode;
        _notices.Toast("network", "Blue", "Come vuoi lavorare con DuckNote?",
            $"Adesso: {DuckNote.Notes.Settings.WorkModes.Label(now)}. Tasto destro per scegliere fra Solo appunti, Controlli manuali e Monitoraggio; un clic per le Impostazioni.",
            () =>
            {
                Navigate("settings");
                _settings.ShowScan();
            }, sticky: true, tab: "Benvenuto",
            more: [.. DuckNote.Notes.Settings.WorkModes.All.Select(mode => new NoticeAction(DuckNote.Notes.Settings.WorkModes.Label(mode), () =>
            {
                _ws.SetWorkMode(mode);
                _ws.Say($"{DuckNote.Notes.Settings.WorkModes.Label(mode)}: {DuckNote.Notes.Settings.WorkModes.Describe(mode)}");
            }))], key: "workmode");
    }


    /// <summary>Qualcosa e' entrato nel cestino: lo si dice, e un clic lo rimette nella nota.</summary>
    private void AnnounceTrash(IReadOnlyList<DuckNote.Notes.Notebook.TrashedItem> items)
    {
        if (_ws.IsLocked || items.Count == 0)
        {
            return;
        }

        DuckNote.Notes.Notebook.TrashedItem first = items[0];
        string title = items.Count == 1 ? DuckNote.Notes.Notebook.NoteTrash.Arrived(first) : $"{items.Count} voci nel Cestino";
        _notices.Toast("trash", "Orange", title,
            "Un clic lo rimette nella nota, come copia. Il cestino tiene quello che togli per 30 giorni: tasto destro su un foglio › Cestino.",
            () =>
            {
                if (_ws.RestoreFromTrash(first.Id))
                {
                    _ws.Say("Di nuovo nella nota.");
                }
            }, tab: "Nota");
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

        _notices.Toast("lock", "Orange", "Password degli accessi da riscrivere",
            "Alcune password o chiavi sono state salvate su un altro computer e qui non si aprono: restano com'erano, riscrivile in Impostazioni › Accessi.",
            () =>
            {
                Navigate("settings");
                _settings.ShowAccesses();
            }, sticky: true, tab: "Impostazioni");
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
            _notices.Toast("bell", "Orange", $"{alerts.Count} promemoria",
                string.Join(", ", alerts.Take(3).Select(alert => AgendaText.Alert(alert, now).Title)) + " e altri.",
                () => Navigate("calendar"), sticky: true);
        }
        else
        {
            foreach (AgendaAlert alert in alerts)
            {
                Occurrence occurrence = alert.Occurrence;
                (string title, string text) = AgendaText.Alert(alert, now);
                string tone = occurrence.Item.Certificate ? "Orange" : occurrence.Item.Kind switch
                {
                    AgendaKinds.Todo => "Green",
                    AgendaKinds.Deadline => "Red",
                    AgendaKinds.Note => "Purple",
                    _ => "Blue"
                };

                // un clic apre la voce nel calendario; Fatto e Rimanda col tasto destro
                _notices.Toast("bell", tone, title, text, () => ShowOccurrence(occurrence), sticky: true, more:
                [
                    new NoticeAction("Fatto", () => _ws.MarkDone(occurrence)),
                    new NoticeAction("Rimanda di 10 minuti", () => _ws.Snooze(occurrence, DateTime.Now.AddMinutes(10))),
                    new NoticeAction("Rimanda di un'ora", () => _ws.Snooze(occurrence, DateTime.Now.AddHours(1))),
                    new NoticeAction("Rimanda a domani alle 9", () => _ws.Snooze(occurrence, DateTime.Today.AddDays(1).AddHours(9)))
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
            Motion.Hop(BrandLogo);
            _notices.Status(greeting);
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
        if (_ws.IsLocked)
        {
            BadgeMap.IsVisible = false;
            return;
        }

        int devices = DuckNote.Notes.Maps.NetworkMap.Devices(_ws.Book.Map);
        BadgeMap.IsVisible = devices > 0;
        BadgeMapText.Text = devices > 999 ? "999+" : devices.ToString(CultureInfo.CurrentCulture);
        ToolTip.SetTip(BadgeMap, devices == 1 ? "1 apparato sulla mappa" : $"{devices} apparati sulla mappa");
    }

    /// <summary>La scheda in fondo alla sidebar: monitoraggio a riposo, oppure la scansione in corso.</summary>
    private void ShowMonitor()
    {
        var session = _ws.Session;

        if (session.IsRunning)
        {
            Card("Analisi in corso", session.Message, session.Progress, "Blue", string.Create(CultureInfo.CurrentCulture, $"{session.Progress:P0}"));
            return;
        }

        if (_ws.IsLocked)
        {
            Card("Monitoraggio", "Fermo finché la nota è chiusa a chiave.", null, "Gray", string.Empty);
            return;
        }

        // Solo appunti: la barra resta per scrivere, la scheda torna solo con un'analisi chiesta a mano
        string mode = _ws.Settings.WorkMode;
        bool auto = _ws.AutomaticAllowed;

        if (mode == DuckNote.Notes.Settings.WorkModes.Notes)
        {
            StatusCard.IsVisible = false;
            return;
        }

        // gli host che il monitoraggio controlla davvero: quelli dei gruppi col loro interruttore acceso
        int hosts = _ws.MonitoredCount;
        Card(
            auto ? "Monitoraggio" : DuckNote.Notes.Settings.WorkModes.Label(mode),
            _ws.Settings.MonitorEnabled && auto
                ? string.Create(CultureInfo.CurrentCulture, $"{hosts} host controllati, ogni {_ws.Settings.MonitorIntervalSec} s. {session.UpCount} attivi, {session.DownCount} spenti.")
                : auto ? "Spento: gli host si controllano solo a mano." : "Gli host si controllano quando lo chiedi, con il pulsante qui accanto o da Rete.",
            null,
            _ws.Settings.MonitorEnabled && auto ? (session.DownCount > 0 ? "Orange" : "Green") : "Gray",
            _ws.Settings.MonitorEnabled && auto ? string.Create(CultureInfo.CurrentCulture, $"{_ws.Settings.MonitorIntervalSec}s") : auto ? "fermo" : "a mano");
    }

    private void Card(string title, string text, double? progress, string dot, string right)
    {
        StatusCard.IsVisible = true;
        CardTitle.Text = title;
        CardText.Text = text;
        CardRight.Text = right;
        CardProgress.IsVisible = progress is not null;
        CardProgress.Value = progress ?? 0;
        CardDot.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, CardDot.GetResourceObservable(dot));
    }

    private void Announce(string message)
    {
        if (message.StartsWith("Analisi interrotta", StringComparison.Ordinal))
        {
            _notices.Toast("error", "Red", "Analisi non riuscita", message, () => Navigate("network"), tab: "Rete");
        }
        else if (message.StartsWith("Fermata", StringComparison.Ordinal))
        {
            _notices.Toast("info", "Blue", "Analisi fermata", message, () => Navigate("network"), tab: "Rete");
        }
        else if (!message.StartsWith("Indica", StringComparison.Ordinal) && !message.StartsWith("Niente", StringComparison.Ordinal))
        {
            _notices.Toast("check", "Green", "Analisi finita", message, () => Navigate("network"), tab: "Rete");
        }
    }
}
