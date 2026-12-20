namespace DuckNote.Notes.Calendar;

/// <summary>
/// L'orologio dei promemoria, finche' la nota e' aperta: a ogni battito dice quali promemoria
/// sono scattati dall'ultimo battito. Quelli scattati mentre DuckNote era chiuso (o la nota
/// bloccata) non suonano uno per uno: li racconta il riepilogo all'apertura. "Rimanda" fa
/// tornare un promemoria piu' tardi, anche se intanto la nota si e' bloccata e riaperta (se e'
/// scaduto mentre era bloccata, torna appena si riapre); se intanto la voce e' fatta o tolta, non
/// torna. Dei rimandati si tiene solo la chiave (id a caso e giorno) e l'ora: a nota bloccata in
/// memoria non resta niente di leggibile.
/// </summary>
public sealed class ReminderClock
{
    private readonly Dictionary<string, DateTime> _snoozed = new(StringComparer.Ordinal);
    private DateTime _last;

    public bool IsRunning => _last != default;

    /// <summary>Si parte da adesso: quello che e' gia' scattato e' per il riepilogo; i rimandati restano.</summary>
    public void Start(DateTime now) => _last = now;

    /// <summary>La nota si chiude o si blocca: niente piu' promemoria finche' non si riapre (i rimandati aspettano).</summary>
    public void Stop() => _last = default;

    /// <summary>Un'altra nota: i rimandati di questa non valgono piu'.</summary>
    public void Forget() => _snoozed.Clear();

    /// <summary>Quanti promemoria aspettano di tornare.</summary>
    public int Snoozed => _snoozed.Count;

    public IReadOnlyList<AgendaAlert> Tick(Agenda agenda, DateTime now)
    {
        if (!IsRunning)
        {
            return [];
        }

        List<AgendaAlert> due = [];

        if (now > _last)
        {
            // della stessa volta basta l'ultimo promemoria (dopo una pausa lunga ne sono passati piu' d'uno)
            due.AddRange(agenda.Alerts(_last, now).GroupBy(alert => alert.Occurrence.Key).Select(group => group.Last()));
        }

        // un orologio tornato indietro (ora legale, data cambiata a mano) riparte da qui
        _last = now;

        foreach ((string key, DateTime until) in _snoozed.ToList())
        {
            if (until > now)
            {
                continue;
            }

            _snoozed.Remove(key);

            if (Current(agenda, key) is { IsDone: false } fresh && due.All(alert => alert.Occurrence.Key != key))
            {
                due.Add(new AgendaAlert(fresh, 0, until));
            }
        }

        return [.. due.OrderBy(alert => alert.At)];
    }

    /// <summary>Il promemoria di questa volta torna a <paramref name="until"/>.</summary>
    public void Snooze(Occurrence occurrence, DateTime until) => _snoozed[occurrence.Key] = until;

    /// <summary>La volta "id@giorno" com'e' adesso nel calendario: la voce puo' essere cambiata, o non esserci piu'.</summary>
    private static Occurrence? Current(Agenda agenda, string key)
    {
        int at = key.LastIndexOf('@');

        if (at <= 0 || Agenda.Day(key[(at + 1)..]) is not { } day)
        {
            return null;
        }

        string id = key[..at];
        AgendaItem? item = agenda.AllItems().FirstOrDefault(candidate => candidate.Id == id);
        return item is not null && Agenda.Dates(item, day, day).Any() ? new Occurrence(item, day) : null;
    }
}
