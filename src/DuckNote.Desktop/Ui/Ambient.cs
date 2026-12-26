using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// I movimenti di sottofondo, quelli che non finiscono mai (il radar, il riflesso, gli aloni).
/// Lasciati al compositore ridisegnano la finestra a ogni fotogramma dello schermo, sessanta o
/// centoventi volte al secondo, anche quando si spostano di meno di un punto. Qui li muove un
/// orologio solo, <see cref="Rate"/> volte al secondo e tutti nello stesso istante: un ridisegno
/// per passo, qualunque sia il loro numero. L'orologio si ferma quando non si muove piu' niente, e
/// cede il passo a chi lavora (priorita' Background).
/// </summary>
public static class Ambient
{
    /// <summary>Quante volte al secondo si muove un sottofondo, come nella versione Windows.</summary>
    public const int Rate = 30;

    private sealed record Mover(Action<double> Step, long Since);

    private static readonly Dictionary<object, Mover> Moving = [];
    private static DispatcherTimer? _beat;

    /// <summary>Muove qualcosa finche' non si chiama <see cref="Stop"/>: il passo riceve i millisecondi dalla partenza.</summary>
    public static void Run(object key, Action<double> step)
    {
        Moving[key] = new Mover(step, Stopwatch.GetTimestamp());
        step(0);

        if (_beat is null)
        {
            _beat = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(1000.0 / Rate) };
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
        foreach (Mover mover in Moving.Values.ToArray())
        {
            mover.Step(Stopwatch.GetElapsedTime(mover.Since).TotalMilliseconds);
        }
    }

    /// <summary>Si vede davvero: nella pagina aperta, con la finestra non ridotta nel Dock.</summary>
    public static bool IsSeen(Visual part) =>
        part.IsEffectivelyVisible && TopLevel.GetTopLevel(part) is { } top && top is not Window { WindowState: WindowState.Minimized };

    /// <summary>Si vede e la finestra e' quella in uso: con un'altra app davanti gli ornamenti si fermano.</summary>
    public static bool IsInUse(Visual part) => IsSeen(part) && TopLevel.GetTopLevel(part) is not Window { IsActive: false };

    /// <summary>Un cambio che puo' accendere o spegnere un sottofondo, visto da chi lo contiene.</summary>
    public static bool Concerns(AvaloniaProperty property) =>
        property == Visual.IsVisibleProperty || property == Window.WindowStateProperty || property == WindowBase.IsActiveProperty;
}
