using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// Le curve della versione WPF, scritte a mano con le stesse formule di ExponentialEase,
/// ElasticEase, BackEase, CubicEase e SineEase: niente curve gia' pronte, i movimenti hanno lo
/// stesso carattere che hanno su Windows. Ogni curva va da 0 a 1; le elastiche e "back" escono
/// un poco oltre l'1 prima di posarsi.
/// </summary>
public static class Curves
{
    public static double Linear(double t) => t;

    public static double CubicIn(double t) => t * t * t;

    public static readonly Func<double, double> CubicOut = Out(CubicIn);

    public static readonly Func<double, double> CubicInOut = InOut(CubicIn);

    public static double SineIn(double t) => 1 - Math.Sin(Math.PI * 0.5 * (1 - t));

    public static readonly Func<double, double> SineInOut = InOut(SineIn);

    /// <summary>ExponentialEase in uscita: parte deciso e si posa.</summary>
    public static Func<double, double> ExpoOut(double exponent = 4) =>
        Out(t => (Math.Exp(exponent * t) - 1) / (Math.Exp(exponent) - 1));

    /// <summary>ElasticEase in uscita: arriva, passa oltre, torna, con le oscillazioni chieste.</summary>
    public static Func<double, double> ElasticOut(double oscillations = 1, double springiness = 6) =>
        Out(t =>
        {
            double expo = springiness <= 0 ? t : (Math.Exp(springiness * t) - 1) / (Math.Exp(springiness) - 1);
            return expo * Math.Sin(((2 * Math.PI * oscillations) + (Math.PI * 0.5)) * t);
        });

    /// <summary>BackEase in uscita: supera di poco l'arrivo e ci torna.</summary>
    public static Func<double, double> BackOut(double amplitude = 0.35) =>
        Out(t => (t * t * t) - (t * amplitude * Math.Sin(Math.PI * t)));

    /// <summary>Da una curva "in" la sua uscita, come EasingMode.EaseOut di WPF.</summary>
    public static Func<double, double> Out(Func<double, double> easeIn) => t => 1 - easeIn(1 - t);

    /// <summary>Entrata e uscita, come EasingMode.EaseInOut di WPF.</summary>
    public static Func<double, double> InOut(Func<double, double> easeIn) =>
        t => t < 0.5 ? easeIn(t * 2) * 0.5 : ((1 - easeIn((1 - t) * 2)) * 0.5) + 0.5;
}

/// <summary>
/// Movimento: una tween a fotogrammi (circa 120 al secondo, come la versione WPF) e i gesti
/// ricorrenti, comparire e sparire. Ogni movimento si puo' interrompere a meta': il successivo
/// con la stessa chiave riparte da dove si vede.
/// </summary>
public static class Motion
{
    private sealed class Run
    {
        public bool Stopped;
    }

    private static readonly Dictionary<object, Run> Running = [];

    private static bool? _still;
    private static DateTime _asked;

    /// <summary>
    /// Il sistema chiede meno movimento (macOS: Accessibilita' > Schermo > Riduci movimento; per
    /// le prove DUCKNOTE_REDUCE_MOTION=1): le animazioni arrivano subito alla fine. Si richiede
    /// al sistema ogni pochi secondi, cosi' cambiarlo con l'app aperta vale.
    /// </summary>
    public static bool Still
    {
        get
        {
            if (_still is { } known && DateTime.UtcNow - _asked < TimeSpan.FromSeconds(5))
            {
                return known;
            }

            _asked = DateTime.UtcNow;
            _still = Environment.GetEnvironmentVariable("DUCKNOTE_REDUCE_MOTION") == "1" || (OperatingSystem.IsMacOS() && MacReduceMotion());
            return _still.Value;
        }
    }

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_getClass")]
    private static extern IntPtr ObjClass(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "sel_registerName")]
    private static extern IntPtr ObjSelector(string name);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    private static extern IntPtr ObjSend(IntPtr receiver, IntPtr selector);

    [DllImport("/usr/lib/libobjc.A.dylib", EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool ObjSendBool(IntPtr receiver, IntPtr selector);

    private static bool MacReduceMotion()
    {
        try
        {
            IntPtr workspace = ObjSend(ObjClass("NSWorkspace"), ObjSelector("sharedWorkspace"));
            return workspace != IntPtr.Zero && ObjSendBool(workspace, ObjSelector("accessibilityDisplayShouldReduceMotion"));
        }
        catch (Exception problem) when (problem is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return false;
        }
    }

    /// <summary>C'e' una tween in corso con questa chiave.</summary>
    public static bool IsRunning(object key) => Running.ContainsKey(key);

    /// <summary>Ferma la tween con questa chiave dove si trova.</summary>
    public static void Stop(object key)
    {
        if (Running.Remove(key, out Run? run))
        {
            run.Stopped = true;
        }
    }

    /// <summary>
    /// Porta un valore da <paramref name="from"/> a <paramref name="to"/> in <paramref name="ms"/>
    /// millisecondi lungo <paramref name="curve"/> (di serie l'uscita cubica), chiamando
    /// <paramref name="step"/> a ogni fotogramma; con <paramref name="delay"/> resta fermo su
    /// <paramref name="from"/> per quei millisecondi prima di partire.
    /// </summary>
    public static void Tween(object key, double from, double to, int ms, Action<double> step, Action? done = null, Func<double, double>? curve = null, int delay = 0)
    {
        Stop(key);

        // «riduci movimento» del sistema: si arriva subito, senza strada
        if (ms <= 0 || Math.Abs(from - to) < 0.0001 || Still)
        {
            step(to);
            done?.Invoke();
            return;
        }

        Run run = new();
        Running[key] = run;
        curve ??= Curves.CubicOut;
        Stopwatch clock = Stopwatch.StartNew();
        DispatcherTimer timer = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(8) };

        timer.Tick += (_, _) =>
        {
            if (run.Stopped)
            {
                timer.Stop();
                return;
            }

            double t = Math.Clamp((clock.Elapsed.TotalMilliseconds - delay) / ms, 0, 1);
            step(from + ((to - from) * curve(t)));

            if (t >= 1)
            {
                timer.Stop();

                if (Running.TryGetValue(key, out Run? current) && ReferenceEquals(current, run))
                {
                    Running.Remove(key);
                }

                done?.Invoke();
            }
        };

        step(from);
        timer.Start();
    }

    /// <summary>
    /// Il cambio di passo di una procedura, come un carosello: il passo che lascia scivola via
    /// dalla parte opposta sfumando, quello nuovo arriva dal lato verso cui si va. I due stanno
    /// nella stessa cella (una Grid con ClipToBounds), quindi per un attimo ci sono tutti e due.
    /// dir: 1 avanti, -1 indietro. Con il movimento ridotto del sistema il cambio e' immediato.
    /// </summary>
    public static void Carousel(Control? leaving, Control coming, int dir)
    {
        coming.IsVisible = true;
        coming.IsHitTestVisible = true;

        if (leaving is not null && !ReferenceEquals(leaving, coming))
        {
            TranslateTransform away = leaving.RenderTransform as TranslateTransform ?? new TranslateTransform();
            leaving.RenderTransform = away;
            leaving.IsHitTestVisible = false;
            Tween((leaving, "carousel"), 0, 1, 200, t =>
            {
                leaving.Opacity = 1 - t;
                away.X = -48 * dir * t;
            }, () =>
            {
                leaving.IsVisible = false;
                leaving.Opacity = 1;
                away.X = 0;
                leaving.IsHitTestVisible = true;
            }, Curves.CubicIn);
        }

        TranslateTransform shift = coming.RenderTransform as TranslateTransform ?? new TranslateTransform();
        coming.RenderTransform = shift;
        coming.Opacity = 0;
        shift.X = 64 * dir;
        Tween((coming, "carousel"), 0, 1, 380, t =>
        {
            coming.Opacity = Math.Min(1, t * 1.5);
            shift.X = 64 * dir * (1 - t);
        }, () =>
        {
            coming.Opacity = 1;
            shift.X = 0;
        }, Curves.ExpoOut(), delay: 60);
    }

    /// <summary>
    /// Ferma il carosello o la comparsa di un elemento e lo rimette com'e' a riposo (opaco, al suo
    /// posto): per i cambi senza animazione, che non devono trovarsi un elemento trasparente o
    /// nascosto a meta' da una tween ancora in corso.
    /// </summary>
    public static void Settle(Control control)
    {
        Stop((control, "carousel"));
        Stop((control, "show"));
        control.Opacity = 1;
        control.IsHitTestVisible = true;

        if (control.RenderTransform is TranslateTransform shift)
        {
            shift.X = 0;
            shift.Y = 0;
        }
    }

    /// <summary>Un segno che si accende (il passo corrente di una procedura): cresce con un piccolo rimbalzo.</summary>
    /// <summary>
    /// Il saltello della papera del marchio: su e giu' due volte, con un dondolio, in meno di un
    /// secondo; appoggiata in basso, come se saltasse davvero. Con «riduci movimento» niente.
    /// </summary>
    public static void Hop(Control duck)
    {
        if (Still)
        {
            return;
        }

        Avalonia.Media.TranslateTransform move = new();
        Avalonia.Media.RotateTransform turn = new();
        duck.RenderTransformOrigin = new Avalonia.RelativePoint(0.5, 1, Avalonia.RelativeUnit.Relative);
        duck.RenderTransform = new Avalonia.Media.TransformGroup { Children = { turn, move } };
        Tween(duck, 0, 1, 760, t =>
        {
            // due salti (il secondo piu' basso) e un dondolio che si spegne
            double y = t < 0.47 ? -10 * Math.Sin(t / 0.47 * Math.PI) : t < 0.82 ? -4 * Math.Sin((t - 0.47) / 0.35 * Math.PI) : 0;
            move.Y = y;
            turn.Angle = 9 * Math.Sin(t * Math.PI * 3) * (1 - t);
        }, () =>
        {
            move.Y = 0;
            turn.Angle = 0;
        }, t => t);
    }

    public static void Pop(Control control, int ms = 360)
    {
        ScaleTransform scale = control.RenderTransform as ScaleTransform ?? new ScaleTransform();
        control.RenderTransform = scale;
        control.RenderTransformOrigin = RelativePoint.Center;
        Tween((control, "pop"), 0.55, 1, ms, value =>
        {
            scale.ScaleX = value;
            scale.ScaleY = value;
        }, null, Curves.BackOut(0.5));
    }

    /// <summary>Un tratto che si riempie da sinistra (la linea fra due passi fatti).</summary>
    public static void Fill(Control control, int ms = 320, int delay = 0)
    {
        ScaleTransform scale = control.RenderTransform as ScaleTransform ?? new ScaleTransform();
        control.RenderTransform = scale;
        control.RenderTransformOrigin = new RelativePoint(0, 0.5, RelativeUnit.Relative);
        Tween((control, "fill"), 0, 1, ms, value => scale.ScaleX = value, null, Curves.CubicOut, delay);
    }

    /// <summary>Compare salendo un poco, in dissolvenza.</summary>
    public static void Show(Control control, double rise = 10, int ms = 260, int delay = 0)
    {
        control.IsVisible = true;
        TranslateTransform shift = control.RenderTransform as TranslateTransform ?? new TranslateTransform();
        control.RenderTransform = shift;
        Tween((control, "show"), 0, 1, ms, t =>
        {
            control.Opacity = t;
            shift.Y = rise * (1 - t);
        }, delay: delay);
    }

    /// <summary>Ferma un pezzo che arriva o se ne va, e lo rimette intero al suo posto.</summary>
    public static void Calm(Control control)
    {
        Stop((control, "show"));
        Stop((control, "arrive"));
        control.Opacity = 1;

        if (control.RenderTransform is TranslateTransform shift)
        {
            shift.X = 0;
            shift.Y = 0;
        }
    }

    /// <summary>
    /// Le righe di un elenco che entrano una dopo l'altra: dissolvenza e uno scivolo da destra di
    /// <paramref name="slide"/> pixel, ognuna <paramref name="step"/> ms dopo la precedente. Entrano
    /// tutte quelle date (al massimo <paramref name="max"/>), anche le ultime in fondo alla
    /// finestra: con tante righe il passo si accorcia, cosi' l'ultima parte entro
    /// <paramref name="spread"/> ms e l'onda dura sempre poco.
    /// </summary>
    public static void Cascade(IEnumerable<Control> items, int step = 22, int max = 400, int ms = 320, double slide = 16, int start = 0, int spread = 420)
    {
        List<Control> rows = [.. items.Take(max)];
        int gap = rows.Count <= 1 ? step : Math.Clamp(spread / (rows.Count - 1), 3, step);

        for (int index = 0; index < rows.Count; index++)
        {
            Arrive(rows[index], ms, slide, start + (gap * index));
        }
    }

    /// <summary>Una riga che arriva: dissolvenza e uno scivolo da destra, dopo <paramref name="delay"/> ms.</summary>
    public static void Arrive(Control item, int ms = 300, double slide = 16, int delay = 0)
    {
        TranslateTransform shift = item.RenderTransform as TranslateTransform ?? new TranslateTransform();
        item.RenderTransform = shift;
        item.Opacity = 0;
        shift.X = slide;
        Tween((item, "arrive"), 0, 1, ms, t =>
        {
            item.Opacity = t;
            shift.X = slide * (1 - t);
        }, () =>
        {
            item.Opacity = 1;
            shift.X = 0;
        }, delay: delay);
    }

    /// <summary>Sparisce scendendo un poco, in dissolvenza; alla fine non occupa piu' spazio.</summary>
    public static void Hide(Control control, double fall = 10, int ms = 180, Action? done = null)
    {
        if (!control.IsVisible)
        {
            done?.Invoke();
            return;
        }

        TranslateTransform shift = control.RenderTransform as TranslateTransform ?? new TranslateTransform();
        control.RenderTransform = shift;
        double from = control.Opacity;
        Tween((control, "show"), from, 0, ms, t =>
        {
            control.Opacity = t;
            shift.Y = fall * (1 - t);
        }, () =>
        {
            control.IsVisible = false;
            done?.Invoke();
        }, Curves.CubicIn);
    }

    // ------------------------------------------------------------------ pezzi che si aprono

    /// <summary>Com'era un pezzo prima di aprirsi o chiudersi, e dove sta andando.</summary>
    private sealed class Kept(Thickness margin, double most, bool clip)
    {
        public Thickness Margin { get; } = margin;
        public double Most { get; } = most;
        public bool Clip { get; } = clip;
        public bool On { get; set; }
    }

    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, Kept> Moving = [];

    /// <summary>Se un pezzo e' aperto, o si sta aprendo (uno che si chiude si vede ancora, ma non lo e' piu').</summary>
    public static bool IsOpen(Control piece) => Moving.TryGetValue(piece, out Kept? kept) ? kept.On : piece.IsVisible;

    /// <summary>
    /// Apre o chiude un pezzo di una colonna: cresce (o cala) in altezza coi suoi margini mentre
    /// compare, cosi' quel che gli sta sotto si sposta invece di saltare. Si inverte a meta' strada.
    /// Dove non si vede (la pagina e' chiusa) vale subito.
    /// </summary>
    public static void Reveal(Control piece, bool on, int ms = 220)
    {
        if (IsOpen(piece) == on)
        {
            return;
        }

        if (Still || TopLevel.GetTopLevel(piece) is null || piece.Parent is not Control { IsEffectivelyVisible: true, Bounds.Width: > 0 } home)
        {
            Stop((piece, "reveal"));
            Rest(piece, on);
            return;
        }

        if (!Moving.TryGetValue(piece, out Kept? kept))
        {
            kept = new Kept(piece.Margin, piece.MaxHeight, piece.ClipToBounds);
            Moving.Add(piece, kept);
        }

        kept.On = on;
        double now = piece.IsVisible ? piece.Bounds.Height : 0;
        Thickness space = kept.Margin;
        piece.IsVisible = true;
        piece.ClipToBounds = true;
        piece.Margin = space;
        piece.MaxHeight = kept.Most;
        piece.Measure(new Size(piece.Bounds.Width > 0 ? piece.Bounds.Width + space.Left + space.Right : home.Bounds.Width, double.PositiveInfinity));
        double full = Math.Max(1, piece.DesiredSize.Height - space.Top - space.Bottom);

        Tween((piece, "reveal"), Math.Clamp(now / full, 0, 1), on ? 1 : 0, ms, t =>
        {
            piece.MaxHeight = full * t;
            piece.Margin = new Thickness(space.Left, space.Top * t, space.Right, space.Bottom * t);
            piece.Opacity = t;
        }, () => Rest(piece, on));
    }

    private static void Rest(Control piece, bool on)
    {
        if (Moving.TryGetValue(piece, out Kept? kept))
        {
            piece.Margin = kept.Margin;
            piece.MaxHeight = kept.Most;
            piece.ClipToBounds = kept.Clip;
            Moving.Remove(piece);
        }

        piece.Opacity = 1;
        piece.IsVisible = on;
    }

    /// <summary>
    /// Un avviso, un errore, un pannello al posto di un altro: compare salendo di poco, e sparisce
    /// subito per lasciare il posto. Se c'e' gia' non si rimuove.
    /// </summary>
    public static void Appear(Control piece, bool on = true, double rise = 6, int ms = 200)
    {
        if (on && piece.IsVisible && piece.Opacity > 0)
        {
            return;
        }

        if (on && TopLevel.GetTopLevel(piece) is not null)
        {
            Show(piece, rise, ms);
            return;
        }

        Stop((piece, "show"));
        piece.IsVisible = on;
        piece.Opacity = 1;
    }

    /// <summary>Un testo che cambia mentre lo si guarda: quello nuovo entra in dissolvenza.</summary>
    public static void Reword(TextBlock line, string text)
    {
        if (line.Text == text)
        {
            return;
        }

        bool first = string.IsNullOrEmpty(line.Text);
        line.Text = text;

        if (!first && line.IsEffectivelyVisible)
        {
            Tween((line, "reword"), 0.2, 1, 240, t => line.Opacity = t);
        }
    }

    /// <summary>La freccia di un ramo: gira verso il basso quando si apre.</summary>
    public static void Turn(Control arrow, bool open)
    {
        if (arrow.RenderTransform is not RotateTransform turn)
        {
            turn = new RotateTransform(open ? 90 : 0);
            arrow.RenderTransformOrigin = RelativePoint.Center;
            arrow.RenderTransform = turn;
            return;
        }

        Tween((arrow, "turn"), turn.Angle, open ? 90 : 0, 200, angle => turn.Angle = angle);
    }

    /// <summary>I menu del tasto destro e quelli a tendina: escono di qualche pixel dal loro pulsante (in su, se stanno sopra) mentre compaiono.</summary>
    public static void RegisterMenus()
    {
        MenuBase.OpenedEvent.AddClassHandler<ContextMenu>((menu, _) =>
            Show(menu, menu.Placement is PlacementMode.Top or PlacementMode.TopEdgeAlignedLeft or PlacementMode.TopEdgeAlignedRight ? 5 : -5, 150));
        ComboBox.IsDropDownOpenProperty.Changed.AddClassHandler<ComboBox>((box, e) =>
        {
            if (e.NewValue is true && box.GetVisualDescendants().OfType<Popup>().FirstOrDefault()?.Child is { } list)
            {
                Show(list, -5, 150);
            }
        });
    }
}
