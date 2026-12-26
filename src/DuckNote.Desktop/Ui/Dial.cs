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
/// Il quadrante del monitoraggio: attorno, quanto manca al prossimo giro (o a che punto e' il
/// controllo); al centro i secondi; dietro, un radar che gira finche' si sorveglia. Fermo, respira
/// piano. Il radar gira con gli altri sottofondi (<see cref="Ambient"/>); fuori vista e con «riduci movimento» non gira niente.
/// </summary>
public sealed class Dial : Panel
{
    public const double Side = 42;
    private const double Line = 3;

    private readonly Ring _ring = new();
    private readonly Sweep _sweep = new() { Opacity = 0 };
    private readonly TextBlock _text = new() { FontWeight = FontWeight.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Glyph _glyph = new() { Width = 13, Height = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    private Visual[] _homes = [];
    private MonitorMood _mood = MonitorMood.Paused;
    private string _tone = "Gray";
    private DateTime? _next;
    private TimeSpan _pace = TimeSpan.FromMinutes(1);
    private double _progress;
    private string _moving = string.Empty;
    private long _due;
    private long _beaten;

    public Dial()
    {
        Width = Height = Side;
        Background = Brushes.Transparent;
        _text.Bind(TextBlock.ForegroundProperty, _text.GetResourceObservable("Label"));
        _text.FontFeatures = FontFeatureCollection.Parse("tnum");
        Children.AddRange([_sweep, _ring, _text, _glyph]);
        _clock.Tick += (_, _) => Step();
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
            _moving = string.Empty;
            _clock.Stop();
            Ambient.Stop(this);
        };
        Tone("Gray");
    }

    /// <summary>Il radar (o il respiro) e' in movimento adesso.</summary>
    public bool IsAlive => _moving.Length > 0;

    /// <summary>Quanto e' pieno l'anello, da 0 a 1 (per le prove).</summary>
    public double Fraction => _ring.Fraction;

    public string Text => _text.IsVisible ? _text.Text ?? string.Empty : string.Empty;

    public void Show(MonitorMood mood, string tone, DateTime? next, TimeSpan pace, double progress)
    {
        bool turned = mood != _mood;
        _mood = mood;
        _next = next;
        _pace = pace;
        _clock.Interval = Tick(pace);
        _progress = progress;
        Tone(tone);

        bool numbers = mood is MonitorMood.Waiting or MonitorMood.Checking;
        _text.IsVisible = numbers;
        _glyph.IsVisible = !numbers;
        _glyph.Kind = mood == MonitorMood.Locked ? "lock" : "pause";

        if (turned && IsEffectivelyVisible)
        {
            Motion.Pop(numbers ? _text : _glyph);
        }

        if (mood == MonitorMood.Checking)
        {
            Motion.Tween((_ring, "fill"), turned ? 0 : _ring.Fraction, progress, 260, value => _ring.Fraction = value);
        }
        else if (turned)
        {
            // dal controllo finito al conto alla rovescia: l'anello si riempie, non ci salta
            Motion.Tween((_ring, "fill"), _ring.Fraction, Remaining(), 420, value => _ring.Fraction = value);
        }

        Step();
        Sync();
    }

    /// <summary>Ogni quanto si ritocca l'anello: su un giro lungo si muove piano, e bastano quattro volte al secondo.</summary>
    private static TimeSpan Tick(TimeSpan pace) => TimeSpan.FromMilliseconds(Math.Clamp(pace.TotalMilliseconds / 200, 100, 250));

    private double Remaining() => _mood == MonitorMood.Waiting && _next is { } next && _pace > TimeSpan.Zero
        ? Math.Clamp((next - DateTime.UtcNow) / _pace, 0, 1)
        : 0;

    private void Step()
    {
        if (_mood == MonitorMood.Waiting && !Motion.IsRunning((_ring, "fill")))
        {
            _ring.Fraction = Remaining();
        }

        string text = _mood switch
        {
            MonitorMood.Checking => Math.Round(_progress * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture),
            MonitorMood.Waiting when _next is { } next => MonitorFace.Left(next - DateTime.UtcNow),
            _ => string.Empty
        };

        if (_text.Text != text)
        {
            _text.Text = text;
            _text.FontSize = text.Length > 3 ? 10.5 : 13;
            _beaten = Environment.TickCount64;
        }
    }

    /// <summary>
    /// Il passo del quadrante, col radar: l'anello, i secondi e il loro battito si muovono nello
    /// stesso istante, cosi' la finestra si ridisegna una volta sola per tutti.
    /// </summary>
    private void Along()
    {
        if (_mood != MonitorMood.Waiting)
        {
            _text.Opacity = 1;
            return;
        }

        long now = Environment.TickCount64;

        if (now >= _due)
        {
            _due = now + (long)Tick(_pace).TotalMilliseconds;
            Step();
        }

        // ogni secondo e' un battito leggero, non uno scatto
        double gone = Math.Min(1, (now - _beaten) / 260.0);
        _text.Opacity = 1 - (0.45 * Math.Pow(1 - gone, 3));
    }

    private void Tone(string tone)
    {
        if (_tone == tone && _ring.Tone is not null)
        {
            return;
        }

        _tone = tone;
        _ring.Bind(Ring.ToneProperty, _ring.GetResourceObservable(tone));
        _ring.Bind(Ring.TrackProperty, _ring.GetResourceObservable("BorderControl"));
        _sweep.Bind(Sweep.ToneProperty, _sweep.GetResourceObservable(tone));
        _glyph.Bind(Glyph.ForegroundProperty, _glyph.GetResourceObservable("LabelSecondary"));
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
        bool seen = Ambient.IsSeen(this);

        string wanted = !seen || Motion.Still ? string.Empty : _mood switch
        {
            MonitorMood.Waiting => "watch",
            MonitorMood.Checking => "check",
            _ => "rest"
        };

        // a effetti spenti il radar non gira, e i secondi li porta avanti il loro orologio
        if (seen && _mood == MonitorMood.Waiting && wanted.Length == 0)
        {
            _clock.Start();
        }
        else
        {
            _clock.Stop();
        }

        if (wanted == _moving || ElementComposition.GetElementVisual(_sweep) is not { } sweep || ElementComposition.GetElementVisual(_ring) is not { } ring)
        {
            return;
        }

        _moving = wanted;
        Ambient.Stop(this);
        ring.Opacity = 1;
        _text.Opacity = 1;
        bool turning = wanted is "watch" or "check";
        Motion.Tween((_sweep, "fade"), _sweep.Opacity, turning ? 1 : 0, 240, value => _sweep.Opacity = value);

        if (turning)
        {
            double lap = wanted == "check" ? 1300 : 3600;
            double from = sweep.RotationAngle;
            sweep.CenterPoint = new Vector3D(Side / 2, Side / 2, 0);
            Ambient.Run(this, ms =>
            {
                sweep.RotationAngle = (float)((from + (ms / lap * 2 * Math.PI)) % (2 * Math.PI));
                Along();
            });
        }
        else if (wanted == "rest")
        {
            Ambient.Run(this, ms =>
            {
                double phase = ms % 3200 / 1600;
                ring.Opacity = (float)(1 - (0.65 * Curves.SineInOut(phase <= 1 ? phase : 2 - phase)));
            });
        }
    }

    /// <summary>L'anello: la traccia, l'arco che manca e la sua punta.</summary>
    private sealed class Ring : Control
    {
        public static readonly StyledProperty<IBrush?> ToneProperty = AvaloniaProperty.Register<Ring, IBrush?>(nameof(Tone));
        public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<Ring, IBrush?>(nameof(Track));
        private double _fraction;

        static Ring() => AffectsRender<Ring>(ToneProperty, TrackProperty);

        public IBrush? Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
        public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }

        public double Fraction
        {
            get => _fraction;
            set
            {
                if (Math.Abs(_fraction - value) < 0.0004)
                {
                    return;
                }

                _fraction = value;
                InvalidateVisual();
            }
        }

        public override void Render(DrawingContext context)
        {
            Point centre = new(Bounds.Width / 2, Bounds.Height / 2);
            double radius = (Side - Line) / 2 - 1;
            context.DrawEllipse(null, new Pen(Track, Line), centre, radius, radius);

            if (_fraction <= 0.002)
            {
                return;
            }

            Pen pen = new(Tone, Line, lineCap: PenLineCap.Round);

            if (_fraction >= 0.998)
            {
                context.DrawEllipse(null, pen, centre, radius, radius);
                return;
            }

            // il tempo che passa mangia l'arco in senso orario: la punta e' dove si e' arrivati
            double from = (1 - _fraction) * 2 * Math.PI;
            Point tip = new(centre.X + (radius * Math.Sin(from)), centre.Y - (radius * Math.Cos(from)));
            StreamGeometry arc = new();

            using (StreamGeometryContext path = arc.Open())
            {
                path.BeginFigure(tip, false);
                path.ArcTo(new Point(centre.X, centre.Y - radius), new Size(radius, radius), 0, _fraction > 0.5, SweepDirection.Clockwise);
                path.EndFigure(false);
            }

            context.DrawGeometry(null, pen, arc);
        }
    }

    /// <summary>Il ventaglio del radar: spicchi sempre piu' tenui dietro alla lancetta.</summary>
    private sealed class Sweep : Control
    {
        public static readonly StyledProperty<IBrush?> ToneProperty = AvaloniaProperty.Register<Sweep, IBrush?>(nameof(Tone));
        private const int Slices = 18;

        static Sweep() => AffectsRender<Sweep>(ToneProperty);

        public IBrush? Tone { get => GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

        public override void Render(DrawingContext context)
        {
            Point centre = new(Bounds.Width / 2, Bounds.Height / 2);
            double radius = (Side / 2) - Line - 3;
            double slice = 130.0 / Slices * Math.PI / 180;

            for (int i = 0; i < Slices; i++)
            {
                double to = -i * slice;
                double from = to - slice;
                StreamGeometry wedge = new();

                using (StreamGeometryContext path = wedge.Open())
                {
                    path.BeginFigure(centre, true);
                    path.LineTo(At(centre, radius, from));
                    path.ArcTo(At(centre, radius, to), new Size(radius, radius), 0, false, SweepDirection.Clockwise);
                    path.EndFigure(true);
                }

                using (context.PushOpacity(0.34 * Math.Pow(1 - ((double)i / Slices), 1.6)))
                {
                    context.DrawGeometry(Tone, null, wedge);
                }
            }
        }

        private static Point At(Point centre, double radius, double angle) => new(centre.X + (radius * Math.Sin(angle)), centre.Y - (radius * Math.Cos(angle)));
    }
}
