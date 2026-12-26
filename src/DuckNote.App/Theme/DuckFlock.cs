using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using DuckNote.App.Ui;

namespace DuckNote.App.Theme;

/// <summary>
/// Tappeto di paperelle sullo sfondo: sagome duck.png tinte con DuckOrange (DynamicResource:
/// cambia da sola col tema) al 6% di opacita'. Se l'animazione e' attiva nuotano a turno, due per
/// volta: scivolano piano di qualche decina di punti, si posano, e tocca ad altre. Stanno sotto a
/// tutto, e dove si muove una papera la finestra si ridisegna: muoverle tutte insieme voleva dire
/// ridisegnarla intera a ogni fotogramma, con DuckNote fermo.
/// </summary>
public sealed class DuckFlock
{
    private const int Swimming = 2;

    private sealed record Duck(Rectangle Shape, RotateTransform Tilt, int Heading)
    {
        public Point At
        {
            get => new(Canvas.GetLeft(Shape), Canvas.GetTop(Shape));
            set
            {
                Canvas.SetLeft(Shape, value.X);
                Canvas.SetTop(Shape, value.Y);
            }
        }
    }

    /// <summary>Una nuotata: da dove, di quanto, in quanto tempo, e l'inclinazione all'arrivo.</summary>
    private sealed record Swim(Duck Duck, TimeSpan Start, double Seconds, Point From, Vector By, double Tilt, double Lean);

    private readonly Canvas _canvas;
    private readonly List<Duck> _ducks = [];
    private readonly Swim?[] _swims = new Swim?[Swimming];
    private readonly Random _rnd = new(7);
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private bool _animate;

    private int _count = 16;
    private double _opacity = 0.06;
    private bool _enabled = true;

    public DuckFlock(Canvas canvas)
    {
        _canvas = canvas;
        _canvas.SizeChanged += (_, _) => { if (_ducks.Count == 0) Build(); };
    }

    /// <summary>Quante papere, quanto visibili (0..1), e se ci sono: dalle impostazioni.</summary>
    public void Configure(bool enabled, int count, double opacity)
    {
        _enabled = enabled;
        _count = Math.Clamp(count, 0, 200);
        _opacity = Math.Clamp(opacity, 0, 1);
        _canvas.Children.Clear();
        _ducks.Clear();
        Array.Clear(_swims);
        Build();
    }

    /// <summary>Ferme a meta' strada, ripartono da li'.</summary>
    public bool Animate
    {
        get => _animate;
        set
        {
            if (_animate == value) return;
            _animate = value;

            if (value)
            {
                _clock.Start();
                // vanno piano: un passo ogni tre bastano, circa undici al secondo
                Ambient.Run(this, _ => Drift(), every: 3);
            }
            else
            {
                Ambient.Stop(this);
                _clock.Stop();
            }
        }
    }

    private void Build()
    {
        if (_canvas.ActualWidth < 10 || !_enabled) return;
        var mask = new ImageBrush(new BitmapImage(new Uri("pack://application:,,,/Assets/duck.png"))) { Stretch = Stretch.Uniform };
        mask.Freeze();
        for (int i = 0; i < _count; i++)
        {
            var size = 34 + _rnd.NextDouble() * 50;
            var r = new Rectangle { Width = size, Height = size, OpacityMask = mask, Opacity = _opacity, IsHitTestVisible = false };
            r.SetResourceReference(Shape.FillProperty, "DuckOrange");
            r.RenderTransformOrigin = new Point(0.5, 0.5);
            var flip = _rnd.Next(2) == 0 ? -1 : 1;
            var tilt = new RotateTransform(_rnd.Next(-12, 12));
            r.RenderTransform = new TransformGroup { Children = { new ScaleTransform(flip, 1), tilt } };
            // la sagoma guarda a sinistra: si nuota dalla parte del becco
            _ducks.Add(new Duck(r, tilt, -flip) { At = new Point(_rnd.NextDouble() * _canvas.ActualWidth, _rnd.NextDouble() * _canvas.ActualHeight) });
            _canvas.Children.Add(r);
        }
    }

    private void Drift()
    {
        for (int i = 0; i < _swims.Length; i++)
        {
            if (_swims[i] is not { } swim)
            {
                _swims[i] = Set();
                continue;
            }

            var t = Math.Min(1, (_clock.Elapsed - swim.Start).TotalSeconds / swim.Seconds);
            var gone = (1 - Math.Cos(Math.PI * t)) / 2;
            swim.Duck.At = swim.From + swim.By * gone;
            // dondola mentre va, e si posa con l'inclinazione nuova
            swim.Duck.Tilt.Angle = swim.Tilt + swim.Lean * gone + 3 * Math.Sin(2 * Math.PI * t);
            if (t >= 1) _swims[i] = null;
        }
    }

    /// <summary>La prossima a nuotare: prima chi e' uscita dalla finestra, che rientra dall'altra parte; poi una a caso.</summary>
    private Swim? Set()
    {
        var free = _ducks.Where(duck => _swims.All(swim => swim?.Duck != duck)).ToList();
        if (free.Count == 0) return null;
        double w = _canvas.ActualWidth, h = _canvas.ActualHeight;
        var next = free.Find(duck => Gone(duck, w, h)) ?? free[_rnd.Next(free.Count)];
        var size = next.Shape.Width;

        if (Gone(next, w, h))
        {
            next.At = new Point(next.Heading > 0 ? -size : w, _rnd.NextDouble() * Math.Max(1, h - size));
        }

        var tilt = next.Tilt.Angle;
        return new Swim(next, _clock.Elapsed, 5 + _rnd.NextDouble() * 4, next.At,
            new Vector(next.Heading * (45 + _rnd.NextDouble() * 50), _rnd.NextDouble() * 24 - 12), tilt, _rnd.Next(-10, 11) - tilt);
    }

    private static bool Gone(Duck duck, double w, double h) =>
        duck.At.X <= -duck.Shape.Width || duck.At.X >= w || duck.At.Y <= -duck.Shape.Height || duck.At.Y >= h;
}
