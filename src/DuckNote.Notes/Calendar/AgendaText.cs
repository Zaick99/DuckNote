using System.Globalization;

namespace DuckNote.Notes.Calendar;

/// <summary>
/// Le parole degli avvisi del calendario, le stesse sul Mac e su Windows: il promemoria che
/// scatta ("oggi alle 09:30 · fra 15 minuti · Switch core") e il riepilogo all'apertura.
/// </summary>
public static class AgendaText
{
    private static string[] Months => [L.T("gennaio"), L.T("febbraio"), L.T("marzo"), L.T("aprile"), L.T("maggio"), L.T("giugno"), L.T("luglio"), L.T("agosto"), L.T("settembre"), L.T("ottobre"), L.T("novembre"), L.T("dicembre")];
    private static string[] Weekdays => [L.T("domenica"), L.T("lunedì"), L.T("martedì"), L.T("mercoledì"), L.T("giovedì"), L.T("venerdì"), L.T("sabato")];

    /// <summary>Il titolo e il testo dell'avviso di un promemoria.</summary>
    public static (string Title, string Text) Alert(AgendaAlert alert, DateTime now)
    {
        Occurrence occurrence = alert.Occurrence;
        AgendaItem item = occurrence.Item;
        string title = item.Title.Length > 0 ? item.Title : L.T("Senza titolo");
        string left = occurrence.AllDay ? string.Empty : Left(occurrence.Start - now);

        string[] parts =
        [
            item.Certificate ? L.T("Certificato") : AgendaKinds.Label(item.Kind),
            Age(occurrence),
            When(occurrence, DateOnly.FromDateTime(now)),
            left,
            item.Link?.Shown ?? string.Empty
        ];

        return (title, string.Join(" · ", parts.Where(part => part.Length > 0)));
    }

    /// <summary>"compie 40 anni"; "" se non e' un compleanno o non si sa l'anno.</summary>
    public static string Age(Occurrence occurrence) =>
        occurrence.Age > 0 ? L.F($"compie {Plural(occurrence.Age, L.T("anno"), L.T("anni"))}") : string.Empty;

    /// <summary>"oggi alle 09:30", "domani, tutto il giorno", "mercoledì 21 aprile", "domani, fino a domenica 2 maggio".</summary>
    public static string When(Occurrence occurrence, DateOnly today)
    {
        int days = occurrence.Date.DayNumber - today.DayNumber;
        string day = days switch
        {
            0 => L.T("oggi"),
            1 => L.T("domani"),
            -1 => L.T("ieri"),
            _ => Day(occurrence.Date, today)
        };

        if (occurrence.Item.Days > 1)
        {
            string last = L.F($"fino a {Day(occurrence.End, today)}");
            return days < 0 && occurrence.End >= today
                ? occurrence.End == today ? L.T("in corso, finisce oggi") : L.F($"in corso, {last}")
                : occurrence.Item.Time is { } from ? L.F($"{day} alle {from.ToString("HH:mm", CultureInfo.InvariantCulture)}, {last}") : $"{day}, {last}";
        }

        if (occurrence.Item is { Time: { } starts, Ends: { } ends })
        {
            return L.F($"{day} dalle {starts.ToString("HH:mm", CultureInfo.InvariantCulture)} alle {ends.ToString("HH:mm", CultureInfo.InvariantCulture)}");
        }

        if (occurrence.Item.Time is { } time)
        {
            return L.F($"{day} alle {time.ToString("HH:mm", CultureInfo.InvariantCulture)}");
        }

        return days is >= -1 and <= 1 ? L.F($"{day}, tutto il giorno") : day;
    }

    /// <summary>"mercoledì 21 aprile", con l'anno se non e' quello di oggi.</summary>
    public static string Day(DateOnly day, DateOnly today) =>
        $"{Weekdays[(int)day.DayOfWeek]} {day.Day} {Months[day.Month - 1]}{(day.Year != today.Year ? $" {day.Year}" : string.Empty)}";

    /// <summary>"fra 15 minuti", "fra 2 ore", "adesso", "iniziato da 5 minuti".</summary>
    public static string Left(TimeSpan span)
    {
        int minutes = (int)Math.Round(span.TotalMinutes);

        if (Math.Abs(minutes) < 1)
        {
            return L.T("adesso");
        }

        string amount = Math.Abs(minutes) switch
        {
            < 60 => Plural(Math.Abs(minutes), L.T("minuto"), L.T("minuti")),
            < 1440 => Plural((int)Math.Round(Math.Abs(minutes) / 60.0), L.T("ora"), L.T("ore")),
            _ => Plural((int)Math.Round(Math.Abs(minutes) / 1440.0), L.T("giorno"), L.T("giorni"))
        };

        return minutes > 0 ? L.F($"fra {amount}") : L.F($"iniziato da {amount}");
    }

    /// <summary>Il titolo del riepilogo: corto, i conti stanno nel testo.</summary>
    public static string SummaryTitle(AgendaSummary summary) =>
        summary.Overdue.Count > 0 ? L.T("Calendario: qualcosa è in ritardo")
        : summary.Today.Count > 0 ? L.T("Calendario: oggi")
        : L.T("Calendario");

    /// <summary>Il testo del riepilogo: le prime voci di oggi e di quelle rimaste indietro, poi i conti.</summary>
    public static string SummaryText(AgendaSummary summary, DateOnly today)
    {
        List<string> lines = [];

        if (summary.Today.Count > 0)
        {
            lines.Add(L.T("Oggi: ") + Names(summary.Today, withTime: true) + ".");
        }

        if (summary.Overdue.Count > 0)
        {
            lines.Add(L.T("In ritardo: ") + Names(summary.Overdue, withTime: false) + ".");
        }

        if (summary.Ongoing.Count > 0)
        {
            lines.Add(L.T("In corso: ") + Names(summary.Ongoing, withTime: false) + ".");
        }

        if (summary.Week.Count > 0)
        {
            lines.Add(L.F($"Nei prossimi 7 giorni: {Plural(summary.Week.Count, L.T("voce"), L.T("voci"))}."));
        }

        if (summary.Certificates.FirstOrDefault() is { } first)
        {
            int days = first.Date.DayNumber - today.DayNumber;
            string host = first.Item.Link?.Host ?? first.Item.Title;
            string when = days == 0 ? L.T("scade oggi") : L.F($"scade fra {Plural(days, L.T("giorno"), L.T("giorni"))}");
            lines.Add(summary.Certificates.Count == 1
                ? L.F($"Il certificato di {host} {when}.")
                : L.F($"Certificati in scadenza: {summary.Certificates.Count}, il primo ({host}) {when}."));
        }

        return string.Join(" ", lines);
    }

    private static string Names(IReadOnlyList<Occurrence> list, bool withTime)
    {
        // la stessa voce saltata piu' volte (una che torna ogni settimana) si nomina una volta sola
        List<IGrouping<string, Occurrence>> items = [.. list.GroupBy(occurrence => occurrence.Item.Id)];
        IEnumerable<string> names = items.Take(2).Select(times =>
        {
            AgendaItem item = times.First().Item;
            string name = item.Title.Length > 0 ? item.Title : L.T("Senza titolo");
            string more = times.Count() > 1 ? $" ×{times.Count()}" : string.Empty;
            return (withTime && item.Time is { } time ? $"{name} ({time.ToString("HH:mm", CultureInfo.InvariantCulture)})" : name) + more;
        });

        string text = string.Join(", ", names);
        return items.Count > 2 ? L.F($"{text} e {Plural(items.Count - 2, L.T("altra"), L.T("altre"))}") : text;
    }

    private static string Plural(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count} {many}";
}
