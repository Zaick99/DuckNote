using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DuckNote.Notes.Status;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// Gli host in una barra: verdi quelli che rispondono, rossi gli spenti, grigi quelli da
/// controllare. I pezzi scorrono quando i numeri cambiano, e un riflesso la attraversa di continuo.
/// </summary>
public sealed class HostsBar : Border
{
    private const double High = 5;
    private const double Shine = 46;

    private readonly Canvas _canvas = new() { Height = High };
    private readonly Border[] _parts = [Part("Green"), Part("Red"), Part("LabelQuaternary")];
    private readonly Border _shine = new() { Width = Shine, Height = High, IsHitTestVisible = false, Opacity = 0 };
    private Visual[] _homes = [];
    private MonitorFace? _face;
    private double _runs;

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
        if (e.Property == IsVisibleProperty)
        {
            Dispatcher.UIThread.Post(Sync, DispatcherPriority.Render);
        }
    }

    private void Sync()
    {
        bool any = _face is { } face && face.Up + face.Down + face.Rest > 0;
        double wide = any && IsEffectivelyVisible && !Motion.Still && TopLevel.GetTopLevel(this) is not null ? Bounds.Width : 0;

        if (Math.Abs(wide - _runs) < 0.5 || ElementComposition.GetElementVisual(_shine) is not { } shine)
        {
            return;
        }

        _runs = wide;
        shine.StopAnimation("Offset");
        _shine.Opacity = wide > 0 ? 1 : 0;

        if (wide <= 0)
        {
            return;
        }

        Vector3DKeyFrameAnimation run = shine.Compositor.CreateVector3DKeyFrameAnimation();
        run.InsertKeyFrame(0, new Vector3D(-Shine, 0, 0));
        run.InsertKeyFrame(0.62f, new Vector3D(wide, 0, 0), new SineEaseInOut());
        run.InsertKeyFrame(1, new Vector3D(wide, 0, 0));
        run.Duration = TimeSpan.FromMilliseconds(3400);
        run.IterationBehavior = AnimationIterationBehavior.Forever;
        shine.StartAnimation("Offset", run);
    }
}
