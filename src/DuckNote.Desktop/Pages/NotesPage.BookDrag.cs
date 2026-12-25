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
/// I libri e le pagine si riordinano trascinandoli nella barra laterale: presa per la sua riga, la
/// riga si solleva e segue il puntatore (quello che le sta sotto, le pagine di un libro o i titoli
/// di una pagina, resta al suo posto, attenuato), una linea dice dove andra', lasciata va li' ed
/// entra scivolando. Un libro va prima o dopo gli altri libri, con le sue pagine; una pagina sopra
/// o sotto un'altra pagina, anche di un altro libro, o in cima a un libro lasciandola sulla sua
/// riga. Vicino ai bordi l'elenco scorre da se', Esc lo rimette dov'era. Sul disco cambia l'indice
/// dei libri; una pagina passata in un altro libro porta il suo file nell'altra cartella.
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
    private string _dropVolume = string.Empty;
    private DispatcherTimer? _dragScroll;

    /// <summary>La riga di un libro o di una pagina si prende e si trascina (prima del Button, che altrimenti si tiene il puntatore).</summary>
    private void DragsRow(Button item, OutlineRow row)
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

    /// <summary>Il punto toccato e' la freccina (o il "+") della riga, non la riga.</summary>
    private static bool OnChevron(object? source, Button item) =>
        (source as Visual)?.GetSelfAndVisualAncestors().TakeWhile(visual => !ReferenceEquals(visual, item)).Any(visual => visual is StyledElement { Classes: var classes } && classes.Contains("chevron")) == true;

    private void PressBook(Button item, OutlineRow row, PointerPressedEventArgs e)
    {
        _pressed = null;
        _cancelled = null;

        // un libro si sposta fra altri libri; una pagina fra altre pagine, e non mentre si cerca
        // (l'elenco mostra solo quello che si trova, e i posti non sarebbero quelli veri)
        bool movable = row.IsVolume ? _ws.Book.Volumes.Count > 1 : row.IsPage && _ws.Book.Sheets.Count > 1 && string.IsNullOrEmpty(_filter.Text);

        if (_renaming is not null || _ws.IsLocked || !movable || !e.GetCurrentPoint(item).Properties.IsLeftButtonPressed
            || _fold is not null || OnChevron(e.Source, item))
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
        Follow(at.Y);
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

        // il Click che segue questo rilascio non apre ne' chiude il libro ne' apre la pagina; dopo, i clic tornano normali
        OutlineRow? dragged = _pressedRow;
        int to = _dropTo;
        string into = _dropVolume;
        _dragClick = true;
        StopBookDrag();
        Dispatcher.UIThread.Post(() =>
        {
            _dragClick = false;

            if (dragged is { IsVolume: true })
            {
                DropBookAt(dragged.VolumeId, to);
            }
            else if (dragged is { IsPage: true })
            {
                DropPageAt(dragged.PageId, into, to);
            }
        });
    }

    private bool StartBookDrag(Button item, IPointer pointer)
    {
        if (_pressedRow is not { } book)
        {
            return false;
        }

        Settle();

        // un libro porta con se' le sue pagine; una pagina i suoi titoli
        Func<OutlineRow, bool> carried = book.IsVolume ? shown => shown.VolumeId == book.VolumeId : shown => shown.PageId == book.PageId;

        foreach (Control row in _rows.Children.Where(child => child.Tag is OutlineRow shown && carried(shown)))
        {
            if (row.Tag is OutlineRow lifted && (book.IsVolume ? lifted.IsVolume : lifted.IsPage))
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

    private void Follow(double at)
    {
        if (_pressedRow is { IsPage: true })
        {
            FollowPage(at);
        }
        else
        {
            FollowBook(at);
        }
    }

    /// <summary>
    /// La pagina sotto al puntatore, e la linea: sopra la pagina d'arrivo se il puntatore sta nella
    /// meta' alta della sua riga, sotto (dopo i suoi titoli) altrimenti; sulla riga di un libro, in
    /// cima a quel libro. Niente linea dove la pagina resterebbe dov'e', o se e' l'unica del suo
    /// libro e andrebbe in un altro.
    /// </summary>
    private void FollowPage(double at)
    {
        if (_pressedRow is not { } page || _dragged.Count == 0 || _ws.Book.ById(page.PageId) is not { } sheet)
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

        void None()
        {
            _dropTo = -1;
            _dropVolume = string.Empty;
            _dropLine.IsVisible = false;
        }

        if (over?.Tag is not OutlineRow target || target.PageId == page.PageId && !target.IsVolume)
        {
            None();
            return;
        }

        string into;
        int to;
        double line;
        double indent;

        if (target.IsVolume)
        {
            into = target.VolumeId;
            to = 0;
            line = over.Bounds.Bottom;
            indent = 28;
        }
        else
        {
            List<Control> rows = [.. shown.Where(child => child.Tag is OutlineRow row && row.PageId == target.PageId && !row.IsVolume)];
            Control head = rows.FirstOrDefault(child => child.Tag is OutlineRow { IsPage: true }) ?? rows[0];
            bool before = ReferenceEquals(over, head) && at < head.Bounds.Y + head.Bounds.Height / 2;
            into = target.VolumeId;

            if (_ws.Book.VolumeById(into) is not { } book)
            {
                None();
                return;
            }

            List<string> others = [.. _ws.Book.SheetsOf(book).Where(other => !ReferenceEquals(other, sheet)).Select(other => other.Id)];
            int at2 = others.IndexOf(target.PageId);

            if (at2 < 0)
            {
                None();
                return;
            }

            to = before ? at2 : at2 + 1;
            line = before ? head.Bounds.Y : rows[^1].Bounds.Bottom;
            indent = 28;
        }

        bool across = into != sheet.VolumeId;
        int now = across ? -1 : _ws.Book.Sheets.Where(other => other.VolumeId == into).ToList().IndexOf(sheet);

        if (to == now || across && _ws.Book.Sheets.Count(other => other.VolumeId == sheet.VolumeId) < 2)
        {
            None();
            return;
        }

        _dropTo = to;
        _dropVolume = into;
        _dropLine.Margin = new Thickness(indent, Math.Max(0, line - 1), 12, 0);
        _dropLine.IsVisible = true;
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
        Follow(_dragView + next);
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

        _open.Remove($"v:{volume.Id}");
        _ws.Touch();
        _arriving = row => row.PageId == sheet.Id;
        RefreshOutline();
        _rows.Children.FirstOrDefault(child => child.Tag is OutlineRow { IsPage: true } row && row.PageId == sheet.Id)?.BringIntoView();
        int count = _ws.Book.SheetsOf(volume).Count();
        int place = _ws.Book.SheetsOf(volume).ToList().IndexOf(sheet) + 1;
        _ws.Say(across
            ? $"\"{sheet.Title}\" ora sta in \"{volume.Title}\": è il {place}° di {count} fogli."
            : $"Foglio \"{sheet.Title}\" spostato: ora è il {place}° di {count} in \"{volume.Title}\".");
    }

    private void StopBookDrag()
    {
        bool was = _dragging;
        _dragging = false;
        _pressed = null;
        _dropTo = -1;
        _dropVolume = string.Empty;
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
