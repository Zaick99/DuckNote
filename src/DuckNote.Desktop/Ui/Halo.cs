using Avalonia;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Rendering.Composition;
using Avalonia.Rendering.Composition.Animations;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// Il cerchio dello stato di un host, sempre in movimento: due aloni del colore dello stato si
/// allargano dal pallino e svaniscono, uno a meta' strada dell'altro, e il pallino respira con loro.
/// Lo muove il compositore, non la finestra: non costa niente a chi lavora, e fuori vista si ferma.
/// Con «riduci movimento» resta il pallino fermo.
/// </summary>
public sealed class Halo : Panel
{
    private const double Core = 14;
    private const double Reach = 44;
    private static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(2600);

    private readonly Ellipse[] _rings = [Round(0), Round(0)];
    private readonly Ellipse _dot = Round(1);
    private string _tone = string.Empty;
    private Visual[] _homes = [];
    private bool _alive;

    public Halo()
    {
        Width = Reach;
        Height = Reach;
        IsHitTestVisible = false;
        Children.AddRange([.. _rings, _dot]);
        AttachedToVisualTree += (_, _) =>
        {
            // chi lo contiene (la scheda, la pagina) si nasconde: si ferma anche lui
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
            _alive = false;
        };
    }

    private void OnHome(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == IsVisibleProperty)
        {
            Dispatcher.UIThread.Post(Sync, DispatcherPriority.Render);
        }
    }

    /// <summary>Gli aloni sono in movimento adesso.</summary>
    public bool IsAlive => _alive;

    /// <summary>Il colore dello stato (un token: Green, Red, Orange); se cambia mentre lo si guarda, il pallino fa uno scatto.</summary>
    public void Show(string tone)
    {
        Sync();

        if (_tone == tone)
        {
            return;
        }

        bool seen = _tone.Length > 0 && IsEffectivelyVisible;
        _tone = tone;

        foreach (Ellipse round in (Ellipse[])[.. _rings, _dot])
        {
            round.Bind(Shape.FillProperty, round.GetResourceObservable(tone));
        }

        if (seen)
        {
            Motion.Pop(_dot);
        }
    }

    /// <summary>Un altro host: il pallino si ripresenta.</summary>
    public void Greet() => Motion.Pop(_dot, 420);

    private static Ellipse Round(double opacity) => new()
    {
        Width = Core,
        Height = Core,
        Opacity = opacity,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center
    };

    private void Sync()
    {
        bool wanted = IsEffectivelyVisible && !Motion.Still && TopLevel.GetTopLevel(this) is not null;

        if (wanted == _alive)
        {
            return;
        }

        if (!wanted)
        {
            _alive = false;

            foreach (Ellipse ring in _rings)
            {
                Rest(ring);
            }

            Rest(_dot);
            return;
        }

        if (ElementComposition.GetElementVisual(_dot) is not { } dot)
        {
            return;
        }

        _alive = true;

        for (int i = 0; i < _rings.Length; i++)
        {
            if (ElementComposition.GetElementVisual(_rings[i]) is not { } ring)
            {
                continue;
            }

            ScalarKeyFrameAnimation fade = ring.Compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, 0.42f);
            fade.InsertKeyFrame(1, 0f, new CubicEaseOut());
            Run(ring, "Opacity", fade, i * Beat / _rings.Length);

            Vector3DKeyFrameAnimation grow = ring.Compositor.CreateVector3DKeyFrameAnimation();
            grow.InsertKeyFrame(0, new Vector3D(1, 1, 1));
            grow.InsertKeyFrame(1, new Vector3D(Reach / Core, Reach / Core, 1), new CubicEaseOut());
            Run(ring, "Scale", grow, i * Beat / _rings.Length);
        }

        Vector3DKeyFrameAnimation breath = dot.Compositor.CreateVector3DKeyFrameAnimation();
        breath.InsertKeyFrame(0, new Vector3D(1, 1, 1));
        breath.InsertKeyFrame(0.5f, new Vector3D(1.14, 1.14, 1), new SineEaseInOut());
        breath.InsertKeyFrame(1, new Vector3D(1, 1, 1), new SineEaseInOut());
        Run(dot, "Scale", breath, TimeSpan.Zero);
    }

    private static void Run(CompositionVisual visual, string property, KeyFrameAnimation move, TimeSpan delay)
    {
        visual.CenterPoint = new Vector3D(Core / 2, Core / 2, 0);
        move.Duration = Beat;
        move.DelayTime = delay;
        move.IterationBehavior = AnimationIterationBehavior.Forever;
        visual.StartAnimation(property, move);
    }

    private static void Rest(Ellipse round)
    {
        if (ElementComposition.GetElementVisual(round) is not { } visual)
        {
            return;
        }

        visual.StopAnimation("Opacity");
        visual.StopAnimation("Scale");
        visual.Opacity = (float)round.Opacity;
        visual.Scale = new Vector3D(1, 1, 1);
    }
}
