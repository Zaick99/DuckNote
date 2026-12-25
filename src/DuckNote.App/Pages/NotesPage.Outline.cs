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
using DuckNote.Notes.Pdf;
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

        // a meta' tendina l'albero non si tocca: ci pensa la fine del movimento
        if (_fold is not null)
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

        foreach (OutlineItem item in _outline)
        {
            item.Favorite = item.Row.IsPage && _ws.IsFavorite(item.Row.PageId);
            item.Quiet = item.Row.IsPage && _ws.IsQuiet(item.Row.PageId);
        }

        int pages = _ws.Book.Sheets.Count;
        int books = _ws.Book.Volumes.Count;
        string many = $"{(books == 1 ? L.T("1 libro") : L.F($"{books} libri"))} · {(pages == 1 ? L.T("1 pagina") : L.F($"{pages} pagine"))}";
        if (!_ws.AutomaticAllowed)
        {
            many += " · " + DuckNote.Notes.Settings.WorkModes.Label(_ws.Settings.WorkMode);
        }

        OutlineFoot.Text = DuckNote.Notes.Status.OutlineStatus.Caption(pages, rows.Count == 0 && !string.IsNullOrWhiteSpace(OutlineFilter.Text), rows.Count > 0 && rows[0].Near);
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
        _ = _ws.Settings.SaveAside();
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

        if (Inside(e.OriginalSource as DependencyObject, "toggle", "rename", "addhere")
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

        // trovata nel testo: la pagina si apre sulla parola, evidenziata
        if (item.Row.IsPage && (item.Row.Hits > 0 || item.Row.Near) && FindInSheet(OutlineFilter.Text))
        {
            return;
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
        _picked = item.Row.IsPage;
    }

    /// <summary>Dalla tastiera, con una riga scelta: Canc la elimina (chiedendo), F2 la rinomina, Invio la apre.</summary>
    private void OnOutlineKey(object sender, KeyEventArgs e)
    {
        if (_renaming is not null || _ws.IsLocked || Keyboard.Modifiers != ModifierKeys.None
            || e.OriginalSource is TextBox || OutlineList.SelectedItem is not OutlineItem item || !(item.Row.IsVolume || item.Row.IsPage))
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Delete:
                OnDropRow(sender, e);
                break;
            case Key.F2:
                OnRenamePage(sender, e);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnOutlineDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // sulle sezioni in cima (preferiti e recenti) il doppio clic non rinomina il foglio aperto
        if (OutlineList.SelectedItem is OutlineItem { Row.IsPage: true } && Ancestor<ListBoxItem>(e.OriginalSource as DependencyObject) is not null
            && !Inside(e.OriginalSource as DependencyObject, "toggle", "rename", "addhere"))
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

    private void OnAddPage(object sender, RoutedEventArgs e) => AddPage(ChosenVolume());

    /// <summary>Il "+" sulla riga di un libro: il foglio nuovo va li' dentro, qualunque sia quello aperto.</summary>
    private void OnAddHere(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;

        if (sender is FrameworkElement { DataContext: OutlineItem { Row.IsVolume: true } item } && _ws.Book.VolumeById(item.Row.VolumeId) is { } volume)
        {
            AddPage(volume);
        }
    }

    private void AddPage(NoteVolume? volume)
    {
        if (_ws.IsLocked || _ws.IsDamaged)
        {
            return;
        }

        Wanted?.Invoke();
        Sheet sheet = _ws.Book.Add(volume);
        _openBranches.Remove($"v:{sheet.VolumeId}");
        _ws.TouchBook();
        _ws.SaveNote();
        Show(sheet);
        string where = _ws.Book.Volumes.Count > 1 && _ws.Book.VolumeById(sheet.VolumeId) is { } book ? L.F($" in «{book.Title}»") : string.Empty;
        _ws.Say(L.F($"Pagina nuova{where}: scrivi il titolo, oppure doppio clic sul nome nella barra laterale. {_ws.Book.Sheets.Count} pagine."));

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

    /// <summary>L'elenco scorre fino al foglio appena entrato (dal cestino, importato), che arriva col suo gesto.</summary>
    private void Arrive(string pageId)
    {
        if (_outline.FirstOrDefault(item => item.Row.IsPage && item.Row.PageId == pageId) is not { } fresh)
        {
            return;
        }

        OutlineList.ScrollIntoView(fresh);
        Dispatcher.BeginInvoke(() =>
        {
            if (!Motion.Still && OutlineList.ItemContainerGenerator.ContainerFromItem(fresh) is ListBoxItem row)
            {
                Fx.Arrive(row);
            }
        }, DispatcherPriority.Loaded);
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
        _ws.TouchBook();
        _ws.SaveNote();
        Show(first);
        _ws.Say(L.F($"Libro nuovo, con la sua prima pagina: scrivi il nome. {_ws.Book.Volumes.Count} libri."));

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
        MenuRename.Header = book ? L.T("Rinomina libro") : L.T("Cambia nome");
        MenuDrop.Header = book ? L.T("Elimina libro…") : L.T("Elimina pagina");

        Sheet? sheet = ChosenSheet();
        NoteVolume? home = sheet is null ? null : _ws.Book.VolumeById(sheet.VolumeId);
        List<NoteVolume> others = home is null ? [] : [.. _ws.Book.Volumes.Where(volume => volume != home)];

        MenuMove.Items.Clear();
        MenuMove.Visibility = !book && others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MenuMove.IsEnabled = !_ws.IsLocked && !_ws.IsDamaged;

        foreach (NoteVolume volume in others)
        {
            // il nome come testo: un "_" nel nome non diventa una scorciatoia
            MenuItem entry = new() { Header = new TextBlock { Text = volume.Title }, Tag = volume.Id };
            entry.Click += OnMovePage;
            MenuMove.Items.Add(entry);
        }

        FillTrashMenu();
        MenuFavorite.Visibility = book ? Visibility.Collapsed : Visibility.Visible;
        MenuFavorite.Header = sheet is not null && _ws.IsFavorite(sheet.Id) ? L.T("Togli dai preferiti") : L.T("Aggiungi ai preferiti");
        MenuQuiet.Visibility = MenuFavorite.Visibility;
        MenuVersions.Visibility = MenuFavorite.Visibility;
        MenuVersions.IsEnabled = sheet is not null && !_ws.IsLocked && !_ws.IsDamaged;
        MenuQuiet.IsEnabled = sheet is not null && !_ws.IsLocked && !_ws.IsDamaged;
        MenuQuiet.Header = sheet is not null && _ws.IsQuiet(sheet.Id) ? L.T("Riprendi i controlli di rete") : L.T("Sospendi i controlli di rete");
        MenuImport.IsEnabled = !_ws.IsLocked && !_ws.IsDamaged;
        string shelf = ChosenVolume()?.Title ?? L.T("Libro");
        MenuExport.IsEnabled = !_ws.IsLocked && !_ws.IsDamaged && ChosenVolume() is not null;
        MenuPagePdf.Visibility = sheet is null ? Visibility.Collapsed : Visibility.Visible;
        MenuBookPdf.Header = new TextBlock { Text = L.F($"«{shelf}» in PDF…") };
        MenuExportBook.Header = new TextBlock { Text = L.F($"«{shelf}» in Markdown…") };
    }

    /// <summary>I controlli di rete di un foglio, sospesi o ripresi: la riga, la striscia sotto al titolo e la tabella seguono.</summary>
    private void Quieten(Sheet sheet, bool quiet)
    {
        _ws.SetQuiet([sheet.Id], quiet);
        RefreshOutline();
        ShowCited();
        _ws.Say(quiet
            ? L.F($"«{sheet.Title}»: controlli di rete sospesi. Gli indirizzi restano, DuckNote non li contatta da solo.")
            : L.F($"«{sheet.Title}»: controlli di rete ripresi."));
    }

    private void OnQuiet(object sender, RoutedEventArgs e)
    {
        if (ChosenSheet() is { } sheet)
        {
            Quieten(sheet, !_ws.IsQuiet(sheet.Id));
        }
    }

    private void OnExportPagePdf(object sender, RoutedEventArgs e)
    {
        if (ChosenSheet() is { } sheet)
        {
            _ = ExportPdf(sheet, null);
        }
    }

    private void OnExportBookPdf(object sender, RoutedEventArgs e)
    {
        if (ChosenVolume() is { } volume)
        {
            _ = ExportPdf(null, volume);
        }
    }

    /// <summary>Il foglio aperto, o il suo libro, in PDF (dalla palette dei comandi).</summary>
    public void ExportPdf(bool book)
    {
        if (_ws.CurrentSheet is { } sheet)
        {
            _ = ExportPdf(book ? null : sheet, book ? _ws.Book.VolumeById(sheet.VolumeId) : null);
        }
    }

    /// <summary>
    /// Un foglio o un libro in PDF. Prima si sceglie dove, poi il file si prepara fuori dal thread
    /// dell'interfaccia; un clic sull'avviso lo apre. Con la cassaforte e' una copia in chiaro.
    /// </summary>
    private async Task ExportPdf(Sheet? sheet, NoteVolume? volume)
    {
        if (_ws.IsLocked || _ws.IsDamaged || (sheet?.Title ?? volume?.Title) is not { } name)
        {
            return;
        }

        Typing.Flush(Editor);
        NoteArchive photo = _ws.Book.Snapshot();
        Microsoft.Win32.SaveFileDialog pick = new()
        {
            Title = DuckNote.Notes.Settings.ExportNotice.Title(L.F($"Esporta «{name}» in PDF"), DuckNote.App.Vault.VaultSession.Exists),
            Filter = L.T("Documento PDF|*.pdf"),
            FileName = BookMarkdown.FileName(name),
            DefaultExt = ".pdf"
        };

        if (pick.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        string path = pick.FileName;

        try
        {
            PdfExport export = await Task.Run(() =>
            {
                PdfExport made = sheet is not null ? SheetPdf.Page(photo, sheet.Id, Readable) : SheetPdf.Book(photo, volume!.Id, Readable);
                System.IO.File.WriteAllBytes(path, made.Bytes);
                return made;
            });
            string file = DuckNote.Notes.Settings.ExportNotice.Done(System.IO.Path.GetFileName(path), DuckNote.App.Vault.VaultSession.Exists);
            Toast.Success(sheet is not null ? L.T("Pagina esportata in PDF") : L.T("Libro esportato in PDF"), export.Summary(file), () => OpenFile(path));
        }
        catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException)
        {
            Toast.Error(L.T("Esportazione non riuscita"), problem.Message);
        }
    }

    private static void OpenFile(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception problem) when (problem is System.ComponentModel.Win32Exception or InvalidOperationException or System.IO.FileNotFoundException)
        {
            Toast.Error(L.T("Il file non si apre"), problem.Message);
        }
    }

    /// <summary>
    /// Per le esportazioni, quello che sa leggere solo Windows: i disegni della versione di prima
    /// (inchiostro) nel formato di adesso, le immagini di altri formati come PNG.
    /// </summary>
    private static byte[]? Readable(InsetKind kind, byte[] bytes)
    {
        if (kind == InsetKind.Drawing)
        {
            return SketchPad.Unified(bytes);
        }

        try
        {
            using System.IO.MemoryStream source = new(bytes, writable: false), made = new();
            System.Windows.Media.Imaging.PngBitmapEncoder encoder = new();
            encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(source, System.Windows.Media.Imaging.BitmapCreateOptions.None, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad));
            encoder.Save(made);
            return made.ToArray();
        }
        catch (Exception problem) when (problem is NotSupportedException or System.IO.IOException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException or OverflowException)
        {
            return null;
        }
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

        MarkdownExport export = BookMarkdown.Export(_ws.Book.Snapshot(), volume.Id, Readable);
        Microsoft.Win32.SaveFileDialog pick = new()
        {
            Title = DuckNote.Notes.Settings.ExportNotice.Title(L.F($"Esporta «{volume.Title}» in Markdown"), DuckNote.App.Vault.VaultSession.Exists),
            Filter = L.T("Archivio zip|*.zip"),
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
            Toast.Success(L.T("Libro esportato in Markdown"), export.Notes.Count == 0
                ? L.F($"{export.Sheets} pagine in {file}")
                : L.F($"{export.Sheets} pagine in {file}. {export.Notes.Count} conversioni da controllare: le trovi nel README.md."));
        }
        catch (Exception problem) when (problem is System.IO.IOException or UnauthorizedAccessException)
        {
            Toast.Error(L.T("Esportazione non riuscita"), problem.Message);
        }
    }

    private void OnImportFiles(object sender, RoutedEventArgs e)
    {
        Microsoft.Win32.OpenFileDialog pick = new()
        {
            Title = L.T("Importa da Markdown"),
            Filter = L.T("Markdown o zip|*.md;*.markdown;*.mdown;*.mkd;*.txt;*.zip"),
            Multiselect = true
        };

        if (pick.ShowDialog(Window.GetWindow(this)) == true)
        {
            // dei file sciolti vanno di solito nel libro su cui si lavora; uno zip fa il suo
            bool zip = pick.FileNames.Any(name => name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));
            _ = ImportFrom(() => MarkdownSource.FromFiles(pick.FileNames), zip ? null : ChosenVolume()?.Id);
        }
    }

    private void OnImportFolder(object sender, RoutedEventArgs e)
    {
        Microsoft.Win32.OpenFolderDialog pick = new() { Title = L.T("La cartella coi file Markdown") };

        if (pick.ShowDialog(Window.GetWindow(this)) == true)
        {
            _ = ImportFrom(() => MarkdownSource.FromFolder(pick.FolderName), null);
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
                Toast.Show("ChipBlue", "Blue", "\uE8B5", L.T("Leggo i file…"), L.T("La nota non cambia finché non confermi l'anteprima."), sticky: true, more: [new ToastAction(L.T("Annulla"), stop.Cancel)], key: Reading);
            }

            (string name, ImportPlan plan) = await reading.WaitAsync(stop.Token);
            Toast.Withdraw(key => key == Reading);

            if (plan.Count == 0)
            {
                Toast.Info(L.T("Niente da importare"), L.T("Lì non ci sono file Markdown (.md) o di testo."));
                return;
            }

            if (!Views.ImportDialog.Ask(Window.GetWindow(this), plan, name, _ws.Book.Volumes, volumeId) || _ws.IsLocked)
            {
                return;
            }

            _ws.SaveNote();

            if (_ws.Import(plan))
            {
                Toast.Success(L.T("Importato da Markdown"), plan.Count == 1 ? L.T("1 pagina nella nota.") : L.F($"{plan.Count} pagine nella nota."));
            }
        }
        catch (Exception problem) when (problem is System.IO.IOException or System.IO.InvalidDataException or UnauthorizedAccessException)
        {
            Toast.Error(L.T("Importazione non riuscita"), problem.Message);
        }
        catch (OperationCanceledException)
        {
            _ws.Say(L.T("Importazione annullata: la nota è com'era."));
        }
        finally
        {
            Toast.Withdraw(key => key == Reading);
        }
    }

    /// <summary>L'avviso della lettura in corso: va via appena finisce.</summary>
    private const string Reading = "importazione/lettura";

    private async void OnVersions(object sender, RoutedEventArgs e)
    {
        if (ChosenSheet() is { } sheet)
        {
            await Views.VersionsDialog.Open(Window.GetWindow(this), _ws, sheet.Id);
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
            MenuTrash.Items.Add(new MenuItem { Header = L.T("Il cestino è vuoto"), IsEnabled = false });
            return;
        }

        foreach (TrashedItem item in items.Take(15))
        {
            MenuItem entry = new() { Header = new TextBlock { Text = NoteTrash.Label(item, DateTime.Now) } };
            MenuItem back = new() { Header = L.T("Rimetti nella nota") };
            back.Click += (_, _) => RestoreTrash(item);
            MenuItem gone = new() { Header = L.T("Elimina per sempre…") };
            gone.Click += (_, _) =>
            {
                if (DuckDialog.Confirm(Window.GetWindow(this), L.T("Eliminare per sempre?"),
                        L.F($"{NoteTrash.Label(item, DateTime.Now)} esce dal cestino e non si potrà più riprendere."), L.T("Elimina per sempre"), danger: true))
                {
                    _ws.DropFromTrash(item.Id);
                    _ws.Say(L.T("Eliminato per sempre."));
                }
            };
            entry.Items.Add(back);
            entry.Items.Add(gone);
            MenuTrash.Items.Add(entry);
        }

        if (items.Count > 15)
        {
            MenuTrash.Items.Add(new MenuItem { Header = L.F($"e altre {items.Count - 15} voci"), IsEnabled = false });
        }

        MenuTrash.Items.Add(new Separator());
        MenuItem empty = new() { Header = L.T("Svuota il cestino…") };
        empty.Click += (_, _) =>
        {
            if (DuckDialog.Confirm(Window.GetWindow(this), L.T("Svuotare il cestino?"),
                    items.Count == 1 ? L.T("La voce nel cestino non si potrà più riprendere.") : L.F($"Le {items.Count} voci nel cestino non si potranno più riprendere."), L.T("Svuota"), danger: true))
            {
                _ws.DropFromTrash(null);
                _ws.Say(L.T("Cestino svuotato."));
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
            _ws.Say(L.T("Non si è potuto rimettere nella nota."));
            return;
        }

        _ws.Say(L.F($"{NoteTrash.Label(item, DateTime.Now)}: di nuovo nella nota."));
    }

    /// <summary>La pagina va in fondo al libro scelto: sul disco il suo file passa nell'altra cartella.</summary>
    private void OnMovePage(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string id } || _ws.Book.VolumeById(id) is not { } volume || ChosenSheet() is not { } sheet)
        {
            return;
        }

        NoteVolume? from = _ws.Book.VolumeById(sheet.VolumeId);

        if (!_ws.Book.MoveTo(sheet, volume))
        {
            return;
        }

        _openBranches.Remove($"v:{volume.Id}");
        _ws.TouchBook();
        _ws.SaveNote();
        RefreshOutline();
        _ws.Say(L.F($"«{sheet.Title}» ora sta in «{volume.Title}».") + Emptied(from));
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
            _ws.Say(L.T("Scegli una pagina o un libro nella struttura, poi modificane il nome."));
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
                _ws.TouchBook();
                _ws.SaveNote();
                _ws.Say(name.Length > 0 ? L.F($"Libro: {name}.") : L.F($"Nome tolto: il libro torna «{LibraryNames.UntitledVolume}»."));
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
            _ws.TouchBook();
            _ws.SaveNote();
            _ws.Say(wanted.Length > 0 ? L.F($"Titolo: {wanted}.") : L.F($"Titolo tolto: la pagina torna «{PageIds.Untitled}»."));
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
            _ws.Say(L.T("L'ultimo libro non si toglie: la nota ne ha sempre uno."));
            return;
        }

        int pages = _ws.Book.SheetsOf(volume).Count();
        string what = pages == 1 ? L.T("la sua pagina") : L.F($"le sue {pages} pagine");

        if (!DuckDialog.Confirm(Window.GetWindow(this), L.T("Eliminare il libro?"),
                L.F($"«{volume.Title}» e {what} escono dalla nota, e la sua cartella dal disco. Restano nel Cestino per 30 giorni (tasto destro su una pagina › Cestino)."),
                L.T("Elimina libro"), danger: true))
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
            _ws.TouchBook();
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
            _ws.Say(L.F($"Libro «{title}» eliminato, con {what}."));
        });
    }

    private void OnDropPage(object sender, RoutedEventArgs e)
    {
        Sheet? sheet = OutlineList.SelectedItem is OutlineItem item ? _ws.Book.ById(item.Row.PageId) : _sheet;

        if (sheet is null)
        {
            return;
        }

        NoteVolume? home = _ws.Book.VolumeById(sheet.VolumeId);

        // una pagina bianca da sola nel suo libro: al suo posto ne arriverebbe un'altra uguale
        if (home is not null && _ws.Book.SheetsOf(home).Count() < 2 && sheet.Name.Length == 0 && IsBare(sheet))
        {
            _ws.Say(_ws.Book.Volumes.Count == 1
                ? L.T("È già una pagina bianca: la nota ne ha sempre una.")
                : L.F($"È già una pagina bianca, l'unica di «{home.Title}»: per togliere il libro, tasto destro sul suo nome."));
            return;
        }

        if (!DuckDialog.Confirm(Window.GetWindow(this), L.T("Eliminare la pagina?"),
                L.F($"«{sheet.Title}» e tutto quello che c'è scritto se ne vanno dalla nota, nel Cestino per 30 giorni."),
                L.T("Elimina pagina"), danger: true))
        {
            return;
        }

        string title = sheet.Title;

        // prima l'animazione nell'elenco, poi la pagina se ne va davvero
        Leave(row => row.Row.PageId == sheet.Id, () =>
        {
            int at = _ws.Book.Sheets.TakeWhile(other => !ReferenceEquals(other, sheet)).Count();

            if (!_ws.Book.Remove(sheet))
            {
                RefreshOutline();
                return;
            }

            _ws.TouchBook();
            _ws.SaveNote();

            if (ReferenceEquals(sheet, _sheet))
            {
                Show(_ws.Book.Sheets[Math.Min(at, _ws.Book.Sheets.Count - 1)]);
            }
            else
            {
                RefreshOutline();
            }

            _ws.SyncHosts(settled: true);
            _ws.Say(L.F($"Pagina «{title}» eliminata.") + Emptied(home));
        });
    }

    /// <summary>Niente scritto e nessun riquadro.</summary>
    private static bool IsBare(Sheet sheet) =>
        sheet.Text.Trim().Length == 0 && InsetRafts.Frames(sheet.Document).Length == 0;

    /// <summary>La frase in piu' quando un libro ha appena perso la sua unica pagina: che cosa c'e' li' adesso, e come si toglie il libro.</summary>
    private string Emptied(NoteVolume? left) =>
        left is not null && _ws.Book.SheetsOf(left).ToList() is [{ Name.Length: 0 } only] && only.Text.Trim().Length == 0
            ? " " + (_ws.Book.Volumes.Count > 1
                ? L.F($"In «{left.Title}» resta una pagina bianca.")
                : L.T("Al suo posto c'è una pagina bianca."))
            : string.Empty;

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

    private TextBox? Field(OutlineItem item)
    {
        if (Container(item) is not { } row)
        {
            return null;
        }

        // la casella sta nel contenuto della riga: se la riga non si e' ancora vista, si riempie adesso
        Fill(row);
        row.UpdateLayout();
        return Hunt<TextBox>(row);
    }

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
