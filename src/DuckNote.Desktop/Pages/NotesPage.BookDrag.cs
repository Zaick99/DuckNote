using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Outline;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// I libri si riordinano trascinandoli nella barra laterale: presa per la sua riga, la riga del
/// libro si solleva e segue il puntatore (le sue pagine restano al loro posto, attenuate), una
/// linea dice dove andra', lasciato va li' con le pagine ed entra scivolando. Vicino ai bordi l'elenco scorre da se', Esc lo rimette dov'era.
/// Sul disco cambia solo l'indice dei libri: le cartelle restano come sono.
/// </summary>
public sealed partial class NotesPage
{
    private const double DragStart = 6;
    private const double DragEdge = 24;

    private readonly ScrollViewer _outlineView = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly Border _dropLine = new() { Height = 2, CornerRadius = new CornerRadius(1), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 0, 12, 0), IsHitTestVisible = false, IsVisible = false };
    private readonly List<Control> _dragged = [];
    private Button? _pressed;
    private Button? _cancelled;
    private OutlineRow? _pressedRow;
    private Point _pressedAt;
    private double _grab;
    private double _dragView;
    private bool _dragging;
    private bool _dragClick;
    private int _dropTo = -1;
    private DispatcherTimer? _dragScroll;

    /// <summary>La riga di un libro si prende e si trascina (prima del Button, che altrimenti si tiene il puntatore).</summary>
    private void DragsBook(Button item, OutlineRow row)
    {
        item.AddHandler(PointerPressedEvent, (_, e) => PressBook(item, row, e), RoutingStrategies.Tunnel, handledEventsToo: true);
        item.AddHandler(PointerMovedEvent, (_, e) => MoveBook(item, e), RoutingStrategies.Tunnel, handledEventsToo: true);
        item.AddHandler(PointerReleasedEvent, (_, _) => ReleaseBook(item), RoutingStrategies.Tunnel, handledEventsToo: true);
        item.PointerCaptureLost += (_, _) =>
        {
            if (ReferenceEquals(_pressed, item) && _dragging)
            {
                StopBookDrag();
            }
        };
    }

    private void PressBook(Button item, OutlineRow row, PointerPressedEventArgs e)
    {
        _pressed = null;
        _cancelled = null;

        if (_renaming is not null || _ws.IsLocked || _ws.Book.Volumes.Count < 2 || !e.GetCurrentPoint(item).Properties.IsLeftButtonPressed
            || (e.Source as Visual)?.GetSelfAndVisualAncestors().TakeWhile(visual => !ReferenceEquals(visual, item)).Any(visual => visual is StyledElement { Classes: var classes } && classes.Contains("chevron")) == true)
        {
            return;
        }

        _pressed = item;
        _pressedRow = row;
        _pressedAt = e.GetPosition(_rows);
        _grab = e.GetPosition(item).Y;
    }

    private void MoveBook(Button item, PointerEventArgs e)
    {
        if (!ReferenceEquals(_pressed, item))
        {
            return;
        }

        Point at = e.GetPosition(_rows);

        if (!_dragging)
        {
            if (Math.Abs(at.Y - _pressedAt.Y) < DragStart || !StartBookDrag(item, e.Pointer))
            {
                return;
            }
        }

        _dragView = e.GetPosition(_outlineView).Y;
        FollowBook(at.Y);
        e.Handled = true;
    }

    private void ReleaseBook(Button item)
    {
        // annullato con Esc: il Click di questo rilascio non apre ne' chiude il libro
        if (ReferenceEquals(_cancelled, item))
        {
            _cancelled = null;
            _dragClick = true;
            Dispatcher.UIThread.Post(() => _dragClick = false);
            return;
        }

        if (!ReferenceEquals(_pressed, item))
        {
            return;
        }

        if (!_dragging)
        {
            _pressed = null;
            return;
        }

        // il Click che segue questo rilascio non apre ne' chiude il libro; dopo, i clic tornano normali
        string id = _pressedRow?.VolumeId ?? string.Empty;
        int to = _dropTo;
        _dragClick = true;
        StopBookDrag();
        Dispatcher.UIThread.Post(() =>
        {
            _dragClick = false;
            DropBookAt(id, to);
        });
    }

    private bool StartBookDrag(Button item, IPointer pointer)
    {
        if (_pressedRow is not { } book)
        {
            return false;
        }

        foreach (Control row in _rows.Children.Where(child => child.Tag is OutlineRow shown && shown.VolumeId == book.VolumeId))
        {
            if (row.Tag is OutlineRow { IsVolume: true })
            {
                row.RenderTransform = new TranslateTransform();
                row.ZIndex = 10;
                row.Classes.Add("lifted");
                _dragged.Insert(0, row);
            }
            else
            {
                row.Opacity = 0.4;
                _dragged.Add(row);
            }
        }

        if (_dragged.Count == 0)
        {
            return false;
        }

        pointer.Capture(item);
        _dragging = true;
        _dropLine.Bind(Border.BackgroundProperty, _dropLine.GetResourceObservable("Accent"));
        TopLevel.GetTopLevel(this)?.AddHandler(KeyDownEvent, OnBookDragKey, RoutingStrategies.Tunnel);
        _dragScroll ??= new DispatcherTimer(TimeSpan.FromMilliseconds(30), DispatcherPriority.Input, (_, _) => ScrollWhileDragging());
        _dragScroll.Start();
        return true;
    }

    /// <summary>Il libro sotto al puntatore, e la linea: sopra il libro d'arrivo se si sale, sotto se si scende.</summary>
    private void FollowBook(double at)
    {
        if (_pressedRow is not { } book || _dragged.Count == 0)
        {
            return;
        }

        if (_dragged[0].RenderTransform is TranslateTransform move)
        {
            move.Y = at - _grab - _dragged[0].Bounds.Y;
        }

        List<Control> shown = [.. _rows.Children.Where(child => child.Tag is OutlineRow)];

        if (shown.Count == 0)
        {
            return;
        }

        Control? over = shown.FirstOrDefault(child => at >= child.Bounds.Y && at < child.Bounds.Bottom)
            ?? (at < shown[0].Bounds.Y ? shown[0] : at >= shown[^1].Bounds.Bottom ? shown[^1] : null);

        if (over?.Tag is not OutlineRow target)
        {
            return;
        }

        List<NoteVolume> books = _ws.Book.Volumes;
        int from = books.FindIndex(volume => volume.Id == book.VolumeId);
        int to = books.FindIndex(volume => volume.Id == target.VolumeId);

        if (from < 0 || to < 0 || to == from)
        {
            _dropTo = -1;
            _dropLine.IsVisible = false;
            return;
        }

        List<Control> rows = [.. shown.Where(child => child.Tag is OutlineRow row && row.VolumeId == target.VolumeId)];
        double line = to < from ? rows[0].Bounds.Y : rows[^1].Bounds.Bottom;
        _dropTo = to;
        _dropLine.Margin = new Thickness(16, Math.Max(0, line - 1), 12, 0);
        _dropLine.IsVisible = true;
    }

    private void ScrollWhileDragging()
    {
        if (!_dragging)
        {
            return;
        }

        double top = _outlineView.Offset.Y;
        double most = Math.Max(0, _outlineView.Extent.Height - _outlineView.Viewport.Height);
        double next = _dragView < DragEdge ? Math.Max(0, top - 8) : _dragView > _outlineView.Bounds.Height - DragEdge ? Math.Min(most, top + 8) : top;

        if (Math.Abs(next - top) < 0.5)
        {
            return;
        }

        _outlineView.Offset = new Vector(_outlineView.Offset.X, next);
        FollowBook(_dragView + next);
    }

    private void OnBookDragKey(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _dragging)
        {
            Button? item = _pressed;
            StopBookDrag();
            _cancelled = item;
            e.Handled = true;
        }
    }

    private void DropBookAt(string id, int to)
    {
        if (to < 0 || _ws.Book.VolumeById(id) is not { } volume || !_ws.Book.MoveVolume(volume, to))
        {
            return;
        }

        _ws.Touch();
        _arriving = row => row.VolumeId == volume.Id;
        RefreshOutline();
        _rows.Children.FirstOrDefault(child => child.Tag is OutlineRow { IsVolume: true } row && row.VolumeId == volume.Id)?.BringIntoView();
        _ws.Say($"Libro \"{volume.Title}\" spostato: ora è il {to + 1}° di {_ws.Book.Volumes.Count}.");
    }

    private void StopBookDrag()
    {
        bool was = _dragging;
        _dragging = false;
        _pressed = null;
        _dropTo = -1;
        _dropLine.IsVisible = false;
        _dragScroll?.Stop();

        foreach (Control row in _dragged)
        {
            row.RenderTransform = null;
            row.Opacity = 1;
            row.ZIndex = 0;
            row.Classes.Remove("lifted");
        }

        _dragged.Clear();

        if (was)
        {
            TopLevel.GetTopLevel(this)?.RemoveHandler(KeyDownEvent, OnBookDragKey);
        }
    }
}
