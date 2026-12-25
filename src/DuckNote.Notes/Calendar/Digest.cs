using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace DuckNote.Notes.Calendar;

/// <summary>Le sezioni del riepilogo, nell'ordine in cui si leggono.</summary>
public enum DigestKind
{
    Late,
    Today,
    Renewal,
    Intervention,
    Down,
    Stale,
    Unknown
}

/// <summary>
/// Una riga del riepilogo: cosa, perche' (il dettaglio), se e' nuova (non ancora letta), e dove
/// porta: <see cref="Target"/> (la voce, il foglio, l'host) ed <see cref="Extra"/> (il giorno).
/// <see cref="Key"/> la riconosce fra un riepilogo e l'altro: un host che si spegne di nuovo
/// dopo essersi riacceso e' un cambiamento nuovo, lo stesso spento no.
/// </summary>
public sealed record DigestRow(DigestKind Kind, string Key, string Title, string Detail, bool Fresh, string Target, string Extra = "");

/// <summary>Un host com'e' adesso nella pagina Rete: rango (0-1 acceso, 2 spento, 4 mai controllato) e l'ultima volta che ha risposto.</summary>
public sealed record DigestHost(string Host, string Label, int Rank, string LastSeen);

/// <summary>
/// Il riepilogo facoltativo: cosa chiede attenzione, da quello che DuckNote sa gia' (il
/// calendario, le ultime analisi e il monitoraggio). Non avvia controlli. Gli host solo fuori da
/// «Solo appunti»; e un host acceso visto l'ultima volta da piu' di un giorno e' un dato vecchio,
/// diverso da uno mai controllato.
/// </summary>
public static class Digest
{
    public const string SeenSalt = "ducknote-riepilogo-v1";

    public static string Title(DigestKind kind) => kind switch
    {
        DigestKind.Late => L.T("In ritardo"),
        DigestKind.Today => L.T("Oggi"),
        DigestKind.Renewal => L.T("Rinnovi"),
        DigestKind.Intervention => L.T("Interventi aperti"),
        DigestKind.Down => L.T("Spenti"),
        DigestKind.Stale => L.T("Dato vecchio"),
        _ => L.T("Stato sconosciuto")
    };

    public static List<DigestRow> Build(Agenda agenda, IEnumerable<DigestHost> hosts, DateTime now, bool network, Func<string, bool> seen, Func<string, bool> later)
    {
        ArgumentNullException.ThrowIfNull(agenda);
        DateOnly today = DateOnly.FromDateTime(now);
        AgendaSummary summary = agenda.Summary(now);
        List<DigestRow> rows = [];

        void Add(DigestKind kind, string key, string title, string detail, string target, string extra = "")
        {
            if (!later(key))
            {
                rows.Add(new DigestRow(kind, key, title, detail, !seen(key), target, extra));
            }
        }

        // un intervento aperto sta sotto «Interventi aperti», non anche fra le cose in ritardo
        static bool IsIntervention(AgendaItem item) => item.Sheet.Length > 0 && !item.Row;

        foreach (Occurrence late in summary.Overdue.Where(occurrence => !IsIntervention(occurrence.Item)).OrderBy(occurrence => occurrence.Date))
        {
            Add(DigestKind.Late, "late:" + late.Key, Named(late.Item.Title), L.F($"{AgendaKinds.Label(late.Item.Kind)} · dal {Day(late.End)}"), late.Item.Id, Agenda.Iso(late.Date));
        }

        foreach (Occurrence now1 in summary.Today.Where(occurrence => !occurrence.Item.Certificate && !IsIntervention(occurrence.Item)))
        {
            string when = now1.Age > 0 ? AgendaText.Age(now1)
                : now1.Item.Days > 1 ? L.F($"fino al {Day(now1.End)}")
                : now1.Item.Time is { } time ? L.F($"alle {time:HH\\:mm}") : L.T("tutto il giorno");
            Add(DigestKind.Today, "today:" + now1.Key, Named(now1.Item.Title), $"{AgendaKinds.Label(now1.Item.Kind)} · {when}", now1.Item.Id, Agenda.Iso(now1.Date));
        }

        foreach (Occurrence going in summary.Ongoing.Where(occurrence => !IsIntervention(occurrence.Item)))
        {
            Add(DigestKind.Today, "today:" + going.Key, Named(going.Item.Title), L.F($"{AgendaKinds.Label(going.Item.Kind)} · in corso, fino al {Day(going.End)}"), going.Item.Id, Agenda.Iso(going.Date));
        }

        foreach (Occurrence renewal in summary.Certificates.Where(occurrence => occurrence.Date <= today.AddDays(30)).OrderBy(occurrence => occurrence.Date))
        {
            int days = renewal.Date.DayNumber - today.DayNumber;
            Add(DigestKind.Renewal, "cert:" + renewal.Key, renewal.Item.Title, days == 0 ? L.T("scade oggi") : days == 1 ? L.T("scade domani") : L.F($"scade fra {days} giorni, il {Day(renewal.Date)}"), renewal.Item.Id, Agenda.Iso(renewal.Date));
        }

        foreach (AgendaItem item in agenda.Items.Where(item => item is { Sheet.Length: > 0, Row: false }))
        {
            if (Intervention.Pending(item, today) is { } open && open <= today)
            {
                Add(DigestKind.Intervention, "int:" + item.Id, Named(item.Title), L.F($"aperto dal {Day(item.Date)}: la pagina aspetta l'esito"), item.Sheet, item.Id);
            }
        }

        if (!network)
        {
            return rows;
        }

        List<DigestHost> all = [.. hosts];

        foreach (DigestHost host in all.Where(host => host.Rank == 2).OrderBy(host => host.Host, StringComparer.OrdinalIgnoreCase))
        {
            string detail = host.LastSeen.Length > 0 ? L.F($"spento · ha risposto l'ultima volta il {Stamp(host.LastSeen)}") : L.T("spento · non ha mai risposto");
            Add(DigestKind.Down, $"down:{host.Host}:{host.LastSeen}", Shown(host), detail, host.Host);
        }

        foreach (DigestHost host in all.Where(host => host.Rank <= 1 && Old(host.LastSeen, now)).OrderBy(host => host.Host, StringComparer.OrdinalIgnoreCase).Take(20))
        {
            Add(DigestKind.Stale, $"stale:{host.Host}:{host.LastSeen}", Shown(host), L.F($"acceso all'ultimo controllo, il {Stamp(host.LastSeen)}: da allora nessuno l'ha riguardato"), host.Host);
        }

        int unknown = all.Count(host => host.Rank >= 4);

        if (unknown > 0)
        {
            Add(DigestKind.Unknown, $"unknown:{unknown}", unknown == 1 ? L.T("1 host mai controllato") : L.F($"{unknown} host mai controllati"),
                L.T("stato sconosciuto: il riepilogo non li controlla, lo fa Rete quando lo chiedi"), string.Empty);
        }

        return rows;
    }

    /// <summary>La chiave di una riga com'e' salvata fra un riepilogo e l'altro: un'impronta, non il nome dell'host.</summary>
    public static string Mark(string key)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(SeenSalt + "\n" + key));
        return Convert.ToHexString(hash, 0, 12).ToLowerInvariant();
    }

    private static string Named(string title) => title.Length > 0 ? title : L.T("Senza titolo");

    private static string Shown(DigestHost host) => host.Label.Length > 0 && host.Label != host.Host ? $"{host.Label} ({host.Host})" : host.Host;

    private static string Day(DateOnly day) => day.ToString("dd/MM", CultureInfo.InvariantCulture);

    private static string Stamp(string lastSeen) =>
        DateTime.TryParseExact(lastSeen, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime at)
            ? L.F(CultureInfo.InvariantCulture, $"{at:dd/MM} alle {at:HH:mm}")
            : lastSeen;

    private static bool Old(string lastSeen, DateTime now) =>
        DateTime.TryParseExact(lastSeen, "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime at)
        && now - at > TimeSpan.FromHours(24);
}
