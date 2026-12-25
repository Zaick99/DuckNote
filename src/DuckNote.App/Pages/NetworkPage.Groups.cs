using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DuckNote.App.Scanning;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Groups;
using DuckNote.Notes.Status;

namespace DuckNote.App.Pages;

/// <summary>
/// I gruppi della pagina Rete, a sinistra della tabella, come le voci del menu laterale: una
/// riga per gruppo con la freccia, la tessera colorata, il nome, le pillole degli host spenti
/// (rosse) e attivi (verdi) e l'interruttore Ping (il monitoraggio li controlla o no). La riga
/// scelta e' evidenziata come la pagina aperta nel menu; aperto, un gruppo mostra rientrati i suoi
/// host (un clic apre la scheda) e i suoi comandi. Un clic sceglie il gruppo: la tabella mostra i
/// suoi host, e i filtri e la ricerca lavorano dentro di lui. In testa Tutti, poi la Nota, la
/// Mappa (gli apparati disegnati, senza interruttore: seguono la Nota), i gruppi propri e la
/// Ricerca (quello che si trova al volo, che non si salva).
/// </summary>
public partial class NetworkPage
{
    private readonly Dictionary<string, GroupRow> _groupRows = [];
    private readonly HashSet<string> _expanded = [];
    private string _groupOrder = string.Empty;

    /// <summary>Quanti host di un gruppo aperto si elencano sotto di lui.</summary>
    private const int MembersShown = 8;

    /// <summary>
    /// Il filtro di stato: lo tiene <see cref="_state"/>, preso dal pulsante che si accende, non
    /// chiesto ai pulsanti (uno appena acceso e uno non ancora spento darebbero il filtro vecchio).
    /// </summary>
    private void OnState(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { IsChecked: true, Tag: string tag } || !Enum.TryParse(tag, out HostState state) || state == _state)
        {
            return;
        }

        int before = (int)_state;
        _state = state;

        // parte anche durante InitializeComponent (radio preselezionato): la tabella non c'e' ancora
        if (Table is not null && _ws is not null)
        {
            // le righe entrano dal lato verso cui ci si e' spostati
            Turn((int)state > before ? 1 : -1, across: true);
        }
    }

    private void OnNewGroup(object sender, RoutedEventArgs e) => EditGroup(null);

    private void OnCloseCard(object sender, RoutedEventArgs e)
    {
        Table.SelectedItem = null;
        Show(null);
    }

    private void OnPageSize(object sender, SizeChangedEventArgs e) => Dock(e.NewSize.Width);

    /// <summary>
    /// La scheda dell'host accanto alla tabella se resta posto per lei (almeno 560 punti per la
    /// tabella), altrimenti al posto della tabella, con «Torna ai risultati»: mai sopra la tabella.
    /// La tabella si nasconde e basta, quindi selezione, filtri e scorrimento restano.
    /// </summary>
    private void Dock(double width)
    {
        PlaceBar(width);

        bool docked = WorkspaceLayout.Network(width) == WorkspaceLayout.NetworkFit.Wide;
        if (docked == _docked)
        {
            return;
        }

        _docked = docked;
        CardGap.Width = new GridLength(docked ? WorkspaceLayout.NetworkGap : 0);
        CardColumn.Width = new GridLength(docked ? WorkspaceLayout.NetworkCard : 0);
        ShowScanWord();
        Grid.SetColumn(HostCard, docked ? 4 : 2);
        HostCard.Width = double.NaN;
        HostCard.HorizontalAlignment = HorizontalAlignment.Stretch;
        HostCard.Margin = new Thickness(0);
        Panel.SetZIndex(HostCard, docked ? 0 : 5);
        HostCard.Effect = null;
        BtnBack.Visibility = docked ? Visibility.Collapsed : Visibility.Visible;
        Place();
    }

    /// <summary>Dove sta la scheda: accanto alla tabella, o al suo posto quando c'e' un host aperto.</summary>
    private void Place()
    {
        bool view = !_docked && _shown is not null;
        bool was = TableCard.Visibility != Visibility.Visible;
        HostCard.Visibility = _docked || _shown is not null ? Visibility.Visible : Visibility.Collapsed;
        TableCard.Visibility = view ? Visibility.Collapsed : Visibility.Visible;

        // una al posto dell'altra: la scheda arriva da destra, la tabella torna da sinistra
        if (view != was)
        {
            Fx.Reset(HostCard);
            Fx.Reset(TableCard);
            Fx.Come(view ? HostCard : TableCard, view ? 36 : -36, 0, 320);
        }

        // la scheda al posto della tabella: il fuoco va con lei, cosi' Esc e Tab lavorano li'
        if (view && !was)
        {
            Dispatcher.BeginInvoke(() => BtnBack.Focus(), System.Windows.Threading.DispatcherPriority.Input);
        }
    }

    private void OnBackToResults(object sender, RoutedEventArgs e) => BackToResults();

    /// <summary>Dalla scheda alla tabella, sulla stessa riga: resta scelta, torna in vista e prende il fuoco.</summary>
    private void BackToResults()
    {
        HostRow? row = _shown;
        _shown = null;
        Fx.Appear(CardEmpty);
        Fx.Reset(Card);
        Card.Visibility = Visibility.Collapsed;
        Place();

        if (row is null)
        {
            return;
        }

        Table.ScrollIntoView(row);
        Dispatcher.BeginInvoke(() =>
        {
            Table.UpdateLayout();

            if (Table.ItemContainerGenerator.ContainerFromItem(row) is DataGridRow line)
            {
                line.Focus();
            }
            else
            {
                Table.Focus();
            }
        }, System.Windows.Threading.DispatcherPriority.Input);
    }

    /// <summary>Le righe dei gruppi, coi numeri di adesso: si rifanno solo se i gruppi cambiano.</summary>
    private void FillGroups()
    {
        IReadOnlyList<HostRow> rows = [.. _ws.Session.Rows.Where(row => _query.Matches(row.Facts()))];
        IReadOnlyList<GroupView> views = GroupViews.Build(rows, _ws.Groups, _ws.Settings.MonitorEnabled, _ws.GroupFlags, map: _ws.Session.Rows.Any(row => row.OnMap), keepFound: _ws.Settings.KeepFound);

        int own = _ws.Groups.All.Count;
        GroupCount.Text = own == 0 ? string.Empty : own == 1 ? L.T("1 gruppo") : L.F(CultureInfo.CurrentCulture, $"{own} gruppi");

        string order = string.Join('|', views.Select(view => view.Id));
        if (order != _groupOrder)
        {
            _groupOrder = order;
            GroupList.Children.Clear();

            foreach (GroupView view in views)
            {
                if (!_groupRows.TryGetValue(view.Id, out GroupRow? row))
                {
                    row = new GroupRow(this, view.Id);
                    _groupRows[view.Id] = row;
                }

                GroupList.Children.Add(row);
            }

            foreach (string gone in _groupRows.Keys.Except(views.Select(view => view.Id)).ToList())
            {
                _groupRows.Remove(gone);
            }
        }

        bool locked = _ws.IsLocked;
        foreach (GroupView view in views)
        {
            bool open = _expanded.Contains(view.Id);
            IReadOnlyList<HostRow> members = open
                ? [.. rows.Where(row => GroupViews.InGroup(view.Id, row, _ws.Groups) && GroupViews.Matches(_state, row))]
                : [];
            _groupRows[view.Id].Show(view, view.Id == _group, open, members, _ws.Settings.MonitorEnabled, locked);
        }
    }

    private void PickGroup(string id)
    {
        if (_group == id)
        {
            return;
        }

        bool down = Position(id) > Position(_group);
        _group = id;
        ShowGroup();

        // la scheda di un host che il gruppo nuovo non ha si chiude, e la tabella non salta a un
        // altro host: la scelta si toglie prima che le righe cambino
        if (Table.SelectedItem is HostRow chosen && !Wanted(chosen))
        {
            Table.SelectedItem = null;
            Show(null);
        }

        Turn(down ? 1 : -1, across: false);
    }

    private void ToggleExpanded(string id)
    {
        if (!_expanded.Remove(id))
        {
            _expanded.Add(id);
        }

        FillGroups();
    }

    private void SetGroupMonitor(string id, bool on)
    {
        _ws.SetMonitor(id, on);
        string name = id switch
        {
            GroupViews.All => L.T("Il monitoraggio"),
            ScanGroups.Note => L.T("Il monitoraggio della nota"),
            GroupViews.Found => L.T("Il monitoraggio della ricerca"),
            _ => L.F($"Il monitoraggio di «{_ws.Groups.Find(id)?.Name}»")
        };
        _ws.Say(on ? L.F($"{name} è acceso: i suoi host si controllano da soli.") : L.F($"{name} è spento."));
        ShowSession();
    }

    /// <summary>"Svuota" sulla Ricerca: via gli host trovati al volo; scelta, si torna a Tutti.</summary>
    private void ClearFound()
    {
        if (_group == NoGroup)
        {
            _group = AllGroups;
            ShowGroup();
        }

        _ws.ClearFound();
        ShowSession();
    }

    private void PickMember(HostRow row)
    {
        if (!_visible.Contains(row))
        {
            ShowAll.IsChecked = true;
        }

        Reveal(row.Shown.Length > 0 ? row.Shown : row.IP);
    }

    private async Task CheckGroup(string id)
    {
        switch (id)
        {
            case GroupViews.All:
                await _ws.ScanGroup(ScanGroups.Note);
                // i gruppi con l'interruttore spento non sono in Tutti: non si analizzano da qui
                foreach (ScanGroup group in _ws.Groups.All.Where(group => group.Monitor && group.Targets.Count > 0))
                {
                    await _ws.ScanGroup(group.Id);
                }
                break;
            case GroupViews.Found:
                if (RangeBox.Text.Trim() is { Length: > 0 } range)
                {
                    await _ws.ScanRange(range);
                }
                break;
            default:
                await _ws.ScanGroup(id);
                break;
        }
    }

    /// <summary>Il simbolo della tessera: un glifo di Segoe Fluent Icons, o un disegno a tratto (comincia con M) per la Mappa, come la sua voce nel menu.</summary>
    private static string IconOf(string icon) => icon switch
    {
        "network" => "",
        "note" => "",
        "search" => "",
        "map" => MainWindow.MapGlyph,
        _ => ""
    };

    /// <summary>La riga di un gruppo (e, aperta, i suoi host): aggiornata sul posto, niente si rifa' a ogni giro.</summary>
    private sealed class GroupRow : StackPanel
    {
        private readonly NetworkPage _page;
        private readonly string _id;
        private readonly Button _row;
        private readonly TextBlock _chevron = new() { Text = "", FontSize = 9, VerticalAlignment = VerticalAlignment.Center };
        private readonly Border _chevronHit;
        private readonly Border _tile = new() { Width = 24, Height = 24, CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _icon = new() { FontSize = 12.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly Path _drawn = new()
        {
            Width = 13,
            Height = 13,
            Stretch = Stretch.Uniform,
            StrokeThickness = 1.5,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        private string _glyph = string.Empty;
        private readonly TextBlock _name = new() { Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Border _down;
        private readonly Border _up;
        private readonly Border _none;
        private readonly CheckBox _ping;
        private readonly Grid _detail = new() { Margin = new Thickness(18, 1, 6, 6), Visibility = Visibility.Collapsed };
        private readonly StackPanel _members = new();
        // la colonna e' stretta: quello che non ci sta va a capo, non oltre il bordo
        private readonly WrapPanel _actions = new() { Margin = new Thickness(0, 4, 0, 0) };
        private bool _updating;
        private string _tone = string.Empty;

        public GroupRow(NetworkPage page, string id)
        {
            _page = page;
            _id = id;

            _chevron.SetResourceReference(StyleProperty, "Icon");
            _chevron.FontSize = 9;
            _chevron.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
            _chevronHit = new Border { Child = _chevron, Background = Brushes.Transparent, Cursor = Cursors.Hand, Padding = new Thickness(2, 6, 6, 6), VerticalAlignment = VerticalAlignment.Center, ToolTip = L.T("Mostra o nascondi i suoi host") };
            _chevronHit.MouseLeftButtonDown += (_, e) =>
            {
                e.Handled = true;
                _page.ToggleExpanded(_id);
            };

            _icon.SetResourceReference(StyleProperty, "TileGlyph");
            _drawn.SetResourceReference(Shape.StrokeProperty, "LabelOnAccent");
            _tile.Child = _icon;

            _down = Badge("RedSoft", "Red");
            _up = Badge("GreenSoft", "Green");
            _none = Badge("BgFieldAlt", "LabelSecondary");

            _ping = new CheckBox { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
            _ping.SetResourceReference(StyleProperty, "Switch");
            _ping.Click += (_, e) =>
            {
                e.Handled = true;
                if (!_updating)
                {
                    _page.SetGroupMonitor(_id, _ping.IsChecked == true);
                }
            };

            StackPanel badges = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { _down, _up, _none } };

            Grid line = new();
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Put(line, _chevronHit, 0);
            Put(line, _tile, 1);
            Put(line, _name, 2);
            Put(line, badges, 3);
            Put(line, _ping, 4);

            // la riga del menu laterale: alta 36, angoli da 8, scelta come la pagina aperta
            _row = new Button { Content = line, Margin = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 0, 8, 0) };
            _row.SetResourceReference(StyleProperty, "NavItem");
            _row.Margin = new Thickness(0, 0, 0, 1);
            _row.Click += (_, _) => _page.PickGroup(_id);

            // aperto: i suoi host sotto, rientrati, con la riga guida come i titoli sotto un foglio
            Rectangle rail = new() { Width = 1, Margin = new Thickness(0, 2, 12, 2) };
            rail.SetResourceReference(Shape.FillProperty, "Separator");
            _detail.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _detail.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _detail.Children.Add(rail);
            StackPanel inside = new() { Children = { _members, _actions } };
            Put(_detail, inside, 1);

            Children.Add(_row);
            Children.Add(_detail);
        }

        private static void Put(Grid grid, UIElement child, int column)
        {
            Grid.SetColumn(child, column);
            grid.Children.Add(child);
        }

        private Border Badge(string background, string foreground)
        {
            TextBlock text = new() { FontSize = 10.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            text.SetResourceReference(TextBlock.ForegroundProperty, foreground);
            Border badge = new() { Child = text, Visibility = Visibility.Collapsed, Margin = new Thickness(4, 0, 0, 0) };
            badge.SetResourceReference(StyleProperty, "Badge");
            badge.SetResourceReference(Border.BackgroundProperty, background);
            return badge;
        }

        private static void Count(Border badge, int count)
        {
            badge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
            ((TextBlock)badge.Child).Text = count > 999 ? "999+" : count.ToString(CultureInfo.CurrentCulture);
        }

        public void Show(GroupView view, bool selected, bool open, IReadOnlyList<HostRow> members, bool monitorAll, bool locked)
        {
            CultureInfo culture = CultureInfo.CurrentCulture;

            if (_tone != view.Tone)
            {
                _tone = view.Tone;
                _tile.SetResourceReference(Border.BackgroundProperty, view.Tone);
            }

            _row.Tag = selected ? "Picked" : null;
            _name.Text = view.Name;
            string glyph = IconOf(view.Icon);
            if (_glyph != glyph)
            {
                _glyph = glyph;

                if (glyph.StartsWith('M'))
                {
                    _drawn.Data = Geometry.Parse(glyph);
                    _tile.Child = _drawn;
                }
                else
                {
                    _icon.Text = glyph;
                    _tile.Child = _icon;
                }
            }

            Count(_down, view.Down);
            Count(_up, view.Up);
            Count(_none, view.Up == 0 && view.Down == 0 ? view.Total : 0);

            List<string> parts = [view.Total == 1 ? "1 host" : L.F(culture, $"{view.Total} host")];
            if (view.Up > 0) parts.Add(L.F(culture, $"{view.Up} attivi"));
            if (view.Down > 0) parts.Add(view.Down == 1 ? L.T("1 spento") : L.F(culture, $"{view.Down} spenti"));
            if (view.Wait > 0) parts.Add(L.F(culture, $"{view.Wait} da controllare"));
            _row.ToolTip = $"{string.Join(" · ", parts)}\n{view.Hint}";

            // la Mappa non ha un interruttore suo (segue la Nota): il posto resta, le pillole stanno in fila
            _updating = true;
            _ping.IsChecked = view.Monitor;
            _updating = false;
            _ping.Visibility = view.Switch ? Visibility.Visible : Visibility.Hidden;
            _ping.IsEnabled = view.Switch && !locked && (view.Id == GroupViews.All || monitorAll);
            _ping.ToolTip = !view.Switch ? null : view.Id == GroupViews.All
                ? (view.Monitor ? L.T("Ping: il monitoraggio è acceso. Spegnilo per fermare tutti i controlli") : L.T("Ping: il monitoraggio è spento. Accendilo per controllare gli host da soli"))
                : !monitorAll ? L.T("Il monitoraggio è spento: accendilo da Tutti")
                : view.Editable
                    ? view.Monitor
                        ? L.T("Acceso: il monitoraggio controlla questi host, e si vedono in Tutti e sulla mappa. Spegni per metterli da parte")
                        : L.T("Spento: questi host non si controllano e non compaiono in Tutti né sulla mappa. Accendi per riaverli: parte subito un'analisi")
                : view.Monitor ? L.T("Ping: il monitoraggio controlla questi host. Spegni per lasciarli stare") : L.T("Ping: questi host si controllano solo a mano. Accendi per farli controllare dal monitoraggio");

            Fx.Turn(_chevron, open);
            bool opening = open && !Fx.IsOpen(_detail);

            if (open)
            {
                ShowMembers(members);
                ShowActions(view, locked);
            }

            // il dettaglio si apre in altezza, e appena aperto gli host entrano uno dopo l'altro, fino all'ultimo
            Fx.Reveal(_detail, open);

            if (opening && !Motion.Still)
            {
                List<FrameworkElement> rows = [.. _members.Children.OfType<FrameworkElement>()];
                int gap = rows.Count <= 1 ? 16 : Math.Clamp(200 / (rows.Count - 1), 3, 16);

                for (int i = 0; i < rows.Count; i++)
                {
                    Fx.Arrive(rows[i], gap * i);
                }
            }
        }

        private void ShowMembers(IReadOnlyList<HostRow> members)
        {
            _members.Children.Clear();

            if (members.Count == 0)
            {
                TextBlock none = new() { Text = L.T("Nessun host con questi filtri."), FontSize = 11.5, Margin = new Thickness(4, 4, 0, 4) };
                none.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
                _members.Children.Add(none);
                return;
            }

            foreach (HostRow row in members.Take(MembersShown))
            {
                Ellipse dot = new() { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                dot.SetResourceReference(Shape.FillProperty, row.Tone);
                TextBlock name = new() { Text = row.Name.Length > 0 ? row.Name : row.IP, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                name.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
                TextBlock side = new() { Text = row.IsUp ? row.Answer : string.Empty, FontSize = 10.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
                side.SetResourceReference(TextBlock.FontFamilyProperty, "FMono");
                side.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");

                Grid line = new();
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Put(line, dot, 0);
                Put(line, name, 1);
                Put(line, side, 2);

                Button item = new() { Content = line, Height = 26, Padding = new Thickness(6, 0, 6, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, ToolTip = $"{row.IP} · {row.ToneText}" };
                item.SetResourceReference(StyleProperty, "Toolbtn");
                item.Height = 26;
                item.HorizontalContentAlignment = HorizontalAlignment.Stretch;
                HostRow picked = row;
                item.Click += (_, _) => _page.PickMember(picked);
                _members.Children.Add(item);
            }

            if (members.Count > MembersShown)
            {
                TextBlock words = new() { Text = L.F(CultureInfo.CurrentCulture, $"e altri {members.Count - MembersShown}…"), FontSize = 11.5 };
                words.SetResourceReference(TextBlock.ForegroundProperty, "AccentInk");
                Button more = new() { Content = words, Height = 24, Padding = new Thickness(6, 0, 6, 0), HorizontalAlignment = HorizontalAlignment.Left, ToolTip = L.T("Mostra tutto il gruppo nella tabella") };
                more.SetResourceReference(StyleProperty, "Toolbtn");
                more.Height = 24;
                more.Click += (_, _) => _page.PickGroup(_id);
                _members.Children.Add(more);
            }
        }

        private void ShowActions(GroupView view, bool locked)
        {
            _actions.Children.Clear();

            Button check = Link("", view.Id switch
            {
                GroupViews.All => L.T("Controlla tutto"),
                ScanGroups.Note => L.T("Controlla la nota"),
                GroupViews.Mapped => L.T("Controlla la mappa"),
                GroupViews.Found => L.T("Riprova l'intervallo"),
                _ => L.T("Analizza")
            });
            bool running = _page._ws.Session.IsRunning;
            check.IsEnabled = !locked && !running && (!view.Editable || view.Targets.Count > 0);
            check.ToolTip = view.Editable ? (view.Targets.Count == 0 ? L.T("Il gruppo è vuoto: aggiungi reti o indirizzi con Modifica") : L.F($"Analizza {string.Join(", ", view.Targets)}")) : view.Hint;
            check.Click += async (_, _) => await _page.CheckGroup(_id);
            _actions.Children.Add(check);

            // la Ricerca e' di passaggio: si svuota quando non serve piu'
            if (view.Id == GroupViews.Found)
            {
                bool kept = _page._ws.Settings.KeepFound;
                Button keep = Link(kept ? "\uE73E" : "\uE81C", kept ? L.T("Ricordati") : L.T("Ricorda"));
                keep.IsEnabled = !locked;
                keep.ToolTip = kept
                    ? L.T("Restano anche alla prossima apertura, con quando si sono visti l'ultima volta. Un clic: di nuovo solo finché DuckNote è aperto")
                    : L.T("Ora restano finché DuckNote è aperto. Un clic li tiene anche per la prossima volta, con quando si sono visti l'ultima");
                keep.Click += (_, _) => _page._ws.SetKeepFound(!kept);
                _actions.Children.Add(keep);

                Button clear = Link("\uE74D", L.T("Svuota"));
                clear.IsEnabled = !locked && !running;
                clear.ToolTip = L.T("Toglie dalla tabella gli host trovati al volo: quelli della nota e dei gruppi restano");
                clear.Click += (_, _) => _page.ClearFound();
                _actions.Children.Add(clear);
            }

            // gli indirizzi, uno per casella: per Tutti e per i gruppi che hanno una rete
            if (view.Id == GroupViews.All || view.Targets.Any(target => target.Contains('/')))
            {
                Button addresses = Link("\uE80A", L.T("Indirizzi"));
                addresses.IsEnabled = !locked;
                addresses.ToolTip = L.T("Una rete, un indirizzo per casella: usati, scritti ma muti, che rispondono ma non sono scritti, liberi");
                addresses.Click += (_, _) => _page.OpenAddresses(view.Targets.FirstOrDefault(target => target.Contains('/')));
                _actions.Children.Add(addresses);
            }

            if (view.Editable)
            {
                Button edit = Link("", L.T("Modifica"));
                edit.IsEnabled = !locked;
                edit.Click += (_, _) =>
                {
                    if (_page._ws.Groups.Find(_id) is { } group)
                    {
                        _page.EditGroup(group);
                    }
                };
                _actions.Children.Add(edit);
            }
        }

        private static Button Link(string icon, string text)
        {
            TextBlock glyph = new() { Text = icon, FontSize = 10, VerticalAlignment = VerticalAlignment.Center };
            glyph.SetResourceReference(StyleProperty, "Icon");
            glyph.FontSize = 10;
            glyph.SetResourceReference(TextBlock.ForegroundProperty, "AccentRing");
            TextBlock words = new() { Text = text, FontSize = 11.5, Margin = new Thickness(5, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
            words.SetResourceReference(TextBlock.ForegroundProperty, "AccentInk");
            Button button = new() { Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { glyph, words } }, Height = 24, Padding = new Thickness(6, 0, 6, 0), Margin = new Thickness(0, 0, 4, 0) };
            button.SetResourceReference(StyleProperty, "Toolbtn");
            button.Height = 24;
            return button;
        }
    }
}
