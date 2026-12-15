using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using DuckNote.Notes.Notebook;

namespace DuckNote.App.Pages;

/// <summary>
/// I libri si riordinano trascinandoli nella barra laterale: presa per la sua riga, la riga del
/// libro si solleva e segue il mouse (le sue pagine restano al loro posto, attenuate), una linea
/// dice dove andra', lasciato va li' con le pagine. Vicino ai bordi l'elenco scorre da se'. Sul disco cambia solo l'indice dei libri: le
/// cartelle restano come sono. Con un libro solo non c'e' niente da trascinare.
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
    private object? _kept;
    private DispatcherTimer? _edgeScroll;

    private void OnOutlinePress(object sender, MouseButtonEventArgs e)
    {
        _pressedBook = null;
        _dragCancelled = false;

        if (_renaming is not null || _folding || _ws.IsLocked || _ws.IsDamaged || _ws.Book.Volumes.Count < 2
            || Inside(e.OriginalSource as DependencyObject, "toggle", "rename")
            || Ancestor<ListBoxItem>(e.OriginalSource as DependencyObject) is not { DataContext: OutlineItem { Row.IsVolume: true } item } row)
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
        FollowBook(at);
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
        foreach (OutlineItem item in _outline.Where(item => item.Row.VolumeId == book.Row.VolumeId))
        {
            if (Container(item) is not { } row)
            {
                continue;
            }

            row.IsHitTestVisible = false;

            if (item.Row.IsVolume)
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
        FollowBook(_dragAt);
    }

    private void DropDraggedBook()
    {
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
        }

        _ws.Say($"Libro \"{volume.Title}\" spostato: ora è il {to + 1}° di {_ws.Book.Volumes.Count}.");
    }

    private void StopBookDrag()
    {
        bool was = _draggingBook;
        _draggingBook = false;
        _pressedBook = null;
        _dropAt = -1;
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
