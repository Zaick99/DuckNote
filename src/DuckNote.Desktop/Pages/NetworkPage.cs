using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia;
using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DuckNote.App.Scanning;
using DuckNote.Desktop.Ui;
using DuckNote.Desktop.Views;
using DuckNote.Notes.Groups;
using DuckNote.Notes.Status;
using DuckNote.Notes.Hosts;
using DuckNote.Notes.Scanning;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// La rete, come nella versione WPF: comandi in una riga, filtri con i conteggi dentro, la
/// tabella a sinistra e la scheda dell'host scelto a destra. Scorrono solo la tabella e la
/// scheda, ognuna nella sua card.
/// </summary>
public sealed partial class NetworkPage : UserControl, IDuckPage
{
    private static readonly string[] CsvHeader =
        [L.T("Indirizzo"), L.T("Stato"), L.T("Nome"), "NetBIOS", "mDNS", "MAC", L.T("Produttore"), L.T("Risposta"), "TTL", L.T("Sistema"), L.T("Tipo"), L.T("Porte aperte"), L.T("Servizi"), L.T("Titolo web"), L.T("Ultima verifica")];

    /// <summary>Il filtro per gruppo: tutti gli host, o quelli fuori dalla nota e dai gruppi.</summary>
    private const string AllGroups = GroupViews.All;
    private const string NoGroup = GroupViews.Found;

    private readonly Workspace _ws;

    /// <summary>
    /// Le righe mostrate: un elenco tutto della tabella, rifatto dai filtri a ogni aggiornamento
    /// (al passo di _refresh), con le stesse righe della sessione.
    /// </summary>
    private readonly ObservableCollection<HostRow> _visible = [];

    // le righe gia' viste e quelle appena trovate da un'analisi in corso (entrano scivolando)
    private readonly HashSet<HostRow> _known = [];
    private readonly HashSet<HostRow> _fresh = [];
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private HostQuery _query = HostQuery.Parse(null);
    private HostRow? _shown;

    private readonly TextBlock _summary = Caption(string.Empty);
    private readonly TextBox _range;
    // un pulsante solo per l'analisi: Analizza, e Ferma mentre e' in corso
    private readonly Button _scan;
    private readonly Glyph _scanIcon = Icon("play", 11);
    private readonly TextBlock _scanText = new() { Text = L.T("Analizza intervallo"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _note;
    private readonly Glyph _noteIcon = Icon("check", 11);
    private readonly TextBlock _noteText = new() { Text = L.T("Controlla la nota"), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _export;

    private readonly RadioButton _all;
    private readonly RadioButton _up;
    private readonly RadioButton _down;
    private readonly RadioButton _wait;
    // il filtro di stato scelto: lo tiene questo campo, non i pulsanti (vedi StateSegment)
    private HostState _state = HostState.All;
    private string _group = AllGroups;

    // la scheda dell'host: accanto alla tabella se c'e' posto, altrimenti sopra, a destra, come
    // la scheda di un apparato sulla mappa (e allora c'e' solo quando un host e' scelto)
    private Grid _pageGrid = null!;
    private Border _hostCard = null!;
    private bool _docked = true;
    private bool _forMenu;
    private bool _filling;

    private WorkspaceLayout.NetworkFit? _fit;
    private Control _groupsPanel = null!;
    private Border _tableCard = null!;
    private Button _groupsButton = null!;
    private Button _back = null!;
    private readonly TextBox _filter;
    private readonly Button _hidden;
    private readonly TextBlock _hiddenText = new() { Text = L.T("Messi da parte") };

    private readonly DataGrid _table;
    private readonly DataGridCollectionView _rows;

    /// <summary>L'ultimo clic era con Maiusc, Ctrl o ⌘.</summary>
    private bool _many;
    private readonly StackPanel _empty;
    private readonly TextBlock _emptyTitle;
    private readonly TextBlock _emptyText;
    private readonly TextBlock _footer = Caption(string.Empty);

    private readonly StackPanel _cardEmpty;
    private readonly Grid _card;
    private readonly Halo _cardHalo = new();
    private readonly Grid _cardActions;
    private readonly ScrollViewer _cardScroll;
    private DateTime _picked;
    private readonly TextBlock _cardTitle;
    private readonly TextBlock _cardSub;
    private readonly Border _cardChip;
    private readonly TextBlock _cardStatus = new() { FontSize = 10.5, FontWeight = FontWeight.SemiBold };
    private readonly StackPanel _cardBody = new() { Margin = new Thickness(16, 0, 16, 14) };

    // i comandi della scheda: ricontrollare, aprire (web, condivisioni, terminale), promemoria, altro
    private readonly Button _cardCheck;
    private readonly Button _cardOpen;
    private readonly Button _cardRemind;
    private readonly Button _cardMore;

    /// <summary>"Aggiungi un promemoria" su un host: una voce nuova del calendario legata a lui.</summary>
    public event Action<object>? ReminderWanted;

    /// <summary>«Apri intervento» su un host: il foglio da modello nella nota, legato a lui.</summary>
    public event Action<DuckNote.Notes.Calendar.AgendaLink>? InterventionWanted;

    /// <summary>"Mostra sulla mappa": l'host com'e' scritto sull'apparato della mappa.</summary>
    public event Action<string>? MapWanted;

    public NetworkPage(Workspace ws)
    {
        _ws = ws;

        // ------------------------------------------------------------ comandi
        _range = new TextBox
        {
            Height = 34,
            Classes = { "lit" },
            FontFamily = Mono,
            FontSize = 12.5,
            PlaceholderText = L.T("Intervallo o CIDR"),
            Text = ws.Settings.LastRange
        };
        Avalonia.Automation.AutomationProperties.SetName(_range, L.T("Intervallo di rete"));
        ToolTip.SetTip(_range, L.T("CIDR, da-a, .1-254 oppure più indirizzi separati da virgole"));
        _range.KeyDown += OnRangeKey;

        _scan = Labelled("Primary", _scanIcon, _scanText, L.T("Analizza l'intervallo scritto a sinistra (Invio)"));
        _scan.Click += async (_, _) =>
        {
            if (_ws.Session.IsRunning)
            {
                _ws.Session.Stop();
            }
            else
            {
                await OnScanRange();
            }
        };
        _note = Labelled("Soft", _noteIcon, _noteText, L.T("Controlla adesso gli indirizzi scritti nella nota e sulle sue mappe"));
        _note.Click += async (_, _) => await _ws.ScanGroup(CheckTarget());

        // portare fuori gli host mostrati: nella nota come tabella, o in un file
        _export = new Button
        {
            Theme = Themes.Of("Quiet"),
            Height = 34,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { Icon("export", 12), _exportText, Icon("down", 9) } }
        };
        ToolTip.SetTip(_export, L.T("Gli host mostrati: come tabella nella nota, o in un file CSV"));
        _export.Click += (_, _) => OnExportMenu();

        TextBlock title = new() { Text = L.T("Rete"), FontSize = 21, FontWeight = FontWeight.Bold };
        title.Bind(TextBlock.ForegroundProperty, title.GetResourceObservable("Label"));

        _filter = new TextBox { Height = 34, Classes = { "lit" }, PlaceholderText = L.T("Cerca host") };
        Avalonia.Automation.AutomationProperties.SetName(_filter, L.T("Cerca host"));
        ToolTip.SetTip(_filter, L.T("Testo libero, oppure per campo: ip: nome: mac: porta: os: tipo: produttore: gruppo: web: nota: stato:"));
        _filter.TextChanged += (_, _) => OnFilter();

        _hidden = new Button
        {
            Theme = Themes.Of("Quiet"),
            Height = 34,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7, Children = { Icon("hide", 11), _hiddenText } }
        };
        ToolTip.SetTip(_hidden, L.T("Gli host che non entrano in nessuna scansione"));
        _hidden.Click += (_, _) => OnHiddenMenu();

        // a pagina stretta i gruppi stanno in un menu: il loro pulsante apre la stessa colonna
        _groupsButton = new Button
        {
            Theme = Themes.Of("Quiet"),
            Height = 34,
            Margin = new Thickness(0, 0, 10, 0),
            IsVisible = false,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Icon("group", 12), new TextBlock { Text = L.T("Gruppi"), VerticalAlignment = VerticalAlignment.Center }, Icon("down", 9) } }
        };
        ToolTip.SetTip(_groupsButton, L.T("I gruppi, coi loro interruttori del monitoraggio"));
        Avalonia.Automation.AutomationProperties.SetName(_groupsButton, L.T("Gruppi"));

        _all = StateSegment(HostState.All, _countAll, true);
        _up = StateSegment(HostState.Up, _countUp);
        _down = StateSegment(HostState.Down, _countDown);
        _wait = StateSegment(HostState.Wait, _countWait);
        BuildBar(title);

        // ------------------------------------------------------------ tabella
        _table = HostTable();
        _rows = new DataGridCollectionView(_visible);
        _table.ItemsSource = _rows;
        // ordinata per un'altra colonna, si guarda dall'inizio
        _table.Sorting += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (SortedRows().FirstOrDefault() is { } top)
            {
                _table.ScrollIntoView(top, null);
            }
        }, DispatcherPriority.Background);
        _table.LoadingRow += OnLoadingRow;
        _table.SelectionChanged += (_, _) => Picking();
        _table.AddHandler(PointerPressedEvent, OnTablePress, RoutingStrategies.Tunnel);
        _table.ContextMenu = RowMenu();

        _emptyTitle = new TextBlock { Text = L.T("Nessun host da mostrare"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        _emptyTitle.Classes.Add("sub");
        _emptyText = new TextBlock { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        _emptyText.Classes.Add("muted");
        _empty = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 380,
            IsHitTestVisible = false,
            Children = { Art.Picture("art/empty_hosts.png", 120), _emptyTitle, _emptyText }
        };

        Border footer = new()
        {
            BorderThickness = new Thickness(0, 1, 0, 0),
            Padding = new Thickness(14, 8),
            Child = Trimmed(_footer, default)
        };
        footer.Bind(Border.BorderBrushProperty, footer.GetResourceObservable("SeparatorSoft"));

        Grid tableArea = new() { RowDefinitions = new RowDefinitions("*,Auto") };
        tableArea.Children.Add(_table);
        tableArea.Children.Add(_empty);
        tableArea.Children.Add(Row(footer, 1));

        Border tableCard = new() { Child = tableArea, ClipToBounds = true };
        tableCard.Classes.Add("card");
        _tableCard = tableCard;

        // ------------------------------------------------------------ scheda dell'host
        TextBlock pick = new() { Text = L.T("Scegli un host"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0) };
        pick.Classes.Add("sub");
        TextBlock pickText = new()
        {
            Text = L.T("Qui compare tutto quello che la scansione ha raccolto: nomi, MAC e produttore, servizi, certificato, SNMP."),
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 4, 0, 0)
        };
        pickText.Classes.Add("muted");
        _cardEmpty = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(24),
            Children = { Art.Picture("art/hosts.png", 96), pick, pickText }
        };

        _cardTitle = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        _cardTitle.Classes.Add("sub");
        _cardSub = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, FontFamily = Mono };
        _cardSub.Classes.Add("caption");
        _cardChip = new Border { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 6, 0, 0), Padding = new Thickness(8, 1), CornerRadius = new CornerRadius(9), Child = _cardStatus };

        Border dotWell = new() { Width = 44, Height = 44, CornerRadius = new CornerRadius(22), VerticalAlignment = VerticalAlignment.Center, Child = _cardHalo };
        dotWell.Bind(Border.BackgroundProperty, dotWell.GetResourceObservable("BgFieldAlt"));

        Button close = new() { Theme = Themes.Of("Tool"), Width = 26, Height = 26, MinWidth = 26, Content = Icon("close", 11), VerticalAlignment = VerticalAlignment.Top };
        ToolTip.SetTip(close, L.T("Chiudi la scheda (Esc)"));
        close.Click += (_, _) => CloseCard();

        Grid head = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        head.Children.Add(dotWell);
        head.Children.Add(Cell(new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _cardTitle, _cardSub, _cardChip } }, 1));
        head.Children.Add(Cell(close, 2));

        _cardCheck = CardButton("refresh", L.T("Ricontrolla"), L.T("Analizza di nuovo questo host, per intero"));
        _cardCheck.Click += async (_, _) =>
        {
            if (_shown is { } row)
            {
                await _ws.Analyse(Target(row));
            }
        };
        _cardOpen = CardButton("open", L.T("Apri"), L.T("Le pagine web, le condivisioni e il terminale di questo host"), chevron: true);
        _cardOpen.Click += (_, _) => OnOpenMenu(_cardOpen);
        _cardRemind = CardButton("bell", null, L.T("Aggiungi un promemoria su questo host"));
        _cardRemind.Click += (_, _) =>
        {
            if (_shown is { } row)
            {
                ReminderWanted?.Invoke(Reminder(row));
            }
        };
        _cardMore = CardButton("more", null, L.T("Altro: copia l'indirizzo, mostralo sulla mappa, mettilo da parte"));
        _cardMore.Click += (_, _) => OnMoreMenu(_cardMore);

        Grid actions = new() { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto"), Margin = new Thickness(0, 12, 0, 0) };
        _cardActions = actions;
        actions.Children.Add(_cardCheck);
        actions.Children.Add(Cell(_cardOpen, 1, new Thickness(6, 0, 0, 0)));
        actions.Children.Add(Cell(_cardRemind, 3));
        actions.Children.Add(Cell(_cardMore, 4, new Thickness(6, 0, 0, 0)));

        _back = new Button
        {
            Theme = Themes.Of("Quiet"),
            Height = 28,
            Margin = new Thickness(-6, -4, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            IsVisible = false,
            Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Icon("left", 11), new TextBlock { Text = L.T("Torna ai risultati"), VerticalAlignment = VerticalAlignment.Center } } }
        };
        ToolTip.SetTip(_back, L.T("Torna alla tabella, sulla stessa riga (Esc)"));
        _back.Click += (_, _) => BackToResults();

        Border headBar = new() { Padding = new Thickness(16, 14), BorderThickness = new Thickness(0, 0, 0, 1), Child = new StackPanel { Children = { _back, head, actions } } };
        headBar.Bind(Border.BorderBrushProperty, headBar.GetResourceObservable("SeparatorSoft"));

        _card = new Grid { RowDefinitions = new RowDefinitions("Auto,*"), IsVisible = false };
        _card.Children.Add(headBar);
        _cardScroll = new ScrollViewer { Content = _cardBody, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _card.Children.Add(Row(_cardScroll, 1));

        _hostCard = new Border { Child = new Grid { Children = { _cardEmpty, _card } }, ClipToBounds = true };
        _hostCard.Classes.Add("card");

        // ------------------------------------------------------------ pagina
        // a sinistra i gruppi, al centro la tabella, a destra la scheda dell'host
        Grid page = new()
        {
            Margin = new Thickness(20, 14, 20, 14),
            // quattro righe per i comandi (due quando c'e' posto), poi il corpo: BarRow e BodyRow
            RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,*"),
            ColumnDefinitions = new ColumnDefinitions("250,14,*,14,340")
        };
        _pageGrid = page;
        page.Children.AddRange([_head, _top, _find, _second]);
        Control groupsPanel = GroupsPanel();
        _groupsPanel = groupsPanel;
        _groupsButton.Click += (_, _) => OpenGroups();
        Grid.SetRow(groupsPanel, BodyRow);
        page.Children.Add(groupsPanel);
        Grid.SetRow(tableCard, BodyRow);
        Grid.SetColumn(tableCard, 2);
        page.Children.Add(tableCard);
        Grid.SetRow(_hostCard, BodyRow);
        Grid.SetColumn(_hostCard, 4);
        page.Children.Add(_hostCard);
        Content = page;
        page.SizeChanged += (_, e) => Dock(e.NewSize.Width);

        // Esc dalla scheda: torna ai risultati (o chiude la scheda accanto alla tabella)
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Escape || _shown is null || e.Handled)
            {
                return;
            }

            if (_docked)
            {
                CloseCard();
            }
            else
            {
                BackToResults();
            }

            e.Handled = true;
        }, RoutingStrategies.Bubble);

        // durante una scansione arrivano decine di esiti al secondo: la tabella si rinfresca a
        // passo d'uomo, non a ogni risultato
        _refresh.Tick += (_, _) =>
        {
            _refresh.Stop();
            ShowSession();
        };

        ws.Session.PropertyChanged += (_, _) => Later();
        ws.HostsChanged += Later;
        // l'intervallo sta con le impostazioni riservate: al blocco esce anche dal campo, e quando la
        // cassaforte si apre torna (la pagina nasce prima, e lo leggeva vuoto)
        ws.NoteReplaced += () =>
        {
            if (ws.IsLocked || string.IsNullOrEmpty(_range.Text))
            {
                _range.Text = ws.IsLocked ? string.Empty : ws.Settings.LastRange;
            }
        };
        ws.GroupsChanged += OnGroupsChanged;
        ShowGroup();
        ShowSession(force: true);
    }

    private void OnGroupsChanged()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(OnGroupsChanged);
            return;
        }

        ShowGroup();
        Later();
    }

    private void Later()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(Later);
            return;
        }

        if (!_refresh.IsEnabled)
        {
            _refresh.Start();
        }
    }

    public void OnShown()
    {
        // le righe che ci sono adesso entrano in cascata; quelle che arriveranno, una per volta
        _known.Clear();
        _known.UnionWith(_ws.Session.Rows);
        _fresh.Clear();
        ShowSession(force: true);
        _range.Focus();
        Dispatcher.UIThread.Post(() => Motion.Cascade(
            _table.GetVisualDescendants().OfType<DataGridRow>().Where(row => row.IsVisible).OrderBy(row => row.Bounds.Top).Cast<Control>(),
            start: 60), DispatcherPriority.Background);
    }

    /// <summary>Una riga che il DataGrid prepara: se e' un host appena trovato, entra scivolando.</summary>
    private void OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is HostRow row && _fresh.Remove(row))
        {
            Motion.Arrive(e.Row);
        }
    }

    public void OnHidden()
    {
    }

    /// <summary>Apre la scheda di un host (chiesta dalla nota o dall'elenco host).</summary>
    public void Reveal(string host)
    {
        if (_ws.Session.Find(host) is not { } row)
        {
            _ws.Say(L.F($"Di {host} non c'è ancora nulla da mostrare."));
            return;
        }

        if (!_visible.Contains(row))
        {
            _filter.Text = string.Empty;
            _group = AllGroups;
            ShowGroup();
            _all.IsChecked = true;
            _query = HostQuery.Parse(null);
            Fill();
        }

        _table.SelectedItem = row;
        _table.ScrollIntoView(row, null);
        Show(row);
    }

    private bool Wanted(HostRow row) => GroupViews.Matches(_state, row) && InGroup(row) && _query.Matches(row.Facts());

    private bool InGroup(HostRow row) => GroupViews.InGroup(_group, row, _ws.Groups);

    /// <summary>
    /// Allinea le righe mostrate ai filtri toccando solo quelle che cambiano: via chi non c'entra
    /// piu', dentro i nuovi al loro posto. Se l'ordine e' cambiato l'elenco si rifa' da capo,
    /// tenendo la riga scelta.
    /// </summary>
    private void Fill()
    {
        // togliendo la riga scelta la tabella ne sceglierebbe un'altra da sola, e ne aprirebbe la
        // scheda: la scelta si rimette (o si toglie) qui, dopo
        List<HostRow> picked = [.. _table.SelectedItems.OfType<HostRow>()];
        _filling = true;

        try
        {
            // con un ordine scelto chi rientra va al suo posto, e non in fondo
            if (Align() && _rows.SortDescriptions.Count > 0)
            {
                _rows.Refresh();
            }

            HashSet<HostRow> still = [.. _visible];
            picked.RemoveAll(row => !still.Contains(row));

            if (!_table.SelectedItems.OfType<HostRow>().ToHashSet().SetEquals(picked))
            {
                _table.SelectedItem = null;

                foreach (HostRow row in picked)
                {
                    _table.SelectedItems.Add(row);
                }
            }
        }
        finally
        {
            _filling = false;
        }

        // la scheda di un host che filtri e ricerca nascondono si chiude, non passa a un altro
        if (_shown is not null && picked.Count == 0 && !_visible.Contains(_shown))
        {
            Show(null);
        }
    }

    /// <summary>Le righe dei filtri; vero se ne e' entrata almeno una.</summary>
    private bool Align()
    {
        bool entered = false;
        List<HostRow> wanted = [.. _ws.Session.Rows.Where(Wanted)];
        HashSet<HostRow> keep = [.. wanted];

        // durante un'analisi gli host appena trovati entrano scivolando (OnLoadingRow)
        bool scanning = _ws.Session.IsRunning && IsVisible;

        foreach (HostRow row in wanted)
        {
            if (_known.Add(row) && scanning)
            {
                _fresh.Add(row);
            }
        }

        for (int i = _visible.Count - 1; i >= 0; i--)
        {
            if (!keep.Contains(_visible[i]))
            {
                _visible.RemoveAt(i);
            }
        }

        HashSet<HostRow> shown = [.. _visible];

        for (int i = 0; i < wanted.Count; i++)
        {
            if (i < _visible.Count && ReferenceEquals(_visible[i], wanted[i]))
            {
                continue;
            }

            if (shown.Contains(wanted[i]))
            {
                _visible.Clear();

                foreach (HostRow row in wanted)
                {
                    _visible.Add(row);
                }

                return true;
            }

            _visible.Insert(i, wanted[i]);
            shown.Add(wanted[i]);
            entered = true;
        }

        return entered;
    }

    private void ShowSession(bool force = false)
    {
        // una pagina che non si vede non si aggiorna: lo fa OnShown quando torna in primo piano
        if (!force && !IsVisible)
        {
            return;
        }

        ScanSession session = _ws.Session;
        CultureInfo culture = CultureInfo.CurrentCulture;

        // i numeri dei filtri contano dentro il gruppo scelto e la ricerca: sono le righe che mostrano
        (int all, int up, int down, int wait) = GroupViews.Count(session.Rows.Where(row => InGroup(row) && _query.Matches(row.Facts())));
        _countAll.Show(all, _turning);
        _countUp.Show(up, _turning);
        _countDown.Show(down, _turning);
        _countWait.Show(wait, _turning);
        _hiddenText.Text = session.Hidden.Count == 0 ? L.T("Messi da parte") : L.F(culture, $"Messi da parte ({session.Hidden.Count})");

        Avalonia.Automation.AutomationProperties.SetName(_hidden, _hiddenText.Text);
        _summary.Text = GroupViews.Summary(session.Rows, _ws.Groups);

        bool running = session.IsRunning;
        _scanIcon.Kind = running ? "stop" : "play";
        ShowScanWord();
        ToolTip.SetTip(_scan, running ? L.T("Ferma l'analisi in corso") : L.T("Analizza l'intervallo scritto a sinistra (Invio)"));
        _note.IsEnabled = !running;
        _range.IsEnabled = !running;
        _export.IsEnabled = _visible.Count > 0 || session.Rows.Count > 0;

        Fill();
        FillGroups();

        int shown = _visible.Count;
        Motion.Appear(_empty, shown == 0, 8, 240);
        _emptyTitle.Text = session.Rows.Count == 0 ? L.T("Nessun host da mostrare") : L.T("Nessun host corrisponde ai filtri");
        _emptyText.Text = session.Rows.Count == 0
            ? L.T("Scrivi un intervallo e premi Analizza, oppure scrivi degli indirizzi in una pagina della nota.")
            : L.T("Cambia filtro o ricerca per vederne altri.");

        // l'avanzamento dell'analisi si vede solo nel menu, sulla voce Rete
        string foot = session.IsRunning
            ? L.F(culture, $"{shown} di {session.Rows.Count(InGroup)} mostrati")
            : L.F(culture, $"{shown} di {session.Rows.Count(InGroup)} mostrati · {session.Message}");

        if (_table.SelectedItems.Count > 1)
        {
            foot = L.F(culture, $"{_table.SelectedItems.Count} host scelti · tasto destro per aggiungerli alla nota o copiarne gli indirizzi");
        }

        if (_turning)
        {
            Motion.Reword(_footer, foot);
        }
        else
        {
            _footer.Text = foot;
        }

        if (_shown is not null && !session.Rows.Contains(_shown))
        {
            Show(null);
        }
        else if (_shown is not null)
        {
            FillCard(_shown);
        }
    }

    /// <summary>Accanto all'intervallo basta «Analizza»; le due parole quando il pulsante sta sopra la scheda.</summary>
    private void ShowScanWord() =>
        _scanText.Text = _ws.Session.IsRunning ? L.T("Ferma") : _docked ? L.T("Analizza intervallo") : L.T("Analizza");

    private async Task OnScanRange()
    {
        string range = _range.Text?.Trim() ?? string.Empty;

        if (range.Length == 0)
        {
            Shake(_range);
            _ws.Say(L.T("Indica un intervallo, per esempio 192.168.1.0/24"));
            return;
        }

        await _ws.ScanRange(range);
    }

    private async void OnRangeKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_ws.Session.IsRunning)
        {
            e.Handled = true;
            await OnScanRange();
        }
    }

    private void OnFilter()
    {
        _query = HostQuery.Parse(_filter.Text);
        ShowSession();
    }

    // ------------------------------------------------------------------ scheda

    /// <summary>La scelta e' cambiata: una riga apre la sua scheda; piu' righe si contano in fondo.</summary>
    private void Picking()
    {
        // mentre le righe si allineano ai filtri la tabella sceglie da sola: non conta
        if (_filling)
        {
            return;
        }

        int count = _table.SelectedItems.Count;
        Later();

        // con Maiusc, Ctrl o ⌘ si scelgono piu' righe: dove la scheda prende il posto della
        // tabella non si apre, o la scelta finirebbe li'
        if (_forMenu || count > 1 || (count == 1 && !_docked && _many))
        {
            return;
        }

        Show(_table.SelectedItem as HostRow);
    }

    /// <summary>Le righe scelte, nell'ordine della tabella.</summary>
    private List<HostRow> Picked()
    {
        HashSet<HostRow> chosen = [.. _table.SelectedItems.OfType<HostRow>()];
        return [.. SortedRows().Where(chosen.Contains)];
    }

    private void Show(HostRow? row)
    {
        HostRow? before = _shown;
        bool fresh = !ReferenceEquals(row, before);
        _shown = row;
        Motion.Appear(_cardEmpty, row is null, 8, 240);

        if (row is null)
        {
            Motion.Hide(_card, 8, 150);
            Place();
            return;
        }

        if (fresh)
        {
            Motion.Calm(_card);
        }

        _card.IsVisible = true;
        Place();
        FillCard(row);

        if (fresh)
        {
            _cardScroll.Offset = default;
            Present(first: before is null, down: before is null || _visible.IndexOf(row) >= _visible.IndexOf(before));
        }
    }

    /// <summary>
    /// La scheda di un altro host si presenta: il cerchio dello stato fa uno scatto, il nome e i
    /// comandi scivolano al loro posto e i gruppi salgono uno dopo l'altro; andando in su
    /// nell'elenco scendono. La prima volta arriva da destra tutta la scheda. Con la freccia tenuta
    /// premuta gli host scorrono e basta.
    /// </summary>
    private void Present(bool first, bool down)
    {
        DateTime now = DateTime.UtcNow;
        bool hurry = now - _picked < TimeSpan.FromMilliseconds(200);
        _picked = now;

        if (hurry)
        {
            return;
        }

        int start = 0;

        if (first && _docked)
        {
            Motion.Arrive(_card, 320, 28);
            start = 60;
        }

        _cardHalo.Greet();
        Control[] said = [_cardTitle, _cardSub, _cardChip];

        for (int i = 0; i < said.Length; i++)
        {
            Motion.Arrive(said[i], 300, 14, start + (30 * i));
        }

        Motion.Show(_cardActions, 0, 260, start + 80);

        for (int i = 0; i < Math.Min(7, _cardBody.Children.Count); i++)
        {
            Motion.Show(_cardBody.Children[i], down ? 14 : -14, 320, start + 60 + (40 * i));
        }
    }

    private void FillCard(HostRow row)
    {
        _cardCheck.IsEnabled = !_ws.Session.IsRunning && !_ws.IsLocked;
        _cardOpen.IsVisible = Doors(row).Count > 0;
        _cardRemind.IsEnabled = !_ws.IsLocked;

        _cardTitle.Text = row.Name.Length > 0 ? row.Name : row.IP;
        // l'IP sotto al titolo solo se il titolo e' un nome: due volte lo stesso numero non serve
        _cardSub.Text = string.Join("  ·  ", ((string[])[row.Name.Length > 0 ? row.IP : string.Empty, row.Kind]).Where(part => part.Length > 0));
        _cardSub.IsVisible = _cardSub.Text.Length > 0;
        _cardStatus.Text = row.StatusShown.ToUpperInvariant();
        _cardHalo.Show(row.Tone);
        // spento a meta', come il pallino in tabella: quello che si vede e' dell'altra volta
        _cardHalo.Opacity = row.Presence;
        _cardStatus.Bind(TextBlock.ForegroundProperty, _cardStatus.GetResourceObservable(row.Tone));
        _cardChip.Bind(Border.BackgroundProperty, _cardChip.GetResourceObservable(row.Tone + "Soft"));

        _cardBody.Children.Clear();

        Section(L.T("Identità"),
            (L.T("Indirizzo IP"), row.IP), (L.T("Nella nota come"), row.NoteKey == row.IP ? string.Empty : row.NoteKey),
            (L.T("Nome DNS"), row.Hostname), (L.T("Nome NetBIOS"), row.NetBiosName), (L.T("Nome mDNS"), row.MdnsName),
            (L.T("Gruppo/Dominio"), First(row.Workgroup, row.Domain)), (L.T("Indirizzo MAC"), row.Mac), (L.T("Produttore"), row.Vendor),
            (L.T("Utente"), row.LoggedUser));
        Section(L.T("Raggiungibilità"),
            (L.T("Stato"), row.Status), (L.T("Latenza"), row.RoundTrip), (L.T("Perdita"), row.Loss), ("TTL", row.Ttl),
            (L.T("Ultima volta attivo"), row.LastSeenText), (L.T("Durata analisi"), row.ScanMs > 0 ? $"{row.ScanMs} ms" : string.Empty));
        Section(L.In("storia", "Storia"), [.. StoryLines(row)]);
        Section(L.T("Sistema"),
            (L.T("Stima OS"), row.Os), (L.T("Tipo"), row.Kind), (L.T("Modello"), First(row.Model, row.WmiModel)), (L.T("Riconosciuto da"), row.Evidence),
            (L.T("Sistema (WMI)"), row.WmiOs),
            (L.T("Seriale"), row.WmiSerial), ("CPU", row.WmiCpu), (L.T("Memoria"), row.WmiRam), (L.T("Dischi"), row.WmiDisks), ("Uptime", row.WmiUptime));
        Section(L.T("Servizi"),
            (L.T("Porte aperte"), row.OpenPorts), (L.T("Servizi"), row.Services), (L.T("Servizi mDNS"), row.MdnsServices), (L.T("Condivisioni"), row.Shares), ("RDP", row.RdpInfo));
        Section(L.T("Applicazioni"),
            (L.T("Titolo web"), row.HttpTitle), (L.T("Server HTTP"), row.HttpServer), ("SSH", row.SshBanner), ("FTP", row.FtpBanner),
            ("SMTP", row.SmtpBanner), ("UPnP", string.Join(" / ", ((string[])[row.UpnpDevice, row.UpnpServer]).Where(p => p.Length > 0))));
        Section(L.T("Certificato TLS"), (L.T("Soggetto"), row.TlsSubject), (L.T("Emittente"), row.TlsIssuer), (L.T("Scadenza"), row.TlsExpiry));
        Section("SNMP",
            (L.T("Nome"), row.SnmpName), (L.T("Descrizione"), row.SnmpDescr), (L.T("Posizione"), row.SnmpLocation),
            (L.T("Contatto"), row.SnmpContact), ("Uptime", row.SnmpUptime));

        if (row.Findings.Length > 0)
        {
            SelectableTextBlock text = new() { Text = row.Findings, TextWrapping = TextWrapping.Wrap, FontSize = 12 };
            text.Bind(TextBlock.ForegroundProperty, text.GetResourceObservable("Label"));
            Border note = new() { Margin = new Thickness(0, 14, 0, 0), Padding = new Thickness(12, 10), Child = text };
            note.Classes.Add("well");
            _cardBody.Children.Add(note);
        }

        if (!row.IsChecked)
        {
            TextBlock wait = new() { Text = L.T("Non ancora analizzato: il controllo parte da solo fra poco."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
            wait.Classes.Add("muted");
            _cardBody.Children.Add(wait);
        }
    }

    /// <summary>Da quando e' acceso o spento, quante volte e' caduto, e gli ultimi cambi con l'ora.</summary>
    private static IEnumerable<(string Label, string? Value)> StoryLines(HostRow row)
    {
        DateTime now = DateTime.Now;
        yield return (row.IsStale ? L.T("All'ultimo controllo") : L.In("storia", "Adesso"), row.IsChecked ? HostStory.Summary(row.History, row.IsUp, now) : string.Empty);

        // il primo momento e' quello di adesso, gia' detto
        foreach ((string when, string what) in HostStory.Tell(row.History, now).Skip(1))
        {
            yield return (when, what);
        }
    }

    private void Section(string title, params (string Label, string? Value)[] lines)
    {
        (string Label, string Value)[] shown = [.. lines.Where(line => !string.IsNullOrWhiteSpace(line.Value)).Select(line => (line.Label, line.Value!))];

        if (shown.Length == 0)
        {
            return;
        }

        TextBlock header = new() { Text = title.ToUpperInvariant(), Margin = new Thickness(0, 16, 0, 6) };
        header.Classes.Add("section");
        header.Margin = new Thickness(0, 16, 0, 6);
        // un gruppo e' un pezzo solo: entra tutto insieme (Present)
        StackPanel part = new() { Children = { header } };
        _cardBody.Children.Add(part);

        foreach ((string label, string value) in shown)
        {
            Grid grid = new() { ColumnDefinitions = new ColumnDefinitions("110,*") };

            TextBlock name = new() { Text = label, TextWrapping = TextWrapping.Wrap };
            name.Classes.Add("caption");
            TextBlock content = new() { Text = value, TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
            content.Bind(TextBlock.ForegroundProperty, content.GetResourceObservable("Label"));

            grid.Children.Add(name);
            grid.Children.Add(Cell(content, 1));

            // un clic sul campo copia il suo valore: la riga si accende al passaggio e per un
            // attimo dice «Copiato» al posto del nome
            Border line = new() { Child = grid, Padding = new Thickness(6, 2), Margin = new Thickness(-6, 0, -6, 3), CornerRadius = new CornerRadius(6), Cursor = new Cursor(StandardCursorType.Hand) };
            line.Classes.Add("copyline");
            ToolTip.SetTip(line, L.F($"Clic per copiare: {Short(value, 80)}"));
            line.PointerReleased += async (_, e) =>
            {
                if (e.InitialPressMouseButton == MouseButton.Left)
                {
                    await CopyField(line, name, label, value);
                }
            };
            part.Children.Add(line);
        }
    }

    /// <summary>Il valore di un campo della scheda negli appunti, col segno sulla riga per un attimo.</summary>
    private async Task CopyField(Border line, TextBlock name, string label, string value)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
        {
            return;
        }

        await clipboard.SetTextAsync(value);

        int stamp = (line.Tag is int previous ? previous : 0) + 1;
        line.Tag = stamp;
        name.Text = L.T("Copiato");
        line.Classes.Set("copied", true);

        await Task.Delay(1200);

        // un altro clic nel frattempo ricomincia il conto: lo rimette a posto lui
        if (line.Tag is int last && last == stamp)
        {
            name.Text = label;
            line.Classes.Set("copied", false);
        }
    }

    private static string First(params string[] candidates) => candidates.FirstOrDefault(c => c.Length > 0) ?? string.Empty;

    // ------------------------------------------------------------------ menu, esportazione

    private HostRow? Chosen => _table.SelectedItem as HostRow;

    /// <summary>Il tasto destro sceglie la riga sotto al puntatore, come in Esplora risorse.</summary>
    private void OnTablePress(object? sender, PointerPressedEventArgs e)
    {
        _many = (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Meta)) != 0;

        if (!e.GetCurrentPoint(_table).Properties.IsRightButtonPressed)
        {
            // la riga gia' scelta dopo «Torna ai risultati»: un clic riapre la scheda
            if (!_many && _shown is null && _table.SelectedItems.Count == 1 && _table.SelectedItem is HostRow chosen && e.Source is Visual source
                && source.GetVisualAncestors().OfType<DataGridRow>().FirstOrDefault() is { DataContext: HostRow pressed } && ReferenceEquals(pressed, chosen))
            {
                Dispatcher.UIThread.Post(() => Show(chosen));
            }

            return;
        }

        for (Visual? at = e.Source as Visual; at is not null && !ReferenceEquals(at, _table); at = at.GetVisualParent())
        {
            if (at is DataGridRow { DataContext: HostRow row })
            {
                // su una delle righe scelte il menu vale per tutte: la scelta resta
                if (_table.SelectedItems.Count > 1 && _table.SelectedItems.Contains(row))
                {
                    e.Handled = true;
                    return;
                }

                // la riga e' scelta per il suo menu: dove la scheda prende il posto della tabella
                // non la apre, o il menu perderebbe la riga da sotto
                _forMenu = !_docked;
                _table.SelectedItem = row;
                Dispatcher.UIThread.Post(() => _forMenu = false);
                return;
            }
        }
    }

    private ContextMenu RowMenu()
    {
        ContextMenu menu = new();
        menu.Opening += (_, _) =>
        {
            menu.Items.Clear();
            List<HostRow> picked = Picked();

            if (picked.Count > 1)
            {
                ManyMenu(menu, picked);
                return;
            }

            HostRow? row = Chosen;
            bool any = row is not null;

            menu.Items.Add(MenuEntry(L.T("Analizza di nuovo"), "refresh", "Green", any && !_ws.Session.IsRunning, async () =>
            {
                if (Chosen is { } chosen)
                {
                    await _ws.Analyse(chosen.NoteKey.Length > 0 ? chosen.NoteKey : chosen.IP);
                }
            }));
            if (row is not null)
            {
                foreach (HostDoor door in Doors(row))
                {
                    menu.Items.Add(MenuEntry(L.F($"Apri {door.Label}"), DoorIcon(door), "Blue", true, () => Open(door)));
                }

                if (_ws.MapHostOf(row) is { } onMap)
                {
                    menu.Items.Add(MenuEntry(L.T("Mostra sulla mappa"), "map", "Teal", true, () =>
                    {
                        MapWanted?.Invoke(onMap);
                        return Task.CompletedTask;
                    }));
                }
            }

            menu.Items.Add(MenuEntry(L.T("Copia indirizzo"), "copy", null, any, async () =>
            {
                if (Chosen is { } chosen)
                {
                    await CopyAddress(chosen);
                }
            }));
            menu.Items.Add(MenuEntry(L.T("Aggiungi alla nota"), "note", "Accent", any && !_ws.IsLocked && !_ws.IsDamaged, () =>
            {
                if (Chosen is { } chosen)
                {
                    ToNote([chosen]);
                }

                return Task.CompletedTask;
            }));
            menu.Items.Add(MenuEntry(L.T("Aggiungi un promemoria…"), "bell", "Orange", any && !_ws.IsLocked, () =>
            {
                if (Chosen is { } chosen)
                {
                    ReminderWanted?.Invoke(Reminder(chosen));
                }

                return Task.CompletedTask;
            }));
            menu.Items.Add(MenuEntry(L.T("Apri intervento"), "todo", "Accent", any && !_ws.IsLocked && !_ws.IsDamaged, () =>
            {
                if (Chosen is { } chosen)
                {
                    InterventionWanted?.Invoke(new DuckNote.Notes.Calendar.AgendaLink(
                        DuckNote.Notes.Calendar.AgendaLink.HostKind, chosen.Shown, Name: chosen.Label == chosen.Shown ? string.Empty : chosen.Label));
                }

                return Task.CompletedTask;
            }));
            if (row is not null)
            {
                menu.Items.Add(MenuEntry(L.T("Indirizzi della sua rete…"), "grid", "Blue", !_ws.IsLocked, () =>
                {
                    OpenAddresses(row.IP);
                    return Task.CompletedTask;
                }));
                menu.Items.Add(GroupsMenu(row));
            }

            menu.Items.Add(new Separator());
            menu.Items.Add(MenuEntry(row is null ? L.T("Metti da parte") : L.F($"Metti da parte {row.Shown}"), "hide", "Red", any, () =>
            {
                if (Chosen is { } chosen)
                {
                    _ws.Hide(chosen.NoteKey.Length > 0 ? chosen.NoteKey : chosen.IP);
                }

                return Task.CompletedTask;
            }));

            // chi e' stato messo da parte non e' piu' in tabella: si riprende da qui, col tasto destro
            if (_ws.Session.Hidden.Count > 0)
            {
                MenuItem list = new() { Header = L.T("Host messi da parte"), Icon = MenuIcon("show", "Green") };

                foreach (string host in _ws.Session.Hidden.ToList())
                {
                    MenuItem item = new() { Header = L.F($"Rimetti in lista {host}") };
                    item.Click += (_, _) => _ws.Show(host);
                    list.Items.Add(item);
                }

                menu.Items.Add(list);
            }
        };

        return menu;
    }

    /// <summary>Gli indirizzi di una rete, uno per casella; senza dirla, la piu' popolata.</summary>
    public void OpenAddresses(string? near = null) => _ = AddressDialog.Open(TopLevel.GetTopLevel(this) as Window, _ws, near, Reveal);

    /// <summary>Il tasto destro su piu' righe scelte: quello che ha senso fare a tutte insieme.</summary>
    private void ManyMenu(ContextMenu menu, List<HostRow> picked)
    {
        menu.Items.Add(MenuEntry(L.F($"Aggiungi {picked.Count} host alla nota"), "note", "Accent", !_ws.IsLocked && !_ws.IsDamaged, () =>
        {
            ToNote(picked);
            return Task.CompletedTask;
        }));
        menu.Items.Add(MenuEntry(L.F($"Copia {picked.Count} indirizzi"), "copy", null, true, async () =>
        {
            if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(string.Join(Environment.NewLine, picked.Select(row => row.Address)));
                _ws.Say(L.F($"{picked.Count} indirizzi copiati."));
            }
        }));
        menu.Items.Add(MenuEntry(L.F($"Analizza di nuovo {picked.Count} host"), "refresh", "Green", !_ws.Session.IsRunning,
            () => _ws.Analyse(picked.Select(Target))));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.F($"Metti da parte {picked.Count} host"), "hide", "Red", true, () =>
        {
            foreach (HostRow row in picked)
            {
                _ws.Hide(Target(row));
            }

            return Task.CompletedTask;
        }));
    }

    /// <summary>Il menu degli host messi da parte: uno per riga, un clic li riprende.</summary>
    private void OnHiddenMenu()
    {
        ContextMenu menu = new()
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            PlacementTarget = _hidden
        };

        if (_ws.Session.Hidden.Count == 0)
        {
            menu.Items.Add(new MenuItem { Header = L.T("Nessuno. Si mette da parte col tasto destro, nella nota o qui."), IsEnabled = false });
        }

        foreach (string host in _ws.Session.Hidden.ToList())
        {
            MenuItem item = new() { Header = L.F($"Riprendi {host}") };
            ToolTip.SetTip(item, L.T("Torna ad analizzarlo"));
            item.Click += (_, _) => _ws.Show(host);
            menu.Items.Add(item);
        }

        menu.Open(_hidden);
    }

    /// <summary>
    /// La voce del calendario per un host: legata a lui; se ha un certificato che scade, gia'
    /// pronta come scadenza una settimana prima.
    /// </summary>
    // ------------------------------------------------------------------ i gruppi di un host

    /// <summary>
    /// "Gruppi" per un host: aggiungerlo a un gruppo (una riga in fondo), toglierlo da quelli che
    /// lo nominano, o farne uno nuovo che parte da lui. Chi ci sta per una rete resta li'.
    /// </summary>
    private MenuItem GroupsMenu(HostRow row)
    {
        MenuItem menu = new() { Header = L.T("Gruppi"), Icon = MenuIcon("group", "Accent"), IsEnabled = !_ws.IsLocked };
        GroupHosts groups = _ws.Groups;
        string[] names = [.. row.Names()];

        foreach (ScanGroup group in groups.All)
        {
            string name = Short(group.Name, 34);

            if (!groups.Contains(group, row))
            {
                menu.Items.Add(MenuEntry(L.F($"Aggiungi a «{name}»"), "add", "Green", true, () =>
                {
                    ChangeGroup(ScanGroups.WithTarget(group, Target(row)), L.F($"{row.Shown} aggiunto a «{group.Name}»."));
                    return Task.CompletedTask;
                }));
            }
            else if (ScanGroups.Listed(group, names).Count > 0)
            {
                menu.Items.Add(MenuEntry(L.F($"Togli da «{name}»"), "close", "Red", true, () =>
                {
                    ChangeGroup(ScanGroups.WithoutHost(group, names), L.F($"{row.Shown} tolto da «{group.Name}»."));
                    return Task.CompletedTask;
                }));
            }
            else
            {
                MenuItem covered = new() { Header = L.F($"In «{name}» per la sua rete"), IsEnabled = false, Icon = MenuIcon("check", null) };
                menu.Items.Add(covered);
            }
        }

        if (groups.All.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(MenuEntry(L.T("Nuovo gruppo con questo host…"), "add", "Accent", true, () => EditGroup(null, Target(row))));
        return menu;
    }

    /// <summary>Salva un gruppo cambiato al volo (un host aggiunto o tolto).</summary>
    private void ChangeGroup(ScanGroup next, string message)
    {
        List<ScanGroup> all = [.. _ws.Groups.All];
        int at = all.FindIndex(group => group.Id == next.Id);

        if (at < 0)
        {
            return;
        }

        ScanGroup before = all[at];
        all[at] = next;
        _ws.SaveGroups(all);
        _ws.Say(message);

        // con l'interruttore acceso, quello appena aggiunto al gruppo si analizza subito
        if (next.Monitor && GroupViews.AddedTargets(before, next) is { Count: > 0 } added)
        {
            _ws.ScanSoon(string.Join(',', added));
        }
        ShowGroup();
        ShowSession();
    }

    // ------------------------------------------------------------------ comandi della scheda

    /// <summary>Come si chiama l'host per i comandi: com'e' scritto nella nota, o il suo IP.</summary>
    private static string Target(HostRow row) => row.NoteKey.Length > 0 ? row.NoteKey : row.IP;

    /// <summary>Quello che si apre su questo host, dalle sue porte aperte (sul Mac: Finder, Terminale, browser).</summary>
    private static IReadOnlyList<HostDoor> Doors(HostRow row) => HostDoors.For(row.IP.Length > 0 ? row.IP : row.NoteKey, row.OpenPorts, mac: true);

    private static string DoorIcon(HostDoor door) => door.Kind switch
    {
        "web" => "web",
        "share" => "folder",
        "ssh" => "code",
        _ => "open"
    };

    private async Task Open(HostDoor door)
    {
        bool opened = false;

        try
        {
            if (TopLevel.GetTopLevel(this)?.Launcher is { } launcher)
            {
                opened = await launcher.LaunchUriAsync(new Uri(door.Target));
            }
        }
        catch (Exception problem) when (problem is UriFormatException or InvalidOperationException)
        {
            opened = false;
        }

        _ws.Say(opened ? L.F($"Aperto {door.Label}.") : L.F($"Non si è aperto {door.Label}: nessuna app lo sa aprire."));
    }

    private async Task CopyAddress(HostRow row)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(row.IP.Length > 0 ? row.IP : row.NoteKey);
            _ws.Say(L.F($"{row.Shown} copiato."));
        }
    }

    /// <summary>"Apri" nella scheda: un menu con le porte che l'host ha aperte.</summary>
    private void OnOpenMenu(Control anchor)
    {
        if (_shown is not { } row)
        {
            return;
        }

        ContextMenu menu = new() { Placement = PlacementMode.BottomEdgeAlignedLeft, PlacementTarget = anchor };

        foreach (HostDoor door in Doors(row))
        {
            menu.Items.Add(MenuEntry(door.Label, DoorIcon(door), "Blue", true, () => Open(door)));
        }

        menu.Open(anchor);
    }

    /// <summary>"Altro" nella scheda: copiare l'indirizzo, la mappa, mettere da parte.</summary>
    private void OnMoreMenu(Control anchor)
    {
        if (_shown is not { } row)
        {
            return;
        }

        ContextMenu menu = new() { Placement = PlacementMode.BottomEdgeAlignedRight, PlacementTarget = anchor };
        menu.Items.Add(MenuEntry(L.T("Copia indirizzo"), "copy", null, true, () => CopyAddress(row)));

        // spento e col MAC: si puo' provare ad accenderlo da qui (Wake-on-LAN)
        if (!row.IsUp && DuckNote.Scan.WakeOnLan.ParseMac(row.Mac) is not null)
        {
            menu.Items.Add(MenuEntry(L.T("Accendi (Wake-on-LAN)"), "power", "Green", !_ws.IsLocked, () => _ws.Wake(row.Mac, Target(row), row.Label)));
        }

        if (_ws.MapHostOf(row) is { } onMap)
        {
            menu.Items.Add(MenuEntry(L.T("Mostra sulla mappa"), "map", "Teal", true, () =>
            {
                MapWanted?.Invoke(onMap);
                return Task.CompletedTask;
            }));
        }

        menu.Items.Add(GroupsMenu(row));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuEntry(L.F($"Metti da parte {row.Shown}"), "hide", "Red", true, () =>
        {
            _ws.Hide(Target(row));
            return Task.CompletedTask;
        }));
        menu.Open(anchor);
    }

    /// <summary>"Esporta" nella barra: gli host mostrati nella nota (come tabella) o in un file.</summary>
    private void OnExportMenu()
    {
        ContextMenu menu = new() { Placement = PlacementMode.BottomEdgeAlignedRight, PlacementTarget = _export };
        menu.Items.Add(MenuEntry(L.T("Tabella nella nota"), "table", "Accent", !_ws.IsLocked, () =>
        {
            OnToNote();
            return Task.CompletedTask;
        }));
        menu.Items.Add(MenuEntry(L.T("File CSV…"), "export", null, true, OnExport));
        menu.Open(_export);
    }

    private static Button CardButton(string icon, string? text, string tip, bool chevron = false)
    {
        StackPanel content = new() { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Icon(icon, 12) } };

        if (text is not null)
        {
            content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
        }

        if (chevron)
        {
            content.Children.Add(Icon("down", 8));
        }

        Button button = new()
        {
            Theme = Themes.Of(text is null ? "Tool" : "Soft"),
            Height = 28,
            MinWidth = 28,
            Padding = new Thickness(text is null ? 0 : 10, 0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            Content = content
        };
        ToolTip.SetTip(button, tip);
        return button;
    }

    private static Dictionary<string, object?> Reminder(HostRow row)
    {
        Dictionary<string, object?> seed = new()
        {
            ["kind"] = "event",
            ["link"] = new Dictionary<string, string> { ["kind"] = "host", ["host"] = row.Shown, ["name"] = row.Label == row.Shown ? string.Empty : row.Label }
        };

        if (DuckNote.Notes.Calendar.Agenda.Day(row.TlsExpiry) is { } expires && expires >= DateOnly.FromDateTime(DateTime.Now))
        {
            seed["kind"] = "deadline";
            seed["title"] = L.F($"Rinnovare il certificato di {row.Shown}");
            DateOnly before = expires.AddDays(-7);
            seed["date"] = DuckNote.Notes.Calendar.Agenda.Iso(before >= DateOnly.FromDateTime(DateTime.Now) ? before : expires);
        }

        return seed;
    }

    // ------------------------------------------------------------------ la scheda dell'host

    /// <summary>
    /// Tre misure, dalla larghezza della pagina (non della finestra: la barra laterale conta).
    /// Larga: gruppi, tabella (almeno 560 punti) e scheda dell'host accanto. Media: gruppi e
    /// tabella; la scheda, quando si apre un host, prende il posto della tabella con «Torna ai
    /// risultati» (niente piu' scheda sopra la tabella). Stretta: in piu' i gruppi stanno nel menu
    /// «Gruppi» e l'intervallo con i suoi pulsanti va su una riga sua. Selezione, filtri e
    /// scorrimento della tabella restano: la tabella si nasconde, non si rifa'.
    /// </summary>
    private void Dock(double width)
    {
        WorkspaceLayout.NetworkFit fit = WorkspaceLayout.Network(width);
        Words(!WorkspaceLayout.NetworkIcons(width));

        if (fit == _fit)
        {
            return;
        }

        _fit = fit;
        bool docked = fit == WorkspaceLayout.NetworkFit.Wide;
        bool groups = fit != WorkspaceLayout.NetworkFit.Narrow;
        _docked = docked;

        _pageGrid.ColumnDefinitions[0].Width = new GridLength(groups ? WorkspaceLayout.NetworkGroups : 0);
        _pageGrid.ColumnDefinitions[1].Width = new GridLength(groups ? WorkspaceLayout.NetworkGap : 0);
        _pageGrid.ColumnDefinitions[3].Width = new GridLength(docked ? WorkspaceLayout.NetworkGap : 0);
        _pageGrid.ColumnDefinitions[4].Width = new GridLength(docked ? WorkspaceLayout.NetworkCard : 0);

        // i gruppi: nella colonna, o nel menu «Gruppi»
        if (groups && _groupsPanel.Parent is not Grid)
        {
            (_groupsPanel.Parent as ContentControl)?.SetValue(ContentControl.ContentProperty, null);
            _pageGrid.Children.Add(_groupsPanel);
        }
        else if (!groups && ReferenceEquals(_groupsPanel.Parent, _pageGrid))
        {
            _pageGrid.Children.Remove(_groupsPanel);
        }

        _groupsButton.IsVisible = !groups;

        Grid.SetColumn(_hostCard, docked ? 4 : 2);
        _hostCard.Width = double.NaN;
        _hostCard.HorizontalAlignment = HorizontalAlignment.Stretch;
        _hostCard.Margin = default;
        _hostCard.ZIndex = docked ? 0 : 5;
        _hostCard.BoxShadow = default;
        _back.IsVisible = !docked;

        PlaceBar(fit);
        ShowScanWord();
        Place();
    }

    /// <summary>Dove sta la scheda: accanto alla tabella, o al suo posto quando c'e' un host aperto.</summary>
    private void Place()
    {
        bool view = !_docked && _shown is not null;
        bool was = !_tableCard.IsVisible;
        _hostCard.IsVisible = _docked || _shown is not null;
        _tableCard.IsVisible = !view;

        // una al posto dell'altra: la scheda arriva da destra, la tabella torna da sinistra
        if (view != was)
        {
            Motion.Calm(_hostCard);
            Motion.Calm(_tableCard);
            Motion.Arrive(view ? _hostCard : _tableCard, 320, view ? 36 : -36);
        }

        // la scheda al posto della tabella: il fuoco va con lei (la riga scelta non si vede piu'),
        // cosi' Esc e Tab lavorano nella scheda
        if (view && !was)
        {
            Dispatcher.UIThread.Post(() => _back.Focus(), DispatcherPriority.Input);
        }
    }

    /// <summary>
    /// Dalla scheda alla tabella, sulla stessa riga: la selezione resta, la riga torna in vista e
    /// prende il fuoco (da tastiera si continua da li').
    /// </summary>
    private void BackToResults()
    {
        HostRow? row = _shown;
        _shown = null;
        Motion.Appear(_cardEmpty);
        Motion.Calm(_card);
        _card.IsVisible = false;
        Place();

        if (row is not null)
        {
            _table.ScrollIntoView(row, null);
            Dispatcher.UIThread.Post(() =>
            {
                _table.Focus();

                foreach (DataGridRow shown in _table.GetVisualDescendants().OfType<DataGridRow>())
                {
                    if (ReferenceEquals(shown.DataContext, row))
                    {
                        shown.Focus();
                        break;
                    }
                }
            }, DispatcherPriority.Input);
        }
    }

    /// <summary>I gruppi a pagina stretta: la stessa colonna, in un riquadro sotto il pulsante.</summary>
    private void OpenGroups()
    {
        if (ReferenceEquals(_groupsPanel.Parent, _pageGrid))
        {
            return;
        }

        if (_groupsPanel.Parent is ContentControl holder)
        {
            holder.Content = null;
        }

        Flyout flyout = new()
        {
            Placement = PlacementMode.BottomEdgeAlignedLeft,
            Content = new ContentControl { Width = 270, Height = 360, Content = _groupsPanel }
        };
        flyout.Closed += (_, _) =>
        {
            if (flyout.Content is ContentControl box)
            {
                box.Content = null;
            }
        };
        flyout.ShowAt(_groupsButton);
    }

    private void CloseCard()
    {
        _table.SelectedItem = null;
        Show(null);
    }

    // ------------------------------------------------------------------ gruppi

    /// <summary>Il secondo comando analizza il gruppo scelto (o la nota); le schede dei gruppi si ridisegnano.</summary>
    private void ShowGroup()
    {
        ScanGroup? group = _ws.Groups.Find(_group);

        if (group is null && _group is not (AllGroups or NoGroup or ScanGroups.Note or GroupViews.Mapped))
        {
            _group = AllGroups;
        }

        bool map = _group == GroupViews.Mapped;
        _noteIcon.Kind = map ? "map" : group is null ? "check" : "group";
        Motion.Reword(_noteText, map ? L.T("Controlla la mappa") : group is null ? L.T("Controlla la nota") : L.F($"Controlla «{Short(group.Name, 22)}»"));
        ToolTip.SetTip(_note, map
            ? L.T("Solo gli indirizzi degli apparati sulle mappe della nota")
            : group is null
            ? L.T("Solo gli indirizzi scritti nelle pagine della nota")
            : group.Targets.Count == 0 ? L.T("Il gruppo è vuoto: aggiungi reti o indirizzi con Modifica") : L.F($"Analizza {Short(string.Join(", ", group.Targets), 120)}"));
    }

    /// <summary>Cosa analizza il secondo comando: la mappa, il gruppo scelto o la nota.</summary>
    private string CheckTarget() =>
        _group == GroupViews.Mapped ? GroupViews.Mapped : _ws.Groups.Find(_group)?.Id ?? ScanGroups.Note;

    /// <summary>
    /// Crea (con <paramref name="group"/> null) o modifica un gruppo; il nuovo diventa quello
    /// scelto. <paramref name="start"/>: le righe di un gruppo nuovo (un host della tabella);
    /// senza, l'intervallo scritto in alto.
    /// </summary>
    private async Task EditGroup(ScanGroup? group, string? start = null)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            return;
        }

        List<ScanGroup> all = [.. _ws.Groups.All];
        string suggested = group is null ? start ?? _range.Text?.Trim() ?? string.Empty : string.Empty;
        GroupChoice? choice = await GroupDialog.Ask(owner, group, all, suggested);

        if (choice is null)
        {
            return;
        }

        if (choice.Removed)
        {
            all.RemoveAll(other => other.Id == choice.Group.Id);
            _group = AllGroups;
            _ws.SaveGroups(all);
            _ws.Say(L.F($"Gruppo «{choice.Group.Name}» eliminato: gli host trovati restano in tabella."));
            return;
        }

        int at = all.FindIndex(other => other.Id == choice.Group.Id);

        if (at >= 0)
        {
            all[at] = choice.Group;
        }
        else
        {
            all.Add(choice.Group);
        }

        _group = choice.Group.Id;
        _ws.SaveGroups(all);

        // con l'interruttore acceso un gruppo nuovo (o cambiato, o appena acceso) si analizza subito
        bool scan = GroupViews.ScanAfterSave(group, choice.Group);

        if (scan)
        {
            _ws.ScanSoon(choice.Group.Expression);
        }

        _ws.Say(at >= 0
            ? scan ? L.F($"Gruppo «{choice.Group.Name}» aggiornato: lo analizzo adesso.") : L.F($"Gruppo «{choice.Group.Name}» aggiornato.")
            : scan ? L.F($"Gruppo «{choice.Group.Name}» creato: la prima analisi parte adesso.") : L.F($"Gruppo «{choice.Group.Name}» creato: Analizza lo controlla tutto."));
    }

    private static string Short(string text, int most) => text.Length <= most ? text : text[..(most - 1)] + "…";

    private List<IReadOnlyList<string>> ShownRows() =>
    [
        .. _table.ItemsSource is null ? [] : SortedRows().Select(row => (IReadOnlyList<string>)
        [
            row.IP, row.Status, row.Hostname, row.NetBiosName, row.MdnsName, row.Mac, row.Vendor, row.RoundTrip,
            row.Ttl, row.Os, row.Kind, row.OpenPorts, row.Services, row.HttpTitle, row.LastSeen
        ])
    ];

    /// <summary>Le righe nell'ordine in cui la tabella le mostra (anche ordinate per colonna).</summary>
    private IEnumerable<HostRow> SortedRows() =>
        _table.CollectionView is { } view ? view.OfType<HostRow>() : _visible;

    private async Task OnExport()
    {
        List<IReadOnlyList<string>> rows = ShownRows();

        if (rows.Count == 0)
        {
            _ws.Say(L.T("Niente da esportare: la tabella è vuota."));
            return;
        }

        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanSave: true } storage)
        {
            return;
        }

        if (!await _ws.ConfirmPlainExport(TopLevel.GetTopLevel(this) as Window))
        {
            return;
        }

        IStorageFile? file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = DuckNote.Notes.Settings.ExportNotice.Title(L.T("Esporta gli host"), DuckNote.App.Vault.VaultSession.Exists),
            SuggestedFileName = $"ducknote-host-{DateTime.Now:yyyyMMdd-HHmm}.csv",
            DefaultExtension = "csv",
            FileTypeChoices = [new FilePickerFileType(L.T("CSV (separato da punto e virgola)")) { Patterns = ["*.csv"], AppleUniformTypeIdentifiers = ["public.comma-separated-values-text"] }]
        });

        if (file is null)
        {
            return;
        }

        try
        {
            byte[] bytes = CsvTable.Write(CsvHeader, rows);
            await using (Stream stream = await file.OpenWriteAsync())
            {
                await stream.WriteAsync(bytes);
            }

            Notices.Current?.Success(L.T("Esportazione fatta"), L.F($"{rows.Count} host in ") + DuckNote.Notes.Settings.ExportNotice.Done(file.Name, DuckNote.App.Vault.VaultSession.Exists));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Notices.Current?.Error(L.T("Esportazione non riuscita"), problem.Message);
        }
    }

    private void OnToNote() => ToNote(SortedRows());

    /// <summary>Una tabella con questi host nel foglio aperto, dove sta il cursore.</summary>
    private void ToNote(IEnumerable<HostRow> hosts)
    {
        (IReadOnlyList<string> header, IReadOnlyList<IReadOnlyList<string>> rows) = HostRow.ForNote(hosts);

        if (rows.Count == 0)
        {
            _ws.Say(L.T("Niente da portare nella nota: la tabella è vuota."));
            return;
        }

        _ws.SendTable(header, rows);
    }

    // ------------------------------------------------------------------ la tabella

    private static DataGrid HostTable()
    {
        DataGrid grid = new()
        {
            IsReadOnly = true,
            // Maiusc e ⌘ (Ctrl) scelgono piu' righe: si aggiungono insieme alla nota
            SelectionMode = DataGridSelectionMode.Extended,
            CanUserReorderColumns = false,
            CanUserResizeColumns = true,
            CanUserSortColumns = true,
            GridLinesVisibility = DataGridGridLinesVisibility.Horizontal,
            HeadersVisibility = DataGridHeadersVisibility.Column,
            RowHeight = 34,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            FontSize = 12
        };
        grid.Classes.Add("hosts");

        DataGridTemplateColumn address = new()
        {
            Header = L.T("Indirizzo"),
            Width = new DataGridLength(1.5, DataGridLengthUnitType.Star),
            // ci stanno lo stato, l'indirizzo piu' lungo e le due icone (nella nota, sulla mappa)
            MinWidth = 180,
            SortMemberPath = nameof(HostRow.SortKey),
            CellTemplate = new FuncDataTemplate<HostRow>((_, _) =>
            {
                // davanti all'indirizzo: colore e forma dello stato (pallino attivo, croce spento,
                // triangolo da verificare): si legge anche senza i colori
                Glyph dot = new() { Width = 10, Height = 10, Margin = new Thickness(12, 0, 9, 0), VerticalAlignment = VerticalAlignment.Center };
                dot.Bind(Glyph.KindProperty, new Binding(nameof(HostRow.Mark)));
                dot.Bind(Glyph.ForegroundProperty, new Binding(nameof(HostRow.Tone)) { Converter = TokenBrush.Instance });
                dot.Bind(ToolTip.TipProperty, new Binding(nameof(HostRow.ToneText)));
                // lo stato della volta scorsa, finche' non lo si ricontrolla, si vede a meta'
                dot.Bind(OpacityProperty, new Binding(nameof(HostRow.Presence)));
                dot.Bind(Avalonia.Automation.AutomationProperties.NameProperty, new Binding(nameof(HostRow.ToneText)));

                TextBlock text = new() { FontFamily = Mono, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                text.Bind(TextBlock.TextProperty, new Binding(nameof(HostRow.Address)));

                Glyph note = new() { Kind = "note", Width = 11, Height = 11, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                note.Bind(Glyph.ForegroundProperty, note.GetResourceObservable("AccentRing"));
                // la matita: scritto in un foglio della nota (gli apparati delle mappe stanno nel gruppo Mappa)
                note.Bind(IsVisibleProperty, new Binding(nameof(HostRow.InSheets)));
                ToolTip.SetTip(note, L.T("Scritto nella nota"));

                // il segno della mappa: un apparato disegnato su una mappa della nota
                Glyph map = new() { Kind = "map", Width = 11, Height = 11, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
                map.Bind(Glyph.ForegroundProperty, map.GetResourceObservable("Teal"));
                map.Bind(IsVisibleProperty, new Binding(nameof(HostRow.OnMap)));
                ToolTip.SetTip(map, L.T("Su una mappa della nota"));

                return new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { dot, text, note, map } };
            }, supportsRecycling: true)
        };
        grid.Columns.Add(address);
        grid.Columns.Add(TextColumn(L.T("Nome"), nameof(HostRow.Label), 1.4, 80));
        grid.Columns.Add(TextColumn(L.T("Tipo"), nameof(HostRow.Kind), 0.9, 84));
        grid.Columns.Add(TextColumn(L.T("Risposta"), nameof(HostRow.Answer), 0.9, 108, nameof(HostRow.AverageMs)));
        // a tabella stretta il posto serve ai nomi: il sistema resta nella scheda
        DataGridTextColumn system = TextColumn(L.T("Sistema"), nameof(HostRow.Os), 1.3, 70);
        grid.Columns.Add(system);
        grid.SizeChanged += (_, e) => system.IsVisible = e.NewSize.Width >= WorkspaceLayout.TableWithSystem;
        grid.Columns.Add(TextColumn(L.T("Porte"), nameof(HostRow.OpenPorts), 1.2, 70, nameof(HostRow.PortCount)));
        return grid;
    }

    private static DataGridTextColumn TextColumn(string header, string path, double stars, double min, string? sortBy = null) => new()
    {
        Header = header,
        Binding = new Binding(path),
        Width = new DataGridLength(stars, DataGridLengthUnitType.Star),
        MinWidth = min,
        SortMemberPath = sortBy ?? path,
        FontSize = 12
    };

    // ------------------------------------------------------------------ pezzi

    private static FontFamily Mono =>
        Application.Current?.TryFindResource("Mono", out object? family) == true && family is FontFamily mono ? mono : FontFamily.Default;

    private static TextBlock Caption(string text)
    {
        TextBlock block = new() { Text = text, TextTrimming = TextTrimming.CharacterEllipsis };
        block.Classes.Add("caption");
        return block;
    }

    private static TextBlock Trimmed(TextBlock block, Thickness margin)
    {
        block.Margin = margin;
        block.VerticalAlignment = VerticalAlignment.Center;
        return block;
    }

    private static Glyph Icon(string kind, double size) => new() { Kind = kind, Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center };

    private static Button Labelled(string theme, string icon, string text, string tip) =>
        Labelled(theme, Icon(icon, 11), new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center }, tip);

    private static Button Labelled(string theme, Glyph icon, TextBlock text, string tip)
    {
        Button button = new()
        {
            Theme = Themes.Of(theme),
            Height = 34,
            Content = new DockPanel { HorizontalSpacing = 7, HorizontalAlignment = HorizontalAlignment.Center, Children = { icon, text } }
        };
        text.TextTrimming = TextTrimming.CharacterEllipsis;
        ToolTip.SetTip(button, tip);
        return button;
    }

    private static Button ToolButton(string icon, string tip)
    {
        Button button = new() { Theme = Themes.Of("Tool"), Width = 34, Height = 34, Content = Icon(icon, 15) };
        ToolTip.SetTip(button, tip);
        return button;
    }

    /// <summary>
    /// Un pulsante dei filtri di stato. Il filtro scelto lo tiene <see cref="_state"/>: quando un
    /// pulsante si accende, quello di prima e' ancora acceso (Avalonia spegne gli altri del gruppo
    /// dopo aver avvisato), e chiedere ai pulsanti quale e' acceso dava il filtro vecchio.
    /// </summary>
    private RadioButton StateSegment(HostState state, Tally content, bool chosen = false)
    {
        RadioButton button = new() { Theme = Themes.Of("Segment"), GroupName = "state", Content = content, IsChecked = chosen };
        content.Owner = button;
        content.Lit = chosen;

        button.IsCheckedChanged += (_, _) =>
        {
            content.Lit = button.IsChecked == true;

            if (button.IsChecked == true && _state != state)
            {
                int before = (int)_state;
                _state = state;
                // le righe entrano dal lato verso cui ci si e' spostati
                Turn((int)state > before ? 1 : -1, across: true);
            }
        };

        return button;
    }

    private static Border Well(params RadioButton[] segments) => Segments.Well(default, segments);

    private static MenuItem MenuEntry(string header, string icon, string? tone, bool enabled, Func<Task> run)
    {
        MenuItem item = new() { Header = header, IsEnabled = enabled, Icon = MenuIcon(icon, tone) };
        item.Click += async (_, _) => await run();
        return item;
    }

    private static Glyph MenuIcon(string icon, string? tone)
    {
        Glyph glyph = new() { Kind = icon, Width = 13, Height = 13 };

        if (tone is not null)
        {
            glyph.Bind(Glyph.ForegroundProperty, glyph.GetResourceObservable(tone));
        }

        return glyph;
    }

    private static void Shake(Control control)
    {
        TranslateTransform shift = control.RenderTransform as TranslateTransform ?? new TranslateTransform();
        control.RenderTransform = shift;
        Motion.Tween((control, "shake"), 0, 1, 420, t => shift.X = Math.Sin(t * Math.PI * 6) * 7 * (1 - t), () => shift.X = 0);
    }

    private static T Cell<T>(T control, int column, Thickness? margin = null) where T : Control
    {
        Grid.SetColumn(control, column);

        if (margin is { } space)
        {
            control.Margin = space;
        }

        return control;
    }

    private static T Row<T>(T control, int row) where T : Control
    {
        Grid.SetRow(control, row);
        return control;
    }

    private static T Span<T>(T control, int row) where T : Control
    {
        Grid.SetRow(control, row);
        Grid.SetColumnSpan(control, 5);
        return control;
    }
}
