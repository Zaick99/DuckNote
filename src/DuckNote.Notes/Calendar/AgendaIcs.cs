using System.Globalization;
using System.Text;

namespace DuckNote.Notes.Calendar;

/// <summary>
/// Il calendario in un file iCalendar (.ics, RFC 5545) da aprire in un altro calendario. Di serie
/// e' riservato: ogni voce porta solo il suo tipo (Appuntamento, Ferie, Compleanno, Da fare...) al
/// posto del titolo, senza appunti ne' legami, cosi' nel file non finiscono nomi di apparati,
/// indirizzi o clienti; con <c>details</c> ci vanno anche titolo, appunti e legame. Le ore sono
/// "fluttuanti" (senza fuso): la riunione delle 9:30 resta alle 9:30 anche dopo il cambio d'ora.
/// Le ripetizioni diventano RRULE (con il 31 che nei mesi corti cade sull'ultimo giorno, come qui),
/// le volte tolte EXDATE, i promemoria VALARM.
/// </summary>
public static class AgendaIcs
{
    /// <summary>Senza ora, una voce dura i suoi giorni; con l'ora e senza una fine, un'ora.</summary>
    private static readonly TimeSpan Length = TimeSpan.FromHours(1);

    public static string Write(Agenda agenda, bool details, DateTime nowUtc)
    {
        ArgumentNullException.ThrowIfNull(agenda);
        StringBuilder ics = new();
        Line(ics, "BEGIN:VCALENDAR");
        Line(ics, "VERSION:2.0");
        Line(ics, "PRODID:-//DuckNote//Calendario//IT");
        Line(ics, "CALSCALE:GREGORIAN");
        Line(ics, "X-WR-CALNAME:" + Escape(details ? "DuckNote" : L.T("DuckNote (riservato)")));

        string stamp = nowUtc.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

        foreach (AgendaItem item in agenda.AllItems().OrderBy(item => item.Date).ThenBy(item => item.Time))
        {
            Event(ics, item, details, stamp);
        }

        Line(ics, "END:VCALENDAR");
        return ics.ToString();
    }

    /// <summary>Il nome che una voce porta nel file riservato: il suo tipo, mai il titolo.</summary>
    public static string NeutralTitle(AgendaItem item) => item.Certificate ? L.T("Scadenza di un certificato") : AgendaKinds.Label(item.Kind);

    private static void Event(StringBuilder ics, AgendaItem item, bool details, string stamp)
    {
        bool allDay = item.Time is null;
        string title = details && item.Title.Trim().Length > 0 ? item.Title.Trim() : NeutralTitle(item);

        Line(ics, "BEGIN:VEVENT");
        Line(ics, $"UID:{Escape(item.Id)}@ducknote");
        Line(ics, "DTSTAMP:" + stamp);

        if (allDay)
        {
            Line(ics, "DTSTART;VALUE=DATE:" + Day(item.Date));
            Line(ics, "DTEND;VALUE=DATE:" + Day(item.Date.AddDays(item.Days)));
        }
        else
        {
            DateTime start = item.Date.ToDateTime(item.Time!.Value);
            Line(ics, "DTSTART:" + Moment(start));
            // DTEND non puo' stare prima dell'inizio: senza un'ora di fine, un'ora dopo (l'ultimo giorno)
            DateTime end = item.Date.AddDays(item.Days - 1).ToDateTime(item.Ends ?? item.Time.Value);
            Line(ics, "DTEND:" + Moment(item.Ends is null ? end + Length : end));
        }

        Line(ics, "SUMMARY:" + Escape(title));
        Line(ics, "CATEGORIES:" + Escape(item.Certificate ? L.T("Certificato") : AgendaKinds.Label(item.Kind)));

        if (details)
        {
            List<string> notes = [];

            if (item.Born is { } born)
            {
                notes.Add(L.F($"Anno di nascita: {born}"));
            }

            if (item.Notes.Trim().Length > 0)
            {
                notes.Add(item.Notes.Trim());
            }

            if (item.Link is { } link)
            {
                string name = link.Name.Length > 0 ? $"{link.Name} ({link.Host})" : link.Host;
                notes.Add((link.Kind == AgendaLink.NodeKind ? L.T("Apparato: ") : "Host: ") + name);
            }

            if (notes.Count > 0)
            {
                Line(ics, "DESCRIPTION:" + Escape(string.Join("\n\n", notes)));
            }
        }

        if (Rule(item) is { } rule)
        {
            Line(ics, "RRULE:" + rule);

            foreach (DateOnly skip in item.Skip)
            {
                Line(ics, allDay ? "EXDATE;VALUE=DATE:" + Day(skip) : "EXDATE:" + Moment(skip.ToDateTime(item.Time!.Value)));
            }
        }

        foreach (int before in item.Remind.Distinct().OrderByDescending(minutes => minutes))
        {
            // senza ora il promemoria si conta dalle 9, come nell'app; nel file l'inizio e' la mezzanotte
            int offset = allDay ? (Agenda.AllDayAt.Hour * 60) + Agenda.AllDayAt.Minute - before : -before;
            Line(ics, "BEGIN:VALARM");
            Line(ics, "ACTION:DISPLAY");
            Line(ics, "DESCRIPTION:" + Escape(title));
            Line(ics, "TRIGGER:" + Trigger(offset));
            Line(ics, "END:VALARM");
        }

        Line(ics, "END:VEVENT");
    }

    /// <summary>La ripetizione come RRULE; null per una voce che non si ripete.</summary>
    public static string? Rule(AgendaItem item)
    {
        string? frequency = item.Repeat switch
        {
            "day" => "DAILY",
            "week" => "WEEKLY",
            "month" => "MONTHLY",
            "year" => "YEARLY",
            _ => null
        };

        if (frequency is null)
        {
            return null;
        }

        StringBuilder rule = new("FREQ=" + frequency);

        if (item.Every > 1)
        {
            rule.Append(CultureInfo.InvariantCulture, $";INTERVAL={item.Every}");
        }

        // il 29, 30 o 31 nei mesi che non l'hanno cade sull'ultimo giorno, come qui (e il 29 febbraio
        // negli anni non bisestili sul 28): l'ultimo dei giorni dal 28 a quello
        int day = item.Date.Day;

        if (frequency == "MONTHLY" && day > 28)
        {
            rule.Append(";BYMONTHDAY=").Append(string.Join(',', Enumerable.Range(28, day - 27))).Append(";BYSETPOS=-1");
        }
        else if (frequency == "YEARLY" && day > 28 && item.Date.Month == 2)
        {
            rule.Append(";BYMONTH=2;BYMONTHDAY=28,29;BYSETPOS=-1");
        }

        if (item.Until is { } until)
        {
            rule.Append(";UNTIL=").Append(item.Time is null ? Day(until) : Moment(until.ToDateTime(new TimeOnly(23, 59, 59))));
        }

        return rule.ToString();
    }

    private static string Day(DateOnly day) => day.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

    private static string Moment(DateTime at) => at.ToString("yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture);

    private static string Trigger(int minutes)
    {
        string sign = minutes < 0 ? "-" : string.Empty;
        int size = Math.Abs(minutes);
        return size % 1440 == 0 && size > 0
            ? string.Create(CultureInfo.InvariantCulture, $"{sign}P{size / 1440}D")
            : string.Create(CultureInfo.InvariantCulture, $"{sign}PT{size}M");
    }

    /// <summary>Il testo come lo vuole iCalendar: barre, punti e virgola, virgole e a capo protetti.</summary>
    public static string Escape(string text) =>
        text.Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace(";", "\\;", StringComparison.Ordinal)
            .Replace(",", "\\,", StringComparison.Ordinal)
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal)
            .Replace("\n", "\\n", StringComparison.Ordinal);

    /// <summary>Una riga del file, piegata a 75 byte come vuole lo standard, con CRLF.</summary>
    private static void Line(StringBuilder ics, string line)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(line);

        if (bytes.Length <= 75)
        {
            ics.Append(line).Append("\r\n");
            return;
        }

        // si piega fra un carattere e l'altro, mai a meta' di una lettera accentata
        StringBuilder part = new();
        int size = 0;
        int limit = 75;

        foreach (Rune rune in line.EnumerateRunes())
        {
            int width = rune.Utf8SequenceLength;

            if (size + width > limit)
            {
                ics.Append(part).Append("\r\n ");
                part.Clear();
                size = 0;
                limit = 74;
            }

            part.Append(rune.ToString());
            size += width;
        }

        ics.Append(part).Append("\r\n");
    }
}
