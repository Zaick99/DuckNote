using System.Globalization;

namespace DuckNote.Notes.Scanning;

/// <summary>Un momento nella storia di un host: quando, e che cosa e' successo.</summary>
/// <param name="What">"up", "down", "mac" (la scheda di rete e' un'altra) o "ip" (il nome porta altrove).</param>
/// <param name="Value">Per mac e ip, il valore nuovo.</param>
public sealed record HostMoment(DateTime When, string What, string Value = "")
{
    public const string Up = "up";
    public const string Down = "down";
    public const string Mac = "mac";
    public const string Ip = "ip";
}

/// <summary>
/// La storia di un host: da quando e' acceso o spento, le ultime cadute, la scheda di rete che
/// cambia. Si segnano solo i cambi, mai ogni controllo, quindi un host tranquillo pesa una riga.
/// Sta con l'ultima scansione, nel suo stesso posto (dentro la cassaforte, se c'e'): e' una
/// stringa, un momento per pezzo ("2026-05-04 03:12 down"), ora locale.
/// </summary>
public static class HostStory
{
    /// <summary>Quanti momenti si tengono per host: gli ultimi.</summary>
    public const int Most = 40;

    private const string Stamp = "yyyy-MM-dd HH:mm";

    public static IReadOnlyList<HostMoment> Read(string story)
    {
        List<HostMoment> moments = [];

        foreach (string piece in story.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            if (piece.Length > Stamp.Length + 1
                && DateTime.TryParseExact(piece[..Stamp.Length], Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime when))
            {
                string[] said = piece[(Stamp.Length + 1)..].Split(' ', 2);
                moments.Add(new HostMoment(when, said[0], said.Length > 1 ? said[1] : string.Empty));
            }
        }

        return moments;
    }

    /// <summary>La storia con un controllo in piu': cambia solo se l'host e' cambiato.</summary>
    /// <param name="up">null: il controllo non e' riuscito, dello stato non si sa niente.</param>
    public static string Add(string story, DateTime now, bool? up, string mac = "", string ip = "")
    {
        List<HostMoment> moments = [.. Read(story)];
        int before = moments.Count;

        if (up is { } alive && StateOf(moments) != alive)
        {
            moments.Add(new HostMoment(now, alive ? HostMoment.Up : HostMoment.Down));
        }

        Note(HostMoment.Mac, mac);
        Note(HostMoment.Ip, ip);

        return moments.Count == before ? story : Write(moments);

        void Note(string what, string value)
        {
            // separatori e spazi non stanno in un MAC ne' in un indirizzo: chi li manda mente
            if (value.Length is 0 or > 60 || value.AsSpan().ContainsAny(" ;\n\r"))
            {
                return;
            }

            if (moments.FindLast(moment => moment.What == what) is not { } last || !last.Value.Equals(value, StringComparison.OrdinalIgnoreCase))
            {
                moments.Add(new HostMoment(now, what, value));
            }
        }
    }

    private static string Write(List<HostMoment> moments)
    {
        // oltre il limite se ne vanno i piu' vecchi, ma l'ultimo valore di ogni cosa resta: serve
        // a riconoscere il prossimo cambio
        while (moments.Count > Most)
        {
            int old = moments.FindIndex(moment => moments.FindLastIndex(other => Same(other, moment)) != moments.IndexOf(moment));
            moments.RemoveAt(old < 0 ? 0 : old);
        }

        return string.Join(';', moments.Select(moment =>
            moment.When.ToString(Stamp, CultureInfo.InvariantCulture) + " " + moment.What + (moment.Value.Length > 0 ? " " + moment.Value : string.Empty)));

        static bool Same(HostMoment one, HostMoment other) =>
            one.What == other.What || (one.What is HostMoment.Up or HostMoment.Down && other.What is HostMoment.Up or HostMoment.Down);
    }

    private static bool? StateOf(IReadOnlyList<HostMoment> moments) =>
        moments.LastOrDefault(moment => moment.What is HostMoment.Up or HostMoment.Down) is { } last ? last.What == HostMoment.Up : null;

    /// <summary>Da quando l'host e' nello stato di adesso; null se non si sa.</summary>
    public static DateTime? Since(string story, bool up) =>
        Read(story).LastOrDefault(moment => moment.What is HostMoment.Up or HostMoment.Down) is { } last && (last.What == HostMoment.Up) == up ? last.When : null;

    /// <summary>Quante volte e' caduto (era acceso, si e' spento) da un certo momento in qua.</summary>
    public static int Falls(string story, DateTime from)
    {
        bool up = false;
        int falls = 0;

        foreach (HostMoment moment in Read(story))
        {
            if (moment.What == HostMoment.Up)
            {
                up = true;
            }
            else if (moment.What == HostMoment.Down)
            {
                falls += up && moment.When >= from ? 1 : 0;
                up = false;
            }
        }

        return falls;
    }

    /// <summary>
    /// La storia in righe per la scheda dell'host, dalla piu' recente: quando, e che cosa. Il primo
    /// MAC e il primo indirizzo conosciuti non sono un cambio e non si mostrano.
    /// </summary>
    public static IReadOnlyList<(string When, string What)> Tell(string story, DateTime now, int most = 6)
    {
        IReadOnlyList<HostMoment> moments = Read(story);
        List<(string, string)> lines = [];

        for (int i = moments.Count - 1; i >= 0 && lines.Count < most; i--)
        {
            HostMoment moment = moments[i];

            if (moment.What is HostMoment.Mac or HostMoment.Ip && !moments.Take(i).Any(earlier => earlier.What == moment.What))
            {
                continue;
            }

            string? what = moment.What switch
            {
                HostMoment.Up => L.In("storia", "Acceso"),
                HostMoment.Down => L.In("storia", "Spento"),
                HostMoment.Mac => L.F($"Un'altra scheda di rete: {moment.Value}"),
                HostMoment.Ip => L.F($"Indirizzo nuovo: {moment.Value}"),
                _ => null
            };

            if (what is not null)
            {
                lines.Add((Moment(moment.When, now), what));
            }
        }

        return lines;
    }

    /// <summary>In una riga, per la scheda e per un foglio d'intervento: "Spento da 5 h (03:12) · 3 cadute in 30 giorni".</summary>
    public static string Summary(string story, bool up, DateTime now)
    {
        if (Since(story, up) is not { } since)
        {
            return string.Empty;
        }

        string text = up ? L.F($"Acceso da {Span(now - since)} ({Moment(since, now)})") : L.F($"Spento da {Span(now - since)} ({Moment(since, now)})");
        int falls = Falls(story, now.AddDays(-30));
        return falls switch
        {
            0 => text,
            1 => text + " · " + L.T("1 caduta in 30 giorni"),
            _ => text + " · " + L.F($"{falls} cadute in 30 giorni")
        };
    }

    /// <summary>Quanto tempo, corto: "4 min", "5 h", "3 g".</summary>
    public static string Span(TimeSpan time) =>
        time.TotalMinutes < 1 ? L.T("poco")
        : time.TotalMinutes < 60 ? L.F($"{(int)time.TotalMinutes} min")
        : time.TotalHours < 48 ? L.F($"{(int)time.TotalHours} h")
        : L.F($"{(int)time.TotalDays} g");

    /// <summary>Il giorno e basta, per una colonna stretta: l'ora se e' oggi, "ieri", "24 dic".</summary>
    public static string Day(DateTime when, DateTime now) => (now.Date - when.Date).Days switch
    {
        0 => L.Clock(when),
        1 => L.T("ieri"),
        < 300 and > 1 => when.ToString("d MMM", CultureInfo.CurrentCulture),
        _ => when.ToString("d", CultureInfo.CurrentCulture)
    };

    /// <summary>Quando, per la scheda: l'ora se e' oggi, "ieri, 18:20", altrimenti il giorno.</summary>
    public static string Moment(DateTime when, DateTime now)
    {
        string hour = L.Clock(when);

        return (now.Date - when.Date).Days switch
        {
            0 => hour,
            1 => L.F($"ieri, {hour}"),
            < 300 and > 1 => string.Create(CultureInfo.CurrentCulture, $"{when.ToString("d MMM", CultureInfo.CurrentCulture)}, {hour}"),
            _ => when.ToString("d", CultureInfo.CurrentCulture)
        };
    }
}
