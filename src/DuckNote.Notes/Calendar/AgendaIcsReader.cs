using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace DuckNote.Notes.Calendar;

/// <summary>Quello che si e' letto da un file .ics: le voci, e quello che non si e' potuto portare uguale.</summary>
/// <param name="Items">Le voci, nell'ordine dei giorni.</param>
/// <param name="Simplified">Voci con una ripetizione che DuckNote non ha (il secondo martedi' del mese): entra la prima volta.</param>
/// <param name="Unread">Voci senza un giorno valido.</param>
/// <param name="Beyond">Voci oltre quelle che un calendario di DuckNote tiene.</param>
public sealed record IcsReading(IReadOnlyList<AgendaItem> Items, int Simplified, int Unread, int Beyond = 0)
{
    /// <summary>La lettura per la pagina, che mostra cosa sta per entrare e chiede.</summary>
    public string Json(string file) => new JsonObject
    {
        ["file"] = file,
        ["items"] = new JsonArray([.. Items.Select(item => (JsonNode)Agenda.WriteItem(item))]),
        ["simplified"] = Simplified,
        ["unread"] = Unread,
        ["beyond"] = Beyond
    }.ToJsonString();
}

/// <summary>
/// Le voci di un file iCalendar (.ics) di un altro calendario. Le ore con un fuso diventano quelle
/// di qui; le ripetizioni per giorni, settimane, mesi e anni restano tali (piu' giorni della
/// settimana: una voce per giorno); COUNT diventa l'ultimo giorno. L'id viene dall'UID: lo stesso
/// file importato due volte non raddoppia niente.
/// </summary>
public static class AgendaIcsReader
{
    /// <summary>Il file piu' grande che si legge.</summary>
    public const long MostBytes = 16L * 1024 * 1024;

    private const int MostEvents = Agenda.MostItems;

    /// <summary>Quanti giorni sparsi (RDATE) si prendono di una voce.</summary>
    private const int MostExtras = 366;

    private sealed record Property(string Name, IReadOnlyDictionary<string, string> Parameters, string Value);

    /// <summary>Un giorno (e un'ora) di qui, e il giorno com'era scritto nel fuso di la'.</summary>
    private sealed record Moment(DateOnly Day, TimeOnly? Time, DateOnly Written);

    /// <summary>Le voci di un file; null se non e' un calendario (o e' piu' grande di <see cref="MostBytes"/>).</summary>
    public static IcsReading? Open(string path) =>
        new FileInfo(path).Length > MostBytes ? null : Read(File.ReadAllText(path));

    /// <summary>null se il testo non e' un calendario.</summary>
    public static IcsReading? Read(string text, TimeZoneInfo? here = null)
    {
        ArgumentNullException.ThrowIfNull(text);

        if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        here ??= TimeZoneInfo.Local;
        Dictionary<string, AgendaItem> items = new(StringComparer.Ordinal);
        List<(string Uid, DateOnly Day)> moved = [];
        Dictionary<string, List<string>> born = new(StringComparer.Ordinal);
        Dictionary<string, (string Start, string Title, int Edition)> seen = new(StringComparer.Ordinal);
        int simplified = 0;
        int unread = 0;
        int events = 0;
        List<Property>? current = null;
        List<Property>? alarm = null;
        List<List<Property>> alarms = [];
        int depth = 0;
        string inside = string.Empty;

        foreach (Property property in Lines(text).Select(Parse).OfType<Property>())
        {
            if (property.Name == "BEGIN")
            {
                string what = property.Value.Trim().ToUpperInvariant();

                if (current is null && what is "VEVENT" or "VTODO")
                {
                    current = [];
                    alarms = [];
                    inside = what;
                    depth = 0;
                }
                else if (current is not null)
                {
                    depth++;
                    alarm = what == "VALARM" ? [] : null;
                }

                continue;
            }

            if (property.Name == "END")
            {
                if (current is null)
                {
                    continue;
                }

                if (depth > 0)
                {
                    depth--;

                    if (alarm is not null)
                    {
                        alarms.Add(alarm);
                        alarm = null;
                    }

                    continue;
                }

                if (events++ < MostEvents)
                {
                    try
                    {
                        Close(current, alarms, inside == "VTODO");
                    }
                    catch (ArgumentOutOfRangeException)
                    {
                        // un giorno ai confini del calendario (l'anno 9999): quella voce non si legge, le altre si'
                        unread++;
                    }
                }

                current = null;
                continue;
            }

            if (alarm is not null)
            {
                alarm.Add(property);
            }
            else if (depth == 0)
            {
                current?.Add(property);
            }
        }

        // una volta spostata di una ripetizione e' una voce sua: nella ripetizione quel giorno non c'e'
        foreach ((string uid, DateOnly day) in moved)
        {
            foreach (string id in born.GetValueOrDefault(uid) ?? [])
            {
                if (items[id].Repeat.Length > 0 && day >= items[id].Date)
                {
                    items[id].Skip.Add(day);
                }
            }
        }

        AgendaItem[] all = [.. items.Values.OrderBy(item => item.Date).ThenBy(item => item.Time)];
        return new IcsReading([.. all.Take(MostEvents)], simplified, unread, Math.Max(0, events - MostEvents) + Math.Max(0, all.Length - MostEvents));

        void Close(List<Property> written, List<List<Property>> bells, bool todo)
        {
            if (Value(written, "STATUS").Equals("CANCELLED", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            Property? starts = Of(written, "DTSTART") ?? (todo ? Of(written, "DUE") : null);

            if (starts is null || When(starts, here) is not { } start)
            {
                unread++;
                return;
            }

            string uid = Value(written, "UID");
            string title = Unescape(Value(written, "SUMMARY")).Trim();
            string again = Of(written, "RECURRENCE-ID") is { } recurrence && When(recurrence, here) is { } original ? Agenda.Iso(original.Day) : string.Empty;
            string key = uid.Length > 0 ? uid : $"{title}|{starts.Value}";

            if (again.Length > 0)
            {
                moved.Add((key, When(Of(written, "RECURRENCE-ID")!, here)!.Day));
            }
            else
            {
                int edition = int.TryParse(Value(written, "SEQUENCE"), NumberStyles.None, CultureInfo.InvariantCulture, out int sequence) ? sequence : 0;

                if (seen.TryGetValue(key, out (string Start, string Title, int Edition) before))
                {
                    if (edition < before.Edition)
                    {
                        return;
                    }

                    if (edition == before.Edition && (before.Start != starts.Value || before.Title != title))
                    {
                        // due voci diverse con lo stesso UID (certi programmi lo fanno): restano due
                        key = $"{key}|{starts.Value}|{title}";
                    }
                    else
                    {
                        // la stessa voce, piu' nuova: prende il posto di quella
                        (born.GetValueOrDefault(key) ?? []).ForEach(id => items.Remove(id));
                        born.Remove(key);
                    }
                }

                seen[key] = (starts.Value, title, edition);
            }

            JsonObject item = new()
            {
                ["kind"] = KindOf(written, todo),
                ["title"] = title,
                ["date"] = Agenda.Iso(start.Day),
                ["notes"] = Notes(written)
            };

            if (start.Time is { } time)
            {
                item["time"] = Clock(time);
            }

            if (EndOf(written, start, here) is { } end)
            {
                if (end.Day > start.Day)
                {
                    item["end"] = Agenda.Iso(end.Day);
                }

                if (end.Time is { } ends)
                {
                    item["to"] = Clock(ends);
                }
            }

            item["remind"] = new JsonArray([.. bells.Select(bell => Before(bell, start, here)).OfType<int>().Distinct().Select(minutes => (JsonNode)minutes)]);

            if (todo && (Value(written, "STATUS").Equals("COMPLETED", StringComparison.OrdinalIgnoreCase) || Of(written, "COMPLETED") is not null))
            {
                item["done"] = new JsonArray(Agenda.Iso(start.Day));
            }

            IReadOnlyList<DateOnly> firsts = [start.Day];

            if (again.Length == 0 && Of(written, "RRULE") is { } rule)
            {
                if (Rule(rule.Value, start, here) is { } repeat)
                {
                    item["repeat"] = repeat.Every.Repeat;
                    item["every"] = repeat.Every.Count;

                    if (repeat.Until is { } until)
                    {
                        item["until"] = Agenda.Iso(until);
                    }

                    item["skip"] = new JsonArray([.. written.Where(one => one.Name == "EXDATE")
                        .SelectMany(one => one.Value.Split(',').Select(day => When(one with { Value = day }, here)?.Day))
                        .OfType<DateOnly>().Distinct().Select(day => (JsonNode)Agenda.Iso(day))]);
                    firsts = repeat.Firsts;
                }
                else
                {
                    simplified++;
                }
            }

            foreach (DateOnly first in firsts)
            {
                JsonObject one = (JsonObject)item.DeepClone();
                Enter(one, first, IdOf(key, again, first.DayNumber - start.Day.DayNumber));
            }

            if (again.Length > 0)
            {
                return;
            }

            // i giorni sparsi (RDATE), oltre a quelli della ripetizione: una voce per giorno
            Moment[] extras = [.. written.Where(one => one.Name == "RDATE")
                .SelectMany(one => one.Value.Split(',').Select(day => When(one with { Value = day.Split('/')[0] }, here)))
                .OfType<Moment>().Where(extra => !firsts.Contains(extra.Day)).DistinctBy(extra => extra.Day)];
            simplified += extras.Length > MostExtras ? 1 : 0;

            foreach (Moment extra in extras.Take(MostExtras))
            {
                JsonObject one = (JsonObject)item.DeepClone();

                foreach (string name in (string[])["repeat", "every", "until", "skip", "done"])
                {
                    one.Remove(name);
                }

                Enter(one, extra.Day, IdOf(key, Agenda.Iso(extra.Day), 0));
            }

            void Enter(JsonObject one, DateOnly first, string id)
            {
                int days = first.DayNumber - start.Day.DayNumber;
                one["id"] = id;
                one["date"] = Agenda.Iso(first);

                if (days != 0 && Agenda.Day(one["end"]?.GetValue<string>() ?? string.Empty) is { } last)
                {
                    one["end"] = Agenda.Iso(last.AddDays(days));
                }

                if (Agenda.ReadItem(one) is { } read)
                {
                    items[read.Id] = read;

                    if (again.Length == 0)
                    {
                        if (!born.TryGetValue(key, out List<string>? same))
                        {
                            born[key] = same = [];
                        }

                        same.Add(read.Id);
                    }
                }
                else
                {
                    unread++;
                }
            }
        }
    }

    // ------------------------------------------------------------------ le righe

    /// <summary>Le righe del file, con quelle piegate rimesse insieme.</summary>
    private static IEnumerable<string> Lines(string text)
    {
        StringBuilder line = new();

        foreach (string raw in text.ReplaceLineEndings("\n").Split('\n'))
        {
            if (raw.Length > 0 && raw[0] is ' ' or '\t')
            {
                line.Append(raw, 1, raw.Length - 1);
                continue;
            }

            if (line.Length > 0)
            {
                yield return line.ToString();
                line.Clear();
            }

            line.Append(raw);
        }

        if (line.Length > 0)
        {
            yield return line.ToString();
        }
    }

    /// <summary>NOME;PARAMETRO=valore:testo (un valore fra virgolette puo' avere due punti dentro).</summary>
    private static Property? Parse(string line)
    {
        bool quoted = false;
        int colon = -1;

        for (int i = 0; i < line.Length && colon < 0; i++)
        {
            quoted ^= line[i] == '"';
            colon = line[i] == ':' && !quoted ? i : -1;
        }

        if (colon <= 0)
        {
            return null;
        }

        string[] head = line[..colon].Split(';');
        Dictionary<string, string> parameters = new(StringComparer.OrdinalIgnoreCase);

        foreach (string parameter in head.Skip(1))
        {
            int equal = parameter.IndexOf('=', StringComparison.Ordinal);

            if (equal > 0)
            {
                parameters[parameter[..equal]] = parameter[(equal + 1)..].Trim('"');
            }
        }

        return new Property(head[0].Trim().ToUpperInvariant(), parameters, line[(colon + 1)..]);
    }

    private static Property? Of(List<Property> written, string name) => written.Find(property => property.Name == name);

    private static string Value(List<Property> written, string name) => Of(written, name)?.Value.Trim() ?? string.Empty;

    private static string Unescape(string text)
    {
        StringBuilder plain = new(text.Length);

        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length)
            {
                i++;
                plain.Append(text[i] is 'n' or 'N' ? '\n' : text[i]);
            }
            else
            {
                plain.Append(text[i]);
            }
        }

        return plain.ToString();
    }

    // ------------------------------------------------------------------ i giorni e le ore

    private static Moment? When(Property property, TimeZoneInfo here)
    {
        string value = property.Value.Trim();

        if (value.Length == 8 && DateOnly.TryParseExact(value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateOnly day))
        {
            return new Moment(day, null, day);
        }

        bool utc = value.EndsWith('Z');

        if (!DateTime.TryParseExact(utc ? value[..^1] : value, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime at))
        {
            return null;
        }

        DateOnly there = DateOnly.FromDateTime(at);
        TimeZoneInfo? zone = utc ? TimeZoneInfo.Utc : null;

        if (zone is null && property.Parameters.TryGetValue("TZID", out string? name))
        {
            // un fuso che questo computer non conosce: l'ora resta quella scritta
            zone = TimeZoneInfo.TryFindSystemTimeZoneById(name, out TimeZoneInfo? found) ? found : null;
        }

        if (zone is not null)
        {
            try
            {
                at = TimeZoneInfo.ConvertTime(at, zone, here);
            }
            catch (ArgumentException)
            {
                // un'ora che quel giorno non esiste (il cambio d'ora): resta quella scritta
            }
        }

        return new Moment(DateOnly.FromDateTime(at), new TimeOnly(at.Hour, at.Minute), there);
    }

    /// <summary>L'ultimo giorno (compreso) e l'ora in cui finisce.</summary>
    private static Moment? EndOf(List<Property> written, Moment start, TimeZoneInfo here)
    {
        Moment? end = (Of(written, "DTEND") ?? Of(written, "DUE")) is { } ends ? When(ends, here) : null;

        if (end is null && Of(written, "DURATION") is { } lasts && Span(lasts.Value) is { } span && span > TimeSpan.Zero)
        {
            DateTime at = start.Day.ToDateTime(start.Time ?? TimeOnly.MinValue) + span;
            end = new Moment(DateOnly.FromDateTime(at), start.Time is null ? null : TimeOnly.FromDateTime(at), DateOnly.FromDateTime(at));
        }

        if (end is null)
        {
            return null;
        }

        if (start.Time is null)
        {
            // i giorni interi finiscono il giorno dopo l'ultimo
            return end with { Day = end.Time is null ? end.Day.AddDays(-1) : end.Day, Time = null };
        }

        // a mezzanotte e' finito il giorno prima
        return end.Time == TimeOnly.MinValue && end.Day > start.Day ? end with { Day = end.Day.AddDays(-1), Time = new TimeOnly(23, 59) } : end;
    }

    /// <summary>Quanti minuti prima dell'inizio suona (per i giorni interi: prima delle 9); null se suona dopo.</summary>
    private static int? Before(List<Property> bell, Moment start, TimeZoneInfo here)
    {
        if (Of(bell, "TRIGGER") is not { } trigger)
        {
            return null;
        }

        DateTime anchor = start.Day.ToDateTime(start.Time ?? Agenda.AllDayAt);
        DateTime at;

        if (Span(trigger.Value) is { } span)
        {
            at = start.Day.ToDateTime(start.Time ?? TimeOnly.MinValue) + span;
        }
        else if (When(trigger, here) is { Time: { } hour } fixedAt)
        {
            at = fixedAt.Day.ToDateTime(hour);
        }
        else
        {
            return null;
        }

        double minutes = Math.Round((anchor - at).TotalMinutes);
        return minutes is >= 0 and <= 525600 ? (int)minutes : null;
    }

    /// <summary>-P1DT2H30M, PT15M, P2W.</summary>
    private static TimeSpan? Span(string text)
    {
        text = text.Trim().ToUpperInvariant();
        int sign = text.StartsWith('-') ? -1 : 1;
        text = text.TrimStart('+', '-');

        if (!text.StartsWith('P'))
        {
            return null;
        }

        double minutes = 0;
        int number = -1;

        foreach (char c in text.AsSpan(1))
        {
            if (char.IsAsciiDigit(c))
            {
                number = Math.Min(((number < 0 ? 0 : number) * 10) + (c - '0'), 10_000_000);
                continue;
            }

            if (c == 'T')
            {
                continue;
            }

            if (number < 0)
            {
                return null;
            }

            minutes += number * c switch { 'W' => 10080d, 'D' => 1440d, 'H' => 60d, 'M' => 1d, 'S' => 1 / 60d, _ => 0d };
            number = -1;
        }

        return TimeSpan.FromMinutes(Math.Clamp(sign * minutes, -5_000_000, 5_000_000));
    }

    private static string Clock(TimeOnly time) => time.ToString("HH:mm", CultureInfo.InvariantCulture);

    // ------------------------------------------------------------------ le ripetizioni

    private sealed record Repetition((string Repeat, int Count) Every, DateOnly? Until, IReadOnlyList<DateOnly> Firsts);

    /// <summary>
    /// La ripetizione com'e' qui; null se DuckNote non ce l'ha. I giorni della regola sono quelli
    /// del fuso di la': il lunedi' alle 20 di Los Angeles qui e' il martedi' mattina.
    /// </summary>
    private static Repetition? Rule(string text, Moment first, TimeZoneInfo here)
    {
        DateOnly start = first.Day;
        DateOnly there = first.Written;
        Dictionary<string, string> parts = new(StringComparer.OrdinalIgnoreCase);

        foreach (string part in text.Split(';'))
        {
            int equal = part.IndexOf('=', StringComparison.Ordinal);

            if (equal > 0)
            {
                parts[part[..equal].Trim()] = part[(equal + 1)..].Trim().ToUpperInvariant();
            }
        }

        string? repeat = parts.GetValueOrDefault("FREQ") switch { "DAILY" => "day", "WEEKLY" => "week", "MONTHLY" => "month", "YEARLY" => "year", _ => null };

        if (repeat is null)
        {
            return null;
        }

        int every = int.TryParse(parts.GetValueOrDefault("INTERVAL"), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : 1;
        List<DateOnly> firsts = [start];

        // il 31 di la' che qui e' l'1: non e' lo stesso giorno di ogni mese
        bool turns = repeat is "month" or "year" && start != there && (start.Month != there.Month || Math.Max(start.Day, there.Day) > 28);

        if (every is < 1 or > 99 || turns || parts.Keys.Any(key => key.StartsWith("BY", StringComparison.OrdinalIgnoreCase) && !Same(key)))
        {
            return null;
        }

        DateOnly? until = parts.TryGetValue("UNTIL", out string? ends) ? When(new Property("UNTIL", new Dictionary<string, string>(), ends), here)?.Day : null;

        if (until is null && int.TryParse(parts.GetValueOrDefault("COUNT"), NumberStyles.None, CultureInfo.InvariantCulture, out int count) && count > 0)
        {
            // quante volte in tutto: qui si dice l'ultimo giorno
            AgendaItem all = new() { Id = "e", Date = start, Repeat = repeat, Every = every };
            until = firsts.Count == 1
                ? Agenda.Dates(all, start, DateOnly.FromDayNumber(Math.Min(start.DayNumber + 73000, DateOnly.MaxValue.DayNumber))).Take(count).LastOrDefault(start)
                : firsts.Order().SelectMany(day => Enumerable.Range(0, Math.Min(count, 5000)).Select(week => day.AddDays(week * 7 * every))).Order().Take(count).Last();
        }

        return new Repetition((repeat, every), until, [.. firsts.Where(day => until is null || day <= until)]);

        // le parti BY… che dicono quello che gia' dice il primo giorno (o i giorni della settimana)
        bool Same(string key)
        {
            string[] values = parts[key].Split(',');

            switch (key.ToUpperInvariant())
            {
                case "BYDAY" when repeat == "week" || (repeat == "day" && every == 1):
                {
                    string[] names = ["SU", "MO", "TU", "WE", "TH", "FR", "SA"];
                    int[] days = [.. values.Select(value => Array.IndexOf(names, value))];

                    // ogni due settimane, coi giorni prima del primo: qui non si puo' dire uguale
                    if (days.Contains(-1) || (every > 1 && days.Length > 1))
                    {
                        return false;
                    }

                    if (repeat == "day" && days.Length < 7)
                    {
                        repeat = "week";
                    }

                    if (repeat == "week")
                    {
                        firsts = [.. days.Distinct().Select(day => start.AddDays((day - (int)there.DayOfWeek + 7) % 7)).Order()];
                    }

                    return true;
                }

                case "BYMONTHDAY":
                    // l'ultimo giorno dei mesi corti, come lo scrive AgendaIcs
                    return values.Contains(there.Day.ToString(CultureInfo.InvariantCulture)) && (values.Length == 1 || parts.GetValueOrDefault("BYSETPOS") == "-1");
                case "BYSETPOS":
                    return parts.ContainsKey("BYMONTHDAY");
                case "BYMONTH":
                    return repeat == "year" && values is [var month] && month == there.Month.ToString(CultureInfo.InvariantCulture);
                default:
                    return false;
            }
        }
    }

    // ------------------------------------------------------------------ che cos'e'

    private static string KindOf(List<Property> written, bool todo)
    {
        string[] names = [.. Unescape(Value(written, "CATEGORIES")).Split(',').Select(name => name.Trim())];

        foreach (string kind in new[] { AgendaKinds.Todo, AgendaKinds.Deadline, AgendaKinds.Note, AgendaKinds.Leave, AgendaKinds.Birthday, AgendaKinds.Event })
        {
            // l'esportazione di DuckNote scrive il tipo nella lingua dell'app
            if (names.Contains(AgendaKinds.Label(kind), StringComparer.OrdinalIgnoreCase))
            {
                return kind;
            }
        }

        return todo ? AgendaKinds.Todo : AgendaKinds.Event;
    }

    private static string Notes(List<Property> written)
    {
        string notes = Unescape(Value(written, "DESCRIPTION")).Trim();
        string place = Unescape(Value(written, "LOCATION")).Trim();
        return place.Length == 0 ? notes : notes.Length == 0 ? L.F($"Luogo: {place}") : L.F($"Luogo: {place}") + "\n" + notes;
    }

    /// <summary>L'id dalla chiave dell'altro calendario: sempre lo stesso. Le voci uscite da DuckNote tengono il loro.</summary>
    private static string IdOf(string uid, string again, int days)
    {
        const string ours = "@ducknote";

        if (again.Length == 0 && days == 0 && uid.EndsWith(ours, StringComparison.Ordinal) && Agenda.IsId(uid[..^ours.Length]))
        {
            return uid[..^ours.Length];
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{uid}\n{again}\n{days}"));
        return "i" + Convert.ToHexStringLower(hash)[..16];
    }
}
