using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Notebook;

namespace DuckNote.App.Pages;

/// <summary>
/// I libri e le pagine si riordinano trascinandoli nella barra laterale: presa per la sua riga, la
/// riga si solleva e segue il mouse (quello che le sta sotto, le pagine di un libro o i titoli di
/// una pagina, resta al suo posto, attenuato), una linea dice dove andra', lasciata va li'. Un
/// libro va prima o dopo gli altri libri, con le sue pagine; una pagina sopra o sotto un'altra
/// pagina, anche di un altro libro, o in cima a un libro lasciandola sulla sua riga. Vicino ai
/// bordi l'elenco scorre da se', Esc lo rimette dov'era. Sul disco cambia l'indice dei libri; una
/// pagina passata in un altro libro porta il suo file nell'altra cartella.
/// </summary>
public partial class NotesPage
{
    private const double EdgeBand = 24;

    private readonly List<ListBoxItem> _draggedRows = [];
    private OutlineItem? _pressedBook;
    private Point _pressedAt;
    private Point _dragAt;
    private double _grab;
    private bool _draggingBook;
    private bool _dragCancelled;
    private int _dropAt = -1;
    private string _dropVolume = string.Empty;
    private object? _kept;
    private DispatcherTimer? _edgeScroll;

    private void OnOutlinePress(object sender, MouseButtonEventArgs e)
    {
        _pressedBook = null;
        _dragCancelled = false;

        if (_renaming is not null || _fold is not null || _ws.IsLocked || _ws.IsDamaged
            || Inside(e.OriginalSource as DependencyObject, "toggle", "rename", "addhere")
            || Ancestor<ListBoxItem>(e.OriginalSource as DependencyObject) is not { DataContext: OutlineItem item } row)
        {
            return;
        }

        // un libro si sposta fra altri libri; una pagina fra altre pagine, e non mentre si cerca
        // (l'elenco mostra solo quello che si trova, e i posti non sarebbero quelli veri)
        bool movable = item.Row.IsVolume ? _ws.Book.Volumes.Count > 1
            : item.Row.IsPage && _ws.Book.Sheets.Count > 1 && string.IsNullOrEmpty(OutlineFilter.Text);

        if (!movable)
        {
            return;
        }

        _pressedBook = item;
        _pressedAt = e.GetPosition(OutlineList);
        _grab = e.GetPosition(row).Y;
    }

    private void OnOutlineDrag(object sender, MouseEventArgs e)
    {
        if (_pressedBook is not { } book)
        {
            return;
        }

        if (e.LeftButton != MouseButtonState.Pressed)
        {
            StopBookDrag();
            return;
        }

        Point at = e.GetPosition(OutlineList);

        if (!_draggingBook && (Math.Abs(at.Y - _pressedAt.Y) < SystemParameters.MinimumVerticalDragDistance * 2 || !StartBookDrag(book)))
        {
            return;
        }

        _dragAt = at;
        Follow(at);
        e.Handled = true;
    }

    /// <summary>La cattura persa (un'altra finestra, Esc del sistema): il libro torna dov'era.</summary>
    private void OnOutlineDragLost(object sender, MouseEventArgs e)
    {
        if (_draggingBook)
        {
            StopBookDrag();
        }
    }

    private bool StartBookDrag(OutlineItem book)
    {
        // un libro porta con se' le sue pagine; una pagina i suoi titoli
        Func<OutlineItem, bool> carried = book.Row.IsVolume ? item => item.Row.VolumeId == book.Row.VolumeId : item => item.Row.PageId == book.Row.PageId;

        foreach (OutlineItem item in _outline.Where(carried))
        {
            if (Container(item) is not { } row)
            {
                continue;
            }

            row.IsHitTestVisible = false;

            if (book.Row.IsVolume ? item.Row.IsVolume : item.Row.IsPage)
            {
                row.RenderTransform = new TranslateTransform();
                row.Tag = "lifted";
                Panel.SetZIndex(row, 10);
                _draggedRows.Insert(0, row);
            }
            else
            {
                row.Opacity = 0.4;
                _draggedRows.Add(row);
            }
        }

        if (_draggedRows.Count == 0)
        {
            return false;
        }

        // cattura sulla sola lista: le righe sotto al mouse non si selezionano mentre il libro passa
        _kept = OutlineList.SelectedItem;
        Mouse.Capture(OutlineList, CaptureMode.Element);
        _draggingBook = true;
        OutlineList.PreviewKeyDown += OnBookDragKey;
        _edgeScroll ??= new DispatcherTimer(TimeSpan.FromMilliseconds(45), DispatcherPriority.Input, (_, _) => ScrollAtEdge(), Dispatcher);
        _edgeScroll.Start();
        return true;
    }

    private void Follow(Point at)
    {
        if (_pressedBook is { Row.IsPage: true })
        {
            FollowPage(at);
        }
        else
        {
            FollowBook(at);
        }
    }

    /// <summary>
    /// La pagina sotto al mouse, e la linea: sopra la pagina d'arrivo se il mouse sta nella meta'
    /// alta della sua riga, sotto (dopo i suoi titoli) altrimenti; sulla riga di un libro, in cima a
    /// quel libro. Niente linea dove la pagina resterebbe dov'e', o se e' l'unica del suo libro e
    /// andrebbe in un altro.
    /// </summary>
    private void FollowPage(Point at)
    {
        if (_pressedBook is not { } page || Container(page) is not { } head || _ws.Book.ById(page.Row.PageId) is not { } sheet)
        {
            return;
        }

        if (!ReferenceEquals(OutlineList.SelectedItem, _kept))
        {
            OutlineList.SelectedItem = _kept;
        }

        if (head.RenderTransform is TranslateTransform move)
        {
            move.Y = at.Y - _grab - Top(head);
        }

        List<(OutlineItem Item, ListBoxItem Row, double Y)> shown = [.. _outline
            .Select(item => (Item: item, Row: Container(item)))
            .Where(pair => pair.Row is not null)
            .Select(pair => (pair.Item, pair.Row!, Top(pair.Row!)))
            .OrderBy(entry => entry.Item3)];

        void None()
        {
            _dropAt = -1;
            _dropVolume = string.Empty;
            DropLine.Visibility = Visibility.Collapsed;
        }

        if (shown.Count == 0)
        {
            None();
            return;
        }

        (OutlineItem Item, ListBoxItem Row, double Y) over = shown.FirstOrDefault(entry => at.Y >= entry.Y && at.Y < entry.Y + entry.Row.ActualHeight);

        if (over.Item is null)
        {
            over = at.Y < shown[0].Y ? shown[0] : at.Y >= shown[^1].Y + shown[^1].Row.ActualHeight ? shown[^1] : default;
        }

        if (over.Item is not { } target || target.Row.PageId == page.Row.PageId && !target.Row.IsVolume)
        {
            None();
            return;
        }

        string into = target.Row.VolumeId;
        int to;
        double line;

        if (target.Row.IsVolume)
        {
            to = 0;
            line = over.Y + over.Row.ActualHeight;
        }
        else
        {
            List<(OutlineItem Item, ListBoxItem Row, double Y)> rows = [.. shown.Where(entry => entry.Item.Row.PageId == target.Row.PageId && !entry.Item.Row.IsVolume)];
            (OutlineItem Item, ListBoxItem Row, double Y) top = rows.FirstOrDefault(entry => entry.Item.Row.IsPage);

            if (top.Item is null)
            {
                top = rows[0];
            }

            bool before = ReferenceEquals(over.Item, top.Item) && at.Y < top.Y + top.Row.ActualHeight / 2;

            if (_ws.Book.VolumeById(into) is not { } book)
            {
                None();
                return;
            }

            List<string> others = [.. _ws.Book.SheetsOf(book).Where(other => !ReferenceEquals(other, sheet)).Select(other => other.Id)];
            int place = others.IndexOf(target.Row.PageId);

            if (place < 0)
            {
                None();
                return;
            }

            to = before ? place : place + 1;
            line = before ? top.Y : rows[^1].Y + rows[^1].Row.ActualHeight;
        }

        bool across = into != sheet.VolumeId;
        int now = across ? -1 : _ws.Book.Sheets.Where(other => other.VolumeId == into).ToList().IndexOf(sheet);

        if (to == now || across && _ws.Book.Sheets.Count(other => other.VolumeId == sheet.VolumeId) < 2)
        {
            None();
            return;
        }

        _dropAt = to;
        _dropVolume = into;
        DropLine.Margin = new Thickness(28, Math.Clamp(line - 1, 0, Math.Max(0, OutlineList.ActualHeight - 2)), 12, 0);
        DropLine.Visibility = Visibility.Visible;
    }

    /// <summary>Il libro sotto al mouse, e la linea dove andra': sopra il libro preso se sale, sotto se scende.</summary>
    private void FollowBook(Point at)
    {
        if (_pressedBook is not { } book || Container(book) is not { } head)
        {
            return;
        }

        if (!ReferenceEquals(OutlineList.SelectedItem, _kept))
        {
            OutlineList.SelectedItem = _kept;
        }

        if (head.RenderTransform is TranslateTransform move)
        {
            move.Y = at.Y - _grab - Top(head);
        }

        List<NoteVolume> books = _ws.Book.Volumes;
        int from = books.FindIndex(volume => volume.Id == book.Row.VolumeId);
        string? over = null;
        double first = double.MaxValue;
        double last = double.MinValue;
        string? top = null;
        string? bottom = null;

        foreach (OutlineItem item in _outline)
        {
            if (Container(item) is not { } row)
            {
                continue;
            }

            double y = Top(row);

            if (at.Y >= y && at.Y < y + row.ActualHeight)
            {
                over = item.Row.VolumeId;
            }

            if (y < first)
            {
                first = y;
                top = item.Row.VolumeId;
            }

            if (y > last)
            {
                last = y;
                bottom = item.Row.VolumeId;
            }
        }

        over ??= at.Y < first ? top : at.Y > last ? bottom : null;
        int to = over is null ? -1 : books.FindIndex(volume => volume.Id == over);

        if (to < 0 || from < 0)
        {
            return;
        }

        if (to == from)
        {
            _dropAt = -1;
            DropLine.Visibility = Visibility.Collapsed;
            return;
        }

        // la linea: sopra la prima riga del libro di arrivo se si sale, sotto l'ultima se si scende
        List<ListBoxItem> target = [.. _outline.Where(item => item.Row.VolumeId == over).Select(Container).OfType<ListBoxItem>()];

        if (target.Count == 0)
        {
            return;
        }

        double line = to < from ? Top(target[0]) : Top(target[^1]) + target[^1].ActualHeight;
        _dropAt = to;
        DropLine.Margin = new Thickness(16, Math.Clamp(line - 1, 0, Math.Max(0, OutlineList.ActualHeight - 2)), 12, 0);
        DropLine.Visibility = Visibility.Visible;
    }

    /// <summary>Esc durante il trascinamento: il libro torna dov'era.</summary>
    private void OnBookDragKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _draggingBook)
        {
            StopBookDrag();
            _dragCancelled = true;
            e.Handled = true;
        }
    }

    private void ScrollAtEdge()
    {
        if (!_draggingBook || Hunt<ScrollViewer>(OutlineList) is not { } view)
        {
            return;
        }

        if (_dragAt.Y < EdgeBand && view.VerticalOffset > 0)
        {
            view.LineUp();
        }
        else if (_dragAt.Y > OutlineList.ActualHeight - EdgeBand && view.VerticalOffset < view.ScrollableHeight)
        {
            view.LineDown();
        }
        else
        {
            return;
        }

        OutlineList.UpdateLayout();
        Follow(_dragAt);
    }

    private void DropDraggedBook()
    {
        if (_pressedBook is { Row.IsPage: true } page)
        {
            string into = _dropVolume;
            int at = _dropAt;
            StopBookDrag();
            DropPageAt(page.Row.PageId, into, at);
            return;
        }

        NoteVolume? volume = _pressedBook is { } book ? _ws.Book.VolumeById(book.Row.VolumeId) : null;
        int to = _dropAt;
        StopBookDrag();

        if (volume is null || to < 0 || !_ws.Book.MoveVolume(volume, to))
        {
            return;
        }

        _ws.Touch();
        _ws.SaveNote();
        RefreshOutline();

        if (_outline.FirstOrDefault(item => item.Row.IsVolume && item.Row.VolumeId == volume.Id) is { } moved)
        {
            OutlineList.ScrollIntoView(moved);

            // il libro spostato entra con le sue pagine, riga dopo riga, dall'alto
            Dispatcher.BeginInvoke(() =>
            {
                if (Motion.Still)
                {
                    return;
                }

                List<ListBoxItem> rows = [.. _outline.Where(item => item.Row.VolumeId == volume.Id).Select(Container).OfType<ListBoxItem>()];
                int gap = rows.Count <= 1 ? 18 : Math.Clamp(200 / (rows.Count - 1), 3, 18);

                for (int i = 0; i < rows.Count; i++)
                {
                    Fx.Arrive(rows[i], gap * i);
                }
            }, DispatcherPriority.Loaded);
        }

        _ws.Say($"Libro \"{volume.Title}\" spostato: ora è il {to + 1}° di {_ws.Book.Volumes.Count}.");
    }

    /// <summary>
    /// La pagina lasciata va al suo posto: nello stesso libro cambia l'ordine, in un altro libro ci
    /// passa (aperto, per vederla arrivare). La riga entra scivolando e la riga in fondo dice dove sta.
    /// </summary>
    private void DropPageAt(string pageId, string volumeId, int to)
    {
        if (to < 0 || _ws.Book.ById(pageId) is not { } sheet || _ws.Book.VolumeById(volumeId) is not { } volume)
        {
            return;
        }

        bool across = sheet.VolumeId != volume.Id;

        if (!_ws.Book.MovePage(sheet, volume, to))
        {
            if (across)
            {
                _ws.Say("È l'unico foglio del libro: resta dov'è. Per toglierlo elimina il libro.");
            }

            return;
        }

        _openBranches.Remove($"v:{volume.Id}");
        _ws.Touch();
        _ws.SaveNote();
        RefreshOutline();

        if (_outline.FirstOrDefault(item => item.Row.IsPage && item.Row.PageId == sheet.Id) is { } moved)
        {
            OutlineList.ScrollIntoView(moved);
            Dispatcher.BeginInvoke(() =>
            {
                if (!Motion.Still && Container(moved) is { } row)
                {
                    Fx.Arrive(row);
                }
            }, DispatcherPriority.Loaded);
        }

        int count = _ws.Book.SheetsOf(volume).Count();
        int place = _ws.Book.SheetsOf(volume).ToList().IndexOf(sheet) + 1;
        _ws.Say(across
            ? $"\"{sheet.Title}\" ora sta in \"{volume.Title}\": è il {place}° di {count} fogli."
            : $"Foglio \"{sheet.Title}\" spostato: ora è il {place}° di {count} in \"{volume.Title}\".");
    }

    private void StopBookDrag()
    {
        bool was = _draggingBook;
        _draggingBook = false;
        _pressedBook = null;
        _dropAt = -1;
        _dropVolume = string.Empty;
        _kept = null;
        _edgeScroll?.Stop();
        OutlineList.PreviewKeyDown -= OnBookDragKey;
        DropLine.Visibility = Visibility.Collapsed;

        foreach (ListBoxItem row in _draggedRows)
        {
            row.IsHitTestVisible = true;
            row.Opacity = 1;
            row.RenderTransform = Transform.Identity;
            row.ClearValue(TagProperty);
            Panel.SetZIndex(row, 0);
        }

        _draggedRows.Clear();

        if (was && OutlineList.IsMouseCaptured)
        {
            OutlineList.ReleaseMouseCapture();
        }
    }

    private ListBoxItem? Container(OutlineItem item) => OutlineList.ItemContainerGenerator.ContainerFromItem(item) as ListBoxItem;

    /// <summary>Dove sta la riga nell'elenco, senza lo spostamento del trascinamento.</summary>
    private double Top(ListBoxItem row) =>
        row.TranslatePoint(new Point(0, 0), OutlineList).Y - (row.RenderTransform is TranslateTransform move ? move.Y : 0);
}
