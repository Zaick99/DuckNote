using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace DuckNote.App.Ui;

/// <summary>
/// I movimenti di sottofondo, quelli che non finiscono mai (il radar, il riflesso, gli aloni, le
/// papere). La finestra di DuckNote e' trasparente e Windows la ricopia a ogni ridisegno: qui li
/// muove un orologio solo, circa trenta volte al secondo e tutti nello stesso istante, cosi' un
/// passo e' un ridisegno, qualunque sia il loro numero. Non sono animazioni di WPF anche perche'
/// quelle, rimaste sole in una finestra quieta dopo che sono nate le viste web, a volte si
/// fermavano fino al clic successivo. L'orologio si ferma quando non si muove piu' niente, e cede
/// il passo a chi lavora (priorita' Background).
/// </summary>
public static class Ambient
{
    private sealed record Mover(Action<double> Step, int Every, long Since);

    private static readonly Dictionary<object, Mover> Moving = [];

    // i timer di Windows scattano a multipli di 15,6 ms: 30 ne danno 31, 33 ne darebbero 47
    private static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(30);
    private static DispatcherTimer? _beat;
    private static long _count;

    /// <summary>
    /// Muove qualcosa finche' non si chiama <see cref="Stop"/>: il passo riceve i millisecondi dalla
    /// partenza. Con <paramref name="every"/> si fa un passo ogni tanti, per cio' che va piano.
    /// </summary>
    public static void Run(object key, Action<double> step, int every = 1)
    {
        Moving[key] = new Mover(step, every, Stopwatch.GetTimestamp());
        step(0);

        if (_beat is null)
        {
            _beat = new DispatcherTimer(DispatcherPriority.Background) { Interval = Pace };
            _beat.Tick += (_, _) => Beat();
        }

        _beat.Start();
    }

    public static void Stop(object key)
    {
        if (Moving.Remove(key) && Moving.Count == 0)
        {
            _beat?.Stop();
        }
    }

    private static void Beat()
    {
        _count++;

        foreach (Mover mover in Moving.Values.ToArray())
        {
            if (_count % mover.Every == 0)
            {
                mover.Step(Stopwatch.GetElapsedTime(mover.Since).TotalMilliseconds);
            }
        }
    }

    /// <summary>Andata e ritorno morbidi, da 0 a 1 e di nuovo a 0, in un giro di tanti millisecondi.</summary>
    public static double Breath(double milliseconds, double lap) => (1 - Math.Cos(2 * Math.PI * (milliseconds % lap / lap))) / 2;

    /// <summary>Si vede davvero: nella pagina aperta, con la finestra non ridotta a icona.</summary>
    public static bool IsSeen(UIElement part) => part.IsVisible && Window.GetWindow(part) is not { WindowState: WindowState.Minimized };

    /// <summary>Si vede e la finestra e' quella in uso: con un'altra app davanti gli ornamenti si fermano.</summary>
    public static bool IsInUse(UIElement part) => IsSeen(part) && Window.GetWindow(part) is not { IsActive: false };

    /// <summary>Richiama <paramref name="sync"/> quando la finestra che lo contiene va davanti, dietro o a icona.</summary>
    public static void Watch(FrameworkElement part, Action sync)
    {
        Window? home = null;
        EventHandler changed = (_, _) => sync();

        part.Loaded += (_, _) =>
        {
            if (home is not null || Window.GetWindow(part) is not { } window)
            {
                return;
            }

            home = window;
            home.Activated += changed;
            home.Deactivated += changed;
            home.StateChanged += changed;
            sync();
        };
        part.Unloaded += (_, _) =>
        {
            if (home is null)
            {
                return;
            }

            home.Activated -= changed;
            home.Deactivated -= changed;
            home.StateChanged -= changed;
            home = null;
        };
    }
}
