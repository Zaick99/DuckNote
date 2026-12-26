using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DuckNote.App.Theme;
using DuckNote.Notes.Status;

namespace DuckNote.App.Ui;

/// <summary>
/// Il quadrante del monitoraggio: attorno, quanto manca al prossimo giro (o a che punto e' il
/// controllo); al centro i secondi; dietro, un radar che gira finche' si sorveglia. Fermo, respira
/// piano. Il radar gira con gli altri sottofondi (<see cref="Ambient"/>); fuori vista e con gli effetti di Windows spenti
/// non gira niente.
/// </summary>
public sealed class Dial : Grid
{
    public const double Side = 42;
    private const double Line = 3;

    private readonly Ring _ring = new();
    private readonly Sweep _sweep = new() { Opacity = 0, RenderTransformOrigin = new Point(0.5, 0.5) };
    private readonly RotateTransform _turn = new();
    private readonly TextBlock _text = new() { FontWeight = FontWeights.Bold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Grid _middle = new();
    private readonly TextBlock _glyph = new() { FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly DispatcherTimer _clock = new(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(100) };
    private MonitorMood _mood = MonitorMood.Paused;
    private DateTime? _next;
    private TimeSpan _pace = TimeSpan.FromMinutes(1);
    private double _progress;
    private string _moving = string.Empty;
    private DateTime _filling;
    private long _due;
    private long _beaten;

    public Dial()
    {
        Width = Height = Side;
        Background = System.Windows.Media.Brushes.Transparent;
        _sweep.RenderTransform = _turn;
        // si disegna una volta sola, poi gira l'immagine (al doppio, per gli schermi fitti)
        _sweep.CacheMode = new BitmapCache(2);
        _text.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        _text.SetResourceReference(TextBlock.FontFamilyProperty, "FText");
        Typography.SetNumeralAlignment(_text, FontNumeralAlignment.Tabular);
        _glyph.SetResourceReference(TextBlock.FontFamilyProperty, "FIcons");
        _glyph.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
        _middle.Children.Add(_text);
        _middle.Children.Add(_glyph);
        Children.Add(_sweep);
        Children.Add(_ring);
        Children.Add(_middle);
        _ring.SetResourceReference(Ring.TrackProperty, "BorderControl");
        _clock.Tick += (_, _) => Step();
        IsVisibleChanged += (_, _) => Sync();
        Ambient.Watch(this, Sync);
        Tone("Gray");
    }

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
        _text.Visibility = numbers ? Visibility.Visible : Visibility.Collapsed;
        _glyph.Visibility = numbers ? Visibility.Collapsed : Visibility.Visible;
        _glyph.Text = mood == MonitorMood.Locked ? "\uE72E" : "\uE769";

        if (turned && IsVisible)
        {
            Fx.Pop(_middle);
        }

        if (mood == MonitorMood.Checking)
        {
            Fill(turned ? 0 : _ring.Fraction, progress, 260);
        }
        else if (turned)
        {
            // dal controllo finito al conto alla rovescia: l'anello si riempie, non ci salta
            Fill(_ring.Fraction, Remaining(), 420);
        }

        Step();
        Sync();
    }

    private void Fill(double from, double to, int ms)
    {
        _filling = DateTime.UtcNow.AddMilliseconds(Motion.Still ? 0 : ms);
        _ring.Fraction = to;
        _ring.BeginAnimation(Ring.FractionProperty, Motion.Slide(from, to, ms, Motion.Ease()));
    }

    /// <summary>Ogni quanto si ritocca l'anello: su un giro lungo si muove piano, e bastano quattro volte al secondo.</summary>
    private static TimeSpan Tick(TimeSpan pace) => TimeSpan.FromMilliseconds(Math.Clamp(pace.TotalMilliseconds / 200, 100, 250));

    private double Remaining() => _mood == MonitorMood.Waiting && _next is { } next && _pace > TimeSpan.Zero
        ? Math.Clamp((next - DateTime.UtcNow) / _pace, 0, 1)
        : 0;

    private void Step()
    {
        if (_mood == MonitorMood.Waiting && DateTime.UtcNow >= _filling)
        {
            _ring.BeginAnimation(Ring.FractionProperty, null);
            _ring.Fraction = Remaining();
        }

        string text = _mood switch
        {
            MonitorMood.Checking => Math.Round(_progress * 100).ToString("0", CultureInfo.InvariantCulture),
            MonitorMood.Waiting when _next is { } next => MonitorFace.Left(next - DateTime.UtcNow),
            _ => string.Empty
        };

        if (_text.Text == text)
        {
            return;
        }

        _text.Text = text;
        _text.FontSize = text.Length > 3 ? 10.5 : 13;
        _beaten = Environment.TickCount64;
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
        _ring.SetResourceReference(Ring.ToneProperty, tone);
        _sweep.SetResourceReference(Sweep.ToneProperty, tone);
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

        if (wanted == _moving)
        {
            return;
        }

        _moving = wanted;
        bool turning = wanted is "watch" or "check";
        _sweep.BeginAnimation(OpacityProperty, Motion.Slide(_sweep.Opacity, turning ? 1 : 0, 240));
        Ambient.Stop(this);
        _ring.Opacity = 1;
        _text.Opacity = 1;

        if (turning)
        {
            double from = _turn.Angle;
            double lap = wanted == "check" ? 1300 : 3600;
            Ambient.Run(this, ms =>
            {
                _turn.Angle = (from + (ms / lap * 360)) % 360;
                Along();
            });
        }
        else if (wanted == "rest")
        {
            Ambient.Run(this, ms => _ring.Opacity = 1 - (0.65 * Ambient.Breath(ms, 3200)));
        }
    }

    /// <summary>L'anello: la traccia, l'arco che manca e la sua punta.</summary>
    private sealed class Ring : FrameworkElement
    {
        public static readonly DependencyProperty ToneProperty = Brushes(nameof(Tone), typeof(Ring));
        public static readonly DependencyProperty TrackProperty = Brushes(nameof(Track), typeof(Ring));
        public static readonly DependencyProperty FractionProperty = DependencyProperty.Register(
            nameof(Fraction), typeof(double), typeof(Ring), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

        public Brush? Tone { get => (Brush?)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }
        public Brush? Track { get => (Brush?)GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
        public double Fraction { get => (double)GetValue(FractionProperty); set => SetValue(FractionProperty, value); }

        protected override void OnRender(DrawingContext drawing)
        {
            Point centre = new(Side / 2, Side / 2);
            double radius = ((Side - Line) / 2) - 1;
            drawing.DrawEllipse(null, new Pen(Track, Line), centre, radius, radius);
            double left = Fraction;

            if (left <= 0.002)
            {
                return;
            }

            Pen pen = new(Tone, Line) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

            if (left >= 0.998)
            {
                drawing.DrawEllipse(null, pen, centre, radius, radius);
                return;
            }

            // il tempo che passa mangia l'arco in senso orario: la punta e' dove si e' arrivati
            double from = (1 - left) * 2 * Math.PI;
            StreamGeometry arc = new();

            using (StreamGeometryContext path = arc.Open())
            {
                path.BeginFigure(new Point(centre.X + (radius * Math.Sin(from)), centre.Y - (radius * Math.Cos(from))), false, false);
                path.ArcTo(new Point(centre.X, centre.Y - radius), new Size(radius, radius), 0, left > 0.5, SweepDirection.Clockwise, true, true);
            }

            drawing.DrawGeometry(null, pen, arc);
        }
    }

    /// <summary>Il ventaglio del radar: spicchi sempre piu' tenui dietro alla lancetta.</summary>
    private sealed class Sweep : FrameworkElement
    {
        public static readonly DependencyProperty ToneProperty = Brushes(nameof(Tone), typeof(Sweep));
        private const int Slices = 18;

        public Brush? Tone { get => (Brush?)GetValue(ToneProperty); set => SetValue(ToneProperty, value); }

        protected override void OnRender(DrawingContext drawing)
        {
            Point centre = new(Side / 2, Side / 2);
            double radius = (Side / 2) - Line - 3;
            double slice = 130.0 / Slices * Math.PI / 180;

            for (int i = 0; i < Slices; i++)
            {
                double to = -i * slice;
                StreamGeometry wedge = new();

                using (StreamGeometryContext path = wedge.Open())
                {
                    path.BeginFigure(centre, true, true);
                    path.LineTo(At(centre, radius, to - slice), false, false);
                    path.ArcTo(At(centre, radius, to), new Size(radius, radius), 0, false, SweepDirection.Clockwise, false, false);
                }

                drawing.PushOpacity(0.34 * Math.Pow(1 - ((double)i / Slices), 1.6));
                drawing.DrawGeometry(Tone, null, wedge);
                drawing.Pop();
            }
        }

        private static Point At(Point centre, double radius, double angle) => new(centre.X + (radius * Math.Sin(angle)), centre.Y - (radius * Math.Cos(angle)));
    }

    private static DependencyProperty Brushes(string name, Type owner) =>
        DependencyProperty.Register(name, typeof(Brush), owner, new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
}
