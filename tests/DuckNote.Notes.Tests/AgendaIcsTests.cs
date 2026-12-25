using System.Text;
using DuckNote.Notes.Calendar;

namespace DuckNote.Notes.Tests;

public sealed class AgendaIcsTests
{
    private static DateOnly D(string iso) => DateOnly.ParseExact(iso, "yyyy-MM-dd");

    private static readonly DateTime Now = new(2027, 4, 14, 8, 0, 0, DateTimeKind.Utc);

    private static Agenda Sample(out AgendaItem meeting, out AgendaItem renew)
    {
        Agenda agenda = new();
        meeting = new AgendaItem
        {
            Id = "e1a2b3c4d5e6",
            Kind = AgendaKinds.Event,
            Title = "Riunione con il fornitore, sede di prova",
            Date = D("2027-04-14"),
            Time = new TimeOnly(9, 30),
            Notes = "Portare il toner; chiedere il preventivo\nSecondo punto",
            Repeat = "week",
            Every = 2,
            Until = D("2027-06-30"),
            Remind = [15, 1440],
            Link = new AgendaLink(AgendaLink.HostKind, "nas.example.local", Name: "NAS")
        };
        meeting.Skip.Add(D("2027-04-28"));
        renew = new AgendaItem
        {
            Id = "e9f8e7d6c5b4",
            Kind = AgendaKinds.Deadline,
            Title = "Rinnovare il certificato di www.example.com",
            Date = D("2027-01-31"),
            Repeat = "month",
            Remind = [0]
        };
        agenda.Items.AddRange([meeting, renew]);
        return agenda;
    }

    [Fact]
    public void The_private_file_says_when_but_not_what()
    {
        string ics = AgendaIcs.Write(Sample(out _, out _), details: false, Now);

        Assert.StartsWith("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n", ics);
        Assert.EndsWith("END:VCALENDAR\r\n", ics);
        Assert.Contains("SUMMARY:Appuntamento\r\n", ics);
        Assert.Contains("SUMMARY:Scadenza\r\n", ics);
        Assert.DoesNotContain("fornitore", ics);
        Assert.DoesNotContain("example", ics);
        Assert.DoesNotContain("toner", ics);
        Assert.DoesNotContain("DESCRIPTION:Portare", ics);
        // le ore restano, senza fuso: alle 9:30 anche dopo il cambio d'ora
        Assert.Contains("DTSTART:20270414T093000\r\n", ics);
        Assert.Contains("DTEND:20270414T103000\r\n", ics);
    }

    [Fact]
    public void With_details_the_title_notes_and_link_travel_escaped()
    {
        string ics = AgendaIcs.Write(Sample(out _, out _), details: true, Now);
        string unfolded = ics.Replace("\r\n ", string.Empty, StringComparison.Ordinal);

        Assert.Contains("SUMMARY:Riunione con il fornitore\\, sede di prova\r\n", unfolded);
        Assert.Contains("DESCRIPTION:Portare il toner\\; chiedere il preventivo\\nSecondo punto\\n\\nHost: NAS (nas.example.local)\r\n", unfolded);
    }

    [Fact]
    public void Repeats_skips_and_reminders_become_rules()
    {
        string ics = AgendaIcs.Write(Sample(out _, out _), details: false, Now);

        Assert.Contains("RRULE:FREQ=WEEKLY;INTERVAL=2;UNTIL=20270630T235959\r\n", ics);
        Assert.Contains("EXDATE:20270428T093000\r\n", ics);
        Assert.Contains("TRIGGER:-P1D\r\n", ics);
        Assert.Contains("TRIGGER:-PT15M\r\n", ics);
        // il 31 di ogni mese: nei mesi corti l'ultimo giorno, come nell'app
        Assert.Contains("RRULE:FREQ=MONTHLY;BYMONTHDAY=28,29,30,31;BYSETPOS=-1\r\n", ics);
        Assert.Contains("DTSTART;VALUE=DATE:20270131\r\n", ics);
        Assert.Contains("DTEND;VALUE=DATE:20270201\r\n", ics);
        // tutto il giorno: il promemoria "il giorno stesso" suona alle 9
        Assert.Contains("TRIGGER:PT540M\r\n", ics);
    }

    [Fact]
    public void Long_lines_are_folded_at_75_bytes_without_breaking_letters()
    {
        Agenda agenda = new();
        agenda.Items.Add(new AgendaItem { Id = "e000000000001", Title = string.Concat(Enumerable.Repeat("Città più lunga è ", 12)), Date = D("2027-04-14") });

        string ics = AgendaIcs.Write(agenda, details: true, Now);

        foreach (string line in ics.Split("\r\n"))
        {
            Assert.True(Encoding.UTF8.GetByteCount(line) <= 75, line);
        }

        string unfolded = ics.Replace("\r\n ", string.Empty, StringComparison.Ordinal);
        Assert.Contains("SUMMARY:" + string.Concat(Enumerable.Repeat("Città più lunga è ", 12)).Trim() + "\r\n", unfolded);
    }

    [Fact]
    public void HolidaysAndTimesKeepTheirEnd()
    {
        Agenda agenda = new();
        agenda.Items.Add(new AgendaItem { Id = "e1", Kind = AgendaKinds.Leave, Title = "Mare", Date = new DateOnly(2027, 8, 2), End = new DateOnly(2027, 8, 15) });
        agenda.Items.Add(new AgendaItem { Id = "e2", Title = "Corso", Date = new DateOnly(2027, 9, 6), Time = new TimeOnly(9, 0), End = new DateOnly(2027, 9, 7), Ends = new TimeOnly(18, 0) });
        agenda.Items.Add(new AgendaItem { Id = "e3", Kind = AgendaKinds.Birthday, Title = "Anna", Date = new DateOnly(2027, 4, 20), Repeat = "year", Born = 1987 });
        string ics = AgendaIcs.Write(agenda, details: false, new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc));
        // DTEND e' il giorno dopo l'ultimo, come vuole lo standard
        Assert.Contains("DTSTART;VALUE=DATE:20270802\r\nDTEND;VALUE=DATE:20270816\r\nSUMMARY:Ferie", ics, StringComparison.Ordinal);
        Assert.Contains("DTSTART:20270906T090000\r\nDTEND:20270907T180000", ics, StringComparison.Ordinal);
        Assert.Contains("SUMMARY:Compleanno", ics, StringComparison.Ordinal);
        Assert.Contains("RRULE:FREQ=YEARLY", ics, StringComparison.Ordinal);
        // riservato: niente nomi ne' anni di nascita
        Assert.DoesNotContain("Anna", ics, StringComparison.Ordinal);
        Assert.DoesNotContain("1987", ics, StringComparison.Ordinal);
        Assert.Contains("Anno di nascita: 1987", AgendaIcs.Write(agenda, details: true, DateTime.UtcNow), StringComparison.Ordinal);
    }
}
