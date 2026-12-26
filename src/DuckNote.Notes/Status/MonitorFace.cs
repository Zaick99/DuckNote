using System.Globalization;
using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Status;

/// <summary>In che momento e' il monitoraggio: aspetta il prossimo giro, sta controllando, e' fermo.</summary>
public enum MonitorMood
{
    Waiting,
    Checking,
    Paused,
    Locked
}

/// <summary>Quello che si sa per disegnare il riquadro in fondo alla barra laterale.</summary>
public sealed record MonitorFacts
{
    public bool Locked { get; init; }
    public string Mode { get; init; } = WorkModes.Monitor;
    public bool Enabled { get; init; }
    public bool Running { get; init; }

    /// <summary>L'analisi in corso l'ha fatta partire DuckNote da solo: e' un giro del monitoraggio.</summary>
    public bool Automatic { get; init; }

    public double Progress { get; init; }
    public int IntervalSec { get; init; } = 60;

    /// <summary>Quanti host controlla il monitoraggio.</summary>
    public int Hosts { get; init; }

    /// <summary>Quanti host controlla il pulsante «Controlla adesso».</summary>
    public int Reach { get; init; }

    public int Up { get; init; }
    public int Down { get; init; }
    public int Total { get; init; }
}

/// <summary>Il riquadro del monitoraggio, in parole e numeri: lo stesso su Windows e sul Mac.</summary>
public sealed record MonitorFace(MonitorMood Mood, string Title, string Pace, string Tone, string Tip, int Up, int Down, int Rest, bool CanCheck, bool ShowsStop)
{
    /// <summary>Gli intervalli proposti nel menu, in secondi.</summary>
    public static readonly IReadOnlyList<int> Paces = [15, 30, 60, 300, 900, 3600];

    public static MonitorFace From(MonitorFacts facts)
    {
        bool auto = WorkModes.AllowsAutomatic(facts.Mode);
        bool on = auto && facts.Enabled;
        int rest = Math.Max(0, facts.Total - facts.Up - facts.Down);

        if (facts.Running)
        {
            // un giro del monitoraggio passa spesso e dura poco: lo dice il quadrante, e le parole
            // (col loro menu) restano ferme dove sono
            return facts.Automatic
                ? new MonitorFace(MonitorMood.Checking, L.T("Monitoraggio"), Every(facts.IntervalSec), "Blue", Watched(facts), facts.Up, facts.Down, rest, false, false)
                : new MonitorFace(MonitorMood.Checking, L.T("Analisi in corso"), L.T("controllo in corso"), "Blue", string.Empty, facts.Up, facts.Down, rest, false, true);
        }

        if (facts.Locked)
        {
            return new MonitorFace(MonitorMood.Locked, L.T("Monitoraggio"), L.T("fermo: nota chiusa a chiave"), "Gray",
                L.T("Fermo finché la nota è chiusa a chiave."), 0, 0, 0, false, false);
        }

        return new MonitorFace(
            on ? MonitorMood.Waiting : MonitorMood.Paused,
            auto ? L.T("Monitoraggio") : WorkModes.Label(facts.Mode),
            on ? Every(facts.IntervalSec) : auto ? L.T("in pausa") : L.T("solo a richiesta"),
            on ? facts.Down > 0 ? "Orange" : "Green" : "Gray",
            on
                ? Watched(facts)
                : auto ? L.T("In pausa: gli host si controllano solo a mano.") : L.T("Gli host si controllano quando lo chiedi, con il pulsante qui accanto o da Rete."),
            facts.Up, facts.Down, rest, facts.Reach > 0, false);
    }

    /// <summary>Il ritmo si sceglie da qui: a monitoraggio acceso, anche mentre fa il suo giro.</summary>
    public bool CanPace => Mood == MonitorMood.Waiting || (Mood == MonitorMood.Checking && !ShowsStop);

    private static string Watched(MonitorFacts facts) =>
        L.F(CultureInfo.CurrentCulture, $"{facts.Hosts} host controllati {Every(facts.IntervalSec)}. {facts.Up} attivi, {facts.Down} spenti.");

    /// <summary>Ogni quanto, in parole corte: «ogni 30 s», «ogni 5 min», «ogni ora».</summary>
    public static string Every(int seconds) => seconds switch
    {
        3600 => L.T("ogni ora"),
        _ when seconds >= 3600 && seconds % 3600 == 0 => L.F(CultureInfo.CurrentCulture, $"ogni {seconds / 3600} ore"),
        _ when seconds >= 60 && seconds % 60 == 0 => L.F(CultureInfo.CurrentCulture, $"ogni {seconds / 60} min"),
        _ => L.F(CultureInfo.CurrentCulture, $"ogni {seconds} s")
    };

    /// <summary>Quanto manca al prossimo giro, scritto nel quadrante: «42», «4:32», «59m».</summary>
    public static string Left(TimeSpan left)
    {
        int seconds = (int)Math.Ceiling(Math.Max(0, left.TotalSeconds));

        return seconds < 60
            ? seconds.ToString(CultureInfo.InvariantCulture)
            : seconds < 600
                ? string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}")
                : seconds < 3600 * 10
                    ? string.Create(CultureInfo.InvariantCulture, $"{(seconds + 59) / 60}m")
                    : string.Create(CultureInfo.InvariantCulture, $"{(seconds + 3599) / 3600}h");
    }

    /// <summary>I pezzi della barra degli host (attivi, spenti, da controllare) in larghezza; chi c'e' si vede sempre.</summary>
    public (double Up, double Down, double Others) Share(double width, double gap = 2, double least = 5)
    {
        int[] counts = [Up, Down, Rest];
        int all = counts.Sum();

        if (all == 0 || width <= 0)
        {
            return (0, 0, 0);
        }

        double room = Math.Max(0, width - (gap * (counts.Count(count => count > 0) - 1)));
        double[] parts = [.. counts.Select(count => count == 0 ? 0 : Math.Max(Math.Min(least, room / 3), room * count / all))];
        double over = parts.Sum() - room;
        int widest = Array.IndexOf(parts, parts.Max());
        parts[widest] -= over;
        return (parts[0], parts[1], parts[2]);
    }
}
