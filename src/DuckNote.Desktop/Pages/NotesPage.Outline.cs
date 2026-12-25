using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DuckNote.Desktop.Notes;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Pdf;
using DuckNote.Notes.Outline;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// L'indice della nota, nella sidebar: i libri (ognuno una cartella sul disco), dentro i loro
/// fogli con la tessera colorata e, sotto, i titoli H1 e H2 (che si aprono e chiudono); la ricerca
/// nei fogli, un libro o un foglio nuovo, il nome che si cambia con un doppio clic. Le righe le mette in fila <see cref="OutlineTree"/>, lo stesso
/// della versione WPF.
/// </summary>
public sealed partial class NotesPage
{
    // le misure delle righe: il libro, il foglio con la sua anteprima, i titoli lungo il loro filo
    private const double BookTall = 34;
    private const double SheetTall = 44;
    private const double HeadingTall = 25;
    private const double SheetIndent = 8;
    private const double Fold = 16;
    private const double TileSide = 24;
    private const double TileAir = 2;

    private static readonly string[] TileTokens = ["Orange", "Blue", "Green", "Pink", "Purple", "Teal", "Red", "Indigo", "Yellow"];

    private readonly DockPanel _navigator = new();
    private readonly StackPanel _rows = new() { Margin = new Thickness(10, 0, 10, 6) };
    private const double FilterTall = 26;
    private readonly TextBox _filter = new() { PlaceholderText = L.T("Cerca nelle pagine"), Height = FilterTall, MinHeight = 0, FontSize = 12, Padding = new Thickness(9, 3, 9, 3), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 4), IsVisible = false };
    private bool _filterWave;
    private readonly TextBlock _count = new() { FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ToggleButton _findSheets = new() { Width = 26, Height = 26 };
    private readonly Dictionary<string, bool> _open = new(StringComparer.Ordinal);

    /// <summary>La riga di cui si sta cambiando il nome (la sua chiave: "p:" un foglio, "v:" un libro).</summary>
    private string? _renaming;

    /// <summary>L'indice dei fogli: la finestra lo mette al centro della sidebar.</summary>
    public Control Navigator => _navigator;

    private void BuildOutline()
    {
        // in testa quanti fogli ci sono, come nelle Note, e i tre comandi dell'elenco
        Grid head = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), Margin = new Thickness(18, 2, 12, 4) };
        _count.Bind(TextBlock.ForegroundProperty, _count.GetResourceObservable("Label"));

        _findSheets.Theme = Find("ToolToggle");
        _findSheets.Focusable = true;
        Avalonia.Automation.AutomationProperties.SetName(_findSheets, L.T("Cerca nelle pagine"));
        _findSheets.Content = new Glyph { Kind = "search", Width = 12, Height = 12 };
        ToolTip.SetTip(_findSheets, OperatingSystem.IsMacOS() ? L.T("Cerca nelle pagine (⌘⇧F)") : L.T("Cerca nelle pagine (Ctrl+Maiusc+F)"));
        _findSheets.Click += (_, _) => ShowFilter(_findSheets.IsChecked == true);

        Button add = new() { Width = 26, Height = 26, Theme = Find("Tool"), Content = new Glyph { Kind = "add", Width = 12, Height = 12 }, Margin = new Thickness(2, 0, 0, 0) };
        ToolTip.SetTip(add, L.T("Nuova pagina, nel libro aperto"));
        add.Focusable = true;
        Avalonia.Automation.AutomationProperties.SetName(add, L.T("Nuova pagina"));
        add.Click += (_, _) => AddSheet();

        Button book = new() { Width = 26, Height = 26, Theme = Find("Tool"), Content = new Glyph { Kind = "book", Width = 12, Height = 12 }, Margin = new Thickness(2, 0, 0, 0) };
        ToolTip.SetTip(book, L.T("Nuovo libro: una cartella con le sue pagine"));
        book.Focusable = true;
        Avalonia.Automation.AutomationProperties.SetName(book, L.T("Nuovo libro"));
        book.Click += (_, _) => AddBook();

        Grid.SetColumn(_findSheets, 1);
        Grid.SetColumn(book, 2);
        Grid.SetColumn(add, 3);
        head.Children.Add(_count);
        head.Children.Add(_findSheets);
        head.Children.Add(book);
        head.Children.Add(add);

        _filter.TextChanged += (_, _) =>
        {
            // si cerca: i libri e i fogli trovati arrivano con una piccola onda, l'elenco non salta
            _filterWave = true;
            RefreshOutline();
        };
        _filter.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                ShowFilter(false);
                FocusText();
                e.Handled = true;
            }
        };

        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(_filter, Dock.Top);
        _navigator.Children.Add(head);
        _navigator.Children.Add(_filter);
        // sotto le righe l'evidenza del foglio aperto, che scivola da uno all'altro; sopra, la linea
        // che dice dove andra' il libro trascinato
        _plate.Bind(Border.BackgroundProperty, _plate.GetResourceObservable("AccentSoft"));
        _plate.RenderTransform = _plateShift;
        _rows.LayoutUpdated += (_, _) =>
        {
            FillRows();
            PlacePlate();
        };
        // preferiti, recenti e libri scorrono insieme: con tanti preferiti i libri non si schiacciano
        _outlineView.Content = new StackPanel { Children = { _quick, _booksHead, new Panel { Children = { _plate, _rows, _dropLine } } } };
        _navigator.Children.Add(_outlineView);
    }

    public void ShowFilter(bool on)
    {
        _findSheets.IsChecked = on;

        if (on)
        {
            SidebarWanted?.Invoke();
            Unfold(true);

            // aperta da tastiera mentre si scrive: l'editor lascia il cursore, il fuoco di Avalonia
            // passa dal foglio alla casella (cosi' il WebView lo perde davvero e rilascia la
            // tastiera) e sul Mac la vista di Avalonia torna first responder. Altrimenti quel che
            // si scrive finirebbe nel foglio.
            Call("dn.blur && dn.blur()");
            _web.Focus();
            _filter.Focus();
            NativeFocus.Take(TopLevel.GetTopLevel(this));
            _filter.SelectAll();
            return;
        }

        _filter.Text = string.Empty;
        Unfold(false);
    }

    /// <summary>
    /// La casella della ricerca si apre scendendo sotto la riga dei libri e si richiude salendo:
    /// l'elenco sotto scivola, non salta.
    /// </summary>
    private void Unfold(bool open)
    {
        void Size(double t)
        {
            _filter.Height = FilterTall * t;
            _filter.Opacity = t;
            _filter.Margin = new Thickness(12, 0, 12, 4 * t);
        }

        if (open)
        {
            if (_filter.IsVisible && !Motion.IsRunning((_filter, "unfold")))
            {
                return;
            }

            double from = _filter.IsVisible ? _filter.Height / FilterTall : 0;
            _filter.IsVisible = true;
            Size(from);
            Motion.Tween((_filter, "unfold"), from, 1, 240, Size, () => Size(1), Curves.ExpoOut());
            return;
        }

        if (!_filter.IsVisible)
        {
            return;
        }

        Motion.Tween((_filter, "unfold"), _filter.Height / FilterTall, 0, 170, Size, () =>
        {
            _filter.IsVisible = false;
            Size(1);
        }, Curves.CubicIn);
    }

    /// <summary>Una riga dell'elenco gia' fatta: finche' il suo aspetto non cambia resta quella.</summary>
    private sealed class RowView
    {
        public required OutlineRow Row { get; set; }
        public required string Look { get; init; }
        public Button Item { get; set; } = null!;
        public Glyph? Mark { get; set; }
        public Border? Thread { get; set; }
        public TextBlock? Under { get; set; }
        public bool IsFilled { get; set; }
    }

    private readonly Dictionary<string, RowView> _views = new(StringComparer.Ordinal);

    /// <summary>Il ramo che si sta aprendo o chiudendo.</summary>
    private sealed class Folding(string key, Control[] rows, double[] tall, Control[] rest)
    {
        /// <summary>Le righe oltre il bordo della vista: non si muovono, si mettono a posto dopo.</summary>
        public Control[] Rest { get; } = rest;
        public string Key { get; } = key;
        public Control[] Rows { get; } = rows;
        public double[] Tall { get; } = tall;
        public double[] Parts { get; } = [.. tall.Select(_ => -1d)];
        public double Total { get; } = tall.Sum();
        public double Shown { get; set; }
        public bool Opening { get; set; }
    }

    private Folding? _fold;

    /// <summary>
    /// Un libro, o una pagina con i suoi titoli, si apre e si chiude come una tendina
    /// (<see cref="Curtain"/>). Un altro clic a meta' strada la fa tornare indietro da dov'e'. A
    /// movimento finito le righe chiuse, ormai alte zero, si tolgono e basta: l'elenco non si rifa'.
    /// </summary>
    private void Flip(OutlineRow row)
    {
        Settle();
        string key = row.Key;

        if (_fold is { } now)
        {
            if (now.Key == key)
            {
                Roll(now, !now.Opening);
                return;
            }

            EndFold();
        }

        if (!_views.TryGetValue(key, out RowView? view))
        {
            return;
        }

        bool opening = !view.Row.IsOpen;

        if (opening)
        {
            _open[key] = true;
            RefreshOutline();
        }

        Control[] kids = [.. Kids(row)];
        double[] tall = [.. kids.Select(kid => TallOf((OutlineRow)kid.Tag!) + AirOf((OutlineRow)kid.Tag!))];
        double room = view.Item.TranslatePoint(new Point(0, view.Item.Bounds.Height), _outlineView) is { } bottom ? _outlineView.Bounds.Height - bottom.Y : double.MaxValue;
        int reach = Curtain.Reach(tall, room);
        Folding fold = new(key, kids[..reach], tall[..reach], kids[reach..]);

        foreach (Control far in fold.Rest)
        {
            far.IsVisible = false;
        }

        fold.Shown = opening ? 0 : fold.Total;
        _fold = fold;
        Roll(fold, opening);
    }

    private void Roll(Folding fold, bool opening)
    {
        fold.Opening = opening;

        if (_views.TryGetValue(fold.Key, out RowView? head) && head.Mark is { } mark)
        {
            Turn(mark, opening);
        }

        Motion.Tween((_rows, "fold"), fold.Shown, opening ? fold.Total : 0, Curtain.Milliseconds(fold.Total),
            shown => Draw(fold, shown), EndFold, opening ? Curves.CubicOut : Curves.CubicInOut);
    }

    private static void Draw(Folding fold, double shown)
    {
        fold.Shown = shown;
        double before = 0;

        for (int i = 0; i < fold.Rows.Length; i++)
        {
            double tall = fold.Tall[i];
            double part = Curtain.Part(shown, before, tall);
            before += tall;

            if (fold.Parts[i] == part)
            {
                continue;
            }

            fold.Parts[i] = part;
            Control row = fold.Rows[i];
            double air = AirOf((OutlineRow)row.Tag!);
            row.ClipToBounds = true;
            row.Height = Math.Min(part, tall - air);
            row.Margin = new Thickness(0, 0, 0, Math.Max(0, part - (tall - air)));
            row.Opacity = part / tall;
        }
    }

    private void EndFold()
    {
        if (_fold is not { } fold)
        {
            return;
        }

        Motion.Stop((_rows, "fold"));
        _fold = null;

        if (fold.Opening)
        {
            foreach (Control row in fold.Rows)
            {
                row.ClipToBounds = false;
                row.Height = double.NaN;
                row.Margin = new Thickness(0, 0, 0, AirOf((OutlineRow)row.Tag!));
                row.Opacity = 1;
            }

            Later(fold.Rest.Select<Control, Action>(row => () => row.IsVisible = true));
            return;
        }

        _open[fold.Key] = false;

        foreach (Control row in fold.Rows)
        {
            row.IsVisible = false;
        }

        // le righe chiuse non si riusano: se il ramo si riapre nascono nuove
        foreach (Control row in fold.Rows.Concat(fold.Rest))
        {
            _views.Remove(((OutlineRow)row.Tag!).Key);
        }

        Later(fold.Rows.Concat(fold.Rest).Select<Control, Action>(row => () => _rows.Children.Remove(row)));
    }

    private readonly Queue<Action> _chores = new();
    private DispatcherTimer? _choreTimer;

    /// <summary>
    /// Il lavoro che resta a movimento finito, poche righe alla volta: sono righe che non si vedono,
    /// e farle tutte insieme in un libro lungo sarebbe di nuovo uno scatto. In fondo l'indice si
    /// controlla da capo, con quel che e' cambiato nel frattempo.
    /// </summary>
    private void Later(IEnumerable<Action> chores)
    {
        foreach (Action chore in chores)
        {
            _chores.Enqueue(chore);
        }

        _chores.Enqueue(RefreshOutline);
        _choreTimer ??= new DispatcherTimer(TimeSpan.FromMilliseconds(8), DispatcherPriority.Background, (_, _) =>
        {
            for (int i = 0; i < Curtain.Chores && _chores.Count > 0; i++)
            {
                _chores.Dequeue()();
            }

            if (_chores.Count == 0)
            {
                _choreTimer!.Stop();
            }
        });
        _choreTimer.Start();
    }

    /// <summary>Quello che resta si finisce subito: sta per cominciare altro.</summary>
    private void Settle()
    {
        _choreTimer?.Stop();

        while (_chores.TryDequeue(out Action? chore))
        {
            chore();
        }
    }

    private static double TallOf(OutlineRow row) => row.IsVolume ? BookTall : row.IsPage ? SheetTall : HeadingTall;

    /// <summary>L'aria sotto una riga; i titoli non ne hanno, il loro filo e' continuo.</summary>
    private static double AirOf(OutlineRow row) => row.IsVolume || row.IsPage ? 1 : 0;

    /// <summary>Le righe che stanno sotto a questa nell'albero, finche' non si risale al suo livello.</summary>
    private List<Control> Kids(OutlineRow row)
    {
        List<Control> shown = [.. _rows.Children];
        int at = shown.FindIndex(child => child.Tag is OutlineRow mine && mine.Key == row.Key);
        List<Control> kids = [];

        for (int i = at + 1; at >= 0 && i < shown.Count && shown[i].Tag is OutlineRow below && below.Depth > row.Depth; i++)
        {
            kids.Add(shown[i]);
        }

        return kids;
    }

    /// <summary>Rifa l'indice, se e' cambiato qualcosa (si chiama a ogni modifica del foglio).</summary>
    private void RefreshOutline()
    {
        ShowQuick();

        // a meta' tendina l'albero non si tocca: ci pensa la fine del movimento
        if (_fold is not null)
        {
            return;
        }

        string wanted = _filter.Text ?? string.Empty;
        OutlineVolume[] shelf = _ws.IsLocked ? [] : [.. Shelf()];
        IReadOnlyList<OutlineRow> rows = _ws.IsLocked ? [] : OutlineTree.Build(shelf, _front ? _sheet?.Id : null, wanted, _open);
        RememberFolds(shelf);

        int pages = _ws.Book.Sheets.Count;
        int books = _ws.Book.Volumes.Count;
        string many = string.Create(CultureInfo.CurrentCulture, $"{(books == 1 ? L.T("1 libro") : L.F($"{books} libri"))} · {(pages == 1 ? L.T("1 pagina") : L.F($"{pages} pagine"))}");
        if (!_ws.AutomaticAllowed)
        {
            many += " · " + DuckNote.Notes.Settings.WorkModes.Label(_ws.Settings.WorkMode);
        }

        _count.Text = DuckNote.Notes.Status.OutlineStatus.Caption(pages, rows.Count == 0 && !string.IsNullOrWhiteSpace(wanted), rows.Count > 0 && rows[0].Near);
        ToolTip.SetTip(_count, many);

        if (Arrange(rows))
        {
            PlacePlate();
        }

        if (_filterWave)
        {
            _filterWave = false;
            Motion.Cascade([.. _rows.Children], step: 14, ms: 220, slide: 8, spread: 240);
        }

        // un foglio (o un libro) appena creato entra scivolando, come le righe di un elenco nuovo
        if (_arriving is { } fresh)
        {
            _arriving = null;

            // in cascata: un libro spostato con le sue pagine entra riga dopo riga, dall'alto
            Motion.Cascade([.. _rows.Children.Where(child => child.Tag is OutlineRow shown && fresh(shown))], step: 18, ms: 320, slide: 18, spread: 200);
        }
    }

    /// <summary>
    /// Mette in fila le righe tenendo quelle che ci sono gia': se ne rifa' una solo quando cambia il
    /// suo aspetto, e aprire un ramo, scrivere o cambiare foglio non rifanno l'elenco.
    /// </summary>
    private bool Arrange(IReadOnlyList<OutlineRow> rows)
    {
        List<RowView> next = new(rows.Count);
        bool changed = rows.Count != _rows.Children.Count;

        foreach (OutlineRow row in rows)
        {
            string look = LookOf(row);

            if (!_views.TryGetValue(row.Key, out RowView? view) || view.Look != look)
            {
                view = Row(row, look);
            }

            changed |= next.Count >= _rows.Children.Count || !ReferenceEquals(_rows.Children[next.Count], view.Item) || view.Row.IsCurrent != row.IsCurrent;
            view.Row = row;
            view.Item.Tag = row;

            if (view.Under is { } under && under.Text != Under(row))
            {
                under.Text = Under(row);
            }

            if (view.Mark is { } mark && !Motion.IsRunning((mark, "turn")))
            {
                ((RotateTransform)mark.RenderTransform!).Angle = row.IsOpen ? 90 : 0;
            }

            if (view.Thread is { } thread)
            {
                thread.Margin = ThreadOf(row);
            }

            next.Add(view);
        }

        if (!changed)
        {
            return false;
        }

        StopBookDrag();
        HashSet<Control> kept = [.. next.Select(view => view.Item)];

        for (int i = _rows.Children.Count - 1; i >= 0; i--)
        {
            if (!kept.Contains(_rows.Children[i]))
            {
                _rows.Children.RemoveAt(i);
            }
        }

        _views.Clear();

        for (int i = 0; i < next.Count; i++)
        {
            RowView view = next[i];
            _views[view.Row.Key] = view;

            if (i < _rows.Children.Count && ReferenceEquals(_rows.Children[i], view.Item))
            {
                continue;
            }

            _rows.Children.Remove(view.Item);
            _rows.Children.Insert(i, view.Item);
        }

        FillAhead();

        // la casella del nome prende il fuoco appena c'e', ovunque sia la riga
        if (_renaming is not null && _views.TryGetValue(_renaming, out RowView? named))
        {
            Fill(named);
        }

        return true;
    }

    /// <summary>Tutto quello per cui una riga va rifatta (l'anteprima, la freccina e il filo si aggiornano sul posto).</summary>
    private string LookOf(OutlineRow row) => string.Join('\u001f', row.Title, row.VolumeId, row.Pages, row.Hits, row.Depth, row.Level,
        row.HasChildren, row.Colour, row.IsPage && _ws.IsFavorite(row.PageId), row.IsPage && _ws.IsQuiet(row.PageId), _renaming == row.Key);

    private static Thickness ThreadOf(OutlineRow row) => new(SheetIndent + Fold + TileAir + (TileSide / 2) - 1, 0, 0, row.IsLast && !row.IsOpen ? 5 : 0);

    /// <summary>
    /// I rami chiusi vanno nelle impostazioni, solo quando cambiano: al riavvio libri e pagine si
    /// ritrovano come li si era lasciati. Con la nota bloccata o danneggiata l'albero e' vuoto, e
    /// non deve cancellare quello che si ricordava.
    /// </summary>
    private void RememberFolds(IEnumerable<OutlineVolume> shelf)
    {
        if (_ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        List<string> closed = OutlineTree.Closed(_open, shelf);

        if (closed.SequenceEqual(_ws.Settings.ClosedOutline, StringComparer.Ordinal))
        {
            return;
        }

        _ws.Settings.ClosedOutline = closed;
        _ = _ws.Settings.SaveAside();
    }

    /// <summary>I libri con i loro fogli, nell'ordine della nota.</summary>
    private IEnumerable<OutlineVolume> Shelf() =>
        _ws.Book.Volumes.Select(volume => new OutlineVolume(volume.Id, volume.Title, [.. _ws.Book.SheetsOf(volume).Select(sheet => sheet.Outline())]));

    /// <summary>Il libro del foglio aperto (o il primo).</summary>
    private NoteVolume? OpenVolume() => (_sheet is null ? null : _ws.Book.VolumeById(_sheet.VolumeId)) ?? _ws.Book.Volumes.FirstOrDefault();

    /// <summary>Le righe appena create: alla prossima costruzione dell'elenco entrano animate.</summary>
    private Func<OutlineRow, bool>? _arriving;

    /// <summary>
    /// Le righe che se ne vanno (un foglio e i suoi titoli, o un libro intero): scivolano a sinistra
    /// sfumando, poi si chiudono e quelle sotto salgono al loro posto. Con il movimento ridotto
    /// del sistema se ne vanno e basta.
    /// </summary>
    private Task Leave(Func<OutlineRow, bool> leaving)
    {
        Control[] going = [.. _rows.Children.Where(child => child.Tag is OutlineRow shown && leaving(shown))];

        if (going.Length == 0 || Motion.Still)
        {
            return Task.CompletedTask;
        }

        TaskCompletionSource done = new();
        int left = going.Length;

        foreach (Control row in going)
        {
            // rimpicciolite e sfumate non si riusano: se tornano (un annulla) nascono nuove
            _views.Remove(((OutlineRow)row.Tag!).Key);
        }

        foreach (Control row in going)
        {
            double tall = row.Bounds.Height;
            Thickness margin = row.Margin;
            TranslateTransform shift = row.RenderTransform as TranslateTransform ?? new TranslateTransform();
            row.RenderTransform = shift;
            row.IsHitTestVisible = false;
            row.ClipToBounds = true;

            Motion.Tween((row, "leave"), 0, 1, 320, progress =>
            {
                double fade = Curves.CubicOut(Math.Min(1, progress / 0.55));
                double shut = Curves.CubicInOut(Math.Clamp((progress - 0.3) / 0.7, 0, 1));
                row.Opacity = 1 - fade;
                shift.X = -26 * fade;
                row.Height = Math.Max(0, tall * (1 - shut));
                row.Margin = new Thickness(margin.Left, margin.Top * (1 - shut), margin.Right, margin.Bottom * (1 - shut));
            }, () =>
            {
                if (--left == 0)
                {
                    done.TrySetResult();
                }
            }, Curves.Linear);
        }

        return done.Task;
    }

    /// <summary>Sotto il nome del foglio: la prima riga del suo testo.</summary>
    private static string Under(OutlineRow row) => row.Preview.Length > 0 ? row.Preview : L.T("Nessun altro testo");

    /// <summary>Dalla tastiera, col fuoco su una riga: Canc (o ⌘⌫) la elimina, chiedendo; F2 la rinomina.</summary>
    private void OnRowKey(OutlineRow row, KeyEventArgs e)
    {
        if (_renaming is not null || _ws.IsLocked || e.Source is TextBox)
        {
            return;
        }

        if ((e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None) || (e.Key == Key.Back && e.KeyModifiers == KeyModifiers.Meta))
        {
            if (row.IsVolume)
            {
                DropBook(row.VolumeId);
            }
            else
            {
                DropSheet(row.PageId);
            }
        }
        else if (e.Key == Key.F2 && e.KeyModifiers == KeyModifiers.None)
        {
            StartRenaming(row.Key);
        }
        else
        {
            return;
        }

        e.Handled = true;
    }

    /// <summary>
    /// Una riga dell'indice, come nelle Note: il libro col suo colore, il nome e quanti fogli ha; il
    /// foglio su due righe, titolo e inizio del testo, con l'icona del colore del libro; i titoli
    /// del testo, piccoli, lungo un filo che scende dal loro foglio.
    /// </summary>
    private RowView Row(OutlineRow row, string look)
    {
        RowView view = new() { Row = row, Look = look };

        // Tag: la riga (il suo libro e il suo foglio), per farla uscire o entrare con garbo
        Button item = new() { Content = new Control { Height = TallOf(row) }, Theme = Find("MenuRow"), Padding = new Thickness(6, 0), Margin = new Thickness(0, 0, 0, AirOf(row)), HorizontalContentAlignment = HorizontalAlignment.Stretch, Tag = row };
        view.Item = item;

        item.Click += (_, _) =>
        {
            // lasciato dopo un trascinamento: il libro va al suo posto, non si apre ne' si chiude
            if (!_dragClick)
            {
                OpenRow(view.Row);
            }
        };

        if (row.IsVolume || row.IsPage)
        {
            DragsRow(item, row);
            item.KeyDown += (_, e) => OnRowKey(view.Row, e);
        }
        item.DoubleTapped += (_, e) =>
        {
            // due clic svelti sulla freccina aprono e richiudono: il nome non c'entra
            if ((row.IsPage || row.IsVolume) && !OnChevron(e.Source, item))
            {
                StartRenaming(row.Key);
            }
        };

        if (row.IsPage || row.IsVolume)
        {
            // il menu si riempie quando si apre: cosi' dice sempre com'e' la nota adesso
            ContextMenu menu = new();
            menu.Opening += (_, _) => FillMenu(menu, view.Row);
            item.ContextMenu = menu;
        }

        return view;
    }

    /// <summary>Il contenuto di una riga, la prima volta che sta per vedersi (vedi NotesPage.Fill.cs).</summary>
    private void Fill(RowView view)
    {
        if (view.IsFilled)
        {
            return;
        }

        view.IsFilled = true;
        OutlineRow row = view.Row;
        bool heading = !row.IsVolume && !row.IsPage;
        double indent = row.IsVolume ? 0 : row.IsPage ? SheetIndent : SheetIndent + Fold + TileAir + (TileSide / 2) + (row.Level == 2 ? 12 : 0);
        Grid line = new() { Height = TallOf(row), VerticalAlignment = VerticalAlignment.Top, ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), Background = Brushes.Transparent };
        string tone = TileTokens[row.Colour % TileTokens.Length];

        Panel left = new() { Width = indent };

        if (heading)
        {
            Border thread = new() { Width = 1, HorizontalAlignment = HorizontalAlignment.Left, Margin = ThreadOf(row) };
            view.Thread = thread;
            thread.Bind(Border.BackgroundProperty, thread.GetResourceObservable("Separator"));
            left.Children.Add(thread);
        }

        line.Children.Add(left);

        Border chevron = new() { Width = Fold, Background = Brushes.Transparent };

        if (row.HasChildren)
        {
            Glyph mark = new() { Kind = "right", Width = 9, Height = 9, Thickness = 1.8, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = RelativePoint.Center, RenderTransform = new RotateTransform(row.IsOpen ? 90 : 0) };
            mark.Bind(Glyph.ForegroundProperty, mark.GetResourceObservable("LabelTertiary"));
            view.Mark = mark;
            chevron.Child = mark;
            chevron.Cursor = new Cursor(StandardCursorType.Hand);
            chevron.Classes.Add("chevron");
            chevron.PointerPressed += (_, e) =>
            {
                Flip(view.Row);
                e.Handled = true;
            };
        }

        Grid.SetColumn(chevron, 1);
        line.Children.Add(chevron);

        Grid label = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*"), VerticalAlignment = VerticalAlignment.Center };

        if (!heading)
        {
            Border tile = Tile(tone, row.IsVolume, TileSide);
            tile.Margin = new Thickness(TileAir, 0, 9, 0);
            label.Children.Add(tile);
        }

        Control name;

        if ((row.IsPage || row.IsVolume) && _renaming == row.Key)
        {
            string now = row.IsVolume ? _ws.Book.VolumeById(row.VolumeId)?.Name ?? string.Empty : _ws.Book.ById(row.PageId)?.Name ?? string.Empty;
            TextBox box = new() { Text = now, PlaceholderText = row.IsVolume ? L.T("Nome del libro") : L.T("Nome della pagina"), Height = 26, MinHeight = 26, FontSize = 12.5, Padding = new Thickness(6, 0) };
            box.AttachedToVisualTree += (_, _) =>
            {
                box.Focus();
                box.SelectAll();
            };
            box.KeyDown += (_, e) =>
            {
                if (e.Key is Key.Enter or Key.Escape)
                {
                    StopRenaming(row.Key, e.Key == Key.Enter ? box.Text : null);
                    e.Handled = true;
                }
            };
            box.LostFocus += (_, _) => StopRenaming(row.Key, box.Text);
            name = box;
        }
        else
        {
            TextBlock text = new()
            {
                Text = row.Title,
                FontSize = row.IsVolume ? 13 : row.IsPage ? 12.5 : row.Level == 1 ? 12 : 11.5,
                FontWeight = row.IsVolume ? FontWeight.Bold : row.IsPage ? FontWeight.SemiBold : row.Level == 1 ? FontWeight.Medium : FontWeight.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            text.Bind(TextBlock.ForegroundProperty, text.GetResourceObservable(heading ? "LabelSecondary" : "Label"));
            name = text;

            if (row.IsPage)
            {
                TextBlock under = new() { Text = Under(row), FontSize = 11, Margin = new Thickness(0, 1, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
                under.Bind(TextBlock.ForegroundProperty, under.GetResourceObservable("LabelTertiary"));
                view.Under = under;
                name = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { text, under } };
            }
        }

        Grid.SetColumn(name, 1);
        label.Children.Add(name);
        Grid.SetColumn(label, 2);
        line.Children.Add(label);

        Panel right = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 2, 0) };

        if (row.Hits > 0)
        {
            Border badge = new() { Classes = { "badge" } };
            badge.Bind(Border.BackgroundProperty, badge.GetResourceObservable("AccentSoft"));
            TextBlock hits = new() { Text = row.Hits.ToString(CultureInfo.CurrentCulture) };
            hits.Bind(TextBlock.ForegroundProperty, hits.GetResourceObservable("AccentInk"));
            badge.Child = hits;
            right.Children.Add(badge);
        }
        else if (row.IsPage && (_ws.IsFavorite(row.PageId) || _ws.IsQuiet(row.PageId)))
        {
            StackPanel signs = new() { Orientation = Orientation.Horizontal, Spacing = 5, VerticalAlignment = VerticalAlignment.Center };

            if (_ws.IsQuiet(row.PageId))
            {
                Glyph pause = new() { Kind = "pause", Width = 10, Height = 10 };
                pause.Bind(Glyph.ForegroundProperty, pause.GetResourceObservable("LabelTertiary"));
                Border sign = new() { Background = Brushes.Transparent, Child = pause };
                ToolTip.SetTip(sign, L.T("Controlli di rete sospesi"));
                signs.Children.Add(sign);
            }

            if (_ws.IsFavorite(row.PageId))
            {
                Glyph star = new() { Kind = "star", Width = 11, Height = 11, Filled = true };
                star.Bind(Glyph.ForegroundProperty, star.GetResourceObservable("Yellow"));
                signs.Children.Add(star);
            }

            right.Children.Add(signs);
        }
        else if (row.IsVolume)
        {
            TextBlock many = new() { Text = row.Pages.ToString(CultureInfo.CurrentCulture), FontSize = 11.5, Classes = { "addcount" }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            many.Bind(TextBlock.ForegroundProperty, many.GetResourceObservable("LabelTertiary"));
            Glyph plus = new() { Kind = "add", Width = 11, Height = 11, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            plus.Bind(Glyph.ForegroundProperty, plus.GetResourceObservable("LabelSecondary"));
            // "chevron": premerlo non comincia un trascinamento del libro
            Border here = new() { Width = 22, Height = 22, Child = plus, Classes = { "addhere", "chevron" }, Cursor = new Cursor(StandardCursorType.Hand) };
            ToolTip.SetTip(here, L.F($"Nuova pagina in «{row.Title}»"));
            here.PointerPressed += (_, e) =>
            {
                e.Handled = true;
                AddSheet(_ws.Book.VolumeById(row.VolumeId));
            };
            right.Children.Add(many);
            right.Children.Add(here);
        }

        Grid.SetColumn(right, 3);
        line.Children.Add(right);
        view.Item.Content = line;
    }

    /// <summary>
    /// Il menu di una riga: su un libro si aggiunge un foglio, si rinomina o si elimina il libro;
    /// su un foglio si rinomina, si sposta in un altro libro o si elimina.
    /// </summary>
    private void FillMenu(ContextMenu menu, OutlineRow row)
    {
        menu.Items.Clear();
        NoteVolume? home = _ws.Book.VolumeById(row.VolumeId);
        int pages = home is null ? 0 : _ws.Book.SheetsOf(home).Count();

        MenuItem add = new() { Header = L.T("Nuova pagina"), Icon = new Glyph { Kind = "add" } };
        add.Click += (_, _) => AddSheet(home);
        MenuItem book = new() { Header = L.T("Nuovo libro"), Icon = new Glyph { Kind = "book" } };
        book.Click += (_, _) => AddBook();
        menu.Items.Add(add);
        menu.Items.Add(book);
        menu.Items.Add(new Separator());

        if (row.IsVolume)
        {
            MenuItem rename = new() { Header = L.T("Rinomina libro"), Icon = new Glyph { Kind = "note" } };
            rename.Click += (_, _) => StartRenaming(row.Key);
            MenuItem drop = new() { Header = L.T("Elimina libro…"), Icon = new Glyph { Kind = "trash" }, IsEnabled = _ws.Book.Volumes.Count > 1 };
            drop.Click += (_, _) => DropBook(row.VolumeId);
            menu.Items.Add(rename);
            menu.Items.Add(ExportMenu(row));
            menu.Items.Add(ImportMenu(row.VolumeId));
            menu.Items.Add(new Separator());
            menu.Items.Add(drop);
            menu.Items.Add(new Separator());
            menu.Items.Add(TrashMenu());
            return;
        }

        MenuItem name = new() { Header = L.T("Cambia nome"), Icon = new Glyph { Kind = "note" } };
        name.Click += (_, _) => StartRenaming(row.Key);
        menu.Items.Add(name);
        bool pinned = _ws.IsFavorite(row.PageId);
        MenuItem favorite = new() { Header = pinned ? L.T("Togli dai preferiti") : L.T("Aggiungi ai preferiti"), Icon = new Glyph { Kind = "star" } };
        favorite.Click += (_, _) =>
        {
            bool on = _ws.ToggleFavorite(row.PageId);
            string title = _ws.Book.ById(row.PageId)?.Title ?? L.T("La pagina");
            _ws.Say(on ? L.F($"«{title}» è fra i preferiti, in cima alla barra laterale.") : L.F($"«{title}» non è più fra i preferiti."));
        };
        menu.Items.Add(favorite);
        bool quiet = _ws.IsQuiet(row.PageId);
        MenuItem checks = new()
        {
            Header = quiet ? L.T("Riprendi i controlli di rete") : L.T("Sospendi i controlli di rete"),
            Icon = new Glyph { Kind = quiet ? "play" : "pause" },
            IsEnabled = !_ws.IsLocked && !_ws.IsDamaged
        };
        ToolTip.SetTip(checks, L.T("Gli indirizzi scritti in questa pagina restano testo: DuckNote non li contatta da solo"));
        checks.Click += (_, _) => Quieten(row.PageId, !quiet);
        menu.Items.Add(checks);

        List<NoteVolume> others = [.. _ws.Book.Volumes.Where(volume => volume != home)];

        if (others.Count > 0)
        {
            MenuItem move = new() { Header = L.T("Sposta nel libro"), Icon = new Glyph { Kind = "folder" }, IsEnabled = !_ws.IsLocked && !_ws.IsDamaged };

            foreach (NoteVolume volume in others)
            {
                // il nome come testo: un "_" nel nome non diventa una scorciatoia
                MenuItem entry = new() { Header = new TextBlock { Text = volume.Title } };
                entry.Click += (_, _) => MoveSheet(row.PageId, volume.Id);
                move.Items.Add(entry);
            }

            menu.Items.Add(move);
        }

        MenuItem versions = new() { Header = L.T("Versioni precedenti…"), Icon = new Glyph { Kind = "history" }, IsEnabled = !_ws.IsLocked && !_ws.IsDamaged };
        versions.Click += (_, _) => _ = Views.VersionsDialog.Open(TopLevel.GetTopLevel(this) as Window, _ws, row.PageId);
        menu.Items.Add(versions);

        MenuItem remove = new() { Header = L.T("Elimina pagina"), Icon = new Glyph { Kind = "trash" }, IsEnabled = !_ws.IsLocked && !_ws.IsDamaged };
        remove.Click += (_, _) => DropSheet(row.PageId);
        menu.Items.Add(ExportMenu(row));
        menu.Items.Add(ImportMenu(row.VolumeId));
        menu.Items.Add(new Separator());
        menu.Items.Add(remove);
        menu.Items.Add(new Separator());
        menu.Items.Add(TrashMenu());
    }

    /// <summary>I controlli di rete di un foglio, sospesi o ripresi: la riga, la striscia sotto al titolo e la tabella seguono.</summary>
    private void Quieten(string pageId, bool quiet)
    {
        if (_ws.Book.ById(pageId) is not { } sheet)
        {
            return;
        }

        _ws.SetQuiet([pageId], quiet);
        RefreshOutline();
        ShowCited();
        _ws.Say(quiet
            ? L.F($"«{sheet.Title}»: controlli di rete sospesi. Gli indirizzi restano, DuckNote non li contatta da solo.")
            : L.F($"«{sheet.Title}»: controlli di rete ripresi."));
    }

    /// <summary>«Esporta»: il foglio della riga in PDF, il suo libro in PDF o in Markdown.</summary>
    private MenuItem ExportMenu(OutlineRow row)
    {
        NoteVolume? volume = _ws.Book.VolumeById(row.VolumeId);
        string shelf = volume?.Title ?? L.T("Libro");
        MenuItem export = new() { Header = L.T("Esporta"), Icon = new Glyph { Kind = "export" }, IsEnabled = volume is not null && !_ws.IsLocked && !_ws.IsDamaged };

        if (!row.IsVolume)
        {
            MenuItem page = new() { Header = L.T("Questa pagina in PDF…") };
            page.Click += async (_, _) => await ExportPdf(row.PageId, null);
            export.Items.Add(page);
        }

        MenuItem book = new() { Header = new TextBlock { Text = L.F($"«{shelf}» in PDF…") } };
        ToolTip.SetTip(book, L.T("Le pagine una dopo l'altra, con l'indice, i segnalibri e i numeri di pagina"));
        book.Click += async (_, _) => await ExportPdf(null, row.VolumeId);
        MenuItem markdown = new() { Header = new TextBlock { Text = L.F($"«{shelf}» in Markdown…") } };
        ToolTip.SetTip(markdown, L.T("Un file .zip con un .md per pagina, le immagini e i disegni, e un indice"));
        markdown.Click += async (_, _) => await ExportMarkdown(row.VolumeId);
        export.Items.Add(book);
        export.Items.Add(markdown);
        return export;
    }

    /// <summary>«Importa da Markdown»: dei file (nel libro della riga, se si vuole) o una cartella.</summary>
    private MenuItem ImportMenu(string volumeId)
    {
        MenuItem import = new() { Header = L.T("Importa da Markdown"), Icon = new Glyph { Kind = "import" }, IsEnabled = !_ws.IsLocked && !_ws.IsDamaged };
        MenuItem files = new() { Header = L.T("File .md o .zip…") };
        files.Click += async (_, _) => await ImportFiles(volumeId);
        MenuItem folder = new() { Header = L.T("Una cartella…") };
        folder.Click += async (_, _) => await ImportFolder();
        import.Items.Add(files);
        import.Items.Add(folder);
        return import;
    }

    private async Task ImportFiles(string volumeId)
    {
        if (TopLevel.GetTopLevel(this) is not { StorageProvider: { } storage })
        {
            return;
        }

        IReadOnlyList<Avalonia.Platform.Storage.IStorageFile> picked = await storage.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = L.T("Importa da Markdown"),
            AllowMultiple = true,
            FileTypeFilter = [new Avalonia.Platform.Storage.FilePickerFileType(L.T("Markdown o zip")) { Patterns = ["*.md", "*.markdown", "*.mdown", "*.mkd", "*.txt", "*.zip"], AppleUniformTypeIdentifiers = ["net.daringfireball.markdown", "public.plain-text", "public.zip-archive"], MimeTypes = ["text/markdown", "text/plain", "application/zip"] }]
        });
        string[] paths = [.. picked.Select(Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath).OfType<string>()];

        if (paths.Length > 0)
        {
            // dei file sciolti vanno di solito nel libro su cui si lavora; uno zip fa il suo
            bool zip = paths.Any(path => path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            await ImportFrom(() => MarkdownSource.FromFiles(paths), zip ? null : volumeId);
        }
    }

    private async Task ImportFolder()
    {
        if (TopLevel.GetTopLevel(this) is not { StorageProvider: { } storage })
        {
            return;
        }

        IReadOnlyList<Avalonia.Platform.Storage.IStorageFolder> picked = await storage.OpenFolderPickerAsync(new Avalonia.Platform.Storage.FolderPickerOpenOptions { Title = L.T("La cartella coi file Markdown") });

        if (picked.Count > 0 && Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(picked[0]) is { } path)
        {
            await ImportFrom(() => MarkdownSource.FromFolder(path), null);
        }
    }

    /// <summary>
    /// Legge i file fuori dal thread dell'interfaccia, mostra l'anteprima e, se si conferma, mette
    /// i fogli nella nota. Gli indirizzi scritti non si controllano, a meno di chiederlo li'.
    /// </summary>
    private async Task ImportFrom(Func<MarkdownSource> open, string? volumeId)
    {
        if (_ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        using CancellationTokenSource stop = new();

        try
        {
            Task<(string Name, ImportPlan Plan)> reading = Task.Run(() =>
            {
                MarkdownSource source = open();
                return (source.Name, new ImportPlan(MarkdownImport.Read(source, stop.Token)));
            }, stop.Token);

            // tanti file, o uno enorme: si vede che si legge, e si puo' smettere
            if (await Task.WhenAny(reading, Task.Delay(600)) != reading)
            {
                Notices.Current?.Toast("import", "Blue", L.T("Leggo i file…"), L.T("La nota non cambia finché non confermi l'anteprima."), sticky: true, more: [new NoticeAction(L.T("Annulla"), stop.Cancel)], key: Reading);
            }

            (string name, ImportPlan plan) = await reading.WaitAsync(stop.Token);
            Notices.Current?.Withdraw(key => key == Reading);

            if (plan.Count == 0)
            {
                Notices.Current?.Info(L.T("Niente da importare"), L.T("Lì non ci sono file Markdown (.md) o di testo."));
                return;
            }

            if (!await Views.ImportDialog.Ask(TopLevel.GetTopLevel(this) as Window, plan, name, _ws.Book.Volumes, volumeId) || _ws.IsLocked)
            {
                return;
            }

            _ws.SaveNote();

            if (_ws.Import(plan))
            {
                Notices.Current?.Success(L.T("Importato da Markdown"), plan.Count == 1 ? L.T("1 pagina nella nota.") : L.F($"{plan.Count} pagine nella nota."));
            }
        }
        catch (Exception problem) when (problem is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            Notices.Current?.Error(L.T("Importazione non riuscita"), problem.Message);
        }
        catch (OperationCanceledException)
        {
            _ws.Say(L.T("Importazione annullata: la nota è com'era."));
        }
        finally
        {
            Notices.Current?.Withdraw(key => key == Reading);
        }
    }

    /// <summary>L'avviso della lettura in corso: va via appena finisce.</summary>
    private const string Reading = "importazione/lettura";

    /// <summary>Il foglio aperto, o il suo libro, in PDF (dalla palette dei comandi).</summary>
    public Task ExportPdf(bool book) =>
        _ws.CurrentSheet is { } sheet ? ExportPdf(book ? null : sheet.Id, book ? sheet.VolumeId : null) : Task.CompletedTask;

    /// <summary>
    /// Un foglio o un libro in PDF. Prima si sceglie dove, poi il file si prepara fuori dal thread
    /// dell'interfaccia; un clic sull'avviso lo apre. Con la cassaforte e' una copia in chiaro.
    /// </summary>
    private async Task ExportPdf(string? pageId, string? volumeId)
    {
        if (_ws.IsLocked || _ws.IsDamaged || TopLevel.GetTopLevel(this) is not { StorageProvider: { } storage } top
            || (pageId is not null ? _ws.Book.ById(pageId)?.Title : _ws.Book.VolumeById(volumeId ?? string.Empty)?.Title) is not { } name)
        {
            return;
        }

        await Flush();
        NoteArchive photo = _ws.Book.Snapshot();

        if (!await _ws.ConfirmPlainExport(top as Window))
        {
            return;
        }

        Avalonia.Platform.Storage.IStorageFile? file = await storage.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = DuckNote.Notes.Settings.ExportNotice.Title(L.F($"Esporta «{name}» in PDF"), DuckNote.App.Vault.VaultSession.Exists),
            SuggestedFileName = BookMarkdown.FileName(name),
            DefaultExtension = "pdf",
            FileTypeChoices = [new Avalonia.Platform.Storage.FilePickerFileType(L.T("Documento PDF")) { Patterns = ["*.pdf"], AppleUniformTypeIdentifiers = ["com.adobe.pdf"], MimeTypes = ["application/pdf"] }]
        });

        if (file is null)
        {
            return;
        }

        try
        {
            PdfExport export = await Task.Run(() => pageId is not null ? SheetPdf.Page(photo, pageId, Readable) : SheetPdf.Book(photo, volumeId!, Readable));

            await using (Stream stream = await file.OpenWriteAsync())
            {
                await stream.WriteAsync(export.Bytes);
            }

            string done = DuckNote.Notes.Settings.ExportNotice.Done(file.Name, DuckNote.App.Vault.VaultSession.Exists);
            Notices.Current?.Success(pageId is not null ? L.T("Pagina esportata in PDF") : L.T("Libro esportato in PDF"), export.Summary(done), () => _ = top.Launcher.LaunchFileAsync(file));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Notices.Current?.Error(L.T("Esportazione non riuscita"), problem.Message);
        }
    }

    /// <summary>
    /// Per le esportazioni: le immagini che un PDF non sa mostrare (gif, webp, bmp) come PNG. I
    /// disegni della versione per Windows di prima si leggono solo la'.
    /// </summary>
    private static byte[]? Readable(InsetKind kind, byte[] bytes)
    {
        if (kind != InsetKind.Picture)
        {
            return null;
        }

        try
        {
            using MemoryStream source = new(bytes, writable: false), made = new();
            using Avalonia.Media.Imaging.Bitmap picture = new(source);
            picture.Save(made, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
            return made.ToArray();
        }
        catch (Exception problem) when (problem is ArgumentException or IOException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Il libro in Markdown: uno zip con un .md per foglio, gli allegati e un README con l'indice
    /// e le conversioni da controllare. Solo quel libro; con la cassaforte e' una copia in chiaro.
    /// </summary>
    private async Task ExportMarkdown(string volumeId)
    {
        if (_ws.IsLocked || _ws.IsDamaged || _ws.Book.VolumeById(volumeId) is not { } volume
            || TopLevel.GetTopLevel(this) is not { StorageProvider: { } storage } top)
        {
            return;
        }

        await Flush();
        MarkdownExport export = BookMarkdown.Export(_ws.Book.Snapshot(), volume.Id, Readable);

        if (!await _ws.ConfirmPlainExport(top as Window))
        {
            return;
        }

        Avalonia.Platform.Storage.IStorageFile? file = await storage.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = DuckNote.Notes.Settings.ExportNotice.Title(L.F($"Esporta «{volume.Title}» in Markdown"), DuckNote.App.Vault.VaultSession.Exists),
            SuggestedFileName = $"{export.Folder} (Markdown)",
            DefaultExtension = "zip",
            FileTypeChoices = [new Avalonia.Platform.Storage.FilePickerFileType(L.T("Archivio zip")) { Patterns = ["*.zip"], AppleUniformTypeIdentifiers = ["public.zip-archive"], MimeTypes = ["application/zip"] }]
        });

        if (file is null)
        {
            return;
        }

        try
        {
            await using (Stream stream = await file.OpenWriteAsync())
            {
                await stream.WriteAsync(BookMarkdown.Zip(export));
            }

            string done = DuckNote.Notes.Settings.ExportNotice.Done(file.Name, DuckNote.App.Vault.VaultSession.Exists);
            Notices.Current?.Success(L.T("Libro esportato in Markdown"), export.Notes.Count == 0
                ? L.F($"{export.Sheets} pagine in {done}")
                : L.F($"{export.Sheets} pagine in {done}. {export.Notes.Count} conversioni da controllare: le trovi nel README.md."));
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Notices.Current?.Error(L.T("Esportazione non riuscita"), problem.Message);
        }
    }

    /// <summary>
    /// Il cestino nel menu: le voci (le piu' recenti prima), ognuna da rimettere nella nota come
    /// copia o da eliminare per sempre, e in fondo Svuota il cestino.
    /// </summary>
    private MenuItem TrashMenu()
    {
        MenuItem trash = new() { Header = L.T("Cestino"), Icon = new Glyph { Kind = "undo" } };
        IReadOnlyList<TrashedItem> items = _ws.TrashItems;

        if (items.Count == 0)
        {
            trash.Items.Add(new MenuItem { Header = L.T("Il cestino è vuoto"), IsEnabled = false });
            return trash;
        }

        foreach (TrashedItem item in items.Take(15))
        {
            MenuItem entry = new() { Header = new TextBlock { Text = NoteTrash.Label(item, DateTime.Now) } };
            MenuItem back = new() { Header = L.T("Rimetti nella nota") };
            back.Click += (_, _) => RestoreTrash(item);
            MenuItem gone = new() { Header = L.T("Elimina per sempre…") };
            gone.Click += async (_, _) =>
            {
                if (await Views.Message.Ask(TopLevel.GetTopLevel(this) as Window, L.T("Eliminare per sempre?"),
                        L.F($"{NoteTrash.Label(item, DateTime.Now)} esce dal cestino e non si potrà più riprendere."), L.T("Elimina per sempre"), danger: true))
                {
                    _ws.DropFromTrash(item.Id);
                    _ws.Say(L.T("Eliminato per sempre."));
                }
            };
            entry.Items.Add(back);
            entry.Items.Add(gone);
            trash.Items.Add(entry);
        }

        if (items.Count > 15)
        {
            trash.Items.Add(new MenuItem { Header = L.F($"e altre {items.Count - 15} voci"), IsEnabled = false });
        }

        trash.Items.Add(new Separator());
        MenuItem empty = new() { Header = L.T("Svuota il cestino…") };
        empty.Click += async (_, _) =>
        {
            if (await Views.Message.Ask(TopLevel.GetTopLevel(this) as Window, L.T("Svuotare il cestino?"),
                    items.Count == 1 ? L.T("La voce nel cestino non si potrà più riprendere.") : L.F($"Le {items.Count} voci nel cestino non si potranno più riprendere."), L.T("Svuota"), danger: true))
            {
                _ws.DropFromTrash(null);
                _ws.Say(L.T("Cestino svuotato."));
            }
        };
        trash.Items.Add(empty);
        return trash;
    }

    /// <summary>Una voce del cestino torna nella nota, come copia: la nota si riapre e si mostra il foglio.</summary>
    private void RestoreTrash(TrashedItem item)
    {
        _ws.SaveNote();

        if (!_ws.RestoreFromTrash(item.Id))
        {
            _ws.Say(L.T("Non si è potuto rimettere nella nota."));
            return;
        }

        _ws.Say(L.F($"{NoteTrash.Label(item, DateTime.Now)}: di nuovo nella nota."));
    }

    private static readonly Lazy<Avalonia.Media.Imaging.Bitmap?> SheetBitmap = new(() =>
    {
        try
        {
            return new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://DuckNote/Assets/sheet.png")));
        }
        catch (Exception problem) when (problem is IOException or FileNotFoundException)
        {
            return null;
        }
    });

    private static Avalonia.Media.Imaging.Bitmap? SheetIcon => SheetBitmap.Value;

    private static readonly Lazy<Avalonia.Media.Imaging.Bitmap?> BookBitmap = new(() =>
    {
        try
        {
            return new Avalonia.Media.Imaging.Bitmap(Avalonia.Platform.AssetLoader.Open(new Uri("avares://DuckNote/Assets/book.png")));
        }
        catch (Exception problem) when (problem is IOException or FileNotFoundException)
        {
            return null;
        }
    });

    private static Avalonia.Media.Imaging.Bitmap? BookIcon => BookBitmap.Value;

    /// <summary>
    /// Un libro si apre e si chiude come una cartella; un foglio porta in cima a se'; un titolo
    /// porta alla sua riga, scorrendo.
    /// </summary>
    private void OpenRow(OutlineRow row)
    {
        if (row.IsVolume)
        {
            if (row.HasChildren)
            {
                Flip(row);
            }

            return;
        }

        if (_ws.Book.ById(row.PageId) is not { } sheet)
        {
            return;
        }

        Wanted?.Invoke();

        if (!ReferenceEquals(sheet, _sheet))
        {
            Show(sheet);
        }

        if (!row.IsPage && row.HeadingIndex >= 0)
        {
            Call($"dn.heading({row.HeadingIndex})");
        }
        else if (row.IsPage && (row.Hits > 0 || row.Near) && _filter.IsVisible)
        {
            // trovata nel testo: la pagina si apre sulla parola, evidenziata
            FindInSheet(_filter.Text ?? string.Empty);
        }
        else
        {
            FocusText(picked: row.IsPage);
        }
    }

    /// <summary>Un foglio nell'editor; quello di prima e' gia' stato tenuto a ogni modifica.</summary>
    private void Show(Sheet sheet)
    {
        Load(sheet);
        RefreshOutline();
    }

    /// <summary>Un foglio nuovo, in fondo al libro dato (se no a quello del foglio aperto).</summary>
    private void AddSheet(NoteVolume? volume = null)
    {
        if (_ws.IsLocked)
        {
            return;
        }

        Sheet sheet = _ws.Book.Add(volume ?? OpenVolume());
        _open.Remove($"v:{sheet.VolumeId}");
        _ws.Touch();
        Wanted?.Invoke();
        _arriving = row => row.PageId == sheet.Id;
        Show(sheet);
        GiveKeyboard();
        Call("dn.focusTitle()");
        string where = _ws.Book.Volumes.Count > 1 && _ws.Book.VolumeById(sheet.VolumeId) is { } book ? L.F($" in «{book.Title}»") : string.Empty;
        _ws.Say(L.F(CultureInfo.CurrentCulture, $"Pagina nuova{where}: scrivi il titolo, oppure doppio clic sul nome nella barra laterale. {_ws.Book.Sheets.Count} pagine."));
    }

    /// <summary>Un libro nuovo, in fondo, con il suo primo foglio; sul disco e' una cartella. Il nome si scrive subito.</summary>
    private void AddBook()
    {
        if (_ws.IsLocked)
        {
            return;
        }

        (NoteVolume volume, Sheet first) = _ws.Book.AddVolume(NoteVolume.NextName(_ws.Book.Volumes));
        _ws.Touch();
        Wanted?.Invoke();
        _arriving = row => row.VolumeId == volume.Id;
        Load(first, focus: false);
        _ws.Say(L.F(CultureInfo.CurrentCulture, $"Libro nuovo, con la sua prima pagina: scrivi il nome. {_ws.Book.Volumes.Count} libri."));

        // il nome si scrive nella sidebar: la tastiera esce dal foglio (vedi ShowFilter)
        Call("dn.blur && dn.blur()");
        NativeFocus.Take(TopLevel.GetTopLevel(this));
        StartRenaming($"v:{volume.Id}");
    }

    /// <summary>Il foglio va in fondo all'altro libro: sul disco il suo file passa nell'altra cartella.</summary>
    private void MoveSheet(string pageId, string volumeId)
    {
        if (_ws.Book.ById(pageId) is not { } sheet || _ws.Book.VolumeById(volumeId) is not { } volume)
        {
            return;
        }

        NoteVolume? from = _ws.Book.VolumeById(sheet.VolumeId);

        if (!_ws.Book.MoveTo(sheet, volume))
        {
            return;
        }

        _open.Remove($"v:{volume.Id}");
        _ws.Touch();
        RefreshOutline();
        _ws.Say(L.F($"«{sheet.Title}» ora sta in «{volume.Title}».") + Emptied(from));
    }

    private void StartRenaming(string key)
    {
        _renaming = key;
        RefreshOutline();
    }

    private void StopRenaming(string key, string? wanted)
    {
        if (_renaming != key)
        {
            return;
        }

        _renaming = null;

        if (key.StartsWith("v:", StringComparison.Ordinal))
        {
            if (wanted is not null && _ws.Book.VolumeById(key[2..]) is { } volume)
            {
                string name = PageIds.Clean(wanted);

                if (name != volume.Name)
                {
                    volume.Name = name;
                    _ws.Touch();
                    _ws.Say(name.Length > 0 ? L.F($"Libro: {name}.") : L.F($"Nome tolto: il libro torna «{LibraryNames.UntitledVolume}»."));
                }
            }

            RefreshOutline();
            FocusText();
            return;
        }

        string id = key.StartsWith("p:", StringComparison.Ordinal) ? key[2..] : key;

        if (wanted is not null && _ws.Book.ById(id) is { } sheet)
        {
            string clean = PageIds.Clean(wanted);

            if (clean != sheet.Name)
            {
                sheet.Name = clean;
                _ws.Touch();
                _ws.Say(clean.Length > 0 ? L.F($"Titolo: {clean}.") : L.F($"Titolo tolto: la pagina torna «{PageIds.Untitled}»."));

                if (ReferenceEquals(sheet, _sheet))
                {
                    Call($"dn.title({Js(clean)})");
                }
            }
        }

        RefreshOutline();
        FocusText();
    }

    private async void DropSheet(string id)
    {
        if (_ws.Book.ById(id) is not { } sheet)
        {
            return;
        }

        NoteVolume? home = _ws.Book.VolumeById(sheet.VolumeId);

        // una pagina bianca da sola nel suo libro: al suo posto ne arriverebbe un'altra uguale
        if (home is not null && _ws.Book.SheetsOf(home).Count() < 2 && sheet.Name.Length == 0 && sheet.Text.Trim().Length == 0 && sheet.Insets.Count == 0)
        {
            _ws.Say(_ws.Book.Volumes.Count == 1
                ? L.T("È già una pagina bianca: la nota ne ha sempre una.")
                : L.F($"È già una pagina bianca, l'unica di «{home.Title}»: per togliere il libro, tasto destro sul suo nome."));
            return;
        }

        bool sure = await Views.Message.Ask(TopLevel.GetTopLevel(this) as Window, L.T("Eliminare la pagina?"),
            L.F($"«{sheet.Title}» e tutto quello che c'è scritto se ne vanno dalla nota, nel Cestino per 30 giorni."), L.T("Elimina"), danger: true);

        if (!sure)
        {
            return;
        }

        // prima l'animazione nell'elenco, poi il foglio se ne va davvero
        await Leave(row => row.PageId == id);

        int at = _ws.Book.IndexOf(sheet);

        if (at < 0 || !_ws.Book.Remove(sheet))
        {
            RefreshOutline();
            return;
        }

        _ws.Touch();
        _ws.SyncHosts();

        if (ReferenceEquals(sheet, _sheet))
        {
            Show(_ws.Book.Sheets[Math.Min(at, _ws.Book.Sheets.Count - 1)]);
        }

        RefreshOutline();
        _ws.Say(L.F($"Pagina «{sheet.Title}» eliminata.") + Emptied(home));
    }

    /// <summary>La frase in piu' quando un libro ha appena perso la sua unica pagina: che cosa c'e' li' adesso, e come si toglie il libro.</summary>
    private string Emptied(NoteVolume? left) =>
        left is not null && _ws.Book.SheetsOf(left).ToList() is [{ Name.Length: 0 } only] && only.Text.Trim().Length == 0
            ? " " + (_ws.Book.Volumes.Count > 1
                ? L.F($"In «{left.Title}» resta una pagina bianca.")
                : L.T("Al suo posto c'è una pagina bianca."))
            : string.Empty;

    /// <summary>
    /// Toglie un libro con tutti i suoi fogli, dopo averlo chiesto: dal disco se ne va la sua
    /// cartella (i file che DuckNote non conosce restano). L'ultimo libro resta.
    /// </summary>
    private async void DropBook(string volumeId)
    {
        if (_ws.IsLocked || _ws.Book.VolumeById(volumeId) is not { } volume)
        {
            return;
        }

        if (_ws.Book.Volumes.Count < 2)
        {
            _ws.Say(L.T("L'ultimo libro non si toglie: la nota ne ha sempre uno."));
            return;
        }

        int pages = _ws.Book.SheetsOf(volume).Count();
        string what = pages == 1 ? L.T("la sua pagina") : L.F(CultureInfo.CurrentCulture, $"le sue {pages} pagine");
        bool sure = await Views.Message.Ask(TopLevel.GetTopLevel(this) as Window, L.T("Eliminare il libro?"),
            L.F($"«{volume.Title}» e {what} se ne vanno dalla nota, e la sua cartella dal disco. Restano nel Cestino per 30 giorni."), L.T("Elimina libro"), danger: true);

        if (!sure)
        {
            return;
        }

        await Leave(row => row.VolumeId == volume.Id);

        bool showing = _sheet is not null && _sheet.VolumeId == volume.Id;
        _ws.Book.RemoveVolume(volume);

        if (_ws.Book.Volumes.Contains(volume))
        {
            RefreshOutline();
            return;
        }

        _open.Remove($"v:{volume.Id}");
        _ws.Touch();
        _ws.SyncHosts();

        if (showing)
        {
            Show(_ws.Book.Sheets[0]);
        }

        RefreshOutline();
        _ws.Say(L.F($"Libro «{volume.Title}» eliminato, con {what}."));
    }

    /// <summary>
    /// La tessera davanti a un nome: quella del libro piena, col libro disegnato; quella di un foglio
    /// tenue, col foglietto a tratto, tutte e due del colore del libro.
    /// </summary>
    private static Border Tile(string tone, bool book, double side)
    {
        Border tile = new() { Width = side, Height = side, CornerRadius = new CornerRadius(side * 0.27), VerticalAlignment = VerticalAlignment.Center };
        tile.Bind(Border.BackgroundProperty, tile.GetResourceObservable(book ? tone : tone + "Soft"));

        if (book)
        {
            tile.Child = new Image { Source = BookIcon, Width = side * 0.76, Height = side * 0.76 };
            return tile;
        }

        Glyph sheet = new() { Kind = "sheet", Width = side * 0.6, Height = side * 0.6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        sheet.Bind(Glyph.ForegroundProperty, sheet.GetResourceObservable(tone));
        tile.Child = sheet;
        return tile;
    }

    /// <summary>La freccina di un ramo gira verso il basso aprendosi, e torna su richiudendosi.</summary>
    private static void Turn(Glyph mark, bool open)
    {
        RotateTransform turn = (RotateTransform)mark.RenderTransform!;
        Motion.Tween((mark, "turn"), turn.Angle, open ? 90 : 0, 200, value => turn.Angle = value, null, Curves.CubicOut);
    }

    // ------------------------------------------------------------------ il foglio aperto

    private readonly Border _plate = new() { CornerRadius = new CornerRadius(8), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(10, 0, 10, 0), Opacity = 0, IsHitTestVisible = false };
    private readonly TranslateTransform _plateShift = new();
    private string? _plateKey;

    /// <summary>
    /// L'evidenza sotto il foglio aperto: e' una sola, e cambiando foglio scivola fino al nuovo.
    /// Quando sono le righe a muoversi (un ramo che si apre, l'elenco che si rifa') le segue.
    /// </summary>
    private void PlacePlate()
    {
        Control? row = _front ? _rows.Children.FirstOrDefault(child => child.Tag is OutlineRow { IsPage: true, IsCurrent: true }) : null;

        if (row?.Tag is not OutlineRow shown)
        {
            if (_plateKey is not null)
            {
                _plateKey = null;
                Motion.Stop((_plate, "slide"));
                Motion.Tween((_plate, "fade"), _plate.Opacity, 0, 160, value => _plate.Opacity = value);
            }

            return;
        }

        if (!row.IsVisible || row.Bounds.Height <= 0)
        {
            // la riga del foglio aperto chiusa nella tendina: l'evidenza sparisce con lei
            if (_plateKey == shown.Key && (_fold is not null || !row.IsVisible))
            {
                _plate.Height = 0;
            }

            return;
        }

        if (_plateKey == shown.Key)
        {
            if (!Motion.IsRunning((_plate, "slide")) && (Math.Abs(_plateShift.Y - row.Bounds.Y) > 0.1 || Math.Abs(_plate.Height - row.Bounds.Height) > 0.1))
            {
                _plateShift.Y = row.Bounds.Y;
                _plate.Height = row.Bounds.Height;
            }

            return;
        }

        bool first = _plateKey is null;
        double from = _plateShift.Y;
        _plateKey = shown.Key;
        _plate.Height = row.Bounds.Height;

        if (first)
        {
            _plateShift.Y = row.Bounds.Y;
            Motion.Tween((_plate, "fade"), _plate.Opacity, 1, 200, value => _plate.Opacity = value);
            return;
        }

        string key = shown.Key;
        Func<double, double> back = Curves.BackOut(0.28);
        Motion.Tween((_plate, "slide"), 0, 1, 340, t =>
        {
            // l'elenco puo' rifarsi a meta' strada: si va dove sta adesso la riga
            double to = _rows.Children.FirstOrDefault(child => child.Tag is OutlineRow now && now.Key == key)?.Bounds.Y ?? _plateShift.Y;
            _plateShift.Y = from + ((to - from) * back(t));
        }, null, Curves.Linear);
    }
}
