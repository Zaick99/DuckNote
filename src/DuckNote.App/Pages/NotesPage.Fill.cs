using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DuckNote.App.Pages;

/// <summary>
/// Il posto di una riga dell'indice: alto quanto la riga, vuoto finche' la riga non sta per
/// vedersi. Una nota con centinaia di pagine ha piu' di mille righe, e disegnarle tutte
/// all'avvio, per mostrarne venti, teneva ferma la finestra per secondi.
/// </summary>
public sealed class RowSlot : Decorator
{
    /// <summary>Il contenuto della riga, la prima volta che serve.</summary>
    public void Fill(DataTemplate template) =>
        Child ??= new ContentPresenter { Content = DataContext, ContentTemplate = template };
}

/// <summary>
/// Le righe dell'indice si riempiono poco prima di entrare in vista. I contenitori invece ci sono
/// tutti, alti il giusto: la barra di scorrimento, l'evidenza, il trascinamento e le tendine
/// contano su quelli e non si accorgono di niente.
/// </summary>
public partial class NotesPage
{
    /// <summary>Quanto prima della vista una riga si riempie: scorrendo non se ne vede mai una vuota.</summary>
    private const double Ahead = 320;

    private ScrollViewer? _outlineView;

    private void WireFill() => OutlineList.LayoutUpdated += (_, _) => FillRows();

    private void FillRows()
    {
        if (!OutlineList.IsVisible || _outline.Count == 0
            || (_outlineView ??= Hunt<ScrollViewer>(OutlineList)) is not { ViewportHeight: > 0 } view
            || Container(_outline[0]) is not { } first || VisualTreeHelper.GetParent(first) is not Panel rows)
        {
            return;
        }

        double top = -rows.TranslatePoint(default, view).Y - Ahead;
        double bottom = top + view.ViewportHeight + (2 * Ahead);

        foreach (UIElement row in rows.Children)
        {
            if (row.Visibility != Visibility.Visible)
            {
                continue;
            }

            double at = VisualTreeHelper.GetOffset(row).Y;

            if (at > bottom)
            {
                break;
            }

            if (at + row.RenderSize.Height >= top)
            {
                Fill(row);
            }
        }
    }

    private void Fill(DependencyObject row)
    {
        if (Hunt<RowSlot>(row) is { Child: null } slot)
        {
            slot.Fill((DataTemplate)FindResource("OutlineRow"));
        }
    }
}
