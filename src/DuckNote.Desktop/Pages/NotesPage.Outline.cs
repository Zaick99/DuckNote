using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using DuckNote.Desktop.Notes;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;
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
    private const double Step = 14;

    private static readonly string[] TileTokens = ["Orange", "Blue", "Green", "Pink", "Purple", "Teal", "Red", "Indigo", "Yellow"];

    private readonly DockPanel _navigator = new();
    private readonly StackPanel _rows = new() { Margin = new Thickness(10, 0, 10, 6) };
    private const double FilterTall = 26;
    private readonly TextBox _filter = new() { PlaceholderText = "Cerca nei fogli", Height = FilterTall, MinHeight = 0, FontSize = 12, Padding = new Thickness(9, 3, 9, 3), VerticalContentAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 4), IsVisible = false };
    private bool _filterWave;
    private readonly TextBlock _count = new() { FontSize = 11.5, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ToggleButton _findSheets = new() { Width = 26, Height = 26 };
    private readonly Dictionary<string, bool> _open = new(StringComparer.Ordinal);
    private string _shown = string.Empty;

    /// <summary>La riga di cui si sta cambiando il nome (la sua chiave: "p:" un foglio, "v:" un libro).</summary>
    private string? _renaming;

    /// <summary>L'indice dei fogli: la finestra lo mette al centro della sidebar.</summary>
    public Control Navigator => _navigator;

    private void BuildOutline()
    {
        Grid head = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto,Auto"), Margin = new Thickness(20, 10, 12, 2) };
        TextBlock title = new() { Text = "Libri", FontSize = 11.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        title.Bind(TextBlock.ForegroundProperty, title.GetResourceObservable("LabelTertiary"));
        _count.Bind(TextBlock.ForegroundProperty, _count.GetResourceObservable("LabelTertiary"));

        _findSheets.Theme = Find("ToolToggle");
        _findSheets.Focusable = true;
        Avalonia.Automation.AutomationProperties.SetName(_findSheets, "Cerca nei fogli");
        _findSheets.Content = new Glyph { Kind = "search", Width = 12, Height = 12 };
        ToolTip.SetTip(_findSheets, OperatingSystem.IsMacOS() ? "Cerca nei fogli (⌘⇧F)" : "Cerca nei fogli (Ctrl+Maiusc+F)");
        _findSheets.Click += (_, _) => ShowFilter(_findSheets.IsChecked == true);

        Button add = new() { Width = 26, Height = 26, Theme = Find("Tool"), Content = new Glyph { Kind = "add", Width = 12, Height = 12 }, Margin = new Thickness(2, 0, 0, 0) };
        ToolTip.SetTip(add, "Nuovo foglio, nel libro aperto");
        add.Focusable = true;
        Avalonia.Automation.AutomationProperties.SetName(add, "Nuovo foglio");
        add.Click += (_, _) => AddSheet();

        Button book = new() { Width = 26, Height = 26, Theme = Find("Tool"), Content = new Glyph { Kind = "book", Width = 12, Height = 12 }, Margin = new Thickness(2, 0, 0, 0) };
        ToolTip.SetTip(book, "Nuovo libro: una cartella con i suoi fogli");
        book.Focusable = true;
        Avalonia.Automation.AutomationProperties.SetName(book, "Nuovo libro");
        book.Click += (_, _) => AddBook();

        Grid.SetColumn(_count, 1);
        Grid.SetColumn(_findSheets, 2);
        Grid.SetColumn(book, 3);
        Grid.SetColumn(add, 4);
        head.Children.Add(title);
        head.Children.Add(_count);
        head.Children.Add(_findSheets);
        head.Children.Add(book);
        head.Children.Add(add);

        _filter.TextChanged += (_, _) =>
        {
            // si cerca: i libri e i fogli trovati arrivano con una piccola onda, l'elenco non salta
            _filterWave = true;
            _shown = string.Empty;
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
        DockPanel.SetDock(_quick, Dock.Top);
        _navigator.Children.Add(head);
        _navigator.Children.Add(_filter);
        _navigator.Children.Add(_quick);
        // sopra le righe la linea che dice dove andra' il libro trascinato
        _outlineView.Content = new Panel { Children = { _rows, _dropLine } };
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

    private const int FoldMs = 170;
    private bool _folding;
    private OutlineRow? _unfolding;

    /// <summary>
    /// Un libro, o una pagina con i suoi titoli, si apre e si chiude come una tendina: aprendo, le
    /// righe sotto entrano una dopo l'altra; chiudendo, si ritirano sfumando e l'elenco si richiude
    /// sotto di loro, senza salti. A meta' movimento l'elenco non si rifa': ci pensa la fine.
    /// </summary>
    private void Flip(OutlineRow row)
    {
        if (_folding)
        {
            return;
        }

        if (!row.IsOpen)
        {
            _open[row.Key] = true;
            _unfolding = row;
            RefreshOutline();
            return;
        }

        List<Control> kids = Kids(row);

        if (kids.Count == 0 || Motion.Still)
        {
            _open[row.Key] = false;
            RefreshOutline();
            return;
        }

        _folding = true;
        double[] tall = [.. kids.Select(kid => kid.Bounds.Height)];

        foreach (Control kid in kids)
        {
            kid.MinHeight = 0;
            kid.ClipToBounds = true;
        }

        Motion.Tween((_rows, "fold"), 1, 0, FoldMs, t =>
        {
            for (int i = 0; i < kids.Count; i++)
            {
                kids[i].Opacity = t;
                kids[i].Height = tall[i] * t;
            }
        }, () =>
        {
            _folding = false;
            _open[row.Key] = false;
            RefreshOutline();
        }, Curves.CubicInOut);
    }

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

        // a meta' chiusura l'albero non si tocca: la fine del movimento lo rifa'
        if (_folding)
        {
            return;
        }

        string wanted = _filter.Text ?? string.Empty;
        OutlineVolume[] shelf = _ws.IsLocked ? [] : [.. Shelf()];
        IReadOnlyList<OutlineRow> rows = _ws.IsLocked ? [] : OutlineTree.Build(shelf, _front ? _sheet?.Id : null, wanted, _open);
        RememberFolds(shelf);

        int pages = _ws.Book.Sheets.Count;
        int books = _ws.Book.Volumes.Count;
        string many = string.Create(CultureInfo.CurrentCulture, $"{(books == 1 ? "1 libro" : $"{books} libri")} · {(pages == 1 ? "1 foglio" : $"{pages} fogli")}");
        if (!_ws.AutomaticAllowed)
        {
            many += " · " + DuckNote.Notes.Settings.WorkModes.Label(_ws.Settings.WorkMode);
        }

        _count.Text = DuckNote.Notes.Status.OutlineStatus.Caption(pages, rows.Count == 0 && !string.IsNullOrWhiteSpace(wanted));
        ToolTip.SetTip(_count, many);

        StringBuilder signature = new();

        foreach (OutlineRow row in rows)
        {
            signature.Append(row.Key).Append('|').Append(row.Title).Append('|').Append(row.IsOpen).Append(row.IsCurrent)
                .Append(row.Hits).Append(row.Depth).Append(row.IsLast).Append(row.HasChildren).Append(row.Colour).Append('\n');
        }

        signature.Append(_renaming).Append(_front);

        if (signature.ToString() == _shown)
        {
            _unfolding = null;
            _filterWave = false;
            return;
        }

        _shown = signature.ToString();
        StopBookDrag();
        _rows.Children.Clear();

        foreach (OutlineRow row in rows)
        {
            _rows.Children.Add(Row(row));
        }

        // il ramo appena aperto: le sue righe entrano una dopo l'altra, dall'alto
        if (_unfolding is { } opened)
        {
            _unfolding = null;
            Motion.Cascade(Kids(opened), step: 18, ms: 260, slide: 10, spread: 180);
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
        _ws.Settings.Save();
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

    private Control Row(OutlineRow row)
    {
        double height = row.IsVolume ? 32 : row.IsPage ? 30 : 26;
        Grid line = new() { Height = height, ColumnDefinitions = new ColumnDefinitions("Auto,14,*,Auto"), Background = Brushes.Transparent };

        // i binari dell'albero
        Avalonia.Controls.Shapes.Path rails = new() { Width = Math.Max(0.1, row.Depth * Step), Data = Geometry.Parse(Rails(row, height)), StrokeThickness = 1, VerticalAlignment = VerticalAlignment.Stretch };
        rails.Bind(Shape.StrokeProperty, rails.GetResourceObservable("Separator"));
        line.Children.Add(rails);

        if (row.HasChildren)
        {
            Glyph mark = new() { Kind = row.IsOpen ? "down" : "right", Width = 9, Height = 9, Thickness = 1.8 };
            mark.Bind(Glyph.ForegroundProperty, mark.GetResourceObservable("LabelTertiary"));
            Border chevron = new() { Child = mark, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand), Padding = new Thickness(2, 4), Classes = { "chevron" } };
            chevron.PointerPressed += (_, e) =>
            {
                Flip(row);
                e.Handled = true;
            };
            Grid.SetColumn(chevron, 1);
            line.Children.Add(chevron);
        }

        StackPanel label = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        if (row.IsPage || row.IsVolume)
        {
            Border tile = new() { Width = 22, Height = 22, CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            tile.Bind(Border.BackgroundProperty, tile.GetResourceObservable(TileTokens[row.Colour % TileTokens.Length]));
            tile.Child = new Image { Source = row.IsVolume ? BookIcon : SheetIcon, Width = 17, Height = 17 };
            label.Children.Add(tile);
        }
        else
        {
            Border level = new() { Width = 22, Height = 15, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 7, 0), VerticalAlignment = VerticalAlignment.Center };
            level.Bind(Border.BackgroundProperty, level.GetResourceObservable("AccentSoft"));
            TextBlock code = new() { Text = row.Level == 1 ? "H1" : "H2", FontSize = 9, FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            code.Bind(TextBlock.ForegroundProperty, code.GetResourceObservable("AccentInk"));
            level.Child = code;
            label.Children.Add(level);
        }

        Control name;

        if ((row.IsPage || row.IsVolume) && _renaming == row.Key)
        {
            string now = row.IsVolume ? _ws.Book.VolumeById(row.VolumeId)?.Name ?? string.Empty : _ws.Book.ById(row.PageId)?.Name ?? string.Empty;
            TextBox box = new() { Text = now, PlaceholderText = row.IsVolume ? "Nome del libro" : "Nome del foglio", Height = 24, MinHeight = 24, FontSize = 12, Width = 150, Padding = new Thickness(6, 0) };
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
                FontSize = row.IsVolume ? 13.5 : row.IsPage ? 13 : 12.5,
                FontWeight = row.IsVolume ? FontWeight.Bold : row.IsPage ? FontWeight.SemiBold : FontWeight.Normal,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            text.Bind(TextBlock.ForegroundProperty, text.GetResourceObservable(row.IsPage || row.IsVolume || row.IsCurrent ? "Label" : "LabelSecondary"));
            name = text;
        }

        label.Children.Add(name);
        Grid.SetColumn(label, 2);
        line.Children.Add(label);

        StackPanel right = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

        if (row.Hits > 0)
        {
            Border badge = new() { Classes = { "badge" } };
            badge.Bind(Border.BackgroundProperty, badge.GetResourceObservable("AccentSoft"));
            TextBlock hits = new() { Text = row.Hits.ToString(CultureInfo.CurrentCulture) };
            hits.Bind(TextBlock.ForegroundProperty, hits.GetResourceObservable("AccentInk"));
            badge.Child = hits;
            right.Children.Add(badge);
        }

        Grid.SetColumn(right, 3);
        line.Children.Add(right);

        // Tag: la riga (il suo libro e il suo foglio), per farla uscire o entrare con garbo
        Button item = new() { Content = line, Theme = Find("MenuRow"), Padding = new Thickness(6, 0), Margin = new Thickness(0, 0, 0, 1), HorizontalContentAlignment = HorizontalAlignment.Stretch, Tag = row };

        if (row.IsCurrent && row.IsPage && _front)
        {
            item.Classes.Add("current");
            item.Bind(BackgroundProperty, item.GetResourceObservable("AccentSoft"));
        }

        item.Click += (_, _) =>
        {
            // lasciato dopo un trascinamento: il libro va al suo posto, non si apre ne' si chiude
            if (!_dragClick)
            {
                OpenRow(row);
            }
        };

        if (row.IsVolume || row.IsPage)
        {
            DragsRow(item, row);
        }
        item.DoubleTapped += (_, _) =>
        {
            if (row.IsPage || row.IsVolume)
            {
                StartRenaming(row.Key);
            }
        };

        if (row.IsPage || row.IsVolume)
        {
            item.ContextMenu = Menu(row);
        }

        return item;
    }

    /// <summary>
    /// Il menu di una riga: su un libro si aggiunge un foglio, si rinomina o si elimina il libro;
    /// su un foglio si rinomina, si sposta in un altro libro o si elimina.
    /// </summary>
    private ContextMenu Menu(OutlineRow row)
    {
        ContextMenu menu = new();
        NoteVolume? home = _ws.Book.VolumeById(row.VolumeId);
        int pages = home is null ? 0 : _ws.Book.SheetsOf(home).Count();

        MenuItem add = new() { Header = "Nuovo foglio", Icon = new Glyph { Kind = "add" } };
        add.Click += (_, _) => AddSheet(home);
        MenuItem book = new() { Header = "Nuovo libro", Icon = new Glyph { Kind = "book" } };
        book.Click += (_, _) => AddBook();
        menu.Items.Add(add);
        menu.Items.Add(book);
        menu.Items.Add(new Separator());

        if (row.IsVolume)
        {
            MenuItem rename = new() { Header = "Rinomina libro", Icon = new Glyph { Kind = "note" } };
            rename.Click += (_, _) => StartRenaming(row.Key);
            MenuItem drop = new() { Header = "Elimina libro…", Icon = new Glyph { Kind = "trash" }, IsEnabled = _ws.Book.Volumes.Count > 1 };
            drop.Click += (_, _) => DropBook(row.VolumeId);
            menu.Items.Add(rename);
            menu.Items.Add(ExportMenu(row.VolumeId));
            menu.Items.Add(new Separator());
            menu.Items.Add(drop);
            menu.Items.Add(new Separator());
            menu.Items.Add(TrashMenu());
            return menu;
        }

        MenuItem name = new() { Header = "Cambia nome", Icon = new Glyph { Kind = "note" } };
        name.Click += (_, _) => StartRenaming(row.Key);
        menu.Items.Add(name);
        bool pinned = _ws.IsFavorite(row.PageId);
        MenuItem favorite = new() { Header = pinned ? "Togli dai preferiti" : "Aggiungi ai preferiti", Icon = new Glyph { Kind = "star" } };
        favorite.Click += (_, _) =>
        {
            bool on = _ws.ToggleFavorite(row.PageId);
            string title = _ws.Book.ById(row.PageId)?.Title ?? "Il foglio";
            _ws.Say(on ? $"\"{title}\" è fra i preferiti, in cima alla barra laterale." : $"\"{title}\" non è più fra i preferiti.");
        };
        menu.Items.Add(favorite);

        List<NoteVolume> others = [.. _ws.Book.Volumes.Where(volume => volume != home)];

        if (others.Count > 0)
        {
            MenuItem move = new() { Header = "Sposta nel libro", Icon = new Glyph { Kind = "folder" }, IsEnabled = pages > 1 };

            if (pages < 2)
            {
                ToolTip.SetTip(move, "È l'unico foglio del libro: per toglierlo elimina il libro.");
            }

            foreach (NoteVolume volume in others)
            {
                // il nome come testo: un "_" nel nome non diventa una scorciatoia
                MenuItem entry = new() { Header = new TextBlock { Text = volume.Title } };
                entry.Click += (_, _) => MoveSheet(row.PageId, volume.Id);
                move.Items.Add(entry);
            }

            menu.Items.Add(move);
        }

        MenuItem remove = new() { Header = "Elimina foglio", Icon = new Glyph { Kind = "trash" }, IsEnabled = pages > 1 };
        remove.Click += (_, _) => DropSheet(row.PageId);
        menu.Items.Add(ExportMenu(row.VolumeId));
        menu.Items.Add(new Separator());
        menu.Items.Add(remove);
        menu.Items.Add(new Separator());
        menu.Items.Add(TrashMenu());
        return menu;
    }

    /// <summary>«Esporta in Markdown…»: il libro della riga (quello di un foglio, o il libro stesso).</summary>
    private MenuItem ExportMenu(string volumeId)
    {
        NoteVolume? volume = _ws.Book.VolumeById(volumeId);
        MenuItem export = new()
        {
            Header = new TextBlock { Text = volume is null ? "Esporta il libro in Markdown…" : $"Esporta «{volume.Title}» in Markdown…" },
            Icon = new Glyph { Kind = "export" },
            IsEnabled = volume is not null && !_ws.IsLocked && !_ws.IsDamaged
        };
        ToolTip.SetTip(export, "Un file .zip con un .md per foglio, le immagini e i disegni, e un indice");
        export.Click += async (_, _) => await ExportMarkdown(volumeId);
        return export;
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

        MarkdownExport export = BookMarkdown.Export(_ws.Book.Snapshot(), volume.Id);

        if (!await _ws.ConfirmPlainExport(top as Window))
        {
            return;
        }

        Avalonia.Platform.Storage.IStorageFile? file = await storage.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = DuckNote.Notes.Settings.ExportNotice.Title($"Esporta «{volume.Title}» in Markdown", DuckNote.App.Vault.VaultSession.Exists),
            SuggestedFileName = $"{export.Folder} (Markdown)",
            DefaultExtension = "zip",
            FileTypeChoices = [new Avalonia.Platform.Storage.FilePickerFileType("Archivio zip") { Patterns = ["*.zip"], AppleUniformTypeIdentifiers = ["public.zip-archive"], MimeTypes = ["application/zip"] }]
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
            Notices.Current?.Success("Libro esportato in Markdown", export.Notes.Count == 0
                ? $"{export.Sheets} fogli in {done}"
                : $"{export.Sheets} fogli in {done}. {export.Notes.Count} conversioni da controllare: le trovi nel README.md.");
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            Notices.Current?.Error("Esportazione non riuscita", problem.Message);
        }
    }

    /// <summary>
    /// Il cestino nel menu: le voci (le piu' recenti prima), ognuna da rimettere nella nota come
    /// copia o da eliminare per sempre, e in fondo Svuota il cestino.
    /// </summary>
    private MenuItem TrashMenu()
    {
        MenuItem trash = new() { Header = "Cestino", Icon = new Glyph { Kind = "undo" } };
        IReadOnlyList<TrashedItem> items = _ws.TrashItems;

        if (items.Count == 0)
        {
            trash.Items.Add(new MenuItem { Header = "Il cestino è vuoto", IsEnabled = false });
            return trash;
        }

        foreach (TrashedItem item in items.Take(15))
        {
            MenuItem entry = new() { Header = new TextBlock { Text = NoteTrash.Label(item, DateTime.Now) } };
            MenuItem back = new() { Header = "Rimetti nella nota" };
            back.Click += (_, _) => RestoreTrash(item);
            MenuItem gone = new() { Header = "Elimina per sempre…" };
            gone.Click += async (_, _) =>
            {
                if (await Views.Message.Ask(TopLevel.GetTopLevel(this) as Window, "Eliminare per sempre?",
                        $"{NoteTrash.Label(item, DateTime.Now)} esce dal cestino e non si potrà più riprendere.", "Elimina per sempre", danger: true))
                {
                    _ws.DropFromTrash(item.Id);
                    _ws.Say("Eliminato per sempre.");
                }
            };
            entry.Items.Add(back);
            entry.Items.Add(gone);
            trash.Items.Add(entry);
        }

        if (items.Count > 15)
        {
            trash.Items.Add(new MenuItem { Header = $"e altre {items.Count - 15} voci", IsEnabled = false });
        }

        trash.Items.Add(new Separator());
        MenuItem empty = new() { Header = "Svuota il cestino…" };
        empty.Click += async (_, _) =>
        {
            if (await Views.Message.Ask(TopLevel.GetTopLevel(this) as Window, "Svuotare il cestino?",
                    items.Count == 1 ? "La voce nel cestino non si potrà più riprendere." : $"Le {items.Count} voci nel cestino non si potranno più riprendere.", "Svuota", danger: true))
            {
                _ws.DropFromTrash(null);
                _ws.Say("Cestino svuotato.");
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
            _ws.Say("Non si è potuto rimettere nella nota.");
            return;
        }

        _ws.Say($"{NoteTrash.Label(item, DateTime.Now)}: di nuovo nella nota.");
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
        else
        {
            FocusText();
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
        string where = _ws.Book.Volumes.Count > 1 && _ws.Book.VolumeById(sheet.VolumeId) is { } book ? $" in \"{book.Title}\"" : string.Empty;
        _ws.Say(string.Create(CultureInfo.CurrentCulture, $"Foglio nuovo{where}: scrivi il titolo, oppure doppio clic sul nome nella sidebar. {_ws.Book.Sheets.Count} fogli."));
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
        _ws.Say(string.Create(CultureInfo.CurrentCulture, $"Libro nuovo, con il suo primo foglio: scrivi il nome. {_ws.Book.Volumes.Count} libri."));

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

        if (!_ws.Book.MoveTo(sheet, volume))
        {
            _ws.Say("È l'unico foglio del libro: resta dov'è. Per toglierlo elimina il libro.");
            return;
        }

        _open.Remove($"v:{volume.Id}");
        _ws.Touch();
        RefreshOutline();
        _ws.Say($"\"{sheet.Title}\" ora sta in \"{volume.Title}\".");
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
                    _ws.Say(name.Length > 0 ? $"Libro: {name}." : $"Nome tolto: il libro torna \"{LibraryNames.UntitledVolume}\".");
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
                _ws.Say(clean.Length > 0 ? $"Titolo: {clean}." : $"Titolo tolto: il foglio torna \"{PageIds.Untitled}\".");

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

        if (_ws.Book.VolumeById(sheet.VolumeId) is { } home && _ws.Book.SheetsOf(home).Count() < 2)
        {
            _ws.Say(_ws.Book.Volumes.Count == 1
                ? "L'ultimo foglio non si toglie."
                : $"È l'unico foglio di \"{home.Title}\": per toglierlo elimina il libro.");
            return;
        }

        bool sure = await Views.Message.Ask(TopLevel.GetTopLevel(this) as Window, "Eliminare il foglio?",
            $"\"{sheet.Title}\" e tutto quello che c'è scritto se ne vanno dalla nota, nel Cestino per 30 giorni.", "Elimina", danger: true);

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
        _ws.Say($"Foglio \"{sheet.Title}\" eliminato.");
    }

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
            _ws.Say("L'ultimo libro non si toglie: la nota ne ha sempre uno.");
            return;
        }

        int pages = _ws.Book.SheetsOf(volume).Count();
        string what = pages == 1 ? "il suo foglio" : string.Create(CultureInfo.CurrentCulture, $"i suoi {pages} fogli");
        bool sure = await Views.Message.Ask(TopLevel.GetTopLevel(this) as Window, "Eliminare il libro?",
            $"\"{volume.Title}\" e {what} se ne vanno dalla nota, e la sua cartella dal disco. Restano nel Cestino per 30 giorni.", "Elimina libro", danger: true);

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
        _ws.Say($"Libro \"{volume.Title}\" eliminato, con {what}.");
    }

    /// <summary>I binari: una verticale per ogni ramo che continua sotto, un gomito verso questa riga.</summary>
    private static string Rails(OutlineRow row, double height)
    {
        double half = 6;
        double middle = Math.Round(height / 2);
        StringBuilder path = new();

        for (int level = 1; level < row.Depth; level++)
        {
            if (row.Continues[level])
            {
                path.Append(CultureInfo.InvariantCulture, $"M {(level - 1) * Step + half} 0 V {height} ");
            }
        }

        if (row.Depth > 0)
        {
            double x = (row.Depth - 1) * Step + half;
            path.Append(CultureInfo.InvariantCulture, $"M {x} 0 V {middle} H {row.Depth * Step - 2} ");

            if (!row.IsLast)
            {
                path.Append(CultureInfo.InvariantCulture, $"M {x} {middle} V {height} ");
            }
        }

        return path.Length == 0 ? "M 0 0" : path.ToString().TrimEnd();
    }
}
