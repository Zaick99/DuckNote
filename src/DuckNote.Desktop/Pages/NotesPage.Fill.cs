using Avalonia;
using Avalonia.Controls;
using DuckNote.Notes.Outline;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// Le righe dell'indice si riempiono poco prima di entrare in vista. Una nota con centinaia di
/// pagine ne ha piu' di mille, e disegnarle tutte all'avvio, per mostrarne venti, teneva ferma la
/// finestra. Le righe vuote ci sono gia', alte il giusto: la barra di scorrimento, l'evidenza, il
/// trascinamento e le tendine contano su quelle e non si accorgono di niente.
/// </summary>
public sealed partial class NotesPage
{
    /// <summary>Quanto prima della vista una riga si riempie: scorrendo non se ne vede mai una vuota.</summary>
    private const double Ahead = 320;

    /// <summary>Appena cambiato l'elenco, prima che si disponga: i posti si sanno dalle altezze.</summary>
    private void FillAhead()
    {
        double at = 0;

        FillWithin(row =>
        {
            double here = at;
            at += row.Tag is OutlineRow shown ? TallOf(shown) + AirOf(shown) : 0;
            return (here, at);
        });
    }

    /// <summary>Le righe al loro posto: scorrendo, o mentre una tendina si apre e si chiude.</summary>
    private void FillRows() => FillWithin(row => (row.Bounds.Top, row.Bounds.Bottom));

    private void FillWithin(Func<Control, (double Top, double Bottom)> placeOf)
    {
        // l'elenco non ancora in pagina: si riempie come se fosse alto quanto uno schermo
        double tall = _outlineView.Viewport.Height is > 0 and double seen ? seen : 900;
        double top = (_rows.TranslatePoint(default, _outlineView) is { } corner ? -corner.Y : 0) - Ahead;
        double bottom = top + tall + (2 * Ahead);

        foreach (Control row in _rows.Children)
        {
            if (!row.IsVisible)
            {
                continue;
            }

            (double from, double to) = placeOf(row);

            if (from > bottom)
            {
                break;
            }

            if (to >= top && row.Tag is OutlineRow shown && _views.TryGetValue(shown.Key, out RowView? view))
            {
                Fill(view);
            }
        }
    }
}
