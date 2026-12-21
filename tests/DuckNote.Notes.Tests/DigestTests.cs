using DuckNote.Notes.Calendar;

namespace DuckNote.Notes.Tests;

public sealed class DigestTests
{
    private static readonly DateTime Now = new(2026, 12, 21, 10, 0, 0);

    private static Agenda Sample()
    {
        Agenda agenda = new();
        agenda.Items.Add(new AgendaItem { Id = "e1", Kind = AgendaKinds.Todo, Title = "Toner", Date = new DateOnly(2026, 12, 18) });
        agenda.Items.Add(new AgendaItem { Id = "e2", Kind = AgendaKinds.Event, Title = "Tecnico UPS", Date = new DateOnly(2026, 12, 21), Time = new TimeOnly(15, 30) });
        agenda.Items.Add(new AgendaItem { Id = "e3", Kind = AgendaKinds.Todo, Title = "Intervento su NAS", Date = new DateOnly(2026, 12, 20), Sheet = "s1" });
        agenda.Items.Add(new AgendaItem { Id = "e4", Kind = AgendaKinds.Todo, Title = "Dalla riga", Date = new DateOnly(2026, 12, 25), Sheet = "s2", Row = true });
        agenda.Learn([new CertificateSeen("nas.example.local", new DateOnly(2026, 12, 30))]);
        return agenda;
    }

    private static readonly DigestHost[] Hosts =
    [
        new("10.0.0.5", "nas", 2, "2026-12-20 22:10"),
        new("10.0.0.6", "", 2, ""),
        new("10.0.0.1", "router", 0, "2026-12-19 08:00"),
        new("10.0.0.2", "", 1, "2026-12-21 09:55"),
        new("10.0.0.7", "", 4, ""),
        new("10.0.0.8", "", 4, "")
    ];

    [Fact]
    public void It_says_what_needs_attention_from_what_is_already_known()
    {
        List<DigestRow> rows = Digest.Build(Sample(), Hosts, Now, network: true, _ => false, _ => false);

        Assert.Equal(
            [DigestKind.Late, DigestKind.Today, DigestKind.Renewal, DigestKind.Intervention, DigestKind.Down, DigestKind.Down, DigestKind.Stale, DigestKind.Unknown],
            rows.Select(row => row.Kind));
        Assert.Equal("Da fare · dal 18/12", rows[0].Detail);
        Assert.Equal("Appuntamento · alle 15:30", rows[1].Detail);
        Assert.Equal("scade fra 9 giorni, il 30/12", rows[2].Detail);
        Assert.Equal("s1", rows[3].Target);
        Assert.Equal("nas (10.0.0.5)", rows[4].Title);
        Assert.Contains("20/12 alle 22:10", rows[4].Detail, StringComparison.Ordinal);
        Assert.Contains("non ha mai risposto", rows[5].Detail, StringComparison.Ordinal);
        // un acceso di ieri e' un dato vecchio; uno mai controllato e' sconosciuto, non spento
        Assert.Equal("router (10.0.0.1)", rows[6].Title);
        Assert.Equal("2 host mai controllati", rows[7].Title);
        Assert.All(rows, row => Assert.True(row.Fresh));
    }

    [Fact]
    public void Read_rows_are_no_longer_new_and_later_hides_them_while_only_notes_hides_the_network()
    {
        Agenda agenda = Sample();
        List<DigestRow> first = Digest.Build(agenda, Hosts, Now, true, _ => false, _ => false);
        HashSet<string> seen = [.. first.Select(row => Digest.Mark(row.Key))];

        List<DigestRow> again = Digest.Build(agenda, Hosts, Now, true, key => seen.Contains(Digest.Mark(key)), _ => false);
        Assert.All(again, row => Assert.False(row.Fresh));

        // lo stesso host che si spegne di nuovo, dopo aver risposto, e' un cambiamento nuovo
        DigestHost[] later = [.. Hosts.Select(host => host.Host == "10.0.0.5" ? host with { LastSeen = "2026-12-21 09:00" } : host)];
        Assert.True(Digest.Build(agenda, later, Now, true, key => seen.Contains(Digest.Mark(key)), _ => false).Single(row => row.Target == "10.0.0.5").Fresh);

        string toner = first[0].Key;
        Assert.DoesNotContain(Digest.Build(agenda, Hosts, Now, true, _ => false, key => key == toner), row => row.Key == toner);

        List<DigestRow> quiet = Digest.Build(agenda, Hosts, Now, network: false, _ => false, _ => false);
        Assert.DoesNotContain(quiet, row => row.Kind is DigestKind.Down or DigestKind.Stale or DigestKind.Unknown);

        // l'impronta non dice il nome
        Assert.Equal(24, Digest.Mark("down:10.0.0.5:x").Length);
        Assert.DoesNotContain("10.0.0.5", Digest.Mark("down:10.0.0.5:x"), StringComparison.Ordinal);
    }
}
