using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DuckNote.App.Theme;

namespace DuckNote.App.Ui;

/// <summary>Pezzi di pagina che si aprono e si chiudono, avvisi che compaiono, testi che cambiano.</summary>
public static partial class Fx
{
    /// <summary>Com'era un pezzo prima di aprirsi o chiudersi, quanto e' alto, e dove sta andando.</summary>
    private sealed class Kept(Thickness margin, double most, bool clip)
    {
        public Thickness Margin { get; } = margin;
        public double Most { get; } = most;
        public bool Clip { get; } = clip;
        public double Full { get; set; }
        public bool On { get; set; }
        public int Turn { get; set; }
    }

    private static readonly ConditionalWeakTable<FrameworkElement, Kept> Moving = [];

    /// <summary>Quanto e' aperto un pezzo, da 0 a 1: lo muove <see cref="Reveal"/>.</summary>
    private static readonly DependencyProperty OpenedProperty = DependencyProperty.RegisterAttached(
        "Opened", typeof(double), typeof(Fx), new PropertyMetadata(1.0, (target, e) =>
        {
            if (target is FrameworkElement piece && Moving.TryGetValue(piece, out Kept? kept))
            {
                Stretch(piece, kept, (double)e.NewValue);
            }
        }));

    private static void Stretch(FrameworkElement piece, Kept kept, double t)
    {
        piece.MaxHeight = kept.Full * t;
        piece.Margin = new Thickness(kept.Margin.Left, kept.Margin.Top * t, kept.Margin.Right, kept.Margin.Bottom * t);
        piece.Opacity = t;
    }

    /// <summary>Se un pezzo e' aperto, o si sta aprendo (uno che si chiude si vede ancora, ma non lo e' piu').</summary>
    public static bool IsOpen(FrameworkElement piece) => Moving.TryGetValue(piece, out Kept? kept) ? kept.On : piece.Visibility == Visibility.Visible;

    /// <summary>
    /// Apre o chiude un pezzo di una colonna: cresce (o cala) in altezza coi suoi margini mentre
    /// compare, cosi' quel che gli sta sotto si sposta invece di saltare. Si inverte a meta' strada.
    /// Dove non si vede (la pagina e' chiusa) vale subito.
    /// </summary>
    public static void Reveal(FrameworkElement piece, bool on, int ms = 220)
    {
        if (IsOpen(piece) == on)
        {
            return;
        }

        if (Motion.Still || !piece.IsLoaded || VisualTreeHelper.GetParent(piece) is not FrameworkElement { IsVisible: true, ActualWidth: > 0 } home)
        {
            Rest(piece, on);
            return;
        }

        if (!Moving.TryGetValue(piece, out Kept? kept))
        {
            kept = new Kept(piece.Margin, piece.MaxHeight, piece.ClipToBounds);
            Moving.Add(piece, kept);
        }

        kept.On = on;
        int turn = ++kept.Turn;
        Thickness space = kept.Margin;
        double now = piece.Visibility == Visibility.Visible ? piece.ActualHeight : 0;
        piece.BeginAnimation(OpenedProperty, null);
        piece.BeginAnimation(UIElement.OpacityProperty, null);
        piece.Visibility = Visibility.Visible;
        piece.ClipToBounds = true;
        piece.Margin = space;
        piece.MaxHeight = kept.Most;
        piece.Measure(new Size(piece.ActualWidth > 0 ? piece.ActualWidth + space.Left + space.Right : home.ActualWidth, double.PositiveInfinity));
        kept.Full = Math.Max(1, piece.DesiredSize.Height - space.Top - space.Bottom);

        double from = Math.Clamp(now / kept.Full, 0, 1);

        // si parte gia' dalla misura giusta: il primo fotogramma non mostra il pezzo intero
        piece.SetValue(OpenedProperty, from);
        Stretch(piece, kept, from);
        DoubleAnimation move = Motion.Slide(from, on ? 1 : 0, ms, Motion.Ease());
        move.Completed += (_, _) =>
        {
            if (kept.Turn == turn)
            {
                Rest(piece, on);
            }
        };
        piece.BeginAnimation(OpenedProperty, move);
    }

    private static void Rest(FrameworkElement piece, bool on)
    {
        if (Moving.TryGetValue(piece, out Kept? kept))
        {
            Moving.Remove(piece);
            piece.BeginAnimation(OpenedProperty, null);
            piece.ClearValue(OpenedProperty);
            piece.Margin = kept.Margin;
            piece.MaxHeight = kept.Most;
            piece.ClipToBounds = kept.Clip;
        }

        piece.BeginAnimation(UIElement.OpacityProperty, null);
        piece.Opacity = 1;
        piece.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// Un avviso, un errore, un pannello al posto di un altro: compare salendo di poco, e sparisce
    /// subito per lasciare il posto. Se c'e' gia' non si rimuove.
    /// </summary>
    public static void Appear(FrameworkElement piece, bool on = true, double rise = 6, int ms = 200)
    {
        if (on == (piece.Visibility == Visibility.Visible))
        {
            return;
        }

        piece.Visibility = on ? Visibility.Visible : Visibility.Collapsed;

        if (!on || PresentationSource.FromVisual(piece) is null)
        {
            return;
        }

        if (rise != 0)
        {
            Rise(piece, rise, ms);
            return;
        }

        // solo dissolvenza: chi ha un movimento suo (la rotellina che gira) se lo tiene
        piece.BeginAnimation(UIElement.OpacityProperty, Motion.Slide(0, 1, ms, Motion.Ease()));
    }

    /// <summary>Un pezzo che scivola al suo posto da <paramref name="dx"/>, <paramref name="dy"/> mentre compare.</summary>
    public static void Come(FrameworkElement piece, double dx, double dy, int ms = 300, int delay = 0)
    {
        var (_, t) = Xf(piece);
        piece.Opacity = 0;
        piece.BeginAnimation(UIElement.OpacityProperty, Anim(0, 1, ms, Smooth(), delay));
        t.BeginAnimation(TranslateTransform.XProperty, Anim(dx, 0, ms, Smooth(), delay));
        t.BeginAnimation(TranslateTransform.YProperty, Anim(dy, 0, ms, Smooth(), delay));
    }

    /// <summary>Un pezzo che se ne va scendendo di poco; alla fine <paramref name="done"/> lo nasconde, se serve ancora.</summary>
    public static void Leave(FrameworkElement piece, Action done, double fall = 8, int ms = 150)
    {
        if (PresentationSource.FromVisual(piece) is null || !piece.IsVisible)
        {
            done();
            return;
        }

        var (_, t) = Xf(piece);
        DoubleAnimation fade = Anim(piece.Opacity, 0, ms, Smooth(EasingMode.EaseIn));
        fade.Completed += (_, _) => done();
        piece.BeginAnimation(UIElement.OpacityProperty, fade);
        t.BeginAnimation(TranslateTransform.YProperty, Anim(0, fall, ms, Smooth(EasingMode.EaseIn)));
    }

    /// <summary>Un testo che cambia mentre lo si guarda: quello nuovo entra in dissolvenza.</summary>
    public static void Reword(TextBlock line, string text)
    {
        if (line.Text == text)
        {
            return;
        }

        bool first = line.Text.Length == 0;
        line.Text = text;

        if (!first && line.IsVisible)
        {
            line.BeginAnimation(UIElement.OpacityProperty, Motion.Slide(0.2, 1, 240, Motion.Ease()));
        }
    }

    /// <summary>La freccia di un ramo: gira verso il basso quando si apre.</summary>
    public static void Turn(FrameworkElement arrow, bool open)
    {
        double to = open ? 90 : 0;

        if (arrow.RenderTransform is not RotateTransform turn || turn.IsFrozen)
        {
            arrow.RenderTransformOrigin = new Point(0.5, 0.5);
            arrow.RenderTransform = new RotateTransform(to);
            arrow.Tag = open;
            return;
        }

        if (arrow.Tag is bool was && was == open)
        {
            return;
        }

        arrow.Tag = open;
        turn.BeginAnimation(RotateTransform.AngleProperty, Motion.Slide(turn.Angle, to, 200, Motion.Ease()));
    }

    /// <summary>I menu del tasto destro e quelli dei pulsanti: scendono di qualche pixel mentre compaiono.</summary>
    public static void RegisterMenus() =>
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is ContextMenu menu && VisualTreeHelper.GetChildrenCount(menu) > 0 && VisualTreeHelper.GetChild(menu, 0) is FrameworkElement face)
            {
                // esce dal suo pulsante: in giu', o in su se il menu sta sopra
                Rise(face, menu.Placement == System.Windows.Controls.Primitives.PlacementMode.Top ? 5 : -5, 150);
            }
        }));
}
