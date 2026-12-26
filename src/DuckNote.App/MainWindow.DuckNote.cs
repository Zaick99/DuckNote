using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using DuckNote.App.Storage;
using System.Windows.Threading;
using DuckNote.App.Pages;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.App.Vault;
using DuckNote.Notes.Calendar;
using DuckNote.Notes.Settings;
using DuckNote.Notes.Status;
using CalendarPage = DuckNote.App.Pages.CalendarPage;

namespace DuckNote.App;

/// <summary>
/// La schermata di blocco, il menu della cassaforte, lo stato della rete, i contatori,
/// le scorciatoie (Ctrl+L, Ctrl+F) e le papere che si fermano mentre si scrive.
/// </summary>
public partial class MainWindow
{
    private void WireWorkspace()
    {
        Lock.Attach(_ws);
        Lock.Opened += () =>
        {
            ShowVault();
            Navigate("notes");
            SetStatus(L.F($"Riaperta alle {DateTime.Now:HH:mm}."));
            AskFirst();
        };

        _ws.Status += message => Dispatcher.BeginInvoke(() => SetStatus(message));
        _ws.Locked += () => Dispatcher.BeginInvoke(ShowLock);
        // a nota bloccata la palette se ne va col suo indice, e non si torna indietro
        _ws.Locked += () => Dispatcher.BeginInvoke(() =>
        {
            _palette?.Close();
            _digest?.Close();
            _beforeJump = null;
        });
        _ws.VaultChanged += () => Dispatcher.BeginInvoke(() =>
        {
            ShowVault();
            ShowSaved();
        });
        // gia' raggruppato dal Workspace: qualche volta al secondo anche durante un'analisi
        _ws.HostsChanged += () =>
        {
            ShowMonitor();
            ShowHosts();
            ShowMapCount();
        };
        _ws.Unsaved += () => Dispatcher.BeginInvoke(ShowMapCount);
        // un interruttore dei gruppi in Rete cambia quello che il monitoraggio controlla
        _ws.MonitorChanged += ShowMonitor;
        StatusCard.Toggled += on => _ws.SetMonitor(Scanning.GroupViews.All, on);
        StatusCard.Stopped += () => _ws.Session.Stop();
        StatusCard.Asked += async () => await _ws.CheckNow();
        StatusCard.Paced += _ws.SetPace;
        _ws.NoteReplaced += () => Dispatcher.BeginInvoke(() =>
        {
            ShowMapCount();
            ShowCalendarCount();
        });
        _ws.CalendarChanged += () => Dispatcher.BeginInvoke(() =>
        {
            ShowCalendarCount();
            // un promemoria la cui volta e' stata fatta o tolta non resta sullo schermo
            Toast.Withdraw(_ws.IsSettled);
        });
        _ws.CalendarTick += ShowCalendarCount;
        _ws.RemindersDue += alerts => Dispatcher.BeginInvoke(() => Remind(alerts));
        _ws.CalendarOpened += summary => Dispatcher.BeginInvoke(() => Summarize(summary));
        _ws.Trashed += items => Dispatcher.BeginInvoke(() => AnnounceTrash(items));
        _ws.Staying += notice => Dispatcher.BeginInvoke(() => Stay(notice));
        // un altro computer puo' aver scritto nella cartella dei libri mentre si era altrove
        Activated += (_, _) => _ws.CheckOutside();
        _ws.Session.Finished += (end, message) =>
        {
            // le analisi partite da sole (monitoraggio, indirizzi appena scritti) non disturbano:
            // il risultato si vede nei colori degli indirizzi e nella scheda in fondo alla sidebar
            if (!_ws.ScanIsAutomatic)
            {
                Dispatcher.BeginInvoke(() => Announce(end, message));
            }
        };

        _ws.HostRequested += host => Dispatcher.BeginInvoke(() =>
        {
            Navigate("network");

            if (Page("network") is NetworkPage network)
            {
                network.Reveal(host);
            }
        });

        // la pagina della nota puo' non esistere ancora: prima la si apre, poi le si consegna la tabella
        _ws.TableToNote += (header, rows) => Dispatcher.BeginInvoke(() =>
        {
            Navigate("notes");

            if (Page("notes") is NotesPage notes)
            {
                notes.InsertTable(header, rows);
            }
        });

        _duckRest.Tick += (_, _) =>
        {
            _duckRest.Stop();
            DucksAnimate = DucksWanted;
        };
        Activated += (_, _) => DucksAnimate = DucksWanted;
        Deactivated += (_, _) => DucksAnimate = false;
        StateChanged += (_, _) => DucksAnimate = DucksWanted;

        PreviewKeyDown += OnShortcut;
        AccountMenu.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                AccountMenu.IsOpen = false;
                BtnLock.Focus();
                e.Handled = true;
            }
        };
        PreviewMouseDown += (_, e) => DismissPeek(e);

        // anche nelle finestre aperte sopra: chi scrive o legge in una finestra non e' fermo
        EventManager.RegisterClassHandler(typeof(Window), PreviewMouseMoveEvent, new MouseEventHandler(OnMouseSeen), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(Window), PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => _ws.Activity()), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(Window), PreviewMouseWheelEvent, new MouseWheelEventHandler((_, _) => _ws.Activity()), handledEventsToo: true);
        EventManager.RegisterClassHandler(typeof(Window), PreviewKeyDownEvent, new KeyEventHandler((_, _) => _ws.Activity()), handledEventsToo: true);
    }

    private Point _mouseSeen;

    /// <summary>
    /// WPF ripete il movimento del mouse ogni volta che sotto cambia qualcosa, anche a mouse fermo:
    /// con le animazioni sempre accese conterebbe come attivita', e la nota non si bloccherebbe mai
    /// da sola. Vale solo se il puntatore si e' spostato davvero.
    /// </summary>
    private void OnMouseSeen(object sender, MouseEventArgs e)
    {
        if (sender is not Window { IsLoaded: true } window)
        {
            return;
        }

        Point now = window.PointToScreen(e.GetPosition(window));

        if (now != _mouseSeen)
        {
            _mouseSeen = now;
            _ws.Activity();
        }
    }

    private void Start()
    {
        _ws.Start();
        WarnUnreadableSecrets();
        _ws.WorkModeChanged += () =>
        {
            AskFirst();
            ShowMonitor();
        };

        // la nota c'e' sempre: i suoi fogli e i suoi comandi stanno nella sidebar
        var notes = (NotesPage)Open("notes");
        NavigatorHost.Content = notes.Navigator;
        ToolbarHost.Content = notes.Toolbar;
        notes.Wanted += () =>
        {
            if (_current != "notes") Navigate("notes");
        };
        notes.SidebarWanted += WantSidebar;
        // dalla fascia di un foglio d'intervento: il suo apparato (o host) e la sua voce
        notes.InterventionLinkWanted += link =>
        {
            if (link.Kind == DuckNote.Notes.Calendar.AgendaLink.NodeKind)
            {
                Navigate("map");
                (Page("map") as MapPage)?.Reveal(link.Node);
            }
            else
            {
                Navigate("network");
                (Page("network") as NetworkPage)?.Reveal(link.Host);
            }
        };
        // Ctrl+clic su una riga diventata attivita': la sua voce nel calendario, nel giorno da fare
        notes.TaskWanted += task =>
        {
            if (_ws.TaskById(task) is not { } item)
            {
                return;
            }

            DateOnly day = DuckNote.Notes.Calendar.Intervention.Pending(item, DateOnly.FromDateTime(DateTime.Now)) ?? item.Date;
            Navigate("calendar");
            (Page("calendar") as CalendarPage)?.Show(day, item.Id + "@" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        };
        notes.InterventionItemWanted += (item, day) =>
        {
            Navigate("calendar");
            (Page("calendar") as CalendarPage)?.Show(day, item + "@" + day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        };

        // la sidebar resta come la si e' lasciata: nascosta, tutta la finestra e' del foglio
        ShowSidebarButton();
        SetSide(_ws.Settings.SidebarHidden ? Side.Hidden : Side.Docked, animate: false);
        ShowSpace();
        ShowVault();
        Version? version = typeof(MainWindow).Assembly.GetName().Version;
        StatusRight.Text = version is null ? string.Empty : $"v{version.ToString(3)}";
        StatusRight.ToolTip = $"DuckNote {StatusRight.Text}";
        ShowHosts();
        ShowMonitor();
        ShowSaved();

        if (_ws.IsLocked)
        {
            ShowLock();
            return;
        }

        Navigate("notes");
        AskFirst();
    }

    // ---------------------------------------------------------------- cassaforte e uscita

    private void OnLockButton(object sender, RoutedEventArgs e)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        if (_ws.Vault.IsOpen && Keyboard.Modifiers == ModifierKeys.Shift)
        {
            LockNow();
            return;
        }

        bool vault = _ws.Vault.IsOpen;
        MenuTitle.Text = DuckNote.Notes.Status.VaultWords.Of(VaultSession.Exists, vault);
        MenuText.Text = vault
            ? L.T("Bloccandola si salva, la chiave lascia la memoria e per riaprirla serve la password.")
            : L.T("La nota è un file leggibile nella cartella dei dati. Proteggerla porta in Impostazioni › Cassaforte.");
        MenuLock.Visibility = vault ? Visibility.Visible : Visibility.Collapsed;
        MenuVault.Visibility = vault ? Visibility.Collapsed : Visibility.Visible;
        AccountMenu.PlacementTarget = BtnLock;
        AccountMenu.IsOpen = true;

        // da tastiera: il fuoco va sulla prima voce, Esc chiude e torna dov'era
        Button first = vault ? MenuLock : MenuVault;
        Dispatcher.BeginInvoke(() => first.Focus(), System.Windows.Threading.DispatcherPriority.Input);
    }

    private void OnMenuLock(object sender, RoutedEventArgs e)
    {
        AccountMenu.IsOpen = false;
        LockNow();
    }

    /// <summary>Blocca a mano: prima quello che sta ancora nella pagina della mappa va nella nota.</summary>
    private async void LockNow()
    {
        if (Page("map") is MapPage map)
        {
            await map.Flush();
        }

        _ws.Lock(L.T("a mano"));
    }

    // ---------------------------------------------------------------- la mappa

    /// <summary>Il disegno a tratto della voce Mappa (lo stesso glifo dell'app per Mac).</summary>
    internal const string MapGlyph = "M2.5,2.5 H6 V6 H2.5 Z M10,2.5 H13.5 V6 H10 Z M6.25,10 H9.75 V13.5 H6.25 Z M6,4.25 H10 M4.25,6 L7,10 M11.75,6 L9,10";

    /// <summary>L'ultima scorciatoia della finestra e quando: la mappa a volte la ripassa, e non deve valere due volte.</summary>
    private (string Key, DateTime At) _lastShortcut = (string.Empty, DateTime.MinValue);

    private NetworkPage CreateNetwork()
    {
        NetworkPage network = new(_ws);
        network.ReminderWanted += Compose;
        network.InterventionWanted += link => Notes()?.OpenIntervention(link, null);
        network.MapWanted += host =>
        {
            Navigate("map");
            (Page("map") as MapPage)?.Reveal(host);
        };
        return network;
    }

    private MapPage CreateMap()
    {
        MapPage map = new(_ws);
        map.WindowKey += OnMapKey;
        map.ReminderWanted += Compose;
        map.InterventionWanted += link => Notes()?.OpenIntervention(link, null);
        map.SheetWanted += id => Notes()?.ShowSheet(id);
        map.NetworkWanted += host =>
        {
            Navigate("network");

            if (host is not null && Page("network") is NetworkPage network)
            {
                network.Reveal(host);
            }
        };
        // l'avviso della fine di un'esplorazione: si torna sulla mappa, sull'apparato di partenza
        map.ShowWanted += host =>
        {
            Navigate("map");
            map.Reveal(host);
        };
        // «Gestisci accessi…» dalla scheda di un apparato: Impostazioni › Accessi
        map.AccessesWanted += () =>
        {
            Navigate("settings");
            ((SettingsPage)Open("settings")).ShowAccesses();
        };
        return map;
    }

    /// <summary>I tasti della finestra premuti mentre si lavora sulla mappa (dal WebView non arrivano da soli).</summary>
    private void OnMapKey(string key)
    {
        if (_lastShortcut.Key == key && DateTime.UtcNow - _lastShortcut.At < TimeSpan.FromMilliseconds(400))
        {
            return;
        }

        switch (key)
        {
            case "sidebar" when !_ws.IsLocked:
                ToggleSidebar();
                break;
            case "lock" when _ws.Vault.IsOpen:
                LockNow();
                break;
            case "settings" when !_ws.IsLocked:
                Navigate(_current == "settings" ? _beforeSettings : "settings");
                break;
            case "searchSheets" when !_ws.IsLocked:
                Navigate("notes");
                break;
            case "palette" when !_ws.IsLocked:
                OpenPalette();
                break;
            case "back" when !_ws.IsLocked:
                GoBack();
                break;
        }
    }

    // ---------------------------------------------------------------- palette dei comandi

    private DuckNote.App.Dialogs.CommandPalette? _palette;

    /// <summary>Dove si era prima dell'ultimo salto dalla palette: la pagina e il foglio (Alt+← ci torna).</summary>
    private (string Page, string? Sheet)? _beforeJump;

    private static readonly (string Title, string Detail, string Target)[] PaletteCommands =
    [
        (L.T("Riepilogo"), L.T("Cosa chiede attenzione oggi"), "digest"),
        (L.T("Modalità scrittura"), L.T("Solo la pagina, in una colonna al centro (F11)"), "writing"),
        (L.T("Spazi di lavoro…"), L.T("Un cliente o una sede per spazio"), "spaces"),
        (L.T("Indirizzi di una rete…"), L.T("Usati, muti, non scritti e liberi"), "addresses"),
        (L.T("Nuova pagina"), "Ctrl+N", "new-sheet"),
        (L.T("Nuovo libro"), L.T("Note"), "new-book"),
        (L.T("Esporta la pagina in PDF…"), L.T("La pagina aperta, da stampare o da mandare"), "pdf-page"),
        (L.T("Esporta il libro in PDF…"), L.T("Tutte le pagine del libro aperto, con l'indice, da stampare"), "pdf-book"),
        (L.T("Vai alle note"), L.T("Pagine e libri"), "page:notes"),
        (L.T("Vai a Rete"), L.T("Gli host e le analisi"), "page:network"),
        (L.T("Vai alla mappa"), L.T("Apparati e cavi"), "page:map"),
        (L.T("Vai al calendario"), L.T("Voci e scadenze"), "page:calendar"),
        (L.T("Impostazioni"), "Ctrl+,", "page:settings"),
        (L.T("Torna indietro"), L.T("Alt+← dopo un salto dalla palette"), "back"),
        (L.T("Blocca la nota"), "Ctrl+L", "lock")
    ];

    /// <summary>Ctrl+P: la palette, con un indice in memoria fatto adesso (e buttato quando si chiude o si blocca).</summary>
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
        _palette = new DuckNote.App.Dialogs.CommandPalette(_ws.PaletteFor(commands), this);
        _palette.Chosen += (entry, query) => Dispatcher.BeginInvoke(() => Go(entry, query));
        _palette.Closed += (_, _) => _palette = null;
        _palette.Show();
    }

    private void Go(DuckNote.Notes.Search.PaletteEntry entry, string query)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        if (entry.Target != "back")
        {
            _beforeJump = (_current ?? "notes", _ws.CurrentSheet?.Id);
        }

        switch (entry.Kind)
        {
            case DuckNote.Notes.Search.PaletteKind.Command:
                RunCommand(entry.Target);
                break;

            case DuckNote.Notes.Search.PaletteKind.Sheet when Notes() is { } notes:
                notes.ShowSheet(entry.Target);
                notes.FindInSheet(query);
                break;

            case DuckNote.Notes.Search.PaletteKind.Device:
                Navigate("map");
                (Page("map") as MapPage)?.Reveal(entry.Target);
                break;

            case DuckNote.Notes.Search.PaletteKind.Map:
                Navigate("map");
                (Page("map") as MapPage)?.OpenMap(entry.Target);
                break;

            case DuckNote.Notes.Search.PaletteKind.Item when DuckNote.Notes.Calendar.Agenda.Day(entry.Extra) is { } day:
                Navigate("calendar");
                (Page("calendar") as CalendarPage)?.Show(day, entry.Target + "@" + entry.Extra);
                break;

            case DuckNote.Notes.Search.PaletteKind.Host:
                Navigate("network");
                (Page("network") as NetworkPage)?.Reveal(entry.Target);
                break;
        }
    }

    private void RunCommand(string target)
    {
        switch (target)
        {
            case "new-sheet" when Notes() is { } notes:
                Navigate("notes");
                notes.NewSheet();
                break;
            case "pdf-page" or "pdf-book" when Notes() is { } notes:
                notes.ExportPdf(book: target == "pdf-book");
                break;
            case "new-book" when Notes() is { } notes:
                Navigate("notes");
                notes.NewBook();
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
                (Page("network") as NetworkPage)?.OpenAddresses();
                break;
            case "lock" when _ws.Vault.IsOpen:
                LockNow();
                break;
            default:
                if (target.StartsWith("page:", StringComparison.Ordinal))
                {
                    Navigate(target[5..]);
                }

                break;
        }
    }

    private DuckNote.App.Dialogs.DigestWindow? _digest;

    private bool _writing;
    private Side _sideBeforeWriting = Side.Docked;

    /// <summary>
    /// La modalita' scrittura: la barra laterale si toglie e il testo sta in una colonna comoda
    /// al centro; di nuovo (F11), e tutto torna com'era.
    /// </summary>
    private void ToggleWriting()
    {
        if (Notes() is not { } notes)
        {
            return;
        }

        _writing = !_writing;

        if (_writing)
        {
            _sideBeforeWriting = _side == Side.Peek ? Side.Hidden : _side;
            Navigate("notes");
            SetSide(Side.Hidden);
        }
        else
        {
            SetSide(_sideBeforeWriting);
        }

        notes.Writing = _writing;
        _ws.Say(_writing ? L.T("Modalità scrittura: solo la pagina. F11 per tornare come prima.") : L.T("Modalità scrittura finita."));
    }

    private void OnSpaceChip(object sender, RoutedEventArgs e) => OpenSpaces();

    /// <summary>Sotto il marchio, il nome dello spazio di lavoro (solo se non e' il principale).</summary>
    private void ShowSpace()
    {
        string name = DuckNote.Notes.Settings.AppPaths.SpaceName;
        SpaceChip.Visibility = name.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        SpaceChipText.Text = name;
        SpaceChip.ToolTip = L.F($"Spazio di lavoro «{name}»: un clic per cambiarlo");
    }

    /// <summary>Gli spazi di lavoro: dalla palette, o dal nome dello spazio sotto il marchio.</summary>
    private void OpenSpaces()
    {
        if (DuckNote.Notes.Settings.AppPaths.SpacesRoot is not { } root)
        {
            _ws.Say(L.T("Con DUCKNOTE_HOME c'è una cartella sola: gli spazi di lavoro non valgono."));
            return;
        }

        DuckNote.App.Dialogs.SpacesWindow window = new(DuckNote.Notes.Settings.AppSpaces.Read(root), this);
        window.Switch += id => Dispatcher.BeginInvoke(() => SwitchSpace(id, null));
        window.Create += name => Dispatcher.BeginInvoke(() => SwitchSpace(null, name));
        window.Show();
    }

    /// <summary>
    /// Il cambio di spazio: la nota si salva, il registro dice lo spazio nuovo e DuckNote si
    /// riapre li'. Niente di quello di prima resta in memoria (suggerimenti, avvisi, indici).
    /// </summary>
    private void SwitchSpace(string? id, string? create)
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
                Toast.Error(L.T("Spazio non creato"), L.T("Ci sono già troppi spazi, o il nome è vuoto."));
                return;
            }

            id = fresh.Id;
            _ws.Settings.Seed(fresh.Folder);
        }

        if (id is null || id == spaces.Current)
        {
            return;
        }

        if (!_ws.IsLocked)
        {
            _ws.SaveNote(force: true, wait: true);
        }

        spaces.Current = id;

        if (!spaces.Write(root))
        {
            Toast.Error(L.T("Spazio non cambiato"), L.T("Il registro degli spazi non si è potuto scrivere."));
            return;
        }

        DuckNote.Notes.Settings.Relaunch.Wanted = true;
        Application.Current.Shutdown();
    }

    /// <summary>Il riepilogo facoltativo: dalla palette o dall'avviso dell'apertura.</summary>
    private void OpenDigest()
    {
        if (_ws.IsLocked)
        {
            return;
        }

        _digest?.Close();
        _digest = new DuckNote.App.Dialogs.DigestWindow(_ws.DigestRows(), _ws.Settings.WorkMode != DuckNote.Notes.Settings.WorkModes.Notes, this);
        _digest.Acted += (row, what) => Dispatcher.BeginInvoke(() => DigestAct(row, what));
        _digest.Finished += rows => _ws.DigestRead(rows);
        _digest.Closed += (_, _) => _digest = null;
        _digest.Show();
    }

    private void DigestAct(DuckNote.Notes.Calendar.DigestRow row, string what)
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
            DuckNote.Notes.Calendar.DigestKind.Down or DuckNote.Notes.Calendar.DigestKind.Stale => new(DuckNote.Notes.Calendar.AgendaLink.HostKind, row.Target),
            DuckNote.Notes.Calendar.DigestKind.Renewal when row.Target.StartsWith(DuckNote.Notes.Calendar.Agenda.CertificatePrefix, StringComparison.Ordinal)
                => new(DuckNote.Notes.Calendar.AgendaLink.HostKind, row.Target[DuckNote.Notes.Calendar.Agenda.CertificatePrefix.Length..]),
            _ => null
        };

        if (what == "intervention")
        {
            Notes()?.OpenIntervention(host, host is null ? row.Target : null);
            return;
        }

        switch (row.Kind)
        {
            case DuckNote.Notes.Calendar.DigestKind.Late or DuckNote.Notes.Calendar.DigestKind.Today or DuckNote.Notes.Calendar.DigestKind.Renewal
                when DuckNote.Notes.Calendar.Agenda.Day(row.Extra) is { } day:
                Navigate("calendar");
                (Page("calendar") as CalendarPage)?.Show(day, row.Target + "@" + row.Extra);
                break;
            case DuckNote.Notes.Calendar.DigestKind.Intervention:
                Notes()?.ShowSheet(row.Target);
                break;
            case DuckNote.Notes.Calendar.DigestKind.Down or DuckNote.Notes.Calendar.DigestKind.Stale:
                Navigate("network");
                (Page("network") as NetworkPage)?.Reveal(row.Target);
                break;
            default:
                Navigate("network");
                break;
        }
    }

    /// <summary>Alt+←: la pagina e il foglio di prima dell'ultimo salto dalla palette.</summary>
    private void GoBack()
    {
        if (_beforeJump is not { } before)
        {
            return;
        }

        _beforeJump = null;

        if (before.Sheet is { } sheet && before.Page == "notes" && Notes() is { } notes)
        {
            notes.ShowSheet(sheet);
        }
        else
        {
            Navigate(before.Page);
        }
    }

    /// <summary>Accanto a Mappa: quanti apparati ci sono disegnati.</summary>
    // ---------------------------------------------------------------- il calendario

    private CalendarPage CreateCalendar()
    {
        CalendarPage calendar = new(_ws);
        calendar.WindowKey += OnMapKey;
        calendar.HostWanted += host =>
        {
            Navigate("network");
            (Page("network") as NetworkPage)?.Reveal(host);
        };
        calendar.DeviceWanted += device =>
        {
            Navigate("map");
            (Page("map") as MapPage)?.Reveal(device);
        };
        calendar.InterventionWanted += item => Notes()?.OpenIntervention(null, item);
        calendar.RowWanted += task => Notes()?.ShowRow(task);
        return calendar;
    }

    /// <summary>Il numero accanto a Calendario: le voci di oggi e quelle rimaste indietro (rosso se ce n'e').</summary>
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
        bool late = summary.Overdue.Count > 0;

        if (DuckNote.Notes.Calendar.DuckMoments.AllDone(_lastCount, count))
        {
            _ws.Say(L.T("Tutto fatto per oggi."));
            Fx.Hop(BrandLogo);
        }

        _lastCount = count;
        string tip = late
            ? L.F($"Oggi {summary.Today.Count}, in ritardo {summary.Overdue.Count}")
            : count == 0 ? L.T("Agenda e scadenze") : summary.Today.Count == 1 ? L.T("1 voce oggi") : L.F($"{summary.Today.Count} voci oggi");
        BadgeCalendar.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, late ? "Red" : "Orange");
        BadgeCalendarText.SetResourceReference(TextBlock.ForegroundProperty, late ? "LabelOnAccent" : "AccentText");
        Badge(BadgeCalendar, BadgeCalendarText, count);
        NavTip(NavCalendar, tip);
    }

    /// <summary>Una voce nuova chiesta da Rete o dalla mappa, gia' legata all'host o all'apparato.</summary>
    /// <summary>La pagina delle note (gli interventi si aprono li'); null a nota chiusa.</summary>
    private NotesPage? Notes() => _ws.IsLocked ? null : Open("notes") as NotesPage;

    private void Compose(object seed)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        Navigate("calendar");
        (Page("calendar") as CalendarPage)?.Compose(seed);
    }

    private void ShowOccurrence(Occurrence occurrence)
    {
        Navigate("calendar");
        (Page("calendar") as CalendarPage)?.Show(occurrence.Date, occurrence.Key);
    }

    /// <summary>
    /// I promemoria scattati: un avviso ciascuno, che resta finche' non si sceglie (Fatto,
    /// Rimanda, Apri). Se DuckNote e' dietro, la barra delle applicazioni lampeggia.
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
            Toast.Withdraw(key => key.StartsWith(FirstSteps.Key, StringComparison.Ordinal));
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
        Toast.Withdraw(key => key.StartsWith(FirstSteps.Key, StringComparison.Ordinal));

        if (step == FirstStep.None)
        {
            return;
        }

        (string title, string text) = FirstSteps.Words(step, _ws.Settings.WorkMode);
        (string Icon, string Tab, Action Open, List<ToastAction> More) ask = step switch
        {
            FirstStep.Language => ("\uE946", "Lingua", SpeakItalian, [new("Passa all'italiano", SpeakItalian)]),
            FirstStep.WorkMode => ("\uE909", L.T("Benvenuto"), () =>
            {
                Navigate("settings");
                ((SettingsPage)Open("settings")).ShowScan();
            }, [.. WorkModes.All.Select(mode => new ToastAction(WorkModes.Label(mode), () =>
            {
                _ws.SetWorkMode(mode);
                _ws.Say($"{WorkModes.Label(mode)}: {WorkModes.Describe(mode)}");
            }))]),
            _ => ("\uE72E", L.T("Cassaforte"), () => OpenVault().Offer(), [new(L.T("Imposta una password…"), () => OpenVault().Offer())])
        };
        Toast.Show("ChipBlue", "Blue", ask.Icon, title, text, ask.Open, sticky: true, tab: ask.Tab, more: ask.More, key: FirstSteps.Key + step, closed: () =>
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
            NoticeGoals.Folder => OpenBooks,
            NoticeGoals.Versions => () => _ = Views.VersionsDialog.Open(this, _ws, notice.Argument),
            NoticeGoals.Rescue => () => _ws.TakeRescue(),
            NoticeGoals.KeepFound => () => _ws.SetKeepFound(true),
            _ => null
        };
        List<ToastAction> more = [];

        if (go is not null)
        {
            more.Add(new ToastAction(NoticeGoals.Label(notice.Goal), go));
        }

        if (notice.Goal == NoticeGoals.Rescue)
        {
            more.Add(new ToastAction(L.T("Scarta la copia"), _ws.DropRescue));
        }

        // una domanda sulla rete non e' un allarme sulla nota: ha la risposta in vista, e se nessuno
        // risponde se ne va da sola invece di stare sopra all'elenco (si ritrova nel gruppo Ricerca)
        bool ask = notice.Goal == NoticeGoals.KeepFound;
        Toast.Show(ask ? "ChipBlue" : "ChipOrange", ask ? "Blue" : "Orange", ask ? "\uE81C" : "\uE7BA", notice.Title, notice.Text, ask ? null : go, sticky: !ask, tab: ask ? L.T("Rete") : L.T("Nota"), more: more, key: "nota/" + notice.Key, choices: ask, seconds: ask ? 20 : 0);
    }

    private void OpenBooks()
    {
        string folder = _ws.Disk.Root;

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
        }
        catch (Exception problem) when (problem is System.ComponentModel.Win32Exception or System.IO.IOException)
        {
            _ws.Say(L.T("La cartella non si apre: ") + problem.Message);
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
        Toast.Show("ChipOrange", "Orange", "\uE74D", title,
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
    /// Qualche password o chiave degli accessi, sigillata su un altro computer (o con il portachiavi
    /// che non risponde), qui non si apre: resta scritta com'era, ma va riscritta per usarla.
    /// </summary>
    private void WarnUnreadableSecrets()
    {
        if (!_ws.Settings.SecretsUnreadable)
        {
            return;
        }

        Toast.Show("ChipOrange", "Orange", "\uE72E", L.T("Password degli accessi da riscrivere"),
            L.T("Alcune password o chiavi sono state salvate su un altro computer e qui non si aprono: restano com'erano, riscrivile in Impostazioni › Accessi."),
            () =>
            {
                Navigate("settings");
                ((SettingsPage)Open("settings")).ShowAccesses();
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
            Toast.Show("ChipOrange", "Orange", "\uEA8F", L.F($"{alerts.Count} promemoria"),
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
                Toast.Show("Chip" + tone, tone, "\uEA8F", title, text, () => ShowOccurrence(occurrence), sticky: true, more:
                [
                    new ToastAction(L.T("Fatto"), () => _ws.MarkDone(occurrence)),
                    new ToastAction(L.T("Rimanda di 10 minuti"), () => _ws.Snooze(occurrence, DateTime.Now.AddMinutes(10))),
                    new ToastAction(L.T("Rimanda di un'ora"), () => _ws.Snooze(occurrence, DateTime.Now.AddHours(1))),
                    new ToastAction(L.T("Rimanda a domani alle 9"), () => _ws.Snooze(occurrence, DateTime.Today.AddDays(1).AddHours(9)))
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
            _ws.Say(greeting);
            Fx.Hop(BrandLogo);
        }

        // una volta al giorno: dopo uno sblocco, o fatta una delle cose, torna solo con qualcosa di nuovo
        if (summary.Today.Count == 0 && summary.Overdue.Count == 0 && summary.Certificates.Count == 0
            || !_summaryGate.Pass(summary, today))
        {
            return;
        }

        string tone = summary.Overdue.Count > 0 ? "Red" : "Orange";

        // un attimo dopo l'apertura: prima la finestra (o lo sblocco), poi il riepilogo
        DispatcherTimer later = new() { Interval = TimeSpan.FromSeconds(1.2) };
        later.Tick += (_, _) =>
        {
            later.Stop();

            if (_ws.IsLocked)
            {
                return;
            }

            // un clic apre il riepilogo: cosa chiede attenzione, con Apri, Crea intervento e Rimanda
            Toast.Show("Chip" + tone, tone, "\uE787", AgendaText.SummaryTitle(summary), AgendaText.SummaryText(summary, today),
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

    private void OnMenuVault(object sender, RoutedEventArgs e)
    {
        AccountMenu.IsOpen = false;
        OpenVault();
    }

    private void OnMenuExit(object sender, RoutedEventArgs e)
    {
        AccountMenu.IsOpen = false;
        OnClose(sender, e);
    }

    /// <summary>La cassaforte e' una scheda delle Impostazioni.</summary>
    private VaultPage OpenVault()
    {
        Navigate("settings");
        var settings = (SettingsPage)Open("settings");
        settings.ShowVault();
        return settings.Vault;
    }

    /// <summary>La pagina gia' creata per quella chiave (null se non e' ancora stata aperta).</summary>
    private FrameworkElement? Page(string key) => _cache.GetValueOrDefault(key);

    private void ShowLock()
    {
        // una finestra aperta sopra (le versioni di una pagina, un'importazione) mostra testo della
        // nota: col blocco automatico resterebbe li', leggibile, davanti alla schermata di blocco
        foreach (Window open in OwnedWindows.OfType<Window>().ToArray())
        {
            open.Close();
        }

        (Page("map") as MapPage)?.Forget();
        (Page("calendar") as CalendarPage)?.Forget();
        Badge(BadgeCalendar, BadgeCalendarText, 0);
        Toast.Clear();
        AccountMenu.IsOpen = false;

        // affacciata non resta: a nota riaperta la si ritrova nascosta com'era
        if (_side == Side.Peek)
        {
            SetSide(Side.Hidden, animate: false);
        }

        Lock.Present();
        ShowVault();
        ShowSaved();
    }

    private void ShowVault()
    {
        bool open = _ws.Vault.IsOpen;
        string state = DuckNote.Notes.Status.VaultWords.Of(VaultSession.Exists, open);
        LockGlyph.Text = _ws.Vault.IsOpen || _ws.IsLocked ? "\uE72E" : "\uE785";
        LockGlyph.SetResourceReference(TextBlock.ForegroundProperty, _ws.Vault.IsOpen ? "Orange" : "LabelSecondary");
        BtnLock.ToolTip = state + (open ? L.T(" · Blocca (Ctrl+L) o esci") : L.T(" · Proteggi con password o esci"));
        System.Windows.Automation.AutomationProperties.SetName(BtnLock, L.F($"Cassaforte e uscita · {state}"));
        ContentArea.IsEnabled = Sidebar.IsEnabled = !_ws.IsLocked;
        Brand.Visibility = NavMenu.Visibility = BtnPalette.Visibility = BtnLock.Visibility = BtnSidebar.Visibility = BtnSettings.Visibility =
            _ws.IsLocked ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowHosts()
    {
        // sulla voce Rete gli host spenti; quelli che rispondono si leggono nel suo suggerimento
        Badge(BadgeDown, BadgeDownText, _ws.Session.DownCount);
        ShowNetworkTip();
    }

    /// <summary>La scheda in fondo alla sidebar: monitoraggio a riposo, oppure la scansione in corso.</summary>
    public void ShowMonitor()
    {
        var session = _ws.Session;

        // Solo appunti: la barra resta per scrivere, il riquadro torna solo con un'analisi chiesta a mano
        bool shown = session.IsRunning || _ws.IsLocked || _ws.Settings.WorkMode != DuckNote.Notes.Settings.WorkModes.Notes;
        Fx.Reveal(StatusCard, shown);
        ShowScan(session.IsRunning ? session.Progress : null);

        if (!shown)
        {
            return;
        }

        // gli host di un gruppo spento non si controllano, e non si contano
        (int all, int up, int down, _) = Scanning.GroupViews.Followed(session.Rows, _ws.Groups);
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
        StatusCard.Show(face.ShowsStop ? face with { Tip = session.Message } : face, _ws.NextCheck, Math.Max(10, _ws.Settings.MonitorIntervalSec), session.Progress);
    }

    private void Announce(Scanning.ScanEnd end, string message)
    {
        if (end == Scanning.ScanEnd.Failed)
        {
            Toast.Error(L.T("Analisi non riuscita"), message, () => Navigate("network"), tab: L.T("Rete"));
        }
        else if (end == Scanning.ScanEnd.Stopped)
        {
            Toast.Info(L.T("Analisi fermata"), message, () => Navigate("network"), tab: L.T("Rete"));
        }
        else
        {
            Toast.Success(L.T("Analisi finita"), message, () => Navigate("network"), tab: L.T("Rete"));
        }
    }

    private void OnShortcut(object sender, KeyEventArgs e)
    {
        _ws.Activity();
        StatusOnKey(e);

        if (e.Key == Key.L && Keyboard.Modifiers == ModifierKeys.Control && _ws.Vault.IsOpen)
        {
            _lastShortcut = ("lock", DateTime.UtcNow);
            LockNow();
            e.Handled = true;
            return;
        }

        if (_ws.IsLocked)
        {
            return;
        }

        // F11: la modalita' scrittura (di nuovo: come prima)
        if (e.Key == Key.F11 && Keyboard.Modifiers == ModifierKeys.None)
        {
            ToggleWriting();
            e.Handled = true;
            return;
        }

        // Ctrl+P: la palette dei comandi; Alt+←: dove si era prima dell'ultimo salto dalla palette
        if (e.Key == Key.P && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _lastShortcut = ("palette", DateTime.UtcNow);
            OpenPalette();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.System && e.SystemKey == Key.Left && Keyboard.Modifiers == ModifierKeys.Alt && _beforeJump is not null)
        {
            _lastShortcut = ("back", DateTime.UtcNow);
            GoBack();
            e.Handled = true;
            return;
        }

        // Ctrl+S salva subito (e riprova, se l'ultima scrittura non era andata)
        if (e.Key == Key.S && Keyboard.Modifiers == ModifierKeys.Control)
        {
            _lastShortcut = ("save", DateTime.UtcNow);
            _ws.SaveNow();
            e.Handled = true;
            return;
        }

        // la sidebar: F9, oppure Ctrl+\ come negli editor (il tasto accanto all'1 sulla tastiera italiana)
        if ((e.Key == Key.F9 && Keyboard.Modifiers == ModifierKeys.None) || (e.Key == Key.Oem5 && Keyboard.Modifiers == ModifierKeys.Control))
        {
            _lastShortcut = ("sidebar", DateTime.UtcNow);
            ToggleSidebar();
            e.Handled = true;
            return;
        }

        // nelle Impostazioni si cerca un'impostazione, altrove nel foglio
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && _current == "settings" && Page("settings") is SettingsPage settings)
        {
            settings.Find();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && Page("notes") is NotesPage notes)
        {
            if (_current != "notes") Navigate("notes");
            e.Handled = notes.HandleShortcut(e);
            return;
        }

        if (Page("notes") is NotesPage open && PageHost.Content == open)
        {
            e.Handled = open.HandleShortcut(e);
        }
    }

    /// <summary>Le papere si fermano mentre si scrive, e ripartono poco dopo.</summary>
    public void RestDucks()
    {
        if (!_ws.Settings.DuckBackground)
        {
            return;
        }

        DucksAnimate = false;
        _duckRest.Stop();
        _duckRest.Start();
    }

    public void RebuildDucks()
    {
        _flock.Configure(_ws.Settings.DuckBackground, _ws.Settings.DuckCount, _ws.Settings.DuckOpacity / 100.0);
        DucksAnimate = DucksWanted;
    }

    /// <summary>
    /// Le papere si muovono solo se la finestra e' quella in uso, se Windows non chiede meno
    /// movimento, e se c'e' una scheda grafica a disegnarle: in desktop remoto o in una macchina
    /// virtuale (livello 0) il disegno lo fa il processore, e restano ferme.
    /// </summary>
    private bool DucksWanted => _ws.Settings.DuckBackground && !_shutDown && !Motion.Still && RenderCapability.Tier >> 16 > 0 && Ambient.IsInUse(this);
}
