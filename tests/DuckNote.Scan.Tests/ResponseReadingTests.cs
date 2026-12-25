using DuckNote.Scan;
using DuckNote.Scan.Probes;
using DuckNote.Scan.Wire;

namespace DuckNote.Scan.Tests;

public class ResponseReadingTests
{
    private const string ProxmoxResponse =
        "HTTP/1.1 200 OK\r\n" +
        "Server: pve-api-daemon/3.0\r\n" +
        "X-Powered-By: Proxmox\r\n" +
        "Content-Type: text/html\r\n\r\n" +
        "<html><head><title>Proxmox Virtual Environment</title></head><body>ciao</body></html>";

    [Fact]
    public void A_web_response_gives_code_server_and_title()
    {
        HttpFindings found = HttpResponseReader.Read(ProxmoxResponse);

        Assert.Equal("200", found.Code);
        Assert.Equal("pve-api-daemon/3.0", found.Server);
        Assert.Equal("Proxmox", found.PoweredBy);
        Assert.Equal("Proxmox Virtual Environment", found.Title);
        Assert.Equal("pve-api-daemon/3.0 / Proxmox", found.DescribeServer());
    }

    [Fact]
    public void A_redirect_is_kept_when_there_is_no_title()
    {
        HttpFindings found = HttpResponseReader.Read(
            "HTTP/1.1 302 Found\r\nLocation: https://nas.casa.lan/login\r\n\r\n");

        Assert.Equal("302", found.Code);
        Assert.Equal("https://nas.casa.lan/login", found.Redirect);
        Assert.Equal("", found.Title);
    }

    [Fact]
    public void A_password_prompt_becomes_the_title_when_there_is_no_page()
    {
        HttpFindings found = HttpResponseReader.Read(
            "HTTP/1.1 401 Unauthorized\r\nWWW-Authenticate: Basic realm=\"Router Admin\"\r\n\r\n");

        Assert.Equal("realm: Router Admin", found.Title);
    }

    [Fact]
    public void Markup_inside_the_title_is_stripped()
    {
        HttpFindings found = HttpResponseReader.Read(
            "HTTP/1.1 200 OK\r\n\r\n<title>NAS <b>DS920+</b> admin</title>");

        Assert.Equal("NAS DS920+ admin", found.Title);
    }

    [Fact]
    public void Nothing_received_reads_as_nothing_found()
    {
        Assert.Equal(HttpFindings.Empty, HttpResponseReader.Read(""));
    }

    [Fact]
    public void An_SSDP_reply_gives_server_location_and_target()
    {
        SsdpFindings found = SsdpProbe.ReadReply(
            "HTTP/1.1 200 OK\r\n" +
            "CACHE-CONTROL: max-age=1800\r\n" +
            "LOCATION: http://192.168.1.1:5000/rootDesc.xml\r\n" +
            "SERVER: Linux/5.15 UPnP/1.0 MiniUPnPd/2.3\r\n" +
            "ST: upnp:rootdevice\r\n\r\n");

        Assert.Equal("Linux/5.15 UPnP/1.0 MiniUPnPd/2.3", found.Server);
        Assert.Equal("http://192.168.1.1:5000/rootDesc.xml", found.Location);
        Assert.Equal("upnp:rootdevice", found.SearchTarget);
    }

    [Fact]
    public void A_device_description_names_the_thing()
    {
        string device = SsdpProbe.ReadDescription(
            "<root><device><friendlyName>FRITZ!Box 7590</friendlyName>" +
            "<manufacturer>AVM Berlin</manufacturer><modelName>FRITZ!Box</modelName></device></root>");

        Assert.Equal("FRITZ!Box 7590 / AVM Berlin / FRITZ!Box", device);
    }

    [Fact]
    public void A_description_missing_its_fields_yields_nothing()
    {
        Assert.Equal("", SsdpProbe.ReadDescription("<root><device/></root>"));
    }

    [Theory]
    [InlineData("Documenti     Disk      Cartella condivisa", "Documenti")]
    [InlineData("Stampante     Print     HP LaserJet", "Stampante")]
    [InlineData("Archivio      Disco     Note", "Archivio")]
    public void Share_rows_are_read_in_both_languages(string row, string expected)
    {
        Assert.Equal([expected], SharesProbe.ReadShares(row));
    }

    [Fact]
    public void Headers_and_blank_lines_are_not_shares()
    {
        IReadOnlyList<string> shares = SharesProbe.ReadShares(
            "Shared resources at \\\\192.168.1.10\r\n\r\n" +
            "Share name   Type   Used as  Comment\r\n" +
            "-------------------------------------\r\n" +
            "Media        Disk\r\n" +
            "Backup       Disk\r\n" +
            "The command completed successfully.\r\n");

        Assert.Equal(["Media", "Backup"], shares);
    }

    [Fact]
    public void A_refined_guess_replaces_a_family_with_a_name()
    {
        Assert.Equal(
            "Linux gw 5.15.0 #1 SMP x86_64",
            OperatingSystemGuess.Refine("Linux / Unix / macOS", "Linux gw 5.15.0 #1 SMP x86_64", ""));
    }

    [Fact]
    public void A_windows_guess_is_not_overwritten_by_an_SNMP_description()
    {
        Assert.Equal("Windows", OperatingSystemGuess.Refine("Windows", "Linux something", ""));
    }

    [Fact]
    public void An_ssh_banner_names_the_distribution_when_nothing_else_did()
    {
        Assert.Equal(
            "SSH-2.0-OpenSSH_8.9p1 Ubuntu-3ubuntu0.4",
            OperatingSystemGuess.Refine("", "", "SSH-2.0-OpenSSH_8.9p1 Ubuntu-3ubuntu0.4"));
    }

    // ------------------------------------------------------------------ chi risponde puo' mentire

    [Theory]
    [InlineData("http://192.168.1.1:5000/rootDesc.xml", true)]
    [InlineData("https://192.168.1.1/desc", true)]
    [InlineData("http://192.168.1.254/reboot", false)]
    [InlineData("http://127.0.0.1:8080/admin", false)]
    [InlineData("http://example.local/desc.xml", false)]
    [InlineData("http://user:pw@192.168.1.1/desc.xml", false)]
    [InlineData("file:///etc/hosts", false)]
    [InlineData("", false)]
    public void A_device_description_is_read_only_from_the_host_that_was_asked(string location, bool asked)
    {
        Assert.Equal(asked, SsdpProbe.DescriptionOf(location, "192.168.1.1") is not null);
    }

    [Fact]
    public async Task A_description_does_not_follow_redirects_and_stops_reading_a_flood()
    {
        using System.Net.HttpListener server = new();
        int port = FreePort();
        server.Prefixes.Add($"http://127.0.0.1:{port}/");
        server.Start();
        int elsewhere = 0;
        long sent = 0;

        Task serving = Task.Run(async () =>
        {
            for (int served = 0; served < 2; served++)
            {
                System.Net.HttpListenerContext call = await server.GetContextAsync();

                if (call.Request.Url!.AbsolutePath == "/altrove")
                {
                    elsewhere++;
                }
                else if (call.Request.Url.AbsolutePath == "/rimando")
                {
                    call.Response.Redirect("/altrove");
                }
                else
                {
                    call.Response.SendChunked = true;
                    byte[] page = System.Text.Encoding.UTF8.GetBytes("<friendlyName>NAS</friendlyName>" + new string('x', 65536));

                    try
                    {
                        for (int piece = 0; piece < 2000; piece++)
                        {
                            await call.Response.OutputStream.WriteAsync(page);
                            sent += page.Length;
                        }
                    }
                    catch (Exception problem) when (problem is System.Net.HttpListenerException or IOException or ObjectDisposedException)
                    {
                    }
                }

                try
                {
                    call.Response.Close();
                }
                catch (Exception problem) when (problem is System.Net.HttpListenerException or IOException or InvalidOperationException)
                {
                }
            }
        });

        Assert.Equal("", await SsdpProbe.ReadDescriptionAsync(new Uri($"http://127.0.0.1:{port}/rimando"), CancellationToken.None));
        Assert.Equal("NAS", await SsdpProbe.ReadDescriptionAsync(new Uri($"http://127.0.0.1:{port}/fiume"), CancellationToken.None));
        await serving.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(0, elsewhere);
        Assert.True(sent < 64L * 1024 * 1024, $"mandati {sent} byte");
    }

    private static int FreePort()
    {
        using System.Net.Sockets.TcpListener probe = new(System.Net.IPAddress.Loopback, 0);
        probe.Start();
        return ((System.Net.IPEndPoint)probe.LocalEndpoint).Port;
    }

    [Fact]
    public async Task One_question_that_breaks_does_not_take_away_the_other_answers()
    {
        static async Task<string> Broken()
        {
            await Task.Yield();
            throw new IndexOutOfRangeException();
        }

        static async Task<string> Stopped()
        {
            await Task.Yield();
            throw new OperationCanceledException();
        }

        Assert.Equal("niente", await HostProbe.OnItsOwn(Broken(), "niente"));
        Assert.Equal("nas", await HostProbe.OnItsOwn(Task.FromResult("nas"), "niente"));
        await Assert.ThrowsAsync<OperationCanceledException>(() => HostProbe.OnItsOwn(Stopped(), "niente"));
    }

    [Fact]
    public void Broken_packets_of_any_length_never_throw()
    {
        Random random = new(20260504);
        byte[] nodeStatus = new byte[56 + 1 + (18 * 3)];
        nodeStatus[12] = 0x20;
        nodeStatus[56] = 200;

        for (int length = 0; length <= nodeStatus.Length; length++)
        {
            _ = NetBiosMessage.ParseNodeStatus(nodeStatus[..length]);
        }

        for (int round = 0; round < 20_000; round++)
        {
            byte[] noise = new byte[random.Next(0, 160)];
            random.NextBytes(noise);
            _ = NetBiosMessage.ParseNodeStatus(noise);

            foreach (BerReader.Node node in BerReader.Children(noise, 0, noise.Length))
            {
                _ = BerReader.ReadValue(noise, node);
                _ = BerReader.Children(noise, node.Offset, node.Offset + node.Length);
            }
        }

        // una lunghezza dichiarata di due miliardi
        Assert.Empty(BerReader.Children([0x30, 0x84, 0x7F, 0xFF, 0xFF, 0xFF, 1, 2], 0, 8));
    }
}
