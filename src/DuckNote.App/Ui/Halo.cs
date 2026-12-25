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
/// Va a 30 fotogrammi al secondo (e' lento: di piu' non si vedrebbe) e fuori vista si ferma. Con gli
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
        bool wanted = IsVisible && !Motion.Still;

        if (wanted == _alive)
        {
            return;
        }

        _alive = wanted;

        for (int i = 0; i < _rings.Length; i++)
        {
            TimeSpan wait = i * Beat / _rings.Length;
            _rings[i].BeginAnimation(OpacityProperty, wanted ? Forever(0.42, 0, Beat, wait) : null);
            Scale(_rings[i], wanted ? Forever(1, Reach / Core, Beat, wait) : null);
        }

        DoubleAnimation? breath = wanted ? Forever(1, 1.14, Beat / 2, TimeSpan.Zero) : null;

        if (breath is not null)
        {
            breath.AutoReverse = true;
            breath.EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut };
        }

        Scale(_dot, breath);
    }

    private static DoubleAnimation Forever(double from, double to, TimeSpan beat, TimeSpan wait)
    {
        DoubleAnimation move = new(from, to, beat) { BeginTime = wait, RepeatBehavior = RepeatBehavior.Forever, EasingFunction = Motion.Ease() };
        Timeline.SetDesiredFrameRate(move, 30);
        return move;
    }

    private static void Scale(Ellipse round, DoubleAnimation? move)
    {
        ScaleTransform scale = (ScaleTransform)round.RenderTransform;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, move);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, move);
    }
}
