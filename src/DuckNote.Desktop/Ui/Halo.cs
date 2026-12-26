using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Rendering.Composition;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// Il cerchio dello stato di un host, sempre in movimento: due aloni del colore dello stato si
/// allargano dal pallino e svaniscono, uno a meta' strada dell'altro, e il pallino respira con loro.
/// Va con gli altri sottofondi (<see cref="Ambient"/>), che cedono il passo a chi lavora; fuori vista si ferma.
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
            Ambient.Stop(this);
        };
    }

    private void OnHome(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (Ambient.Concerns(e.Property))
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
        bool wanted = Ambient.IsSeen(this) && !Motion.Still;

        if (wanted == _alive)
        {
            return;
        }

        _alive = wanted;
        Ambient.Stop(this);

        if (!wanted || ElementComposition.GetElementVisual(_dot) is not { } dot)
        {
            _alive = false;

            foreach (Ellipse round in (Ellipse[])[.. _rings, _dot])
            {
                Rest(round);
            }

            return;
        }

        CompositionVisual[] rings = [.. _rings.Select(ElementComposition.GetElementVisual).OfType<CompositionVisual>()];

        foreach (CompositionVisual visual in (CompositionVisual[])[.. rings, dot])
        {
            visual.CenterPoint = new Vector3D(Core / 2, Core / 2, 0);
        }

        double beat = Beat.TotalMilliseconds;
        Ambient.Run(this, ms =>
        {
            for (int i = 0; i < rings.Length; i++)
            {
                // un alone parte a meta' strada dell'altro
                double late = ms - (i * beat / rings.Length);
                double gone = late < 0 ? 1 : Curves.CubicOut(late % beat / beat);
                double wide = 1 + (((Reach / Core) - 1) * gone);
                rings[i].Opacity = (float)(0.42 * (1 - gone));
                rings[i].Scale = new Vector3D(wide, wide, 1);
            }

            double phase = ms % beat / (beat / 2);
            double breath = 1 + (0.14 * Curves.SineInOut(phase <= 1 ? phase : 2 - phase));
            dot.Scale = new Vector3D(breath, breath, 1);
        });
    }

    private static void Rest(Ellipse round)
    {
        if (ElementComposition.GetElementVisual(round) is not { } visual)
        {
            return;
        }

        visual.Opacity = (float)round.Opacity;
        visual.Scale = new Vector3D(1, 1, 1);
    }
}
