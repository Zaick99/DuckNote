using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DuckNote.App.Theme;
using DuckNote.Notes.Status;

namespace DuckNote.App.Ui;

/// <summary>
/// Gli host in una barra: verdi quelli che rispondono, rossi gli spenti, grigi quelli da
/// controllare. I pezzi scorrono quando i numeri cambiano, e un riflesso la attraversa di continuo
/// finche' DuckNote e' la finestra in uso.
/// </summary>
public sealed class HostsBar : Border
{
    private const double High = 5;
    private const double Shine = 46;
    private const double Lap = 3400;

    private readonly Canvas _canvas = new() { Height = High };
    private readonly Border[] _parts = [Part("Green"), Part("Red"), Part("LabelQuaternary")];
    private readonly Border _shine = new() { Width = Shine, Height = High, IsHitTestVisible = false, Opacity = 0 };
    private readonly TranslateTransform _run = new(-Shine, 0);
    private MonitorFace? _face;
    private double _runs;
    private bool _leaving;

    public HostsBar()
    {
        Height = High;
        CornerRadius = new CornerRadius(High / 2);
        SetResourceReference(BackgroundProperty, "SeparatorSoft");
        LinearGradientBrush light = new() { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        light.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0));
        light.GradientStops.Add(new GradientStop(Color.FromArgb(150, 255, 255, 255), 0.5));
        light.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 1));
        light.Freeze();
        _shine.Background = light;
        _shine.RenderTransform = _run;

        foreach (Border part in _parts)
        {
            _canvas.Children.Add(part);
        }

        _canvas.Children.Add(_shine);
        Child = _canvas;
        SizeChanged += (_, _) =>
        {
            Clip = new RectangleGeometry(new Rect(0, 0, ActualWidth, High), High / 2, High / 2);
            Place(immediate: true);
            Sync();
        };
        IsVisibleChanged += (_, _) => Sync();
        Ambient.Watch(this, Sync);
    }

    public void Show(MonitorFace face)
    {
        bool first = _face is null;
        _face = face;
        Place(first);
        Sync();
    }

    private static Border Part(string tone)
    {
        Border part = new() { Height = High, Width = 0, CornerRadius = new CornerRadius(High / 2) };
        part.SetResourceReference(BackgroundProperty, tone);
        return part;
    }

    private void Place(bool immediate)
    {
        if (_face is null || ActualWidth <= 0)
        {
            return;
        }

        (double up, double down, double rest) = _face.Share(ActualWidth);
        double[] goals = [up, down, rest];
        double at = 0;

        for (int i = 0; i < _parts.Length; i++)
        {
            Move(_parts[i], WidthProperty, _parts[i].Width, goals[i], immediate);
            Move(_parts[i], Canvas.LeftProperty, double.IsNaN(Canvas.GetLeft(_parts[i])) ? at : Canvas.GetLeft(_parts[i]), at, immediate);
            at += goals[i] > 0.5 ? goals[i] + 2 : 0;
        }
    }

    private static void Move(Border part, DependencyProperty property, double from, double to, bool immediate)
    {
        if (Math.Abs(from - to) < 0.01 && !part.HasAnimatedProperties)
        {
            part.SetValue(property, to);
            return;
        }

        part.SetValue(property, to);
        part.BeginAnimation(property, immediate ? null : Motion.Slide(from, to, 420, Motion.Ease()));
    }

    private void Sync()
    {
        bool any = _face is { } face && face.Up + face.Down + face.Rest > 0;
        bool may = any && !Motion.Still && Ambient.IsSeen(this);

        if (may && _runs > 0 && !Ambient.IsInUse(this))
        {
            // un'altra finestra, o un menu aperto: finisce la corsa e poi aspetta, non sparisce a meta'
            _leaving = true;
            return;
        }

        _leaving = false;
        double wide = may && Ambient.IsInUse(this) ? ActualWidth : 0;

        if (Math.Abs(wide - _runs) < 0.5)
        {
            return;
        }

        _runs = wide;
        _shine.Opacity = wide > 0 ? 1 : 0;

        Ambient.Stop(this);

        if (wide <= 0)
        {
            return;
        }

        // attraversa la barra nei primi due terzi del giro, poi aspetta fuori
        Ambient.Run(this, ms =>
        {
            double way = Math.Min(1, ms % Lap / (0.62 * Lap));

            if (_leaving && way >= 1)
            {
                _leaving = false;
                _runs = 0;
                _shine.Opacity = 0;
                Ambient.Stop(this);
                return;
            }

            _run.X = -Shine + ((wide + Shine) * (1 - Math.Cos(Math.PI * way)) / 2);
        });
    }
}
