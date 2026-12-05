using System.Net;
using DuckNote.Scan;

namespace DuckNote.Scan.Tests;

/// <summary>Il pacchetto magico del Wake-on-LAN e dove lo si manda.</summary>
public class WakeOnLanTests
{
    [Theory]
    [InlineData("00:11:22:aa:bb:cc")]
    [InlineData("00-11-22-AA-BB-CC")]
    [InlineData("0011.22aa.bbcc")]
    [InlineData("001122aabbcc")]
    [InlineData(" 00:11:22:AA:BB:CC ")]
    public void A_mac_is_read_in_every_usual_spelling(string written)
    {
        Assert.Equal("00:11:22:AA:BB:CC", WakeOnLan.Format(WakeOnLan.ParseMac(written)!));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("00:11:22:aa:bb")]
    [InlineData("00:11:22:aa:bb:cc:dd")]
    [InlineData("00:11:22:aa:bb:zz")]
    [InlineData("00:00:00:00:00:00")]
    [InlineData("ff:ff:ff:ff:ff:ff")]
    public void What_is_not_a_device_mac_is_refused(string? written)
    {
        Assert.Null(WakeOnLan.ParseMac(written));
    }

    [Fact]
    public void The_magic_packet_is_six_ff_and_the_mac_sixteen_times()
    {
        byte[] mac = WakeOnLan.ParseMac("00:11:22:aa:bb:cc")!;
        byte[] packet = WakeOnLan.Packet(mac);

        Assert.Equal(102, packet.Length);
        Assert.All(packet.Take(6), b => Assert.Equal(0xFF, b));
        for (int i = 0; i < 16; i++)
        {
            Assert.Equal(mac, packet.Skip(6 + i * 6).Take(6));
        }
    }

    [Fact]
    public void It_goes_to_every_broadcast_and_to_the_24_of_an_address_outside_the_local_networks()
    {
        IPAddress[] local = [IPAddress.Parse("192.168.1.255"), IPAddress.Parse("10.0.0.255")];

        Assert.Equal(["255.255.255.255", "192.168.1.255", "10.0.0.255"],
            WakeOnLan.Targets("192.168.1.20", local, _ => true).Select(target => target.ToString()));
        Assert.Equal(["255.255.255.255", "192.168.1.255", "10.0.0.255", "172.16.5.255"],
            WakeOnLan.Targets("172.16.5.20", local, _ => false).Select(target => target.ToString()));
        // un nome non e' un indirizzo: restano i broadcast
        Assert.Equal(3, WakeOnLan.Targets("nas.lan", local, _ => false).Count);
    }
}
