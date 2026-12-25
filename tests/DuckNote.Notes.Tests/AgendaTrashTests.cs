using System.Text;
using System.Text.Json.Nodes;
using DuckNote.Notes.Calendar;
using DuckNote.Notes.Library;

namespace DuckNote.Notes.Tests;

/// <summary>Il cestino del calendario, Annulla e l'importazione dei file .ics.</summary>
public sealed class AgendaTrashTests
{
    private static JsonObject Op(string json) => JsonNode.Parse(json)!.AsObject();

    private static Agenda With(params string[] ids)
    {
        Agenda agenda = new();

        foreach (string id in ids)
        {
            Assert.True(agenda.Apply(Op($$"""{"op":"put","item":{"id":"{{id}}","title":"Voce {{id}}","date":"2027-04-14","time":"09:30","notes":"Appunti"} }""")));
        }

        return agenda;
    }

    [Fact]
    public void A_deleted_entry_waits_in_the_trash_and_comes_back_as_it_was()
    {
        Agenda agenda = With("e1", "e2");
        Assert.True(agenda.Apply(Op("""{"op":"remove","id":"e1"}""")));
        Assert.False(agenda.Apply(Op("""{"op":"remove","id":"e1"}""")));

        // sta nel file della nota, e torna intera
        Agenda again = Agenda.Read(agenda.Write());
        Assert.Equal("e2", Assert.Single(again.Items).Id);
        Assert.Equal("Voce e1", Assert.Single(again.Trash).Item.Title);

        Assert.True(again.Apply(Op("""{"op":"restore","id":"e1"}""")));
        Assert.Empty(again.Trash);
        Assert.Equal(new TimeOnly(9, 30), again.Find("e1")!.Time);
        Assert.Equal("Appunti", again.Find("e1")!.Notes);
    }

    [Fact]
    public void The_trash_keeps_thirty_days_and_can_be_emptied()
    {
        string old = DateTime.UtcNow.AddDays(-31).ToString("o"), recent = DateTime.UtcNow.AddDays(-29).ToString("o");
        Agenda agenda = Agenda.Read(Encoding.UTF8.GetBytes($$"""
            {"v":1,"items":[{"id":"e3","title":"Viva","date":"2027-04-14"}],"trash":[
              {"id":"e1","title":"Vecchia","date":"2027-04-14","deleted":"{{old}}"},
              {"id":"e2","title":"Recente","date":"2027-04-14","deleted":"{{recent}}"},
              {"id":"e3","title":"Ripresa altrove","date":"2027-04-14","deleted":"{{recent}}"},
              {"id":"e4","title":"Senza quando","date":"2027-04-14"}]}
            """));
        Assert.Equal("e2", Assert.Single(agenda.Trash).Item.Id);
        Assert.Equal("Viva", agenda.Find("e3")!.Title);

        Assert.True(agenda.Apply(Op("""{"op":"forget"}""")));
        Assert.False(agenda.Apply(Op("""{"op":"forget"}""")));
        Assert.Empty(agenda.Trash);
    }

    [Fact]
    public void A_calendar_with_only_a_trash_is_still_written()
    {
        Agenda agenda = With("e1");
        agenda.Apply(Op("""{"op":"remove","id":"e1"}"""));
        Assert.NotNull(agenda.Write());
        agenda.Apply(Op("""{"op":"forget","id":"e1"}"""));
        Assert.Null(agenda.Write());
    }

    [Fact]
    public void Undo_takes_entries_back_to_how_they_were_without_filling_the_trash()
    {
        Agenda agenda = With("e1", "e2");
        agenda.Apply(Op("""{"op":"remove","id":"e1"}"""));
        Assert.True(agenda.Apply(Op("""{"op":"back","items":[{"id":"e1","item":{"id":"e1","title":"Di prima","date":"2027-04-15"}},{"id":"e2","item":null},{"id":"e9","item":null}]}""")));
        Assert.Equal("Di prima", Assert.Single(agenda.Items).Title);
        Assert.Empty(agenda.Trash);
    }

    [Fact]
    public void Two_computers_that_delete_different_entries_keep_both_in_the_trash()
    {
        byte[] common = With("e1", "e2", "e3").Write()!;
        Agenda one = Agenda.Read(common), two = Agenda.Read(common);
        one.Apply(Op("""{"op":"remove","id":"e1"}"""));
        two.Apply(Op("""{"op":"remove","id":"e2"}"""));

        Agenda merged = Agenda.Read(JsonMerge.Merge(common, one.Write(), two.Write()));
        Assert.Equal("e3", Assert.Single(merged.Items).Id);
        Assert.Equal(["e1", "e2"], merged.Trash.Select(entry => entry.Item.Id).Order());
    }

    // ------------------------------------------------------------------ .ics

    private static readonly TimeZoneInfo Here = TimeZoneInfo.CreateCustomTimeZone("prova", TimeSpan.FromHours(2), "prova", "prova");

    private static IcsReading Ics(string events) =>
        AgendaIcsReader.Read("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n" + events.ReplaceLineEndings("\r\n") + "\r\nEND:VCALENDAR\r\n", Here)!;

    [Fact]
    public void An_event_of_another_calendar_comes_in_with_its_hours_here()
    {
        AgendaItem item = Assert.Single(Ics("""
            BEGIN:VTIMEZONE
            TZID:Altrove
            BEGIN:STANDARD
            DTSTART:19700101T000000
            END:STANDARD
            END:VTIMEZONE
            BEGIN:VEVENT
            UID:abc-123@example.com
            DTSTART:20270414T073000Z
            DTEND:20270414T090000Z
            SUMMARY:Sostituzione firewall\, sede di pro
             va
            DESCRIPTION:Primo punto\nSecondo\; punto
            LOCATION:Sala server
            BEGIN:VALARM
            ACTION:DISPLAY
            DESCRIPTION:non è un appunto
            TRIGGER:-PT1H30M
            END:VALARM
            BEGIN:VALARM
            TRIGGER:PT5M
            END:VALARM
            END:VEVENT
            """).Items);
        Assert.Equal("Sostituzione firewall, sede di prova", item.Title);
        Assert.Equal((new DateOnly(2027, 4, 14), new TimeOnly(9, 30), new TimeOnly(11, 0)), (item.Date, item.Time!.Value, item.Ends!.Value));
        Assert.Equal(L.F($"Luogo: {"Sala server"}") + "\nPrimo punto\nSecondo; punto", item.Notes);
        Assert.Equal([90], item.Remind);
    }

    [Fact]
    public void Whole_days_end_on_their_last_day()
    {
        IcsReading read = Ics("""
            BEGIN:VEVENT
            UID:ferie
            DTSTART;VALUE=DATE:20270801
            DTEND;VALUE=DATE:20270815
            SUMMARY:Chiusura estiva
            END:VEVENT
            BEGIN:VEVENT
            UID:uno
            DTSTART;VALUE=DATE:20270601
            DTEND;VALUE=DATE:20270602
            SUMMARY:Un giorno
            END:VEVENT
            BEGIN:VEVENT
            UID:notte
            DTSTART:20270603T220000
            DTEND:20270604T000000
            SUMMARY:Fino a mezzanotte
            END:VEVENT
            """);
        Assert.Equal(["Un giorno", "Fino a mezzanotte", "Chiusura estiva"], read.Items.Select(item => item.Title));
        Assert.Null(read.Items[0].End);
        Assert.Null(read.Items[1].End);
        Assert.Equal(new DateOnly(2027, 8, 14), read.Items[2].End);
    }

    [Fact]
    public void Repetitions_stay_repetitions()
    {
        IcsReading read = Ics("""
            BEGIN:VEVENT
            UID:settimanale
            DTSTART:20270412T100000
            RRULE:FREQ=WEEKLY;BYDAY=MO,WE;COUNT=5
            EXDATE:20270419T100000
            SUMMARY:Due giorni a settimana
            END:VEVENT
            BEGIN:VEVENT
            UID:mese
            DTSTART;VALUE=DATE:20270131
            RRULE:FREQ=MONTHLY;BYMONTHDAY=28,29,30,31;BYSETPOS=-1;UNTIL=20271231
            SUMMARY:Fine mese
            END:VEVENT
            BEGIN:VEVENT
            UID:martedi
            DTSTART;VALUE=DATE:20270413
            RRULE:FREQ=MONTHLY;BYDAY=2TU
            SUMMARY:Aggiornamenti
            END:VEVENT
            """);
        AgendaItem[] twice = [.. read.Items.Where(item => item.Title.StartsWith("Due", StringComparison.Ordinal))];
        DateOnly from = new(2027, 4, 1), to = new(2027, 12, 31);
        // cinque volte in tutto, meno quella tolta
        Assert.Equal(["2027-04-12", "2027-04-14", "2027-04-21", "2027-04-26"],
            twice.SelectMany(item => Agenda.Dates(item, from, to)).Order().Select(Agenda.Iso));

        AgendaItem month = read.Items.Single(item => item.Title == "Fine mese");
        Assert.Equal(("month", new DateOnly(2027, 12, 31)), (month.Repeat, month.Until!.Value));
        Assert.Equal(1, read.Simplified);
        Assert.Equal(string.Empty, read.Items.Single(item => item.Title == "Aggiornamenti").Repeat);
    }

    [Fact]
    public void One_moved_time_of_a_repetition_is_not_there_twice()
    {
        IcsReading read = Ics("""
            BEGIN:VEVENT
            UID:serie
            DTSTART:20270414T090000
            RRULE:FREQ=DAILY;COUNT=3
            SUMMARY:Controllo
            END:VEVENT
            BEGIN:VEVENT
            UID:serie
            RECURRENCE-ID:20270415T090000
            DTSTART:20270415T150000
            SUMMARY:Controllo, spostato
            END:VEVENT
            BEGIN:VEVENT
            UID:annullato
            STATUS:CANCELLED
            DTSTART:20270415T090000
            SUMMARY:Mai fatto
            END:VEVENT
            """);
        Assert.Equal(2, read.Items.Count);
        AgendaItem series = read.Items.Single(item => item.Repeat.Length > 0);
        Assert.Equal(["2027-04-14", "2027-04-16"], Agenda.Dates(series, new(2027, 4, 1), new(2027, 5, 1)).Select(Agenda.Iso));
    }

    [Fact]
    public void What_DuckNote_wrote_comes_back_the_same_and_twice_is_once()
    {
        Agenda agenda = With("e1a2b3c4d5");
        agenda.Apply(Op("""{"op":"put","item":{"id":"e2a2b3c4d5","kind":"leave","title":"Ferie, d'estate","date":"2027-08-02","end":"2027-08-13","remind":[1440]}}"""));
        agenda.Apply(Op("""{"op":"put","item":{"id":"e3a2b3c4d5","kind":"todo","title":"Copie","date":"2027-04-30","repeat":"month","every":2,"until":"2027-12-31","remind":[0,30]}}"""));
        IcsReading read = AgendaIcsReader.Read(AgendaIcs.Write(agenda, details: true, DateTime.UtcNow))!;

        Assert.Equal((3, 0, 0), (read.Items.Count, read.Simplified, read.Unread));

        foreach (AgendaItem item in read.Items)
        {
            AgendaItem before = agenda.Find(item.Id)!;
            Assert.Equal((before.Kind, before.Title, before.Date, before.Time, before.End, before.Repeat, before.Every, before.Until, before.Notes),
                (item.Kind, item.Title, item.Date, item.Time, item.End, item.Repeat, item.Every, item.Until, item.Notes));
            Assert.Equal(before.Remind, item.Remind);
        }

        // importate dove ci sono gia': non cambia niente; in un calendario vuoto entrano tutte
        JsonObject import = new() { ["op"] = "import", ["items"] = JsonNode.Parse(read.Json("x.ics"))!["items"]!.DeepClone() };
        Assert.False(agenda.Apply(import));
        Agenda empty = new();
        Assert.True(empty.Apply(import));
        Assert.Equal(3, empty.Items.Count);
    }

    [Fact]
    public void The_days_of_a_repetition_written_in_another_time_zone_are_the_days_here()
    {
        IcsReading read = Ics("""
            BEGIN:VEVENT
            UID:sera
            DTSTART;TZID=America/Los_Angeles:20270412T200000
            RRULE:FREQ=WEEKLY;BYDAY=MO,WE
            SUMMARY:Lunedì e mercoledì sera
            END:VEVENT
            BEGIN:VEVENT
            UID:mese
            DTSTART;TZID=America/Los_Angeles:20270412T200000
            RRULE:FREQ=MONTHLY;BYMONTHDAY=12
            SUMMARY:Il 12
            END:VEVENT
            BEGIN:VEVENT
            UID:fine
            DTSTART;TZID=America/Los_Angeles:20270430T200000
            RRULE:FREQ=MONTHLY;BYMONTHDAY=30
            SUMMARY:Il 30
            END:VEVENT
            """);

        // là il lunedì alle 20, qui il martedì alle 5
        AgendaItem[] evenings = [.. read.Items.Where(item => item.Title.StartsWith("Lun", StringComparison.Ordinal))];
        Assert.Equal([DayOfWeek.Tuesday, DayOfWeek.Thursday], evenings.Select(item => item.Date.DayOfWeek));
        Assert.All(evenings, item => Assert.Equal(("week", new TimeOnly(5, 0)), (item.Repeat, item.Time!.Value)));
        AgendaItem month = read.Items.Single(item => item.Title == "Il 12");
        Assert.Equal(("month", 13), (month.Repeat, month.Date.Day));

        // il 30 di là è l'1 di qui, ma non tutti i mesi: entra la prima volta e lo si dice
        Assert.Equal(string.Empty, read.Items.Single(item => item.Title == "Il 30").Repeat);
        Assert.Equal(1, read.Simplified);
    }

    [Fact]
    public void Scattered_days_and_different_events_with_the_same_code_all_come_in()
    {
        IcsReading read = Ics("""
            BEGIN:VEVENT
            UID:turni
            DTSTART:20270414T090000
            DTEND:20270414T100000
            RDATE:20270420T090000,20270503T090000
            SUMMARY:Turno
            END:VEVENT
            BEGIN:VEVENT
            UID:0
            DTSTART:20270601T090000
            SUMMARY:Uno
            END:VEVENT
            BEGIN:VEVENT
            UID:0
            DTSTART:20270602T090000
            SUMMARY:Due
            END:VEVENT
            BEGIN:VEVENT
            UID:corretta
            SEQUENCE:0
            DTSTART:20270701T090000
            SUMMARY:Prima
            END:VEVENT
            BEGIN:VEVENT
            UID:corretta
            SEQUENCE:1
            DTSTART:20270702T090000
            SUMMARY:Dopo
            END:VEVENT
            """);
        Assert.Equal(["Turno 2027-04-14", "Turno 2027-04-20", "Turno 2027-05-03", "Uno 2027-06-01", "Due 2027-06-02", "Dopo 2027-07-02"],
            read.Items.Select(item => $"{item.Title} {Agenda.Iso(item.Date)}"));
        Assert.Equal((0, 0, 0), (read.Simplified, read.Unread, read.Beyond));
    }

    [Theory]
    [InlineData("DTSTART;TZID=America/Los_Angeles:99991231T235900")]
    [InlineData("DTSTART:99991231T230000Z\nDURATION:P3000D")]
    [InlineData("DTSTART;VALUE=DATE:99991231\nRRULE:FREQ=WEEKLY;BYDAY=MO,WE;COUNT=40")]
    [InlineData("DTSTART:00010101T000000Z\nDTEND;VALUE=DATE:00010101")]
    public void An_event_at_the_edge_of_time_does_not_stop_the_others(string edge)
    {
        IcsReading read = Ics($"BEGIN:VEVENT\nUID:confine\n{edge}\nSUMMARY:Confine\nEND:VEVENT\nBEGIN:VEVENT\nUID:buona\nDTSTART:20270414T090000\nSUMMARY:Buona\nEND:VEVENT");
        Assert.Contains(read.Items, item => item.Title == "Buona");
    }

    [Fact]
    public void What_does_not_fit_in_the_calendar_is_counted()
    {
        IcsReading read = Ics(string.Join("\n", Enumerable.Range(0, Agenda.MostItems + 7).Select(n => $"BEGIN:VEVENT\nUID:u{n}\nDTSTART:20270414T090000\nSUMMARY:{n}\nEND:VEVENT")));
        Assert.Equal((Agenda.MostItems, 7), (read.Items.Count, read.Beyond));
        Assert.Contains("\"beyond\":7", read.Json("x.ics"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("non è un calendario")]
    public void Another_file_is_not_a_calendar(string text) => Assert.Null(AgendaIcsReader.Read(text));

    [Fact]
    public void Broken_files_do_not_stop_the_reading()
    {
        IcsReading read = Ics("""
            BEGIN:VEVENT
            SUMMARY:Senza giorno
            END:VEVENT
            :riga rovinata
            DTSTART
            BEGIN:VEVENT
            UID:buono
            DTSTART;TZID="Fuso:inventato":20270414T093000
            DURATION:PT45M
            RRULE:FREQ=WEEKLY;INTERVAL=99999999999
            SUMMARY:Questo sì
            BEGIN:VALARM
            TRIGGER:P99999999999999999999D
            END:VALARM
            END:VEVENT
            BEGIN:VEVENT
            """);
        AgendaItem item = Assert.Single(read.Items);
        Assert.Equal((new TimeOnly(9, 30), new TimeOnly(10, 15)), (item.Time!.Value, item.Ends!.Value));
        // quella senza giorno, e l'ultima, tagliata a metà
        Assert.Equal(2, read.Unread);
    }
}
