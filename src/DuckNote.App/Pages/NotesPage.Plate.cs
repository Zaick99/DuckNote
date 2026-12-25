using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DuckNote.App.Theme;

namespace DuckNote.App.Pages;

/// <summary>
/// L'evidenza sotto la riga scelta dell'indice: e' una sola, e cambiando foglio scivola fino al
/// nuovo. Quando sono le righe a muoversi (un ramo che si apre, l'elenco che si rifa') le segue.
/// </summary>
public partial class NotesPage
{
    private readonly TranslateTransform _plateShift = new();
    private Border? _plate;
    private string? _plateKey;
    private bool _plateSliding;
    private int _plateTurn;

    private void WirePlate() => OutlineList.LayoutUpdated += (_, _) => PlacePlate();

    private void PlacePlate()
    {
        if (_plate is null)
        {
            _plate = OutlineList.Template?.FindName("PART_Plate", OutlineList) as Border;

            if (_plate is null)
            {
                return;
            }

            _plate.RenderTransform = _plateShift;
        }

        if (OutlineList.SelectedItem is not OutlineItem item || Container(item) is not { IsVisible: true, ActualHeight: > 0 } row)
        {
            // la riga scelta chiusa nella tendina: l'evidenza sparisce con lei
            if ((OutlineList.SelectedItem as OutlineItem)?.Key is { } gone && gone == _plateKey && OutlineList.IsVisible)
            {
                _plate.Height = 0;
            }

            if (_plateKey is not null && OutlineList.SelectedItem is null)
            {
                _plateKey = null;
                _plateSliding = false;
                _plate.BeginAnimation(OpacityProperty, Motion.Slide(_plate.Opacity, 0, 160, Motion.Ease()));
            }

            return;
        }

        // il posto della riga nell'elenco, senza gli spostamenti delle animazioni e del trascinamento
        double at = VisualTreeHelper.GetOffset(row).Y;

        if (_plateKey == item.Key)
        {
            if (!_plateSliding && (Math.Abs(_plateShift.Y - at) > 0.1 || Math.Abs(_plate.Height - row.ActualHeight) > 0.1))
            {
                _plateShift.BeginAnimation(TranslateTransform.YProperty, null);
                _plateShift.Y = at;
                _plate.Height = row.ActualHeight;
            }

            return;
        }

        bool first = _plateKey is null;
        double from = _plateShift.Y;
        _plateKey = item.Key;
        _plate.Height = row.ActualHeight;

        if (first || Motion.Still)
        {
            _plateShift.BeginAnimation(TranslateTransform.YProperty, null);
            _plateShift.Y = at;
            _plate.BeginAnimation(OpacityProperty, Motion.Slide(_plate.Opacity, 1, 200, Motion.Ease()));
            return;
        }

        int turn = ++_plateTurn;
        _plateSliding = true;
        DoubleAnimation slide = Motion.Slide(from, at, 340, Motion.Ease("Back", EasingMode.EaseOut, 0.28));
        slide.Completed += (_, _) =>
        {
            if (turn == _plateTurn)
            {
                // finita la corsa si riallinea: intanto l'elenco puo' essere cambiato
                _plateSliding = false;
                PlacePlate();
            }
        };
        _plateShift.BeginAnimation(TranslateTransform.YProperty, slide);
    }
}
