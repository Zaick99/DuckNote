using DuckNote.App.Scanning;
using DuckNote.Notes.Groups;
using DuckNote.Notes.Maps;
using DuckNote.Notes.Scanning;
using DuckNote.Scan;

namespace DuckNote.Notes.Tests;

public class HostStoryTests
{
    private static readonly DateTime Noon = new(2026, 5, 4, 12, 0, 0);

    [Fact]
    public void Only_changes_are_written_never_every_check()
    {
        string story = HostStory.Add(string.Empty, Noon, true, "00:11:22:33:44:55");
        Assert.Equal(story, HostStory.Add(story, Noon.AddMinutes(1), true, "00:11:22:33:44:55"));
        Assert.Equal(story, HostStory.Add(story, Noon.AddMinutes(2), null));

        story = HostStory.Add(story, Noon.AddHours(1), false);
        Assert.Equal(["up", "mac", "down"], HostStory.Read(story).Select(moment => moment.What));
        Assert.Equal(Noon.AddHours(1), HostStory.Since(story, up: false));
        Assert.Null(HostStory.Since(story, up: true));
    }

    [Fact]
    public void Falls_count_only_who_was_up()
    {
        string story = HostStory.Add(string.Empty, Noon.AddDays(-40), true);
        story = HostStory.Add(story, Noon.AddDays(-39), false);
        story = HostStory.Add(story, Noon.AddDays(-5), true);
        story = HostStory.Add(story, Noon.AddDays(-4), false);
        story = HostStory.Add(story, Noon.AddDays(-3), true);
        story = HostStory.Add(story, Noon.AddHours(-5), false);

        Assert.Equal(2, HostStory.Falls(story, Noon.AddDays(-30)));
        Assert.Equal(3, HostStory.Falls(story, DateTime.MinValue));
        Assert.Equal(0, HostStory.Falls(HostStory.Add(string.Empty, Noon, false), DateTime.MinValue));
        Assert.Contains("5 h", HostStory.Summary(story, up: false, Noon));
        Assert.Contains("2", HostStory.Summary(story, up: false, Noon));
    }

    [Fact]
    public void A_long_story_keeps_the_last_moments_and_the_last_card()
    {
        string story = HostStory.Add(string.Empty, Noon, true, "00:11:22:33:44:55");

        for (int i = 1; i <= 200; i++)
        {
            story = HostStory.Add(story, Noon.AddMinutes(i), i % 2 == 0);
        }

        IReadOnlyList<HostMoment> moments = HostStory.Read(story);
        Assert.Equal(HostStory.Most, moments.Count);
        Assert.Equal(Noon.AddMinutes(200), moments[^1].When);
        // il MAC conosciuto resta, o al prossimo controllo sembrerebbe nuovo
        Assert.Equal("00:11:22:33:44:55", moments.Single(moment => moment.What == HostMoment.Mac).Value);
    }

    [Fact]
    public void The_first_card_is_not_a_change_the_second_is()
    {
        string story = HostStory.Add(string.Empty, Noon, true, "00:11:22:33:44:55");
        Assert.Single(HostStory.Tell(story, Noon));

        story = HostStory.Add(story, Noon.AddDays(1), true, "00:11:22:AA:BB:CC");
        Assert.Contains("00:11:22:AA:BB:CC", HostStory.Tell(story, Noon.AddDays(1))[0].What);
        // chi risponde sceglie cosa mandare: niente separatori nella storia
        Assert.Equal(story, HostStory.Add(story, Noon.AddDays(2), true, "x;2026-05-04 03:12 down"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(";;;")]
    [InlineData("ieri up")]
    [InlineData("2026-05-04 03:12")]
    [InlineData("2026-99-04 03:12 up")]
    public void A_broken_story_is_no_story(string story)
    {
        Assert.Empty(HostStory.Read(story));
        Assert.Empty(HostStory.Tell(story, Noon));
        Assert.Equal(string.Empty, HostStory.Summary(story, true, Noon));
    }

    [Fact]
    public void After_a_restart_the_state_is_yesterdays_until_the_host_is_checked()
    {
        HostRow row = HostRow.Pending("10.0.0.1");
        row.Refresh(new HostScanResult { Input = "10.0.0.1", Address = "10.0.0.1", Status = HostStatus.Online, RoundTrip = "2 ms", AverageMs = 2 });
        Assert.False(row.IsStale);
        Assert.Equal("2 ms", row.Answer);

        HostRow back = HostRow.FromRecord(LastScanFile.Read(LastScanFile.Write([row.ToRecord()]))[0]);
        Assert.True(back.IsStale);
        Assert.True(back.Presence < 1);
        Assert.NotEqual("2 ms", back.Answer);
        Assert.Equal(row.History, back.History);

        back.Refresh(new HostScanResult { Input = "10.0.0.1", Address = "10.0.0.1", Status = HostStatus.Unreachable });
        Assert.False(back.IsStale);
        Assert.Equal(["up", "down"], HostStory.Read(back.History).Select(moment => moment.What));
        Assert.True(HostRow.FromRecord(HostRow.Pending("10.0.0.2").ToRecord()) is { IsStale: false });
    }

    // ------------------------------------------------------------------ gli indirizzi di una rete

    [Fact]
    public void Every_address_of_a_network_has_its_use()
    {
        AddressPlan plan = AddressPlan.Of("192.168.1.0/24",
        [
            new KnownAddress("192.168.1.1", true, true, true, "gw"),
            new KnownAddress("192.168.1.2", false, true, true),
            new KnownAddress("192.168.1.3", true, false, true),
            new KnownAddress("192.168.1.4", false, false, false),
            new KnownAddress("192.168.1.5", null, true, false),
            new KnownAddress("192.168.1.5", false, false, false, "ups"),
            new KnownAddress("10.0.0.1", true, true, true),
            new KnownAddress("nas.example.local", true, true, true)
        ])!;

        Assert.Equal(256, plan.Cells.Count);
        Assert.Equal(AddressUse.Reserved, plan.Cells[0].Use);
        Assert.Equal(AddressUse.Used, plan.Cells[1].Use);
        Assert.Equal(AddressUse.Silent, plan.Cells[2].Use);
        Assert.Equal(AddressUse.Unknown, plan.Cells[3].Use);
        Assert.Equal(AddressUse.Free, plan.Cells[4].Use);
        // scritto da una parte e muto dall'altra: e' lo stesso indirizzo
        Assert.Equal((AddressUse.Silent, "ups"), (plan.Cells[5].Use, plan.Cells[5].Name));
        Assert.Equal(AddressUse.Reserved, plan.Cells[255].Use);
        Assert.Equal("192.168.1.4", plan.NextFree);
        Assert.Contains("gw", AddressPlan.Say(plan.Cells[1]));
    }

    [Theory]
    [InlineData("10.0.4.77/22", "10.0.4.0/22", 1024)]
    [InlineData("10.0.0.9/29", "10.0.0.8/29", 8)]
    [InlineData("192.168.1.0/30", "192.168.1.0/30", 4)]
    public void A_network_starts_where_its_mask_says(string asked, string network, int size)
    {
        AddressPlan plan = AddressPlan.Of(asked, [])!;
        Assert.Equal((network, size), (plan.Network, plan.Cells.Count));
    }

    [Theory]
    [InlineData("10.0.0.0/16")]
    [InlineData("10.0.0.0/31")]
    [InlineData("10.0.0.0")]
    [InlineData("fe80::/64")]
    [InlineData("1.2/24")]
    [InlineData("rete")]
    public void What_is_not_a_small_ipv4_network_has_no_plan(string network) => Assert.Null(AddressPlan.Of(network, []));

    [Fact]
    public void The_networks_are_the_written_ones_and_those_of_the_known_hosts_busiest_first()
    {
        IReadOnlyList<string> networks = AddressPlan.Networks(["10.0.0.0/23, 172.16.0.0/16", ".1-254"],
            ["192.168.1.1", "192.168.1.2", "192.168.1.3", "10.0.1.9", "8.8.8.8", "nas"]);

        Assert.Equal(["192.168.1.0/24", "10.0.0.0/23"], networks);
        Assert.Equal("10.0.0.0/23", AddressPlan.Home("10.0.1.200", networks));
        Assert.Equal("10.9.9.0/24", AddressPlan.Home("10.9.9.9", networks));
        Assert.Equal("192.168.1.0/24", AddressPlan.Home(null, networks));
        Assert.Null(AddressPlan.Home(null, []));
    }

    [Fact]
    public void The_networks_written_on_the_map_zones_are_read()
    {
        byte[] map = """{"maps":[{"zones":[{"cidr":"10.1.0.0/24"},{"cidr":"ufficio"},{"cidr":7},4]},{"zones":7}]}"""u8.ToArray();
        Assert.Equal(["10.1.0.0/24"], NetworkMap.Networks(map));
        Assert.Empty(NetworkMap.Networks(null));
    }
}
