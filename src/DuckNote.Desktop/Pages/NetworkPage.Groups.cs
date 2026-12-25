using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using DuckNote.App.Scanning;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Groups;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// I gruppi della pagina Rete, a sinistra della tabella, come le voci del menu laterale: una
/// riga per gruppo con la freccia, la tessera colorata, il nome, le pillole degli host spenti
/// (rosse) e attivi (verdi) e l'interruttore Ping (il monitoraggio li controlla o no). La riga
/// scelta e' evidenziata come la pagina aperta nel menu; aperto, un gruppo mostra rientrati i suoi
/// host (un clic apre la scheda) e i suoi comandi, come i titoli sotto un foglio. Un clic sceglie
/// il gruppo: la tabella mostra i suoi host, e i filtri e la ricerca lavorano dentro di lui. In
/// testa Tutti, poi la Nota, la Mappa (gli apparati disegnati, senza interruttore: seguono la
/// Nota), i gruppi propri e la Ricerca (quello che si trova al volo, che non si salva).
/// </summary>
public sealed partial class NetworkPage
{
    private readonly StackPanel _groupList = new() { Spacing = 1, Margin = new Thickness(0, 0, 0, 12) };
    private readonly Dictionary<string, GroupCard> _groupCards = [];
    private readonly HashSet<string> _expanded = [];
    private readonly TextBlock _groupCount = new() { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
    private string _groupOrder = string.Empty;

    /// <summary>Quanti host di un gruppo aperto si elencano sotto di lui.</summary>
    private const int MembersShown = 8;

    private Control GroupsPanel()
    {
        // la testata come quella dei fogli: il nome piccolo, quanti sono, il "+"
        TextBlock title = new() { Text = L.T("Gruppi"), FontSize = 11.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        title.Bind(TextBlock.ForegroundProperty, title.GetResourceObservable("LabelTertiary"));
        _groupCount.Bind(TextBlock.ForegroundProperty, _groupCount.GetResourceObservable("LabelTertiary"));

        Button add = new() { Theme = Themes.Of("Tool"), Width = 26, Height = 26, MinWidth = 26, Content = Icon("add", 12) };
        ToolTip.SetTip(add, L.T("Nuovo gruppo: reti, intervalli e indirizzi da analizzare e controllare insieme"));
        add.Click += async (_, _) => await EditGroup(null);

        Grid head = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(10, 4, 4, 4) };
        head.Children.Add(title);
        head.Children.Add(Cell(_groupCount, 1));
        head.Children.Add(Cell(add, 2));

        ScrollViewer scroll = new()
        {
            Content = GroupsWithPlate(),
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };

        Grid panel = new() { RowDefinitions = new RowDefinitions("Auto,*") };
        panel.Children.Add(head);
        panel.Children.Add(Row(scroll, 1));
        return panel;
    }

    /// <summary>Le schede dei gruppi, coi numeri di adesso: si rifanno solo se i gruppi cambiano.</summary>
    private void FillGroups()
    {
        IReadOnlyList<HostRow> rows = [.. _ws.Session.Rows.Where(row => _query.Matches(row.Facts()))];
        IReadOnlyList<GroupView> views = GroupViews.Build(rows, _ws.Groups, _ws.Settings.MonitorEnabled, _ws.GroupFlags, map: _ws.Session.Rows.Any(row => row.OnMap), keepFound: _ws.Settings.KeepFound);

        int own = _ws.Groups.All.Count;
        _groupCount.Text = own == 0 ? string.Empty : own == 1 ? L.T("1 gruppo") : L.F(CultureInfo.CurrentCulture, $"{own} gruppi");

        string order = string.Join('|', views.Select(view => view.Id));
        if (order != _groupOrder)
        {
            _groupOrder = order;
            _groupList.Children.Clear();

            foreach (GroupView view in views)
            {
                if (!_groupCards.TryGetValue(view.Id, out GroupCard? card))
                {
                    card = new GroupCard(this, view.Id);
                    _groupCards[view.Id] = card;
                }

                _groupList.Children.Add(card);
            }

            foreach (string gone in _groupCards.Keys.Except(views.Select(view => view.Id)).ToList())
            {
                _groupCards.Remove(gone);
            }
        }

        bool locked = _ws.IsLocked;
        foreach (GroupView view in views)
        {
            bool open = _expanded.Contains(view.Id);
            IReadOnlyList<HostRow> members = open
                ? [.. rows.Where(row => GroupViews.InGroup(view.Id, row, _ws.Groups) && GroupViews.Matches(_state, row))]
                : [];
            _groupCards[view.Id].Show(view, view.Id == _group, open, members, _ws.Settings.MonitorEnabled, locked);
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
        // altro host: la scelta si toglie prima che le righe cambino (togliendo la riga scelta,
        // la tabella ne sceglierebbe un'altra da sola e ne aprirebbe la scheda)
        if (_table.SelectedItem is HostRow chosen && !Wanted(chosen))
        {
            CloseCard();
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
        Later();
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
        Later();
    }

    private void PickMember(HostRow row)
    {
        if (!_visible.Contains(row))
        {
            _all.IsChecked = true;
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
                if (_range.Text is { Length: > 0 } range)
                {
                    await _ws.ScanRange(range.Trim());
                }
                break;
            default:
                await _ws.ScanGroup(id);
                break;
        }
    }

    /// <summary>La riga di un gruppo (e, aperta, i suoi host): aggiornata sul posto, niente si rifa' a ogni giro.</summary>
    private sealed class GroupCard : StackPanel
    {
        private readonly NetworkPage _page;
        private readonly string _id;
        private readonly Button _row;
        private readonly Glyph _chevron = new() { Kind = "right", Width = 9, Height = 9, Thickness = 1.8 };
        private readonly Border _chevronHit;
        private readonly Border _tile = new() { Width = 24, Height = 24, CornerRadius = new CornerRadius(6), VerticalAlignment = VerticalAlignment.Center };
        private readonly Glyph _icon = new() { Width = 14, Height = 14, Foreground = Brushes.White };
        private readonly TextBlock _name = new() { Margin = new Thickness(10, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly Border _down = Badge("RedSoft", "Red");
        private readonly Border _up = Badge("GreenSoft", "Green");
        private readonly Border _none = Badge("BgFieldAlt", "LabelSecondary");
        private readonly OnOff _ping;
        private readonly Grid _detail = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(18, 1, 6, 6), IsVisible = false };
        private readonly StackPanel _members = new() { Spacing = 0 };
        // la colonna e' stretta: quello che non ci sta va a capo, non oltre il bordo
        private readonly WrapPanel _actions = new() { ItemSpacing = 4, LineSpacing = 2, Margin = new Thickness(0, 4, 0, 0) };
        private bool _updating;
        private string _tone = string.Empty;

        public GroupCard(NetworkPage page, string id)
        {
            _page = page;
            _id = id;

            _chevron.Bind(Glyph.ForegroundProperty, _chevron.GetResourceObservable("LabelTertiary"));
            _chevronHit = new Border { Child = _chevron, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Padding = new Thickness(2, 6, 6, 6), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(_chevronHit, L.T("Mostra o nascondi i suoi host"));
            _chevronHit.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                _page.ToggleExpanded(_id);
            };

            _tile.Child = _icon;

            _ping = Kit.Switch(false, on =>
            {
                if (!_updating)
                {
                    _page.SetGroupMonitor(_id, on);
                }
            });
            _ping.VerticalAlignment = VerticalAlignment.Center;
            _ping.Margin = new Thickness(6, 0, 0, 0);
            // il clic dell'interruttore non risale alla riga: accende o spegne, non sceglie il gruppo
            _ping.Click += (_, e) => e.Handled = true;

            StackPanel badges = new() { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { _down, _up, _none } };

            Grid line = new() { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto,Auto") };
            line.Children.Add(_chevronHit);
            line.Children.Add(Cell(_tile, 1));
            line.Children.Add(Cell(_name, 2));
            line.Children.Add(Cell(badges, 3));
            line.Children.Add(Cell(_ping, 4));

            // la riga del menu laterale: alta 36, angoli da 8, scelta come la pagina aperta
            _row = new Button { Theme = Themes.Of("Nav"), Content = line, Margin = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 0, 8, 0) };
            _row.Click += (_, _) => _page.PickGroup(_id);

            // aperto: i suoi host sotto, rientrati, con la riga guida come i titoli sotto un foglio
            Border rail = new() { Width = 1, Margin = new Thickness(0, 2, 12, 2) };
            rail.Bind(Border.BackgroundProperty, rail.GetResourceObservable("Separator"));
            _detail.Children.Add(rail);
            _detail.Children.Add(Cell(new StackPanel { Children = { _members, _actions } }, 1));

            Children.Add(_row);
            Children.Add(_detail);
        }

        private static Border Badge(string background, string foreground)
        {
            TextBlock text = new();
            text.Bind(TextBlock.ForegroundProperty, text.GetResourceObservable(foreground));
            Border badge = new() { Classes = { "badge" }, Child = text, IsVisible = false };
            badge.Bind(Border.BackgroundProperty, badge.GetResourceObservable(background));
            return badge;
        }

        private static void Count(Border badge, int count)
        {
            badge.IsVisible = count > 0;
            ((TextBlock)badge.Child!).Text = count > 999 ? "999+" : count.ToString(CultureInfo.CurrentCulture);
        }

        public void Show(GroupView view, bool selected, bool open, IReadOnlyList<HostRow> members, bool monitorAll, bool locked)
        {
            CultureInfo culture = CultureInfo.CurrentCulture;

            if (_tone != view.Tone)
            {
                _tone = view.Tone;
                _tile.Bind(Border.BackgroundProperty, _tile.GetResourceObservable(view.Tone));
            }

            _row.Classes.Set("picked", selected);
            _name.Text = view.Name;
            _icon.Kind = view.Icon;

            Count(_down, view.Down);
            Count(_up, view.Up);
            // nessuno acceso o spento: il numero degli host, grigio
            Count(_none, view.Up == 0 && view.Down == 0 ? view.Total : 0);
            _none.IsVisible = view.Up == 0 && view.Down == 0;

            List<string> parts = [view.Total == 1 ? "1 host" : L.F(culture, $"{view.Total} host")];
            if (view.Up > 0) parts.Add(L.F(culture, $"{view.Up} attivi"));
            if (view.Down > 0) parts.Add(view.Down == 1 ? L.T("1 spento") : L.F(culture, $"{view.Down} spenti"));
            if (view.Wait > 0) parts.Add(L.F(culture, $"{view.Wait} da controllare"));
            ToolTip.SetTip(_row, $"{string.Join(" · ", parts)}\n{view.Hint}");

            // l'interruttore: Tutti e' il monitoraggio intero; gli altri contano solo se e' acceso.
            // La Mappa non ne ha uno suo (segue la Nota): il posto resta, le pillole stanno in fila
            _updating = true;
            _ping.IsChecked = view.Monitor;
            _updating = false;
            _ping.Opacity = view.Switch ? 1 : 0;
            _ping.IsHitTestVisible = view.Switch;
            _ping.Focusable = view.Switch;
            _ping.IsEnabled = view.Switch && !locked && (view.Id == GroupViews.All || monitorAll);
            ToolTip.SetTip(_ping, !view.Switch ? null : view.Id == GroupViews.All
                ? (view.Monitor ? L.T("Ping: il monitoraggio è acceso. Spegnilo per fermare tutti i controlli") : L.T("Ping: il monitoraggio è spento. Accendilo per controllare gli host da soli"))
                : !monitorAll ? L.T("Il monitoraggio è spento: accendilo da Tutti")
                : view.Editable
                    ? view.Monitor
                        ? L.T("Acceso: il monitoraggio controlla questi host, e si vedono in Tutti e sulla mappa. Spegni per metterli da parte")
                        : L.T("Spento: questi host non si controllano e non compaiono in Tutti né sulla mappa. Accendi per riaverli: parte subito un'analisi")
                : view.Monitor ? L.T("Ping: il monitoraggio controlla questi host. Spegni per lasciarli stare") : L.T("Ping: questi host si controllano solo a mano. Accendi per farli controllare dal monitoraggio"));

            Motion.Turn(_chevron, open);
            bool opening = open && !Motion.IsOpen(_detail);

            if (open)
            {
                ShowMembers(members);
                ShowActions(view, locked);
            }

            // il dettaglio si apre in altezza, e appena aperto gli host entrano uno dopo l'altro, fino all'ultimo
            Motion.Reveal(_detail, open);

            if (opening)
            {
                Motion.Cascade([.. _members.Children], step: 16, ms: 260, slide: 10, spread: 200);
            }
        }

        private void ShowMembers(IReadOnlyList<HostRow> members)
        {
            _members.Children.Clear();

            if (members.Count == 0)
            {
                TextBlock none = new() { Text = L.T("Nessun host con questi filtri."), FontSize = 11.5, Margin = new Thickness(4, 4, 0, 4) };
                none.Bind(TextBlock.ForegroundProperty, none.GetResourceObservable("LabelTertiary"));
                _members.Children.Add(none);
                return;
            }

            foreach (HostRow row in members.Take(MembersShown))
            {
                Ellipse dot = new() { Width = 7, Height = 7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
                dot.Bind(Shape.FillProperty, dot.GetResourceObservable(row.Tone));
                TextBlock name = new() { Text = row.Name.Length > 0 ? row.Name : row.IP, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
                name.Bind(TextBlock.ForegroundProperty, name.GetResourceObservable("LabelSecondary"));
                TextBlock side = new() { Text = row.IsUp ? row.Answer : string.Empty, FontSize = 10.5, FontFamily = Mono, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) };
                side.Bind(TextBlock.ForegroundProperty, side.GetResourceObservable("LabelTertiary"));

                Grid line = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
                line.Children.Add(dot);
                line.Children.Add(Cell(name, 1));
                line.Children.Add(Cell(side, 2));

                Button item = new() { Theme = Themes.Of("MenuRow"), Content = line, Height = 26, Padding = new Thickness(6, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
                ToolTip.SetTip(item, $"{row.IP} · {row.ToneText}");
                HostRow picked = row;
                item.Click += (_, _) => _page.PickMember(picked);
                _members.Children.Add(item);
            }

            if (members.Count > MembersShown)
            {
                Button more = new() { Theme = Themes.Of("MenuRow"), Height = 24, Padding = new Thickness(6, 0), Content = new TextBlock { Text = L.F(CultureInfo.CurrentCulture, $"e altri {members.Count - MembersShown}…"), FontSize = 11.5 } };
                ((TextBlock)more.Content).Bind(TextBlock.ForegroundProperty, ((TextBlock)more.Content).GetResourceObservable("AccentInk"));
                ToolTip.SetTip(more, L.T("Mostra tutto il gruppo nella tabella"));
                more.Click += (_, _) => _page.PickGroup(_id);
                _members.Children.Add(more);
            }
        }

        private void ShowActions(GroupView view, bool locked)
        {
            _actions.Children.Clear();

            bool running = _page._ws.Session.IsRunning;
            Button check = Link("refresh", view.Id switch
            {
                GroupViews.All => L.T("Controlla tutto"),
                ScanGroups.Note => L.T("Controlla la nota"),
                GroupViews.Mapped => L.T("Controlla la mappa"),
                GroupViews.Found => L.T("Riprova l'intervallo"),
                _ => L.T("Analizza")
            });
            check.IsEnabled = !locked && !running && (!view.Editable || view.Targets.Count > 0);
            ToolTip.SetTip(check, view.Editable ? (view.Targets.Count == 0 ? L.T("Il gruppo è vuoto: aggiungi reti o indirizzi con Modifica") : L.F($"Analizza {string.Join(", ", view.Targets)}")) : view.Hint);
            check.Click += async (_, _) => await _page.CheckGroup(_id);
            _actions.Children.Add(check);

            // la Ricerca e' di passaggio: si svuota quando non serve piu'
            if (view.Id == GroupViews.Found)
            {
                bool kept = _page._ws.Settings.KeepFound;
                Button keep = Link(kept ? "check" : "history", kept ? L.T("Ricordati") : L.T("Ricorda"));
                keep.IsEnabled = !locked;
                ToolTip.SetTip(keep, kept
                    ? L.T("Restano anche alla prossima apertura, con quando si sono visti l'ultima volta. Un clic: di nuovo solo finché DuckNote è aperto")
                    : L.T("Ora restano finché DuckNote è aperto. Un clic li tiene anche per la prossima volta, con quando si sono visti l'ultima"));
                keep.Click += (_, _) => _page._ws.SetKeepFound(!kept);
                _actions.Children.Add(keep);

                Button clear = Link("trash", L.T("Svuota"));
                clear.IsEnabled = !locked && !running;
                ToolTip.SetTip(clear, L.T("Toglie dalla tabella gli host trovati al volo: quelli della nota e dei gruppi restano"));
                clear.Click += (_, _) => _page.ClearFound();
                _actions.Children.Add(clear);
            }

            // gli indirizzi, uno per casella: per Tutti e per i gruppi che hanno una rete
            if (view.Id == GroupViews.All || view.Targets.Any(target => target.Contains('/')))
            {
                Button addresses = Link("grid", L.T("Indirizzi"));
                addresses.IsEnabled = !locked;
                ToolTip.SetTip(addresses, L.T("Una rete, un indirizzo per casella: usati, scritti ma muti, che rispondono ma non sono scritti, liberi"));
                addresses.Click += (_, _) => _page.OpenAddresses(view.Targets.FirstOrDefault(target => target.Contains('/')));
                _actions.Children.Add(addresses);
            }

            if (view.Editable)
            {
                Button edit = Link("edit", L.T("Modifica"));
                edit.IsEnabled = !locked;
                edit.Click += async (_, _) =>
                {
                    if (_page._ws.Groups.Find(_id) is { } group)
                    {
                        await _page.EditGroup(group);
                    }
                };
                _actions.Children.Add(edit);
            }
        }

        private static Button Link(string icon, string text)
        {
            Glyph glyph = new() { Kind = icon, Width = 10, Height = 10 };
            glyph.Bind(Glyph.ForegroundProperty, glyph.GetResourceObservable("AccentRing"));
            TextBlock words = new() { Text = text, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center };
            words.Bind(TextBlock.ForegroundProperty, words.GetResourceObservable("AccentInk"));
            return new Button
            {
                Theme = Themes.Of("MenuRow"),
                Height = 24,
                Padding = new Thickness(6, 0),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { glyph, words } }
            };
        }
    }
}
