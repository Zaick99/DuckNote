using DuckNote.App.Scanning;
using DuckNote.Notes.Groups;

namespace DuckNote.Notes.Tests;

/// <summary>
/// I due gruppi della pagina Rete che non si scrivono: la Mappa (gli apparati disegnati sulle
/// mappe della nota, una parte della Nota) e la Ricerca (quello che si trova al volo, che non si
/// salva con l'ultima scansione e si svuota).
/// </summary>
public class MapAndSearchGroupTests
{
    private static readonly ScanGroup Lab = new("glab", "Lab", ["10.0.5.0/24"], Monitor: true);

    private static HostRow Found(string ip, string hostname = "") =>
        HostRow.FromRecord(new Dictionary<string, string> { ["IP"] = ip, ["Hostname"] = hostname, ["Rank"] = "0" });

    private static HostRow Written(string host) =>
        HostRow.FromRecord(new Dictionary<string, string> { ["IP"] = host, ["NoteKey"] = host, ["Rank"] = "0" });

    [Fact]
    public void The_map_group_holds_the_devices_of_the_map_by_any_of_their_names()
    {
        ScanSession session = new();
        session.Rows.Add(Written("10.0.1.1"));
        session.Rows.Add(Found("10.0.1.2", "nas.local"));
        session.Rows.Add(Written("10.0.1.3"));

        session.MarkOnMap(["10.0.1.1", "NAS.local"]);

        Assert.Equal([true, true, false], session.Rows.Select(row => row.OnMap));

        // l'apparato tolto dalla mappa esce dal gruppo
        session.MarkOnMap(["10.0.1.1"]);
        Assert.Equal([true, false, false], session.Rows.Select(row => row.OnMap));
    }

    [Fact]
    public void The_map_group_comes_after_the_note_and_follows_its_switch()
    {
        GroupHosts groups = new([Lab]);
        HostRow mapped = Written("10.0.1.1");
        mapped.OnMap = true;
        List<HostRow> rows = [mapped, Written("10.0.1.3"), Found("10.0.5.9")];

        IReadOnlyList<GroupView> views = GroupViews.Build(rows, groups, monitorAll: true, new ScanGroupFlags(NoteMonitor: false));

        Assert.Equal([GroupViews.All, ScanGroups.Note, GroupViews.Mapped, Lab.Id], views.Select(view => view.Id));
        GroupView map = views.Single(view => view.Id == GroupViews.Mapped);
        Assert.Equal(1, map.Total);
        Assert.False(map.Switch);
        Assert.False(map.Monitor);
        Assert.Equal("Teal", map.Tone);
        Assert.True(GroupViews.InGroup(GroupViews.Mapped, mapped, groups));
        Assert.False(GroupViews.InGroup(GroupViews.Mapped, rows[1], groups));
    }

    /// <summary>La testata, il riquadro del monitoraggio e il filtro Tutti contano gli stessi host.</summary>
    [Fact]
    public void Hosts_of_a_switched_off_group_are_counted_apart()
    {
        List<HostRow> rows = [Written("10.0.1.1"), Found("10.0.5.9"), Found("10.0.5.10")];

        Assert.Equal(3, GroupViews.Followed(rows, new GroupHosts([Lab])).All);
        Assert.Equal("3 host, 1 dalla nota · 3 attivi", GroupViews.Summary(rows, new GroupHosts([Lab])));

        GroupHosts paused = new([Lab with { Monitor = false }]);
        Assert.Equal(1, GroupViews.Followed(rows, paused).All);
        Assert.Equal("1 host · 1 attivi · 2 in pausa", GroupViews.Summary(rows, paused));
        Assert.Equal("Nessun host ancora", GroupViews.Summary([], paused));
    }

    [Fact]
    public void The_note_group_holds_only_what_is_written_in_the_sheets()
    {
        GroupHosts groups = new([Lab]);
        ScanSession session = new();
        session.Rows.Add(Written("10.0.1.1"));
        session.Rows.Add(Written("10.0.1.2"));
        session.Rows.Add(Found("10.0.1.3", "nas.lan"));
        // 10.0.1.1 nei fogli e sulla mappa, 10.0.1.2 solo sulla mappa, nas.lan nei fogli per nome
        session.MarkInSheets(["10.0.1.1", "NAS.lan"]);
        session.MarkOnMap(["10.0.1.1", "10.0.1.2"]);

        IReadOnlyList<GroupView> views = GroupViews.Build([.. session.Rows], groups, monitorAll: true, ScanGroupFlags.Default);

        Assert.Equal(2, views.Single(view => view.Id == ScanGroups.Note).Total);
        Assert.Equal(2, views.Single(view => view.Id == GroupViews.Mapped).Total);
        Assert.False(GroupViews.InGroup(ScanGroups.Note, session.Rows[1], groups));
        // solo sulla mappa non e' "di passaggio": non va nella Ricerca e si salva
        Assert.False(GroupViews.Passing(session.Rows[1], groups));
    }

    [Fact]
    public void The_map_feed_marks_sheets_and_maps_so_the_search_keeps_only_what_has_no_mark()
    {
        GroupHosts groups = new([Lab]);
        ScanSession session = new();
        session.Rows.Add(Written("10.0.1.1"));
        session.Rows.Add(Written("10.0.1.2"));
        session.Rows.Add(Found("192.168.1.4"));
        session.MarkInSheets(["10.0.1.1"]);
        session.MarkOnMap(["10.0.1.2"]);

        Dictionary<string, List<string>> tags = MapFeed.Hosts(session, groups).ToDictionary(host => (string)host["key"], host => (List<string>)host["groups"]);

        Assert.Equal([ScanGroups.Note], tags["10.0.1.1"]);
        Assert.Equal([GroupViews.Mapped], tags["10.0.1.2"]);
        Assert.Empty(tags["192.168.1.4"]);
    }

    [Fact]
    public void The_map_feed_carries_the_open_ports_and_the_certificate_for_the_card_warnings()
    {
        ScanSession session = new();
        session.Rows.Add(HostRow.FromRecord(new Dictionary<string, string>
        {
            ["IP"] = "10.0.1.5", ["Rank"] = "0", ["OpenPorts"] = "443, 23, 80, 23", ["TlsExpiry"] = "2027-01-31"
        }));
        session.Rows.Add(Found("10.0.1.6"));

        Dictionary<string, Dictionary<string, object>> feed = MapFeed.Hosts(session, new GroupHosts([])).ToDictionary(host => (string)host["key"]);

        Assert.Equal([23, 80, 443], (List<int>)feed["10.0.1.5"]["ports"]);
        Assert.Equal("2027-01-31", feed["10.0.1.5"]["tls"]);
        Assert.Empty((List<int>)feed["10.0.1.6"]["ports"]);
        Assert.Equal(string.Empty, feed["10.0.1.6"]["tls"]);
    }

    [Fact]
    public void A_check_asked_by_hand_does_not_tie_a_host_to_the_note()
    {
        ScanSession session = new();
        session.Restore([Found("192.168.1.4").ToRecord()]);

        // Ricontrolla su un host della Ricerca: resta com'era, non passa nella Nota
        session.EnsurePending(["192.168.1.4"], bind: false);
        Assert.Equal(string.Empty, session.Find("192.168.1.4")!.NoteKey);

        // un host che la tabella non ha: una riga in attesa, non legata
        Assert.Equal(["10.9.9.9"], session.EnsurePending(["10.9.9.9"], bind: false));
        Assert.Equal(string.Empty, session.Find("10.9.9.9")!.NoteKey);
        Assert.False(session.Find("10.9.9.9")!.FromNote);

        // scritto nella nota invece si lega, come prima
        session.EnsurePending(["192.168.1.4"]);
        Assert.Equal("192.168.1.4", session.Find("192.168.1.4")!.NoteKey);
    }

    [Fact]
    public void A_written_host_removed_while_it_was_checked_is_remembered_as_removed()
    {
        GroupHosts groups = new([]);
        ScanSession session = new();
        session.EnsurePending(["192.168.1.1"]);
        session.Restore([Found("192.168.1.50").ToRecord()]);

        // si scriveva 192.168.1.10: il 192.168.1.1 di passaggio esce dalla nota
        session.Prune(["192.168.1.10"]);
        session.DropWhere(row => row.IP == "192.168.1.50");

        Assert.Null(session.Find("192.168.1.1"));
        Assert.True(session.WasRemoved("192.168.1.1"));
        // una riga trovata al volo e tolta (Svuota) non e' fra quelle da non rifare: la si puo' ritrovare
        Assert.False(session.WasRemoved("192.168.1.50"));
    }

    [Fact]
    public void The_map_group_stays_while_a_filter_hides_its_hosts_and_is_gone_without_a_map()
    {
        GroupHosts groups = new([]);

        Assert.Contains(GroupViews.Build([], groups, true, ScanGroupFlags.Default, map: true), view => view.Id == GroupViews.Mapped);
        Assert.DoesNotContain(GroupViews.Build([Written("10.0.1.3")], groups, true, ScanGroupFlags.Default), view => view.Id == GroupViews.Mapped);
    }

    [Fact]
    public void Own_groups_never_take_the_colour_of_the_map()
    {
        GroupHosts groups = new([.. Enumerable.Range(0, 12).Select(i => new ScanGroup($"g{i:00}x", $"G{i}", [], Monitor: true))]);

        Assert.All(groups.All, group => Assert.NotEqual("Teal", GroupViews.ToneOf(group.Id, groups)));
    }

    [Fact]
    public void Only_hosts_found_on_the_fly_are_passing()
    {
        GroupHosts groups = new([Lab]);

        Assert.True(GroupViews.Passing(Found("192.168.1.4"), groups));
        Assert.False(GroupViews.Passing(Found("10.0.5.9"), groups));
        Assert.False(GroupViews.Passing(Written("192.168.1.5"), groups));
        Assert.True(GroupViews.InGroup(GroupViews.Found, Found("192.168.1.4"), groups));
    }

    [Fact]
    public void The_search_is_not_saved_with_the_last_scan_nor_brought_back()
    {
        GroupHosts groups = new([Lab]);
        ScanSession session = new();
        session.Restore([Found("192.168.1.4").ToRecord(), Found("10.0.5.9").ToRecord(), Written("192.168.1.5").ToRecord()]);

        string[] saved = [.. session.Records(row => !GroupViews.Passing(row, groups)).Select(record => record["IP"])];
        Assert.Equal(["10.0.5.9", "192.168.1.5"], saved.Order());

        // un file di una versione di prima, con la ricerca dentro: all'avvio la ricerca non torna
        ScanSession next = new();
        next.Restore(session.Records(), row => !GroupViews.Passing(row, groups));
        Assert.Equal(["10.0.5.9", "192.168.1.5"], next.Rows.Select(row => row.IP).Order());
        Assert.Null(next.Find("192.168.1.4"));
    }

    [Theory]
    [InlineData("nas.example.com:5001", "https://nas.example.com:5001/")]
    [InlineData("http://10.0.0.1:8080/admin", "http://10.0.0.1:8080/admin")]
    [InlineData("https://cloud.example.com", "https://cloud.example.com/")]
    [InlineData("javascript:alert(1)", null)]
    [InlineData("ftp://files.example.com", null)]
    [InlineData("mailto:admin@example.com", null)]
    [InlineData("admin@example.com", null)]
    [InlineData("https://admin:secret@example.com", null)]
    [InlineData("file:///etc/passwd", null)]
    [InlineData("nas example", null)]
    [InlineData("", null)]
    public void The_public_url_of_an_exposed_device_opens_only_as_a_web_page(string written, string? opened)
    {
        Assert.Equal(opened, MapFeed.PublicUrl(written)?.AbsoluteUri);
    }

    [Fact]
    public void Emptying_the_search_drops_only_the_hosts_found_on_the_fly()
    {
        GroupHosts groups = new([Lab]);
        ScanSession session = new();
        session.Restore([Found("192.168.1.4", "printer.local").ToRecord(), Found("10.0.5.9").ToRecord(), Written("192.168.1.5").ToRecord()]);

        Assert.Equal(1, session.DropWhere(row => GroupViews.Passing(row, groups)));
        Assert.Equal(["10.0.5.9", "192.168.1.5"], session.Rows.Select(row => row.IP).Order());
        // l'indice dei nomi lo dimentica: non resta un fantasma da trovare
        Assert.Null(session.Find("192.168.1.4"));
        Assert.Null(session.Find("printer.local"));
    }

    [Fact]
    public void A_host_that_comes_back_to_the_note_comes_back_with_what_was_known()
    {
        ScanSession session = new();
        session.Restore([new Dictionary<string, string> { ["IP"] = "10.0.0.5", ["NoteKey"] = "10.0.0.5", ["Hostname"] = "nas.example.local", ["Rank"] = "0", ["DeviceType"] = "Stampante", ["OpenPorts"] = "80, 9100" }]);

        // la pagina si svuota: l'indirizzo non e' piu' scritto da nessuna parte
        session.Prune([]);
        Assert.Empty(session.Rows);

        // Annulla, o una versione precedente: torna lui, non un host mai controllato
        Assert.Empty(session.EnsurePending(["10.0.0.5"]));
        HostRow back = Assert.Single(session.Rows);
        Assert.True(back.IsChecked);
        Assert.Equal("80, 9100", back.OpenPorts);
        Assert.Same(back, session.Find("nas.example.local"));

        // al blocco non ne resta memoria
        session.Prune([]);
        session.Clear();
        Assert.Equal(["10.0.0.5"], session.EnsurePending(["10.0.0.5"]));
        Assert.False(Assert.Single(session.Rows).IsChecked);
    }

    [Fact]
    public void The_table_for_the_note_says_the_kind_and_skips_the_columns_nobody_fills()
    {
        HostRow printer = HostRow.FromRecord(new Dictionary<string, string> { ["IP"] = "10.0.0.20", ["Rank"] = "0", ["Status"] = "Online", ["DeviceType"] = "Stampante", ["Os"] = "Linux", ["OpenPorts"] = "9100" });
        HostRow plain = HostRow.FromRecord(new Dictionary<string, string> { ["IP"] = "10.0.0.21", ["Rank"] = "0", ["Status"] = "Online" });

        (IReadOnlyList<string> header, IReadOnlyList<IReadOnlyList<string>> rows) = HostRow.ForNote([printer, plain]);

        Assert.Equal([L.T("Indirizzo"), L.T("Tipo"), L.T("Stato"), L.T("Sistema"), L.T("Porte aperte")], header);
        Assert.Equal(["10.0.0.20", printer.Kind, "Online", "Linux", "9100"], rows[0]);
        Assert.Equal(["10.0.0.21", string.Empty, "Online", string.Empty, string.Empty], rows[1]);
        Assert.Empty(HostRow.ForNote([]).Rows);
    }
}
