using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DuckNote.App.Theme;

namespace DuckNote.App.Ui;

/// <summary>
/// Indica una riga: un velo d'accento con gli angoli tondi che pulsa due volte e se ne va. Sta
/// sopra la pagina, non dentro, e lascia passare i clic.
/// </summary>
public sealed class Spotlight : Adorner
{
    private readonly Brush _fill = new SolidColorBrush(ThemeManager.Color("Accent")) { Opacity = 0.16 };
    private readonly Pen _edge = new(new SolidColorBrush(ThemeManager.Color("Accent")) { Opacity = 0.55 }, 1);

    private Spotlight(UIElement row) : base(row)
    {
        IsHitTestVisible = false;
        Opacity = 0;
    }

    public static void On(UIElement row)
    {
        if (AdornerLayer.GetAdornerLayer(row) is not { } layer)
        {
            return;
        }

        Spotlight light = new(row);
        layer.Add(light);

        // senza movimento il velo non pulsa: resta quel tanto che basta a vederlo (le curve vanno
        // mille volte piu' veloci, i passi secchi no: il tempo e' dato a mano)
        DoubleAnimationUsingKeyFrames beat = new() { Duration = TimeSpan.FromMilliseconds(1500), SpeedRatio = 1 };
        (double At, double Value)[] steps = Motion.Still ? [(0, 1), (1, 1)] : [(0, 0), (0.22, 1), (0.5, 0.15), (0.72, 0.85), (1, 0)];

        foreach ((double at, double value) in steps)
        {
            beat.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromPercent(at), Motion.Ease("Cubic", EasingMode.EaseInOut)));
        }

        beat.Completed += (_, _) => layer.Remove(light);
        light.BeginAnimation(OpacityProperty, beat);
    }

    protected override void OnRender(DrawingContext drawing)
    {
        Rect box = new(AdornedElement.RenderSize);
        box.Inflate(8, 2);
        drawing.DrawRoundedRectangle(_fill, _edge, box, 8, 8);
    }
}
