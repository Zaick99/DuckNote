using DuckNote.App.Scanning;
using DuckNote.Notes.Groups;

namespace DuckNote.Notes.Tests;

/// <summary>
/// L'interruttore dei gruppi della pagina Rete: spento, gli host del gruppo escono da Tutti e
/// dalla mappa (si vedono ancora scegliendo il gruppo); salvato acceso, il gruppo si analizza.
/// </summary>
public class GroupSwitchTests
{
    private static readonly ScanGroup Lab = new("glab", "Lab", ["10.0.5.0/24"], Monitor: false);
    private static readonly ScanGroup Office = new("goff", "Ufficio", ["10.0.1.0/24", "10.0.5.7"], Monitor: true);

    private static HostRow Found(string ip) => HostRow.FromRecord(new Dictionary<string, string> { ["IP"] = ip });

    [Fact]
    public void A_host_only_in_switched_off_groups_is_silenced()
    {
        GroupHosts groups = new([Lab, Office]);

        Assert.True(groups.Silenced(Found("10.0.5.20")));
        // sta anche in un gruppo acceso: resta
        Assert.False(groups.Silenced(Found("10.0.5.7")));
        // in nessun gruppo (la Ricerca) o scritto nella nota: resta
        Assert.False(groups.Silenced(Found("192.168.1.4")));
        Assert.False(groups.Silenced(HostRow.Pending("10.0.5.30")));
    }

    [Fact]
    public void All_leaves_out_switched_off_groups_but_the_group_still_shows_its_hosts()
    {
        GroupHosts groups = new([Lab, Office]);
        List<HostRow> rows = [Found("10.0.5.20"), Found("10.0.5.7"), Found("10.0.1.3"), Found("192.168.1.4")];

        Assert.False(GroupViews.InGroup(GroupViews.All, rows[0], groups));
        Assert.True(GroupViews.InGroup(Lab.Id, rows[0], groups));

        IReadOnlyList<GroupView> views = GroupViews.Build(rows, groups, monitorAll: true, ScanGroupFlags.Default);
        Assert.Equal(3, views.Single(view => view.Id == GroupViews.All).Total);
        Assert.Equal(2, views.Single(view => view.Id == Lab.Id).Total);
    }

    [Fact]
    public void The_map_gets_neither_the_hosts_nor_the_group_when_the_switch_is_off()
    {
        GroupHosts groups = new([Lab, Office]);
        ScanSession session = new();
        foreach (string ip in new[] { "10.0.5.20", "10.0.5.7", "10.0.1.3" })
        {
            session.Rows.Add(Found(ip));
        }

        List<string> keys = [.. MapFeed.Hosts(session, groups).Select(host => (string)host["key"])];
        Assert.Equal(["10.0.5.7", "10.0.1.3"], keys);
        Assert.Equal(["goff"], MapFeed.Groups(groups).Select(group => (string)group["id"]));
    }

    [Fact]
    public void A_group_saved_with_its_switch_on_is_analysed_when_new_changed_or_just_switched_on()
    {
        ScanGroup on = Office;

        Assert.True(GroupViews.ScanAfterSave(null, on));
        Assert.False(GroupViews.ScanAfterSave(null, on with { Monitor = false }));
        Assert.False(GroupViews.ScanAfterSave(null, on with { Targets = [] }));
        // solo il nome: niente analisi
        Assert.False(GroupViews.ScanAfterSave(on, on with { Name = "Uffici" }));
        // gli stessi bersagli in un altro ordine non sono un cambiamento
        Assert.False(GroupViews.ScanAfterSave(on, on with { Targets = ["10.0.5.7", "10.0.1.0/24"] }));
        Assert.True(GroupViews.ScanAfterSave(on, on with { Targets = ["10.0.1.0/24", "10.0.2.0/24"] }));
        Assert.True(GroupViews.ScanAfterSave(on with { Monitor = false }, on));
    }

    [Fact]
    public void Only_the_targets_just_added_are_new()
    {
        ScanGroup after = Office with { Targets = ["10.0.1.0/24", "10.0.5.7", "10.0.9.9"] };

        Assert.Equal(["10.0.9.9"], GroupViews.AddedTargets(Office, after));
        Assert.Empty(GroupViews.AddedTargets(after, Office));
    }
}
