using System.Net;
using System.Text;
using DuckNote.App.Scanning;
using DuckNote.Notes.Settings;
using DuckNote.Scan;
using DuckNote.Scan.Api;
using DuckNote.Scan.Snmp;

namespace DuckNote.Notes.Tests;

/// <summary>
/// La prova di un accesso (il tasto «Prova» nelle Impostazioni) e le letture con l'API: solo verso
/// la rete locale (l'apparato e la console), utente e password del router nell'intestazione,
/// e l'esito in una riga per chi lo legge, giusto o sbagliato che sia.
/// </summary>
public class AccessReaderTests
{
    private const string Identity = """{ "name": "crs-core" }""";
    private const string Resource = """{ "version": "7.15.3 (stable)", "board-name": "CRS326-24G-2S+", "uptime": "1d2h" }""";
    private const string Interfaces = """
        [
          { ".id": "*1", "name": "ether1", "default-name": "ether1", "type": "ether", "running": "true", "disabled": "false" },
          { ".id": "*2", "name": "ether2", "default-name": "ether2", "type": "ether", "running": "false", "disabled": "false" }
        ]
        """;
    private const string Ethernet = """[ { "name": "ether1", "default-name": "ether1", "speed": "1Gbps" }, { "name": "ether2", "default-name": "ether2", "speed": "1Gbps" } ]""";

    [Fact]
    public async Task A_mikrotik_access_is_tried_with_its_user_on_the_rest_api_of_the_device()
    {
        List<string> asked = [];
        SnmpReader reader = new(http: _ => new HttpClient(new RouterOs(asked)));
        DeviceAccess access = DeviceAccess.Of(new ApiAccess { Kind = ApiAccess.MikroTik, Profile = "Router", User = "lettura", Password = "segreta" });

        AccessTest test = await reader.TestAsync(" 192.168.88.1 ", access);

        Assert.True(test.Report.Ok);
        Assert.Equal((ApiAccess.MikroTik, "crs-core", 2), (test.Report.Source, test.Report.Name, test.Report.Ports.Count));
        string basic = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("lettura:segreta"));
        Assert.Equal($"192.168.88.1 /rest/system/identity {basic}", asked[0]);
        Assert.All(asked, one => Assert.StartsWith("192.168.88.1 /rest/", one, StringComparison.Ordinal));
        // senza TLS (la prova) non c'e' un certificato da ricordare
        Assert.Equal((string.Empty, "192.168.88.1"), (test.Certificate, test.CertificateHost));

        Assert.Equal((true, "crs-core risponde con l'API MikroTik · MikroTik CRS326-24G-2S+ · 2 porte."), MapFeed.TestText("192.168.88.1", test));
    }

    [Fact]
    public async Task A_refused_password_says_to_check_the_access()
    {
        SnmpReader reader = new(http: _ => new HttpClient(new RouterOs([], HttpStatusCode.Unauthorized)));
        DeviceAccess access = DeviceAccess.Of(new ApiAccess { Kind = ApiAccess.MikroTik, User = "lettura", Password = "sbagliata" });

        AccessTest test = await reader.TestAsync("192.168.88.1", access);

        Assert.Equal(SnmpReport.ApiKey, test.Report.Error);
        Assert.Equal((false, "API MikroTik: utente o password non accettati (nell'accesso, nelle Impostazioni)."), MapFeed.TestText("192.168.88.1", test));
    }

    [Theory]
    [InlineData("8.8.8.8", "")]
    [InlineData("192.168.1.20", "1.1.1.1")]
    [InlineData("192.168.1.20", "https://1.1.1.1:8443")]
    public async Task The_api_never_goes_outside_the_local_network_not_even_through_the_console(string host, string console)
    {
        SnmpReader reader = new(http: _ => throw new InvalidOperationException("nessuna connessione deve partire"));
        DeviceAccess access = DeviceAccess.Of(new ApiAccess { Kind = ApiAccess.UniFi, Key = "chiave", Address = console });

        AccessTest test = await reader.TestAsync(host, access);

        Assert.Equal((SnmpReport.NotLocal, ApiAccess.UniFi), (test.Report.Error, test.Report.Source));
        Assert.Equal((false, "API UniFi solo verso la rete locale: l'apparato o la console non hanno un indirizzo privato."), MapFeed.TestText(host, test));
    }

    [Fact]
    public async Task Snmp_too_is_tried_only_towards_the_local_network()
    {
        SnmpReader reader = new(transport: _ => throw new InvalidOperationException("nessun pacchetto deve partire"));

        AccessTest test = await reader.TestAsync("8.8.8.8", DeviceAccess.Of(SnmpCredentials.FromCommunity("public")));

        Assert.Equal(SnmpReport.NotLocal, test.Report.Error);
        Assert.Equal((false, "SNMP solo verso la rete locale: «8.8.8.8» non è un indirizzo privato."), MapFeed.TestText("8.8.8.8", test));
    }

    [Fact]
    public async Task Snmp_v3_chosen_on_the_card_without_a_user_sends_nothing_and_says_what_is_missing()
    {
        SnmpReader reader = new(transport: _ => throw new InvalidOperationException("senza utente non parte niente"));
        AppSettings settings = new() { SnmpCommunity = "casa" };

        AccessTest test = await reader.TestAsync("192.168.1.2", AccessProfiles.Resolve(settings, AccessProfiles.SnmpV3, "192.168.1.2"));

        Assert.Equal(SnmpReport.V3None, test.Report.Error);
        Assert.Equal((false, "SNMPv3 senza utente: scrivilo nelle Impostazioni › Accessi, SNMP predefinito, o scegli sulla scheda un accesso SNMPv3."), MapFeed.TestText("192.168.1.2", test));
    }

    [Fact]
    public void The_unifi_console_says_how_many_devices_it_has_and_whether_the_address_is_one_of_them()
    {
        SnmpReport console = new("192.168.1.1") { Source = ApiAccess.UniFi };

        Assert.Equal((true, "La console UniFi risponde: 3 apparati nel sito «Default»."),
            MapFeed.TestText("192.168.1.1", new AccessTest(console) { Found = false, Console = true, Devices = 3, Site = "Default" }));
        Assert.Equal((true, "La console UniFi risponde (1 apparato), ma nessuno ha l'indirizzo 192.168.1.1: prova con quello di un suo apparato."),
            MapFeed.TestText("192.168.1.1", new AccessTest(console) { Found = false, Devices = 1 }));

        SnmpReport device = new("192.168.1.2") { Source = ApiAccess.UniFi, Name = "Switch Piano 1", Vendor = "Ubiquiti", Model = "USW-Lite-8-PoE", Ports = [new SnmpPort(1, "rj45", 1, string.Empty)] };
        Assert.Equal((true, "Switch Piano 1 risponde con l'API UniFi · Ubiquiti USW-Lite-8-PoE · 1 porta · 4 apparati sulla console nel sito «Default»."),
            MapFeed.TestText("192.168.1.2", new AccessTest(device) { Devices = 4, Site = "Default" }));
    }

    [Fact]
    public void An_snmp_nas_says_its_version_model_ports_and_disks()
    {
        SnmpReport nas = new("192.168.1.8")
        {
            Version = SnmpPdu.Version3,
            Name = "nas",
            Vendor = "Synology",
            Model = "DS920+",
            Ports = [new SnmpPort(2, "rj45", 1, string.Empty), new SnmpPort(3, "rj45", 2, string.Empty)],
            Disks = [Disk(1), Disk(2), Disk(4)]
        };

        Assert.Equal((true, "nas risponde con SNMPv3 · Synology DS920+ · 2 porte · 3 dischi."), MapFeed.TestText("192.168.1.8", new AccessTest(nas)));
    }

    [Theory]
    [InlineData(SnmpReport.ApiKey, ApiAccess.UniFi, "API UniFi: la chiave non è accettata.")]
    [InlineData(SnmpReport.ApiMissing, ApiAccess.MikroTik, "API MikroTik: niente REST a questo indirizzo")]
    [InlineData(SnmpReport.ApiCertificate, ApiAccess.MikroTik, "API MikroTik: il certificato non è più quello della prima volta.")]
    [InlineData(SnmpReport.ApiDevice, ApiAccess.UniFi, "La console UniFi non ha un apparato con questo indirizzo")]
    [InlineData(SnmpReport.NoAnswer, ApiAccess.UniFi, "L'API UniFi non risponde")]
    [InlineData(SnmpReport.NoAnswer, "snmp", "Nessuna risposta SNMP")]
    [InlineData(SnmpReport.V3Auth, "snmp", "SNMPv3: la password o il tipo di autenticazione non tornano")]
    public void Every_failure_is_told_to_whoever_has_to_fix_it(string error, string source, string start)
    {
        Assert.StartsWith(start, MapFeed.ErrorText("10.0.0.1", new SnmpReport("10.0.0.1") { Error = error, Source = source }), StringComparison.Ordinal);
        Assert.Equal(string.Empty, MapFeed.ErrorText("10.0.0.1", new SnmpReport("10.0.0.1") { Source = source }));
    }

    private static SnmpDisk Disk(int slot) => new(slot, $"Disk {slot}", "WD40EFRX", "ok", "hdd", 0, 35);

    /// <summary>Un router MikroTik finto: risponde ai percorsi REST che conosce, [] agli altri; ricorda chi ha chiesto cosa.</summary>
    private sealed class RouterOs(List<string> asked, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        private static readonly Dictionary<string, string> Answers = new(StringComparer.Ordinal)
        {
            ["/rest/system/identity"] = Identity,
            ["/rest/system/resource"] = Resource,
            ["/rest/system/routerboard"] = """{ "model": "CRS326-24G-2S+", "serial-number": "HEX0123456" }""",
            ["/rest/interface"] = Interfaces,
            ["/rest/interface/ethernet"] = Ethernet
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri uri = request.RequestUri!;
            lock (asked)
            {
                asked.Add($"{uri.Host} {uri.AbsolutePath} {request.Headers.Authorization}");
            }

            if (status != HttpStatusCode.OK)
            {
                return Task.FromResult(new HttpResponseMessage(status));
            }

            string body = Answers.TryGetValue(uri.AbsolutePath, out string? json) ? json : "[]";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
