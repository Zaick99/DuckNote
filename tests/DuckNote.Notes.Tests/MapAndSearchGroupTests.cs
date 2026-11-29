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
}
