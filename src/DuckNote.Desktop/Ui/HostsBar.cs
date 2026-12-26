using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DuckNote.Notes.Status;

namespace DuckNote.Desktop.Ui;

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
    private Visual[] _homes = [];
    private MonitorFace? _face;
    private double _runs;
    private bool _leaving;

    public HostsBar()
    {
        Height = High;
        CornerRadius = new CornerRadius(High / 2);
        ClipToBounds = true;
        Bind(BackgroundProperty, this.GetResourceObservable("SeparatorSoft"));
        _shine.Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.FromArgb(0, 255, 255, 255), 0), new GradientStop(Color.FromArgb(150, 255, 255, 255), 0.5), new GradientStop(Color.FromArgb(0, 255, 255, 255), 1) }
        };
        // da fermo aspetta fuori dalla barra
        Canvas.SetLeft(_shine, -Shine);
        _canvas.Children.AddRange([.. _parts, _shine]);
        Child = _canvas;
        SizeChanged += (_, _) =>
        {
            Place(immediate: true);
            Sync();
        };
        AttachedToVisualTree += (_, _) =>
        {
            _homes = [.. this.GetSelfAndVisualAncestors()];

            foreach (Visual home in _homes)
            {
                home.PropertyChanged += OnHome;
            }

            Sync();
        };
        DetachedFromVisualTree += (_, _) =>
        {
            foreach (Visual home in _homes)
            {
                home.PropertyChanged -= OnHome;
            }

            _homes = [];
            _runs = 0;
            Ambient.Stop(this);
        };
    }

    /// <summary>Il riflesso corre adesso.</summary>
    public bool IsAlive => _runs > 0;

    /// <summary>Le larghezze dei tre pezzi, come si vedono (per le prove).</summary>
    public double[] Widths => [.. _parts.Select(part => part.Width)];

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
        part.Bind(BackgroundProperty, part.GetResourceObservable(tone));
        return part;
    }

    private void Place(bool immediate)
    {
        if (_face is null || Bounds.Width <= 0)
        {
            return;
        }

        (double up, double down, double rest) = _face.Share(Bounds.Width);
        double[] goals = [up, down, rest];
        double[] from = [.. _parts.Select(part => part.Width)];

        if (goals.Zip(from).All(pair => Math.Abs(pair.First - pair.Second) < 0.5) && !Motion.IsRunning((this, "parts")))
        {
            Put(goals);
            return;
        }

        Motion.Tween((this, "parts"), 0, 1, immediate ? 0 : 420, t => Put([.. goals.Select((goal, i) => from[i] + ((goal - from[i]) * t))]));
    }

    private void Put(double[] widths)
    {
        double at = 0;

        for (int i = 0; i < _parts.Length; i++)
        {
            _parts[i].Width = Math.Max(0, widths[i]);
            Canvas.SetLeft(_parts[i], at);
            at += widths[i] > 0.5 ? widths[i] + 2 : 0;
        }
    }

    private void OnHome(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (Ambient.Concerns(e.Property))
        {
            Dispatcher.UIThread.Post(Sync, DispatcherPriority.Render);
        }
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
        double wide = may && Ambient.IsInUse(this) ? Bounds.Width : 0;

        if (Math.Abs(wide - _runs) < 0.5 || ElementComposition.GetElementVisual(_shine) is not { } shine)
        {
            return;
        }

        _runs = wide;
        Ambient.Stop(this);
        _shine.Opacity = wide > 0 ? 1 : 0;

        if (wide <= 0)
        {
            return;
        }

        // attraversa la barra nei primi due terzi del giro, poi aspetta fuori
        double at = double.NaN;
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

            double x = -Shine + ((wide + Shine) * Curves.SineInOut(way));

            if (x != at)
            {
                at = x;
                shine.Offset = new Vector3D(x, 0, 0);
            }
        });
    }
}
