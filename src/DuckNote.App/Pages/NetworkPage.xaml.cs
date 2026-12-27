using System.Collections.ObjectModel;
using System.Diagnostics;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using DuckNote.App.Dialogs;
using DuckNote.App.Scanning;
using DuckNote.App.Ui;
using DuckNote.App.Views;
using DuckNote.Notes.Groups;
using DuckNote.Notes.Hosts;
using DuckNote.Notes.Scanning;
using DuckNote.Notes.Status;
using Microsoft.Win32;

namespace DuckNote.App.Pages;

/// <summary>
/// La rete: scansione per intervallo o degli host della nota, contatori, filtro, tabella e la
/// scheda dell'host scelto, che entra da destra. Un clic sulla stessa riga la richiude.
/// </summary>
public partial class NetworkPage : UserControl, IDuckPage
{
    private static readonly string[] CsvHeader =
        [L.T("Indirizzo"), L.T("Stato"), L.T("Nome"), "NetBIOS", "mDNS", "MAC", L.T("Produttore"), L.T("Risposta"), "TTL", L.T("Sistema"), L.T("Tipo"), L.T("Porte aperte"), L.T("Servizi"), L.T("Titolo web"), L.T("Ultima verifica")];

    /// <summary>Il filtro per gruppo: tutti gli host, o quelli fuori dalla nota e dai gruppi.</summary>
    private const string AllGroups = GroupViews.All;
    private const string NoGroup = GroupViews.Found;

    // il filtro di stato scelto: lo tiene questo campo (vedi OnState)
    private HostState _state = HostState.All;

    // la scheda dell'host: accanto alla tabella se c'e' posto, altrimenti sopra, a destra
    private bool _docked = true;
    private bool _forMenu;
    private bool _filling;

    private readonly Workspace _ws;
    private string _group = AllGroups;
    /// <summary>
    /// Le righe mostrate: un elenco tutto della tabella, rifatto dai filtri a ogni aggiornamento
    /// (al passo di _refresh), con le stesse righe della sessione. Niente vista filtrata
    /// condivisa sopra la collezione che la scansione sta riempiendo.
    /// </summary>
    private readonly ObservableCollection<HostRow> _visible = [];

    // le righe gia' viste e quelle appena trovate da un'analisi in corso (entrano scivolando)
    private readonly HashSet<HostRow> _known = [];
    private readonly HashSet<HostRow> _fresh = [];
    private HostQuery _query = HostQuery.Parse(null);
    private readonly System.Windows.Threading.DispatcherTimer _refresh = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private HostRow? _shown;

    private void Later()
    {
        if (!_refresh.IsEnabled)
        {
            _refresh.Start();
        }
    }

    public NetworkPage(Workspace ws)
    {
        _ws = ws;
        InitializeComponent();

        Table.ItemsSource = _visible;
        Table.LoadingRow += OnLoadingRow;
        // Esc dalla scheda: torna ai risultati (o chiude la scheda accanto alla tabella); un clic
        // sulla riga gia' scelta riapre la scheda
        PreviewKeyDown += (_, key) =>
        {
            if (key.Key != System.Windows.Input.Key.Escape || _shown is null || key.Handled)
            {
                return;
            }

            if (_docked)
            {
                Table.SelectedItem = null;
                Show(null);
            }
            else
            {
                BackToResults();
            }

            key.Handled = true;
        };
        // il tasto destro sceglie la riga per il suo menu: dove la scheda prende il posto della
        // tabella non la apre, o il menu perderebbe la riga da sotto
        Table.PreviewMouseRightButtonDown += (_, _) =>
        {
            _forMenu = !_docked;
            Dispatcher.BeginInvoke(() => _forMenu = false, System.Windows.Threading.DispatcherPriority.Input);
        };
        Table.PreviewMouseLeftButtonUp += (_, up) =>
        {
            // la riga gia' scelta riapre la scheda; l'intestazione e la barra di scorrimento no
            if (_shown is null && Keyboard.Modifiers == ModifierKeys.None && Table.SelectedItems.Count == 1 && Table.SelectedItem is HostRow chosen && up.OriginalSource is DependencyObject source
                && ItemsControl.ContainerFromElement(Table, source) is DataGridRow { DataContext: HostRow pressed } && ReferenceEquals(pressed, chosen))
            {
                Show(chosen);
            }
        };
        Table.SizeChanged += (_, change) =>
        {
            if (change.WidthChanged)
            {
                // a tabella stretta il posto serve ai nomi: il sistema resta nella scheda
                SystemColumn.Visibility = change.NewSize.Width >= WorkspaceLayout.TableWithSystem ? Visibility.Visible : Visibility.Collapsed;
                Dispatcher.BeginInvoke(SpreadColumns, System.Windows.Threading.DispatcherPriority.Loaded);
            }
        };
        RangeBox.Text = ws.Settings.LastRange;
        // un gruppo che si apre sposta quelli sotto: l'evidenza li segue
        GroupList.LayoutUpdated += (_, _) => PlaceGroupPlate();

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
            if (ws.IsLocked || RangeBox.Text.Length == 0)
            {
                RangeBox.Text = ws.IsLocked ? string.Empty : ws.Settings.LastRange;
            }
        };
        ws.GroupsChanged += () => Dispatcher.BeginInvoke(() =>
        {
            ShowGroup();
            Later();
        });
        ShowGroup();
        ShowSession();
    }

    /// <summary>
    /// Le colonne a larghezza proporzionale si misurano quando la tabella ha gia' il suo spazio:
    /// una pagina preparata fuori schermo le lascerebbe strette al minimo, con gli indirizzi
    /// tagliati. Le si riassegna quando la tabella cambia misura.
    /// </summary>
    private void SpreadColumns()
    {
        foreach (DataGridColumn column in Table.Columns)
        {
            DataGridLength width = column.Width;

            if (width.IsStar)
            {
                column.Width = new DataGridLength(width.Value, DataGridLengthUnitType.Pixel);
                column.Width = new DataGridLength(width.Value, DataGridLengthUnitType.Star);
            }
        }
    }

    public void OnShown()
    {
        // le righe che ci sono adesso entrano in cascata; quelle che arriveranno, una per volta
        _known.Clear();
        _known.UnionWith(_ws.Session.Rows);
        _fresh.Clear();
        SpreadColumns();
        ShowSession(force: true);
        RangeBox.Focus();
        Fx.Cascade(Table, 120);
    }

    /// <summary>Una riga che il DataGrid prepara: se e' un host appena trovato, entra scivolando.</summary>
    private void OnLoadingRow(object? sender, DataGridRowEventArgs e)
    {
        if (e.Row.DataContext is HostRow row && _fresh.Remove(row))
        {
            Fx.Arrive(e.Row);
        }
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
            FilterBox.Text = string.Empty;
            _group = AllGroups;
            ShowGroup();
            ShowAll.IsChecked = true;
            Fill();
        }

        Table.SelectedItem = row;
        Table.ScrollIntoView(row);
        Show(row);
    }

    private bool Wanted(HostRow row) => GroupViews.Matches(_state, row) && InGroup(row) && _query.Matches(row.Facts());

    private bool InGroup(HostRow row) => GroupViews.InGroup(_group, row, _ws.Groups);

    /// <summary>
    /// Allinea le righe mostrate ai filtri toccando solo quelle che cambiano, in un passaggio
    /// solo: via chi non c'entra piu', dentro i nuovi al loro posto. Se l'ordine e' cambiato
    /// (raro: un nome che diventa un IP) l'elenco si rifa' da capo, tenendo la riga scelta.
    /// </summary>
    private void Fill()
    {
        // togliendo la riga scelta la tabella ne sceglierebbe un'altra da sola, e ne aprirebbe la
        // scheda: la scelta si rimette (o si toglie) qui, dopo
        List<HostRow> picked = [.. Table.SelectedItems.OfType<HostRow>()];
        _filling = true;

        try
        {
            // la vista di WPF mette da sola le righe nuove al posto che l'ordine scelto vuole
            Align();

            HashSet<HostRow> still = [.. _visible];
            picked.RemoveAll(row => !still.Contains(row));

            if (!Table.SelectedItems.OfType<HostRow>().ToHashSet().SetEquals(picked))
            {
                Table.SelectedItem = null;

                foreach (HostRow row in picked)
                {
                    Table.SelectedItems.Add(row);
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

        // i numeri dei filtri contano dentro il gruppo scelto e la ricerca: sono le righe che mostrano
        (int all, int up, int down, int wait) = GroupViews.Count(session.Rows.Where(row => InGroup(row) && _query.Matches(row.Facts())));
        CountAll.Show(all, _turning);
        CountUp.Show(up, _turning);
        CountDown.Show(down, _turning);
        CountWait.Show(wait, _turning);
        HiddenText.Text = session.Hidden.Count == 0
            ? L.T("Messi da parte")
            : L.F(CultureInfo.CurrentCulture, $"Messi da parte ({session.Hidden.Count})");

        Summary.Text = GroupViews.Summary(session.Rows, _ws.Groups);

        bool running = session.IsRunning;
        ScanIcon.Text = running ? "\uE71A" : "\uE768";
        ShowScanWord();
        BtnScan.ToolTip = running ? L.T("Ferma l'analisi in corso") : L.T("Analizza l'intervallo scritto a sinistra (Invio)");
        BtnNote.IsEnabled = !running;
        RangeBox.IsEnabled = !running;

        Fill();
        FillGroups();

        int shown = _visible.Count;
        Fx.Appear(Empty, shown == 0, 8, 240);
        EmptyTitle.Text = session.Rows.Count == 0 ? L.T("Nessun host da mostrare") : L.T("Nessun host corrisponde ai filtri");
        EmptyText.Text = session.Rows.Count == 0
            ? L.T("Scrivi un intervallo e premi Analizza, oppure scrivi degli indirizzi in una pagina della nota.")
            : L.T("Cambia filtro o ricerca per vederne altri.");

        // l'avanzamento dell'analisi si vede solo nel menu, sulla voce Rete
        string foot = session.IsRunning
            ? L.F(CultureInfo.CurrentCulture, $"{shown} di {session.Rows.Count(InGroup)} mostrati")
            : L.F(CultureInfo.CurrentCulture, $"{shown} di {session.Rows.Count(InGroup)} mostrati · {session.Message}");

        if (Table.SelectedItems.Count > 1)
        {
            foot = L.F(CultureInfo.CurrentCulture, $"{Table.SelectedItems.Count} host scelti · tasto destro per aggiungerli alla nota o copiarne gli indirizzi");
        }

        if (_turning)
        {
            Fx.Reword(Footer, foot);
        }
        else
        {
            Footer.Text = foot;
        }

        if (_shown is not null && !session.Rows.Contains(_shown))
        {
            Show(null);
        }
        else if (_shown is not null)
        {
            Fill(_shown);
        }
    }

    private async void OnScanRange(object sender, RoutedEventArgs e)
    {
        // mentre un'analisi e' in corso il pulsante e' "Ferma"
        if (_ws.Session.IsRunning)
        {
            _ws.Session.Stop();
            return;
        }

        if (RangeBox.Text.Trim().Length == 0)
        {
            Fx.Shake(RangeBox);
            _ws.Say(L.T("Indica un intervallo, per esempio 192.168.1.0/24"));
            return;
        }

        await _ws.ScanRange(RangeBox.Text.Trim());
    }

    private async void OnRangeKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !_ws.Session.IsRunning)
        {
            e.Handled = true;
            await _ws.ScanRange(RangeBox.Text.Trim());
        }
    }

    private async void OnScanNote(object sender, RoutedEventArgs e) => await _ws.ScanGroup(CheckTarget());

    /// <summary>Cosa analizza il secondo comando: la mappa, il gruppo scelto o la nota.</summary>
    private string CheckTarget() =>
        _group == GroupViews.Mapped ? GroupViews.Mapped : _ws.Groups.Find(_group)?.Id ?? ScanGroups.Note;

    private void OnFilter(object sender, RoutedEventArgs e)
    {
        // parte anche durante InitializeComponent (radio preselezionato): la tabella non c'e' ancora
        if (Table is null || FilterBox is null)
        {
            return;
        }

        _query = HostQuery.Parse(FilterBox.Text);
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

        int count = Table.SelectedItems.Count;
        Later();

        // con Maiusc, Ctrl o ⌘ si scelgono piu' righe: dove la scheda prende il posto della
        // tabella non si apre, o la scelta finirebbe li'
        if (_forMenu || count > 1 || (count == 1 && !_docked && Keyboard.Modifiers != ModifierKeys.None))
        {
            return;
        }

        Show(Table.SelectedItem as HostRow);
    }

    /// <summary>Le righe scelte, nell'ordine della tabella.</summary>
    private List<HostRow> Picked()
    {
        HashSet<HostRow> chosen = [.. Table.SelectedItems.OfType<HostRow>()];
        return [.. Table.Items.OfType<HostRow>().Where(chosen.Contains)];
    }

    private void OnPick(object sender, SelectionChangedEventArgs e) => Picking();

    /// <summary>
    /// Un clic sull'intestazione ordina per quella colonna e, a parita' (host senza porte, senza
    /// nome), per indirizzo; poi si guarda dall'inizio.
    /// </summary>
    private void OnSorting(object sender, DataGridSortingEventArgs e)
    {
        if (e.Column.SortMemberPath is not { Length: > 0 } path)
        {
            return;
        }

        e.Handled = true;
        System.ComponentModel.ListSortDirection way = e.Column.SortDirection == System.ComponentModel.ListSortDirection.Ascending
            ? System.ComponentModel.ListSortDirection.Descending
            : System.ComponentModel.ListSortDirection.Ascending;

        foreach (DataGridColumn column in Table.Columns)
        {
            column.SortDirection = ReferenceEquals(column, e.Column) ? way : null;
        }

        using (Table.Items.DeferRefresh())
        {
            Table.Items.SortDescriptions.Clear();
            Table.Items.SortDescriptions.Add(new System.ComponentModel.SortDescription(path, way));

            if (path != nameof(HostRow.SortKey))
            {
                Table.Items.SortDescriptions.Add(new System.ComponentModel.SortDescription(nameof(HostRow.SortKey), System.ComponentModel.ListSortDirection.Ascending));
            }
        }

        if (Table.Items.Count > 0)
        {
            Table.ScrollIntoView(Table.Items[0]);
        }
    }

    private void Show(HostRow? row)
    {
        HostRow? before = _shown;
        bool fresh = !ReferenceEquals(row, before);
        _shown = row;
        Fx.Appear(CardEmpty, row is null, 8, 240);

        if (row is null)
        {
            if (fresh)
            {
                // se intanto se ne sceglie un altro, la scheda resta
                Fx.Leave(Card, () => Card.Visibility = _shown is null ? Visibility.Collapsed : Visibility.Visible);
            }

            Place();
            return;
        }

        if (fresh)
        {
            Fx.Reset(Card);
        }

        Card.Visibility = Visibility.Visible;
        Place();
        Fill(row);

        if (fresh)
        {
            CardScroll.ScrollToTop();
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

        if (hurry || !IsVisible)
        {
            return;
        }

        int start = 0;

        if (first && _docked)
        {
            Fx.Come(Card, 28, 0, 320);
            start = 60;
        }

        CardHalo.Greet();
        FrameworkElement[] said = [CardTitle, CardSub, CardChip];

        for (int i = 0; i < said.Length; i++)
        {
            Fx.Come(said[i], 14, 0, 300, start + (30 * i));
        }

        Fx.Come(CardActions, 0, 0, 260, start + 80);

        for (int i = 0; i < Math.Min(7, CardBody.Children.Count); i++)
        {
            Fx.Come((FrameworkElement)CardBody.Children[i], 0, down ? 14 : -14, 320, start + 60 + (40 * i));
        }
    }

    private DateTime _picked;

    private void Fill(HostRow row)
    {
        CardCheck.IsEnabled = !_ws.Session.IsRunning && !_ws.IsLocked;
        CardOpen.Visibility = Doors(row).Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        CardRemind.IsEnabled = !_ws.IsLocked;

        CardTitle.Text = row.Name.Length > 0 ? row.Name : row.IP;
        // l'IP sotto al titolo solo se il titolo e' un nome: due volte lo stesso numero non serve
        CardSub.Text = string.Join("  ·  ", ((string[])[row.Name.Length > 0 ? row.IP : string.Empty, row.Kind]).Where(part => part.Length > 0));
        CardSub.Visibility = CardSub.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        CardStatus.Text = row.StatusShown.ToUpperInvariant();
        CardHalo.Show(row.Tone);
        // spento a meta', come il pallino in tabella: quello che si vede e' dell'altra volta
        CardHalo.Opacity = row.Presence;
        CardChip.Style = (Style)FindResource(row.Chip);
        CardStatus.SetResourceReference(TextBlock.ForegroundProperty, row.Tone);

        CardBody.Children.Clear();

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
            Border note = new() { Style = (Style)FindResource("NoteBox"), Margin = new Thickness(0, 14, 0, 0) };
            TextBlock text = new() { Text = row.Findings, TextWrapping = TextWrapping.Wrap };
            text.SetResourceReference(TextBlock.ForegroundProperty, "Label");
            note.Child = text;
            CardBody.Children.Add(note);
        }

        if (!row.IsChecked)
        {
            TextBlock wait = new() { Text = L.T("Non ancora analizzato: il controllo parte da solo fra poco."), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0) };
            wait.Style = (Style)FindResource("TxtMuted");
            CardBody.Children.Add(wait);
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

        // un gruppo e' un pezzo solo: entra tutto insieme (Present)
        StackPanel part = new();
        CardBody.Children.Add(part);
        part.Children.Add(new TextBlock
        {
            Text = title.ToUpperInvariant(),
            Style = (Style)FindResource("GroupHeader"),
            Margin = new Thickness(0, 16, 0, 6)
        });

        foreach ((string label, string value) in shown)
        {
            Grid grid = new();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());

            TextBlock name = new() { Text = label, TextWrapping = TextWrapping.Wrap, Style = (Style)FindResource("TxtCaption") };
            TextBlock content = new() { Text = value, TextWrapping = TextWrapping.Wrap, FontSize = 11.5 };
            content.SetResourceReference(TextBlock.ForegroundProperty, "Label");
            Grid.SetColumn(content, 1);

            grid.Children.Add(name);
            grid.Children.Add(content);

            // un clic sul campo copia il suo valore: la riga si accende al passaggio e per un
            // attimo dice «Copiato» al posto del nome
            Border line = new()
            {
                Child = grid,
                Padding = new Thickness(6, 2, 6, 2),
                Margin = new Thickness(-6, 0, -6, 3),
                CornerRadius = new CornerRadius(6),
                Cursor = Cursors.Hand,
                ToolTip = L.F($"Clic per copiare: {Short(value, 80)}")
            };
            line.SetResourceReference(StyleProperty, "CopyLine");
            line.MouseLeftButtonUp += (_, _) => CopyField(line, name, label, value);
            part.Children.Add(line);
        }
    }

    /// <summary>Il valore di un campo della scheda negli appunti, col segno sulla riga per un attimo.</summary>
    private async void CopyField(Border line, TextBlock name, string label, string value)
    {
        try
        {
            Clipboard.SetText(value);
        }
        catch (ExternalException)
        {
            _ws.Say(L.T("Gli appunti sono occupati da un altro programma: riprova."));
            return;
        }

        int stamp = (line.Tag is int previous ? previous : 0) + 1;
        line.Tag = stamp;
        name.Text = L.T("Copiato");
        name.SetResourceReference(TextBlock.ForegroundProperty, "Green");
        line.SetResourceReference(Border.BackgroundProperty, "GreenSoft");

        await Task.Delay(1200);

        // un altro clic nel frattempo ricomincia il conto: lo rimette a posto lui
        if (line.Tag is int last && last == stamp)
        {
            name.Text = label;
            name.ClearValue(TextBlock.ForegroundProperty);
            line.ClearValue(Border.BackgroundProperty);
        }
    }

    private static string First(params string[] candidates) => candidates.FirstOrDefault(c => c.Length > 0) ?? string.Empty;

    // ------------------------------------------------------------------ menu, esportazione

    private HostRow? Chosen => Table.SelectedItem as HostRow;

    private void OnRowMenu(object sender, RoutedEventArgs e)
    {
        bool any = Chosen is not null;

        // su piu' righe scelte restano le voci che hanno senso per tutte insieme
        int many = Table.SelectedItems.Count;
        RowAnalyse.Header = many > 1 ? L.F($"Analizza di nuovo {many} host") : L.T("Analizza di nuovo");
        RowCopy.Header = many > 1 ? L.F($"Copia {many} indirizzi") : L.T("Copia indirizzo");
        RowToNote.Header = many > 1 ? L.F($"Aggiungi {many} host alla nota") : L.T("Aggiungi alla nota");
        RowToNote.IsEnabled = any && !_ws.IsLocked && !_ws.IsDamaged;
        RowAddresses.IsEnabled = any && !_ws.IsLocked;
        RowRemind.Visibility = RowIntervention.Visibility = RowAddresses.Visibility = many > 1 ? Visibility.Collapsed : Visibility.Visible;

        // aprire: le porte che l'host ha aperte; la mappa: se un apparato ha il suo indirizzo
        RowOpen.Items.Clear();

        if (many <= 1 && Chosen is { } open)
        {
            foreach (HostDoor door in Doors(open))
            {
                RowOpen.Items.Add(Command(door.Label, DoorIcon(door), "Blue", () => Launch(door)));
            }
        }

        RowOpen.Visibility = RowOpen.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (Chosen is { } grouped)
        {
            FillGroups(RowGroups, grouped);
        }

        RowGroups.Visibility = Chosen is null || many > 1 ? Visibility.Collapsed : Visibility.Visible;
        RowMap.Visibility = many <= 1 && Chosen is { } placed && _ws.MapHostOf(placed) is not null ? Visibility.Visible : Visibility.Collapsed;
        RowAnalyse.IsEnabled = any && !_ws.Session.IsRunning;
        RowCopy.IsEnabled = any;
        RowRemind.IsEnabled = any && !_ws.IsLocked;
        RowIntervention.IsEnabled = any && !_ws.IsLocked && !_ws.IsDamaged;
        RowHide.IsEnabled = any;
        RowHide.Header = many > 1 ? L.F($"Metti da parte {many} host") : Chosen is { } row ? L.F($"Metti da parte {row.Shown}") : L.T("Metti da parte");

        // chi e' stato messo da parte non e' piu' in tabella: si riprende da qui, col tasto destro
        RowHiddenList.Items.Clear();

        foreach (string host in _ws.Session.Hidden.ToList())
        {
            MenuItem item = new() { Header = L.F($"Rimetti in lista {host}") };
            item.Click += (_, _) => _ws.Show(host);
            RowHiddenList.Items.Add(item);
        }

        RowHiddenList.Visibility = RowHiddenList.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnRowAnalyse(object sender, RoutedEventArgs e)
    {
        if (Picked() is { Count: > 0 } picked)
        {
            await _ws.Analyse(picked.Select(row => row.NoteKey.Length > 0 ? row.NoteKey : row.IP));
        }
    }

    private void OnRowToNote(object sender, RoutedEventArgs e) => ToNote(Picked());

    /// <summary>Gli indirizzi di una rete, uno per casella; senza dirla, la piu' popolata.</summary>
    public void OpenAddresses(string? near = null) => AddressDialog.Open(Window.GetWindow(this), _ws, near, Reveal);

    private void OnRowAddresses(object sender, RoutedEventArgs e) => OpenAddresses(Chosen?.IP);

    /// <summary>"Aggiungi un promemoria" su un host: una voce nuova del calendario legata a lui.</summary>
    public event Action<object>? ReminderWanted;

    private void OnRowRemind(object sender, RoutedEventArgs e)
    {
        if (Chosen is not { } row)
        {
            return;
        }

        Dictionary<string, object?> seed = new()
        {
            ["kind"] = "event",
            ["link"] = new Dictionary<string, string> { ["kind"] = "host", ["host"] = row.Shown, ["name"] = row.Label == row.Shown ? string.Empty : row.Label }
        };

        // con un certificato che scade, la voce e' gia' pronta come scadenza una settimana prima
        if (DuckNote.Notes.Calendar.Agenda.Day(row.TlsExpiry) is { } expires && expires >= DateOnly.FromDateTime(DateTime.Now))
        {
            DateOnly before = expires.AddDays(-7);
            seed["kind"] = "deadline";
            seed["title"] = L.F($"Rinnovare il certificato di {row.Shown}");
            seed["date"] = DuckNote.Notes.Calendar.Agenda.Iso(before >= DateOnly.FromDateTime(DateTime.Now) ? before : expires);
        }

        ReminderWanted?.Invoke(seed);
    }

    /// <summary>«Apri intervento» su un host: il foglio da modello nella nota, legato a lui.</summary>
    public event Action<DuckNote.Notes.Calendar.AgendaLink>? InterventionWanted;

    private void OnRowIntervention(object sender, RoutedEventArgs e)
    {
        if (Chosen is { } row)
        {
            InterventionWanted?.Invoke(new DuckNote.Notes.Calendar.AgendaLink(
                DuckNote.Notes.Calendar.AgendaLink.HostKind, row.Shown, Name: row.Label == row.Shown ? string.Empty : row.Label));
        }
    }

    private void OnRowCopy(object sender, RoutedEventArgs e)
    {
        List<HostRow> picked = Picked();

        if (picked.Count > 1)
        {
            CopyAddresses(picked);
        }
        else if (Chosen is { } row)
        {
            CopyAddress(row);
        }
    }

    private void OnRowMap(object sender, RoutedEventArgs e)
    {
        if (Chosen is { } row && _ws.MapHostOf(row) is { } onMap)
        {
            MapWanted?.Invoke(onMap);
        }
    }

    /// <summary>"Mostra sulla mappa": l'host com'e' scritto sull'apparato della mappa.</summary>
    public event Action<string>? MapWanted;

    // ------------------------------------------------------------------ i gruppi di un host

    /// <summary>
    /// "Gruppi" per un host: aggiungerlo a un gruppo (una riga in fondo), toglierlo da quelli che
    /// lo nominano, o farne uno nuovo che parte da lui. Chi ci sta per una rete resta li'.
    /// </summary>
    private void FillGroups(MenuItem menu, HostRow row)
    {
        menu.Items.Clear();
        menu.IsEnabled = !_ws.IsLocked;
        GroupHosts groups = _ws.Groups;
        string[] names = [.. row.Names()];

        foreach (ScanGroup group in groups.All)
        {
            ScanGroup chosen = group;
            string name = Short(group.Name, 34);

            if (!groups.Contains(group, row))
            {
                menu.Items.Add(Command(L.F($"Aggiungi a «{name}»"), "\uE710", "Green",
                    () => ChangeGroup(ScanGroups.WithTarget(chosen, Target(row)), L.F($"{row.Shown} aggiunto a «{chosen.Name}»."))));
            }
            else if (ScanGroups.Listed(group, names).Count > 0)
            {
                menu.Items.Add(Command(L.F($"Togli da «{name}»"), "\uE711", "Red",
                    () => ChangeGroup(ScanGroups.WithoutHost(chosen, names), L.F($"{row.Shown} tolto da «{chosen.Name}»."))));
            }
            else
            {
                menu.Items.Add(new MenuItem { Header = L.F($"In «{name}» per la sua rete"), IsEnabled = false, Icon = Glyph("\uE73E", null) });
            }
        }

        if (groups.All.Count > 0)
        {
            menu.Items.Add(new Separator());
        }

        menu.Items.Add(Command(L.T("Nuovo gruppo con questo host..."), "\uE710", "Accent", () => EditGroup(null, Target(row))));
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

    /// <summary>Quello che si apre su questo host, dalle sue porte aperte (su Windows: browser, Esplora risorse, mstsc).</summary>
    private static IReadOnlyList<HostDoor> Doors(HostRow row) => HostDoors.For(row.IP.Length > 0 ? row.IP : row.NoteKey, row.OpenPorts, mac: false);

    private static string DoorIcon(HostDoor door) => door.Kind switch
    {
        "web" => "\uE774",
        "share" => "\uE8B7",
        "rdp" => "\uE7F4",
        _ => "\uE8A7"
    };

    private void Launch(HostDoor door) => DoorLauncher.Open(door, _ws.Say);

    private async void OnCardCheck(object sender, RoutedEventArgs e)
    {
        if (_shown is { } row)
        {
            await _ws.Analyse(Target(row));
        }
    }

    /// <summary>"Apri" nella scheda: un menu con le porte che l'host ha aperte.</summary>
    private void OnCardOpen(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } row)
        {
            return;
        }

        OpenMenu.Items.Clear();

        foreach (HostDoor door in Doors(row))
        {
            OpenMenu.Items.Add(Command(door.Label, DoorIcon(door), "Blue", () => Launch(door)));
        }

        OpenMenu.PlacementTarget = CardOpen;
        OpenMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        OpenMenu.IsOpen = true;
    }

    /// <summary>"Altro" nella scheda: copiare l'indirizzo, la mappa, mettere da parte.</summary>
    private void OnCardMore(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } row)
        {
            return;
        }

        MoreMenu.Items.Clear();
        MoreMenu.Items.Add(Command(L.T("Copia indirizzo"), "\uE8C8", null, () => CopyAddress(row)));

        // spento e col MAC: si puo' provare ad accenderlo da qui (Wake-on-LAN)
        if (!row.IsUp && DuckNote.Scan.WakeOnLan.ParseMac(row.Mac) is not null)
        {
            MoreMenu.Items.Add(Command(L.T("Accendi (Wake-on-LAN)"), "\uE7E8", "Green", () => _ = _ws.Wake(row.Mac, Target(row), row.Label)));
        }

        if (_ws.MapHostOf(row) is { } onMap)
        {
            MoreMenu.Items.Add(Command(L.T("Mostra sulla mappa"), "\uE707", "Teal", () => MapWanted?.Invoke(onMap)));
        }

        MenuItem groupsItem = new() { Header = L.T("Gruppi"), Icon = Glyph("\uE81E", "Accent") };
        FillGroups(groupsItem, row);
        MoreMenu.Items.Add(groupsItem);
        MoreMenu.Items.Add(new Separator());
        MoreMenu.Items.Add(Command(L.F($"Metti da parte {row.Shown}"), "\uE711", "Red", () => _ws.Hide(Target(row))));
        MoreMenu.PlacementTarget = CardMore;
        MoreMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        MoreMenu.IsOpen = true;
    }

    /// <summary>"Esporta" nella barra: gli host mostrati nella nota (come tabella) o in un file.</summary>
    private void OnExportMenu(object sender, RoutedEventArgs e)
    {
        ExportMenu.PlacementTarget = BtnExport;
        ExportMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        ExportMenu.IsOpen = true;
    }

    private void CopyAddress(HostRow row)
    {
        string address = row.IP.Length > 0 ? row.IP : row.NoteKey;

        try
        {
            Clipboard.SetText(address);
            _ws.Say(L.F($"{address} copiato."));
        }
        catch (ExternalException)
        {
            _ws.Say(L.T("Gli appunti sono occupati da un altro programma: riprova."));
        }
    }

    private void CopyAddresses(List<HostRow> rows)
    {
        try
        {
            Clipboard.SetText(string.Join(Environment.NewLine, rows.Select(row => row.Address)));
            _ws.Say(L.F($"{rows.Count} indirizzi copiati."));
        }
        catch (ExternalException)
        {
            _ws.Say(L.T("Gli appunti sono occupati da un altro programma: riprova."));
        }
    }

    private void OnRowHide(object sender, RoutedEventArgs e)
    {
        foreach (HostRow row in Picked())
        {
            _ws.Hide(row.NoteKey.Length > 0 ? row.NoteKey : row.IP);
        }
    }

    /// <summary>Il menu degli host messi da parte: uno per riga, un clic li riprende.</summary>
    private void OnHiddenMenu(object sender, RoutedEventArgs e)
    {
        HiddenMenu.Items.Clear();

        if (_ws.Session.Hidden.Count == 0)
        {
            HiddenMenu.Items.Add(new MenuItem
            {
                Header = L.T("Nessuno. Si mette da parte col tasto destro, nella nota o qui."),
                IsEnabled = false
            });
        }

        foreach (string host in _ws.Session.Hidden.ToList())
        {
            MenuItem item = new() { Header = L.F($"Riprendi {host}"), ToolTip = L.T("Torna ad analizzarlo") };
            item.Click += (_, _) => _ws.Show(host);
            HiddenMenu.Items.Add(item);
        }

        HiddenMenu.PlacementTarget = BtnHidden;
        HiddenMenu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        HiddenMenu.IsOpen = true;
    }

    // ------------------------------------------------------------------ gruppi

    /// <summary>Il nome del gruppo scelto sul pulsante, e il secondo comando che analizza lui (o la nota).</summary>
    private void ShowGroup()
    {
        ScanGroup? group = _ws.Groups.Find(_group);

        if (group is null && _group is not (AllGroups or NoGroup or ScanGroups.Note or GroupViews.Mapped))
        {
            _group = AllGroups;
        }

        bool map = _group == GroupViews.Mapped;
        NoteIcon.Text = map ? "\uE707" : group is null ? "\uE73E" : "\uE81E";
        Fx.Reword(NoteText, map ? L.T("Controlla la mappa") : group is null ? L.T("Controlla la nota") : L.F($"Controlla «{Short(group.Name, 22)}»"));
        BtnNote.ToolTip = map
            ? L.T("Solo gli indirizzi degli apparati sulle mappe della nota")
            : group is null
            ? L.T("Solo gli indirizzi scritti nelle pagine della nota")
            : group.Targets.Count == 0 ? L.T("Il gruppo è vuoto: aggiungi reti o indirizzi con Modifica") : L.F($"Analizza {Short(string.Join(", ", group.Targets), 120)}");
    }

    private static MenuItem Command(string header, string icon, string? tone, Action run)
    {
        MenuItem item = new() { Header = header, Icon = Glyph(icon, tone) };
        item.Click += (_, _) => run();
        return item;
    }

    private static TextBlock Glyph(string icon, string? tone)
    {
        TextBlock glyph = new() { Text = icon, FontSize = 12 };
        glyph.SetResourceReference(StyleProperty, "Icon");

        if (tone is not null)
        {
            glyph.SetResourceReference(TextBlock.ForegroundProperty, tone);
        }

        return glyph;
    }

    /// <summary>
    /// Crea (con <paramref name="group"/> null) o modifica un gruppo; il nuovo diventa quello
    /// scelto. <paramref name="start"/>: le righe di un gruppo nuovo (un host della tabella);
    /// senza, l'intervallo scritto in alto.
    /// </summary>
    private void EditGroup(ScanGroup? group, string? start = null)
    {
        List<ScanGroup> all = [.. _ws.Groups.All];
        string suggested = group is null ? start ?? RangeBox.Text.Trim() : string.Empty;

        if (GroupDialog.Ask(Window.GetWindow(this), group, all, suggested) is not { } choice)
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
        .. Table.Items.OfType<HostRow>().Select(row => (IReadOnlyList<string>)
        [
            row.IP, row.Status, row.Hostname, row.NetBiosName, row.MdnsName, row.Mac, row.Vendor, row.RoundTrip,
            row.Ttl, row.Os, row.Kind, row.OpenPorts, row.Services, row.HttpTitle, row.LastSeen
        ])
    ];

    private void OnExport(object sender, RoutedEventArgs e)
    {
        List<IReadOnlyList<string>> rows = ShownRows();

        if (rows.Count == 0)
        {
            _ws.Say(L.T("Niente da esportare: la tabella è vuota."));
            return;
        }

        SaveFileDialog pick = new()
        {
            Title = DuckNote.Notes.Settings.ExportNotice.Title(L.T("Esporta gli host"), DuckNote.App.Vault.VaultSession.Exists),
            Filter = L.T("CSV (separato da punto e virgola)|*.csv"),
            FileName = $"ducknote-host-{DateTime.Now:yyyyMMdd-HHmm}.csv"
        };

        if (pick.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            File.WriteAllBytes(pick.FileName, CsvTable.Write(CsvHeader, rows));
            Toast.Success(L.T("Esportazione fatta"), L.F($"{rows.Count} host in ") + DuckNote.Notes.Settings.ExportNotice.Done(Path.GetFileName(pick.FileName), DuckNote.App.Vault.VaultSession.Exists));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Toast.Error(L.T("Esportazione non riuscita"), problem.Message);
        }
    }

    private void OnToNote(object sender, RoutedEventArgs e) => ToNote(Table.Items.OfType<HostRow>());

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
}
