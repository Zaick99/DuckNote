using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DuckNote.App.Dialogs;
using DuckNote.App.Editor;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Outline;

namespace DuckNote.App.Pages;

public partial class NotesPage
{
    private readonly ObservableCollection<OutlineItem> _outline = [];
    private readonly Dictionary<string, bool> _openBranches = [];
    private OutlineItem? _renaming;
    private bool _outlineBound;

    private const double HeadingAir = 60;

    /// <summary>Ricostruisce la struttura tenendo le righe che c'erano: niente sfarfallio mentre si scrive.</summary>
    private void RefreshOutline()
    {
        ShowQuick();

        if (!_outlineBound)
        {
            OutlineList.ItemsSource = _outline;
            _outlineBound = true;
        }

        if (_renaming is not null)
        {
            return;
        }

        // a meta' animazione l'albero non si tocca: EndFold lo ricostruisce a movimento finito
        if (_folding)
        {
            return;
        }

        OutlineVolume[] shelf = [.. Shelf()];
        IReadOnlyList<OutlineRow> rows = OutlineTree.Build(shelf, _front ? _sheet?.Id : null, OutlineFilter.Text, _openBranches);
        RememberFolds(shelf);

        HashSet<string> keys = [.. rows.Select(row => row.Key)];

        for (int i = _outline.Count - 1; i >= 0; i--)
        {
            if (!keys.Contains(_outline[i].Key))
            {
                _outline.RemoveAt(i);
            }
        }

        for (int i = 0; i < rows.Count; i++)
        {
            if (i < _outline.Count && _outline[i].Key == rows[i].Key)
            {
                _outline[i].Update(rows[i]);
            }
            else
            {
                _outline.Insert(i, new OutlineItem(rows[i]));
            }
        }

        while (_outline.Count > rows.Count)
        {
            _outline.RemoveAt(_outline.Count - 1);
        }

        int pages = _ws.Book.Sheets.Count;
        int books = _ws.Book.Volumes.Count;
        string many = $"{(books == 1 ? "1 libro" : $"{books} libri")} · {(pages == 1 ? "1 foglio" : $"{pages} fogli")}";
        if (!_ws.AutomaticAllowed)
        {
            many += " · " + DuckNote.Notes.Settings.WorkModes.Label(_ws.Settings.WorkMode);
        }

        OutlineFoot.Text = DuckNote.Notes.Status.OutlineStatus.Caption(pages, rows.Count == 0 && !string.IsNullOrWhiteSpace(OutlineFilter.Text));
        OutlineFoot.ToolTip = many;

        // nell'indice e' evidenziato il foglio aperto (o un suo titolo), non quello di prima
        if (_front && _sheet is not null && (OutlineList.SelectedItem as OutlineItem)?.Row.PageId != _sheet.Id
            && _outline.FirstOrDefault(item => item.Row.IsPage && item.Row.PageId == _sheet.Id) is { } open)
        {
            OutlineList.SelectedItem = open;
        }
    }

    /// <summary>I libri con le loro pagine, nell'ordine della nota.</summary>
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

        List<string> closed = OutlineTree.Closed(_openBranches, shelf);

        if (closed.SequenceEqual(_ws.Settings.ClosedOutline, StringComparer.Ordinal))
        {
            return;
        }

        _ws.Settings.ClosedOutline = closed;
        _ws.Settings.Save();
    }

    private IEnumerable<OutlineVolume> Shelf() =>
        _ws.Book.Volumes.Select(volume => new OutlineVolume(volume.Id, volume.Title, [.. _ws.Book.SheetsOf(volume).Select(sheet => sheet.Outline())]));

    /// <summary>
    /// Il libro su cui si lavora: quello della riga scelta nella struttura (che di solito e' il
    /// foglio aperto), se no quello del foglio aperto.
    /// </summary>
    private NoteVolume? ChosenVolume() =>
        (OutlineList.SelectedItem as OutlineItem)?.Row.VolumeId is { Length: > 0 } id && _ws.Book.VolumeById(id) is { } chosen ? chosen
        : _sheet is not null ? _ws.Book.VolumeById(_sheet.VolumeId) : null;

    /// <summary>Il foglio della riga scelta (anche di un suo titolo); per la riga di un libro nessuno.</summary>
    private Sheet? ChosenSheet() => OutlineList.SelectedItem is OutlineItem item
        ? item.Row.IsVolume ? null : _ws.Book.ById(item.Row.PageId)
        : _sheet;

    private void OnOutlineFilter(object sender, TextChangedEventArgs e)
    {
        RefreshOutline();

        // si cerca: i libri e i fogli trovati arrivano con una piccola onda, l'elenco non salta
        if (!Motion.Still)
        {
            Dispatcher.BeginInvoke(() =>
            {
                int count = _outline.Count;
                int step = count == 0 ? 0 : Math.Clamp(240 / count, 4, 14);

                for (int i = 0; i < count; i++)
                {
                    if (Container(_outline[i]) is { } row)
                    {
                        Fx.Glance(row, step * i);
                    }
                }
            }, DispatcherPriority.Loaded);
        }
    }

    /// <summary>
    /// La casella della ricerca si apre scendendo sotto la riga dei libri e si richiude salendo:
    /// l'elenco sotto scivola, non salta.
    /// </summary>
    private void Unfold(bool open)
    {
        const double Tall = 26;
        OutlineFilter.BeginAnimation(HeightProperty, null);
        OutlineFilter.BeginAnimation(OpacityProperty, null);

        if (Motion.Still)
        {
            OutlineFilter.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        if (open)
        {
            bool shown = OutlineFilter.Visibility == Visibility.Visible;
            OutlineFilter.Visibility = Visibility.Visible;

            if (!shown)
            {
                OutlineFilter.BeginAnimation(HeightProperty, Motion.Slide(0, Tall, 240, Fx.Expo()));
                OutlineFilter.BeginAnimation(OpacityProperty, Motion.Slide(0, 1, 200, Fx.Smooth()));
            }

            return;
        }

        if (OutlineFilter.Visibility != Visibility.Visible)
        {
            return;
        }

        DoubleAnimation shrink = Motion.Slide(OutlineFilter.ActualHeight, 0, 170, Fx.Smooth(EasingMode.EaseIn));
        shrink.Completed += (_, _) =>
        {
            if (BtnFind.IsChecked != true)
            {
                OutlineFilter.Visibility = Visibility.Collapsed;
                OutlineFilter.BeginAnimation(HeightProperty, null);
                OutlineFilter.BeginAnimation(OpacityProperty, null);
            }
        };
        OutlineFilter.BeginAnimation(OpacityProperty, Motion.Slide(OutlineFilter.Opacity, 0, 140, Fx.Smooth(EasingMode.EaseIn)));
        OutlineFilter.BeginAnimation(HeightProperty, shrink);
    }

    /// <summary>La lente apre la ricerca sopra i fogli; richiusa, la ricerca si svuota.</summary>
    private void OnFilterToggle(object sender, RoutedEventArgs e) => ShowFilter(BtnFind.IsChecked == true);

    public void ShowFilter(bool on)
    {
        BtnFind.IsChecked = on;
        Unfold(on);

        if (on)
        {
            SidebarWanted?.Invoke();
            OutlineFilter.Focus();
            OutlineFilter.SelectAll();
        }
        else
        {
            OutlineFilter.Clear();
        }
    }

    private void OnFilterKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            ShowFilter(false);
            Editor.Focus();
            e.Handled = true;
        }
    }

    /// <summary>
    /// Una pagina porta in cima a se', sul suo titolo, anche se era gia' quella aperta; una
    /// sezione porta alla sua riga, scorrendo (si vede da dove si viene).
    /// </summary>
    private void OnOutlineClick(object sender, MouseButtonEventArgs e)
    {
        // lasciato dopo un trascinamento: il libro va al suo posto, non si apre ne' si chiude
        if (_draggingBook || _dragCancelled)
        {
            if (_draggingBook)
            {
                DropDraggedBook();
            }

            _dragCancelled = false;
            e.Handled = true;
            return;
        }

        _pressedBook = null;

        if (Inside(e.OriginalSource as DependencyObject, "toggle", "rename")
            || Ancestor<ListBoxItem>(e.OriginalSource as DependencyObject)?.DataContext is not OutlineItem item)
        {
            return;
        }

        // un libro si apre e si chiude come una cartella
        if (item.Row.IsVolume)
        {
            if (item.Row.HasChildren)
            {
                Flip(item);
            }

            return;
        }

        if (_ws.Book.ById(item.Row.PageId) is not { } sheet)
        {
            return;
        }

        Wanted?.Invoke();

        if (!ReferenceEquals(sheet, _sheet))
        {
            Show(sheet);
        }

        Paragraph[] rows = Doc.Rows(sheet.Document);
        Paragraph? target = item.Row.IsPage ? rows.FirstOrDefault()
            : item.Row.HeadingIndex >= 0 && item.Row.HeadingIndex < rows.Length ? rows[item.Row.HeadingIndex] : null;

        if (target is null)
        {
            Editor.Focus();
            return;
        }

        if (item.Row.IsPage)
        {
            Editor.CaretPosition = target.ContentStart;
        }

        Glide(target);
    }

    private void OnOutlineDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (OutlineList.SelectedItem is OutlineItem { Row.IsPage: true })
        {
            OnRenamePage(sender, e);
        }
    }

    private void Glide(Paragraph target)
    {
        if (Doc.Scroller(Editor) is not { } view)
        {
            return;
        }

        Editor.UpdateLayout();
        Rect spot = target.ContentStart.GetCharacterRect(LogicalDirection.Forward);
        double wanted = view.VerticalOffset + spot.Top - HeadingAir;

        // in cima al foglio c'e' il titolo della pagina: le prime righe lo portano con se'
        if (wanted < Editor.Document.PagePadding.Top)
        {
            wanted = 0;
        }

        Motion.ScrollTo(view, wanted);
        Editor.Focus();
    }

    private bool _folding;

    /// <summary>Se un'animazione non arrivasse in fondo, l'albero si sblocca comunque da solo.</summary>
    private DispatcherTimer? _foldGuard;

    private void StartFold()
    {
        _folding = true;
        if (_foldGuard is null)
        {
            _foldGuard = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(1200) };
            _foldGuard.Tick += (_, _) =>
            {
                if (_folding)
                {
                    EndFold();
                }
            };
        }

        _foldGuard.Stop();
        _foldGuard.Start();
    }

    /// <summary>
    /// Apre o chiude un ramo dell'albero con un'animazione: chiudendo, le righe figlie si
    /// accorciano e svaniscono dal basso verso l'alto; aprendo, crescono e compaiono in cascata
    /// dall'alto. Solo a movimento finito l'albero si ricostruisce, cosi' nulla salta.
    /// </summary>
    private void OnOutlineToggle(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: OutlineItem item } || _folding)
        {
            return;
        }

        e.Handled = true;
        Flip(item);
    }

    private void Flip(OutlineItem item)
    {
        if (_folding)
        {
            return;
        }

        bool opening = !item.Row.IsOpen;

        if (!opening)
        {
            Fold(item);
            return;
        }

        _openBranches[item.Key] = true;
        RefreshOutline();

        // le righe nuove nascono adesso e partono gia' chiuse: nessun fotogramma a piena altezza
        OutlineList.UpdateLayout();
        Unfold(item);
    }

    /// <summary>Movimento finito: si ricostruisce l'albero (con quel che e' cambiato nel frattempo).</summary>
    private void EndFold()
    {
        _foldGuard?.Stop();
        _folding = false;
        RefreshOutline();
        OutlineList.UpdateLayout();
    }

    /// <summary>Le righe che stanno sotto a questa nell'albero, finche' non si risale al suo livello.</summary>
    private List<OutlineItem> Kids(OutlineItem item)
    {
        int at = _outline.IndexOf(item);
        List<OutlineItem> kids = [];

        for (int i = at + 1; at >= 0 && i < _outline.Count && _outline[i].Row.Depth > item.Row.Depth; i++)
        {
            kids.Add(_outline[i]);
        }

        return kids;
    }

    private const int FoldMs = 170;

    private void Fold(OutlineItem item)
    {
        List<ListBoxItem> rows = [.. Kids(item).Select(kid => OutlineList.ItemContainerGenerator.ContainerFromItem(kid)).OfType<ListBoxItem>()];

        if (rows.Count == 0)
        {
            _openBranches[item.Key] = false;
            RefreshOutline();
            return;
        }

        StartFold();
        double step = Math.Min(22, 140.0 / rows.Count);
        int place = 0;
        int left = rows.Count;

        // dal basso verso l'alto: il ramo si richiude sul suo titolo
        foreach (ListBoxItem row in Enumerable.Reverse(rows))
        {
            TimeSpan delay = TimeSpan.FromMilliseconds(step * place++);
            var shrink = Motion.Slide(row.ActualHeight, 0, FoldMs, Motion.Ease(mode: System.Windows.Media.Animation.EasingMode.EaseIn));
            shrink.BeginTime = delay;
            var fade = Motion.Slide(1, 0, FoldMs * 4 / 5, Motion.Ease());
            fade.BeginTime = delay;
            shrink.Completed += (_, _) =>
            {
                if (--left > 0)
                {
                    return;
                }

                // le righe chiuse escono dalla lista a altezza zero: non tornano mai piene
                _openBranches[item.Key] = false;
                EndFold();
            };
            row.BeginAnimation(HeightProperty, shrink);
            row.BeginAnimation(OpacityProperty, fade);
        }
    }

    private void Unfold(OutlineItem item)
    {
        int place = 0;
        List<OutlineItem> kids = Kids(item);
        double step = Math.Min(26, 190.0 / Math.Max(1, kids.Count));
        int left = kids.Count;

        if (left == 0)
        {
            return;
        }

        StartFold();
        foreach (OutlineItem kid in kids)
        {
            if (OutlineList.ItemContainerGenerator.ContainerFromItem(kid) is not ListBoxItem row)
            {
                if (--left == 0)
                {
                    EndFold();
                }

                continue;
            }

            TimeSpan delay = TimeSpan.FromMilliseconds(step * place++);
            double full = kid.RowHeight + row.Margin.Top + row.Margin.Bottom;
            row.Opacity = 0;
            // l'altezza resta a zero anche durante l'attesa: niente righe piene che poi si chiudono
            var grow = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames();
            grow.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(0, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.Zero)));
            grow.KeyFrames.Add(new System.Windows.Media.Animation.DiscreteDoubleKeyFrame(0, System.Windows.Media.Animation.KeyTime.FromTimeSpan(delay)));
            grow.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(full,
                System.Windows.Media.Animation.KeyTime.FromTimeSpan(delay + TimeSpan.FromMilliseconds(200)), Motion.Ease()));
            grow.Completed += (_, _) =>
            {
                row.BeginAnimation(HeightProperty, null);

                if (--left == 0)
                {
                    EndFold();
                }
            };
            var fade = Motion.Slide(0, 1, 240, Motion.Ease());
            fade.BeginTime = delay;
            fade.Completed += (_, _) =>
            {
                row.BeginAnimation(OpacityProperty, null);
                row.Opacity = 1;
            };
            row.BeginAnimation(HeightProperty, grow);
            row.BeginAnimation(OpacityProperty, fade);
        }
    }

    private void OnAddPage(object sender, RoutedEventArgs e)
    {
        if (_ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        Wanted?.Invoke();
        NoteVolume? volume = ChosenVolume();
        Sheet sheet = _ws.Book.Add(volume);
        _openBranches.Remove($"v:{sheet.VolumeId}");
        _ws.Touch();
        _ws.SaveNote();
        Show(sheet);
        string where = _ws.Book.Volumes.Count > 1 && _ws.Book.VolumeById(sheet.VolumeId) is { } book ? $" in \"{book.Title}\"" : string.Empty;
        _ws.Say($"Foglio nuovo{where}: scrivi il titolo, oppure doppio clic sul nome nella sidebar. {_ws.Book.Sheets.Count} fogli.");

        if (_outline.FirstOrDefault(item => item.Row.IsPage && item.Row.PageId == sheet.Id) is { } fresh)
        {
            OutlineList.SelectedItem = fresh;
            Dispatcher.BeginInvoke(() =>
            {
                // la pagina nuova entra scivolando, come le voci di un elenco nuovo
                if (!Motion.Still && OutlineList.ItemContainerGenerator.ContainerFromItem(fresh) is ListBoxItem row)
                {
                    Fx.Arrive(row);
                }

                OnRenamePage(this, new RoutedEventArgs());
            }, DispatcherPriority.Loaded);
        }
    }

    /// <summary>
    /// Un libro nuovo, in fondo, con la sua prima pagina; sul disco e' una cartella. Il nome si
    /// scrive subito, nella riga del libro.
    /// </summary>
    private void OnAddBook(object sender, RoutedEventArgs e)
    {
        if (_ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        Wanted?.Invoke();
        (NoteVolume volume, Sheet first) = _ws.Book.AddVolume(NoteVolume.NextName(_ws.Book.Volumes));
        _ws.Touch();
        _ws.SaveNote();
        Show(first);
        _ws.Say($"Libro nuovo, con la sua prima pagina: scrivi il nome. {_ws.Book.Volumes.Count} libri.");

        if (_outline.FirstOrDefault(item => item.Row.IsVolume && item.Row.VolumeId == volume.Id) is { } fresh)
        {
            OutlineList.SelectedItem = fresh;
            OutlineList.ScrollIntoView(fresh);
            Dispatcher.BeginInvoke(() =>
            {
                if (!Motion.Still && OutlineList.ItemContainerGenerator.ContainerFromItem(fresh) is ListBoxItem row)
                {
                    Fx.Arrive(row);
                }

                Rename(fresh);
            }, DispatcherPriority.Loaded);
        }
    }

    /// <summary>Il menu cambia con la riga: per un libro si rinomina e si elimina il libro, per una pagina la si sposta.</summary>
    private void OnOutlineMenu(object sender, RoutedEventArgs e)
    {
        bool book = OutlineList.SelectedItem is OutlineItem { Row.IsVolume: true };
        MenuRename.Header = book ? "Rinomina libro" : "Modifica titolo";
        MenuDrop.Header = book ? "Elimina libro…" : "Elimina pagina";

        Sheet? sheet = ChosenSheet();
        NoteVolume? home = sheet is null ? null : _ws.Book.VolumeById(sheet.VolumeId);
        List<NoteVolume> others = home is null ? [] : [.. _ws.Book.Volumes.Where(volume => volume != home)];
        bool last = home is not null && _ws.Book.SheetsOf(home).Count() < 2;

        MenuMove.Items.Clear();
        MenuMove.Visibility = !book && others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MenuMove.IsEnabled = !last;
        MenuMove.ToolTip = last ? "È l'unica pagina del libro: per toglierla elimina il libro." : null;

        foreach (NoteVolume volume in others)
        {
            // il nome come testo: un "_" nel nome non diventa una scorciatoia
            MenuItem entry = new() { Header = new TextBlock { Text = volume.Title }, Tag = volume.Id };
            entry.Click += OnMovePage;
            MenuMove.Items.Add(entry);
        }

        FillTrashMenu();
        MenuFavorite.Visibility = book ? Visibility.Collapsed : Visibility.Visible;
        MenuFavorite.Header = sheet is not null && _ws.IsFavorite(sheet.Id) ? "Togli dai preferiti" : "Aggiungi ai preferiti";
        MenuExportBook.IsEnabled = !_ws.IsLocked && !_ws.IsDamaged && ChosenVolume() is not null;
        MenuExportBook.Header = ChosenVolume() is { } shelf ? $"Esporta «{shelf.Title}» in Markdown…" : "Esporta il libro in Markdown…";
    }

    /// <summary>
    /// Il libro scelto in Markdown: uno zip con un .md per foglio, gli allegati e un README con
    /// l'indice e le conversioni da controllare. Solo quel libro; con la cassaforte e' una copia in chiaro.
    /// </summary>
    private void OnExportMarkdown(object sender, RoutedEventArgs e)
    {
        if (_ws.IsLocked || _ws.IsDamaged || ChosenVolume() is not { } volume)
        {
            return;
        }

        MarkdownExport export = BookMarkdown.Export(_ws.Book.Snapshot(), volume.Id);
        Microsoft.Win32.SaveFileDialog pick = new()
        {
            Title = DuckNote.Notes.Settings.ExportNotice.Title($"Esporta «{volume.Title}» in Markdown", DuckNote.App.Vault.VaultSession.Exists),
            Filter = "Archivio zip|*.zip",
            FileName = $"{export.Folder} (Markdown)",
            DefaultExt = ".zip"
        };

        if (pick.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        try
        {
            System.IO.File.WriteAllBytes(pick.FileName, BookMarkdown.Zip(export));
            string file = DuckNote.Notes.Settings.ExportNotice.Done(System.IO.Path.GetFileName(pick.FileName), DuckNote.App.Vault.VaultSession.Exists);
            Toast.Success("Libro esportato in Markdown", export.Notes.Count == 0
                ? $"{export.Sheets} fogli in {file}"
                : $"{export.Sheets} fogli in {file}. {export.Notes.Count} conversioni da controllare: le trovi nel README.md.");
        }
        catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException)
        {
            Toast.Error("Esportazione non riuscita", problem.Message);
        }
    }

    /// <summary>
    /// Il cestino nel menu: le voci (le piu' recenti prima), ognuna da rimettere nella nota come
    /// copia o da eliminare per sempre, e in fondo Svuota il cestino.
    /// </summary>
    private void FillTrashMenu()
    {
        MenuTrash.Items.Clear();
        IReadOnlyList<TrashedItem> items = _ws.TrashItems;

        if (items.Count == 0)
        {
            MenuTrash.Items.Add(new MenuItem { Header = "Il cestino è vuoto", IsEnabled = false });
            return;
        }

        foreach (TrashedItem item in items.Take(15))
        {
            MenuItem entry = new() { Header = new TextBlock { Text = NoteTrash.Label(item, DateTime.Now) } };
            MenuItem back = new() { Header = "Rimetti nella nota" };
            back.Click += (_, _) => RestoreTrash(item);
            MenuItem gone = new() { Header = "Elimina per sempre…" };
            gone.Click += (_, _) =>
            {
                if (DuckDialog.Confirm(Window.GetWindow(this), "Eliminare per sempre?",
                        $"{NoteTrash.Label(item, DateTime.Now)} esce dal cestino e non si potrà più riprendere.", "Elimina per sempre", danger: true))
                {
                    _ws.DropFromTrash(item.Id);
                    _ws.Say("Eliminato per sempre.");
                }
            };
            entry.Items.Add(back);
            entry.Items.Add(gone);
            MenuTrash.Items.Add(entry);
        }

        if (items.Count > 15)
        {
            MenuTrash.Items.Add(new MenuItem { Header = $"e altre {items.Count - 15} voci", IsEnabled = false });
        }

        MenuTrash.Items.Add(new Separator());
        MenuItem empty = new() { Header = "Svuota il cestino…" };
        empty.Click += (_, _) =>
        {
            if (DuckDialog.Confirm(Window.GetWindow(this), "Svuotare il cestino?",
                    items.Count == 1 ? "La voce nel cestino non si potrà più riprendere." : $"Le {items.Count} voci nel cestino non si potranno più riprendere.", "Svuota", danger: true))
            {
                _ws.DropFromTrash(null);
                _ws.Say("Cestino svuotato.");
            }
        };
        MenuTrash.Items.Add(empty);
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

    /// <summary>La pagina va in fondo al libro scelto: sul disco il suo file passa nell'altra cartella.</summary>
    private void OnMovePage(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string id } || _ws.Book.VolumeById(id) is not { } volume || ChosenSheet() is not { } sheet)
        {
            return;
        }

        if (!_ws.Book.MoveTo(sheet, volume))
        {
            _ws.Say("È l'unica pagina del libro: resta dov'è. Per toglierla elimina il libro.");
            return;
        }

        _openBranches.Remove($"v:{volume.Id}");
        _ws.Touch();
        _ws.SaveNote();
        RefreshOutline();
        _ws.Say($"\"{sheet.Title}\" ora sta in \"{volume.Title}\".");
    }

    private void OnRenamePage(object sender, RoutedEventArgs e)
    {
        OutlineItem? item = OutlineList.SelectedItem as OutlineItem
            ?? _outline.FirstOrDefault(row => row.Row.IsPage && row.Row.PageId == _sheet?.Id);

        // dal titolo di una sezione si rinomina la sua pagina
        if (item is { Row.IsPage: false, Row.IsVolume: false })
        {
            item = _outline.FirstOrDefault(row => row.Row.IsPage && row.Row.PageId == item.Row.PageId);
        }

        if (item is null)
        {
            _ws.Say("Scegli una pagina o un libro nella struttura, poi modificane il nome.");
            return;
        }

        Rename(item);
    }

    private void Rename(OutlineItem item)
    {
        foreach (OutlineItem other in _outline)
        {
            other.Editing = false;
        }

        item.Editing = true;
        _renaming = item;

        Dispatcher.BeginInvoke(() =>
        {
            if (Field(item) is { } field)
            {
                field.Text = item.Row.IsVolume
                    ? _ws.Book.VolumeById(item.Row.VolumeId)?.Name ?? string.Empty
                    : _ws.Book.ById(item.Row.PageId)?.Name ?? string.Empty;
                field.Focus();
                field.SelectAll();
            }
        }, DispatcherPriority.Input);
    }

    private void OnRenameKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Keep(sender as TextBox);
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            StopRenaming();
            e.Handled = true;
        }
    }

    /// <summary>Il nome si salva quando la casella perde il fuoco: cliccare altrove vuol dire "ho finito".</summary>
    private void OnRenameDone(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (sender is TextBox field && !(e.NewFocus is DependencyObject next && IsWithin(field, next)))
        {
            Keep(field);
        }
    }

    private void Keep(TextBox? field)
    {
        if (_renaming is { Row.IsVolume: true } && field is not null && _ws.Book.VolumeById(_renaming.Row.VolumeId) is { } volume)
        {
            string name = PageIds.Clean(field.Text);

            if (name != volume.Name)
            {
                volume.Name = name;
                _ws.Touch();
                _ws.SaveNote();
                _ws.Say(name.Length > 0 ? $"Libro: {name}." : $"Nome tolto: il libro torna \"{LibraryNames.UntitledVolume}\".");
            }

            StopRenaming();
            return;
        }

        if (_renaming is null || field is null || _ws.Book.ById(_renaming.Row.PageId) is not { } sheet)
        {
            StopRenaming();
            return;
        }

        string wanted = PageIds.Clean(field.Text);

        if (wanted != sheet.Name)
        {
            sheet.Name = wanted;
            _ws.Touch();
            _ws.SaveNote();
            _ws.Say(wanted.Length > 0 ? $"Titolo: {wanted}." : $"Titolo tolto: la pagina torna \"{PageIds.Untitled}\".");
        }

        StopRenaming();
    }

    private void StopRenaming()
    {
        bool was = _renaming is not null;

        if (_renaming is { } item)
        {
            item.Editing = false;
        }

        _renaming = null;
        RefreshOutline();
        ShowCounts();

        // dato il nome, si scrive: il cursore torna nel foglio senza doverci cliccare
        if (was)
        {
            Dispatcher.BeginInvoke(() => Editor.Focus(), DispatcherPriority.Input);
        }
    }

    /// <summary>«Elimina» del menu: il libro, se la riga e' un libro, se no la pagina.</summary>
    private void OnDropRow(object sender, RoutedEventArgs e)
    {
        if (OutlineList.SelectedItem is OutlineItem { Row.IsVolume: true } item && _ws.Book.VolumeById(item.Row.VolumeId) is { } volume)
        {
            DropBook(volume);
        }
        else
        {
            OnDropPage(sender, e);
        }
    }

    /// <summary>
    /// Toglie un libro con tutte le sue pagine, dopo averlo chiesto: dal disco se ne va la sua
    /// cartella (i file che DuckNote non conosce restano). L'ultimo libro resta.
    /// </summary>
    private void DropBook(NoteVolume volume)
    {
        if (_ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        if (_ws.Book.Volumes.Count == 1)
        {
            _ws.Say("L'ultimo libro non si toglie: la nota ne ha sempre uno.");
            return;
        }

        int pages = _ws.Book.SheetsOf(volume).Count();
        string what = pages == 1 ? "la sua pagina" : $"le sue {pages} pagine";

        if (!DuckDialog.Confirm(Window.GetWindow(this), "Eliminare il libro?",
                $"\"{volume.Title}\" e {what} escono dalla nota, e la sua cartella dal disco. Restano nel Cestino per 30 giorni (tasto destro su un foglio › Cestino).",
                "Elimina libro", danger: true))
        {
            return;
        }

        string title = volume.Title;

        Leave(item => item.Row.VolumeId == volume.Id, () =>
        {
            bool showing = _sheet is not null && _sheet.VolumeId == volume.Id;
            _ws.Book.RemoveVolume(volume);

            if (_ws.Book.Volumes.Contains(volume))
            {
                RefreshOutline();
                return;
            }

            _openBranches.Remove($"v:{volume.Id}");
            _ws.Touch();
            _ws.SaveNote();

            if (showing)
            {
                Show(_ws.Book.Sheets[0]);
            }
            else
            {
                RefreshOutline();
            }

            _ws.SyncHosts(settled: true);
            _ws.Say($"Libro \"{title}\" eliminato, con {what}.");
        });
    }

    private void OnDropPage(object sender, RoutedEventArgs e)
    {
        Sheet? sheet = OutlineList.SelectedItem is OutlineItem item ? _ws.Book.ById(item.Row.PageId) : _sheet;

        if (sheet is null)
        {
            return;
        }

        if (_ws.Book.VolumeById(sheet.VolumeId) is { } home && _ws.Book.SheetsOf(home).Count() < 2)
        {
            _ws.Say(_ws.Book.Volumes.Count == 1
                ? "L'ultima pagina non si toglie."
                : $"È l'unica pagina di \"{home.Title}\": per toglierla elimina il libro.");
            return;
        }

        if (!DuckDialog.Confirm(Window.GetWindow(this), "Eliminare la pagina?",
                $"\"{sheet.Title}\" e tutto quel che contiene escono dalla nota. Resta solo nella copia di sicurezza fino al prossimo giro.",
                "Elimina pagina", danger: true))
        {
            return;
        }

        string title = sheet.Title;

        // prima l'animazione nell'elenco, poi la pagina se ne va davvero
        Leave(row => row.Row.PageId == sheet.Id, () =>
        {
            if (!_ws.Book.Remove(sheet))
            {
                RefreshOutline();
                return;
            }

            _ws.Touch();
            _ws.SaveNote();

            if (ReferenceEquals(sheet, _sheet))
            {
                Show(_ws.Book.Sheets[0]);
            }
            else
            {
                RefreshOutline();
            }

            _ws.SyncHosts(settled: true);
            _ws.Say($"Pagina \"{title}\" eliminata.");
        });
    }

    /// <summary>
    /// Le righe che se ne vanno (una pagina e i suoi titoli, o un libro intero): scivolano a sinistra
    /// sfumando, poi si chiudono e quelle sotto salgono al loro posto; alla fine done. Con le
    /// animazioni di Windows spente se ne vanno e basta.
    /// </summary>
    private void Leave(Func<OutlineItem, bool> leaving, Action done)
    {
        List<ListBoxItem> going = [];

        foreach (OutlineItem item in _outline)
        {
            if (leaving(item) && OutlineList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row)
            {
                going.Add(row);
            }
        }

        if (going.Count == 0 || Motion.Still)
        {
            done();
            return;
        }

        int left = going.Count;
        IEasingFunction away = Motion.Ease("Cubic", EasingMode.EaseOut);
        IEasingFunction close = Motion.Ease("Cubic", EasingMode.EaseInOut);

        foreach (ListBoxItem row in going)
        {
            row.IsHitTestVisible = false;
            TranslateTransform shift = new();
            row.RenderTransform = shift;
            row.BeginAnimation(OpacityProperty, new DoubleAnimation(1, 0, TimeSpan.FromMilliseconds(180)) { EasingFunction = away });
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(0, -26, TimeSpan.FromMilliseconds(180)) { EasingFunction = away });

            DoubleAnimation shut = new(row.ActualHeight, 0, TimeSpan.FromMilliseconds(220))
            {
                BeginTime = TimeSpan.FromMilliseconds(100),
                EasingFunction = close
            };

            shut.Completed += (_, _) =>
            {
                if (--left == 0)
                {
                    done();
                }
            };

            row.BeginAnimation(HeightProperty, shut);
        }
    }

    private TextBox? Field(OutlineItem item) =>
        OutlineList.ItemContainerGenerator.ContainerFromItem(item) is ListBoxItem row ? Hunt<TextBox>(row) : null;

    private static T? Hunt<T>(DependencyObject where) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(where); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(where, i);

            if (child is T found)
            {
                return found;
            }

            if (Hunt<T>(child) is { } deeper)
            {
                return deeper;
            }
        }

        return null;
    }

    private static T? Ancestor<T>(DependencyObject? from) where T : DependencyObject
    {
        while (from is not null and not T)
        {
            from = from is Visual ? VisualTreeHelper.GetParent(from) : LogicalTreeHelper.GetParent(from);
        }

        return from as T;
    }

    private static bool Inside(DependencyObject? from, params string[] names)
    {
        for (DependencyObject? step = from; step is not null; step = step is Visual ? VisualTreeHelper.GetParent(step) : LogicalTreeHelper.GetParent(step))
        {
            if (step is FrameworkElement { Name.Length: > 0 } named && names.Contains(named.Name))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsWithin(DependencyObject owner, DependencyObject other)
    {
        for (DependencyObject? step = other; step is not null; step = step is Visual ? VisualTreeHelper.GetParent(step) : LogicalTreeHelper.GetParent(step))
        {
            if (ReferenceEquals(step, owner))
            {
                return true;
            }
        }

        return false;
    }
}
