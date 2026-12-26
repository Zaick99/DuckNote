using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DuckNote.App.Theme;

namespace DuckNote.App.Ui;

/// <summary>
/// Il cerchio dello stato di un host, sempre in movimento: due aloni del colore dello stato si
/// allargano dal pallino e svaniscono, uno a meta' strada dell'altro, e il pallino respira con loro.
/// Va con gli altri sottofondi (<see cref="Ambient"/>) e fuori vista si ferma. Con gli
/// effetti di Windows spenti resta il pallino fermo.
/// </summary>
public sealed class Halo : Grid
{
    private const double Core = 14;
    private const double Reach = 44;
    private static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(2600);

    private readonly Ellipse[] _rings = [Round(0), Round(0)];
    private readonly Ellipse _dot = Round(1);
    private readonly Grid _heart = new() { Width = Core, Height = Core };
    private string _tone = string.Empty;
    private bool _alive;

    public Halo()
    {
        Width = Reach;
        Height = Reach;
        IsHitTestVisible = false;
        // il pallino respira, il suo riquadro fa lo scatto: due movimenti, due trasformazioni
        _heart.Children.Add(_dot);

        foreach (Ellipse ring in _rings)
        {
            Children.Add(ring);
        }

        Children.Add(_heart);
        IsVisibleChanged += (_, _) => Sync();
        Ambient.Watch(this, Sync);
    }

    /// <summary>Il colore dello stato (un token: Green, Red, Orange); se cambia mentre lo si guarda, il pallino fa uno scatto.</summary>
    public void Show(string tone)
    {
        if (_tone == tone)
        {
            return;
        }

        bool seen = _tone.Length > 0 && IsVisible;
        _tone = tone;

        foreach (Ellipse round in (Ellipse[])[.. _rings, _dot])
        {
            round.SetResourceReference(Shape.FillProperty, tone);
        }

        if (seen)
        {
            Fx.Pop(_heart);
        }
    }

    /// <summary>Un altro host: il pallino si ripresenta.</summary>
    public void Greet() => Fx.Pop(_heart);

    private static Ellipse Round(double opacity) => new()
    {
        Width = Core,
        Height = Core,
        Opacity = opacity,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        RenderTransformOrigin = new Point(0.5, 0.5),
        RenderTransform = new ScaleTransform(1, 1)
    };

    private void Sync()
    {
        bool wanted = Ambient.IsSeen(this) && !Motion.Still;

        if (wanted == _alive)
        {
            return;
        }

        _alive = wanted;
        Ambient.Stop(this);

        if (!wanted)
        {
            foreach (Ellipse ring in _rings)
            {
                ring.Opacity = 0;
            }

            Scale(_dot, 1);
            return;
        }

        double beat = Beat.TotalMilliseconds;
        IEasingFunction ease = Motion.Ease();
        Ambient.Run(this, ms =>
        {
            for (int i = 0; i < _rings.Length; i++)
            {
                // un alone parte a meta' strada dell'altro
                double late = ms - (i * beat / _rings.Length);
                double gone = late < 0 ? 1 : ease.Ease(late % beat / beat);
                _rings[i].Opacity = 0.42 * (1 - gone);
                Scale(_rings[i], 1 + (((Reach / Core) - 1) * gone));
            }

            Scale(_dot, 1 + (0.14 * Ambient.Breath(ms, beat)));
        });
    }

    private static void Scale(Ellipse round, double size)
    {
        ScaleTransform scale = (ScaleTransform)round.RenderTransform;
        scale.ScaleX = size;
        scale.ScaleY = size;
    }
}
