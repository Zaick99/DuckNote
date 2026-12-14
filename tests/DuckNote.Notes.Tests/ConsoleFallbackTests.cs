using System.Net;
using System.Text;
using DuckNote.App.Scanning;
using DuckNote.Notes.Settings;
using DuckNote.Scan.Api;
using DuckNote.Scan.Snmp;

namespace DuckNote.Notes.Tests;

/// <summary>
/// Un apparato con l'accesso «Automatico» che in SNMP non risponde (un AP UniFi senza agente, un
/// UNAS): lo si chiede alle console UniFi delle Impostazioni. La chiave va solo all'indirizzo della
/// console, mai all'apparato; un accesso scelto sulla scheda resta quello e basta.
/// </summary>
public class ConsoleFallbackTests
{
    private const string Ap = "00:11:22:aa:00:20";
    private const string Nas = "00:11:22:aa:00:30";

    [Fact]
    public async Task An_automatic_device_silent_in_snmp_is_read_by_the_unifi_console_that_knows_it()
    {
        List<string> asked = [];
        SnmpReader reader = new(transport: _ => new Silent(), http: _ => new HttpClient(new UniFiConsole(asked)));
        AppSettings settings = Settings(new AccessProfile { Name = "UniFi", Kind = AccessProfile.UniFi, Address = "192.168.1.1", ApiKey = "chiave-console" });
        DeviceAccess how = AccessProfiles.Resolve(settings, string.Empty, "192.168.1.20");

        Dictionary<string, object?>? feed = await reader.ReadAsync("192.168.1.20", how, "Ubiquiti Inc.", Ap, AccessProfiles.Consoles(settings, string.Empty, how));

        Assert.NotNull(feed);
        Assert.True((bool)feed["ok"]!);
        Assert.Equal(string.Empty, (string)feed["failure"]!);
        Assert.Equal(("UniFi", ApiAccess.UniFi, "AP Ufficio", "ap"), ((string)feed["access"]!, (string)feed["source"]!, (string)feed["name"]!, (string)feed["kind"]!));
        Assert.Equal("Non risponde in SNMP: l'ha letto la console UniFi, con le porte e l'uplink che conosce lei.", (string)feed["hint"]!);
        // la chiave e' andata solo alla console, e solo con GET
        Assert.NotEmpty(asked);
        Assert.All(asked, one => Assert.StartsWith("GET 192.168.1.1 ", one, StringComparison.Ordinal));
        Assert.All(asked, one => Assert.EndsWith(" chiave-console", one, StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_unas_behind_the_console_is_not_asked_with_the_console_key_only_told_how()
    {
        List<string> asked = [];
        SnmpReader reader = new(transport: _ => new Silent(), http: _ => new HttpClient(new UniFiConsole(asked)));
        AppSettings settings = Settings(new AccessProfile { Name = "UniFi", Kind = AccessProfile.UniFi, Address = "192.168.1.1", ApiKey = "chiave-console" });
        DeviceAccess how = AccessProfiles.Resolve(settings, string.Empty, "192.168.1.30");

        Dictionary<string, object?>? feed = await reader.ReadAsync("192.168.1.30", how, "Ubiquiti Inc.", Nas, AccessProfiles.Consoles(settings, string.Empty, how));

        Assert.True((bool)feed!["ok"]!);
        Assert.Equal(("Archivio", "UniFi"), ((string)feed["name"]!, (string)feed["access"]!));
        Assert.StartsWith("I dischi di un UNAS li dice solo l'UNAS", (string)feed["hint"]!, StringComparison.Ordinal);
        Assert.DoesNotContain(asked, one => one.Contains("192.168.1.30", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_device_the_console_does_not_know_keeps_the_snmp_failure()
    {
        List<string> asked = [];
        SnmpReader reader = new(transport: _ => new Silent(), http: _ => new HttpClient(new UniFiConsole(asked)));
        AppSettings settings = Settings(new AccessProfile { Name = "UniFi", Kind = AccessProfile.UniFi, Address = "192.168.1.1", ApiKey = "chiave-console" });
        DeviceAccess how = AccessProfiles.Resolve(settings, string.Empty, "192.168.1.77");

        Dictionary<string, object?>? feed = await reader.ReadAsync("192.168.1.77", how, string.Empty, string.Empty, AccessProfiles.Consoles(settings, string.Empty, how));

        Assert.False((bool)feed!["ok"]!);
        Assert.Equal(("snmp", string.Empty, SnmpReport.NoAnswer), ((string)feed["source"]!, (string)feed["access"]!, (string)feed["failure"]!));
        Assert.StartsWith("Nessuna risposta SNMP", (string)feed["error"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_unifi_access_without_the_console_address_asks_the_map_device_that_uses_it()
    {
        List<string> asked = [];
        SnmpReader reader = new(transport: _ => new Silent(), http: _ => new HttpClient(new UniFiConsole(asked)));
        AppSettings settings = Settings(new AccessProfile { Name = "UniFi casa", Kind = AccessProfile.UniFi, ApiKey = "chiave-casa" });
        DeviceAccess how = AccessProfiles.Resolve(settings, string.Empty, "192.168.1.20");
        // la Dream Machine sulla mappa si legge con «UniFi casa»: la console e' lei
        IReadOnlyList<ApiAccess> consoles = AccessProfiles.Consoles(settings, string.Empty, how, [("unifi casa", "192.168.1.1")]);

        Dictionary<string, object?>? feed = await reader.ReadAsync("192.168.1.20", how, "Ubiquiti Inc.", Ap, consoles);

        Assert.True((bool)feed!["ok"]!);
        Assert.Equal(("UniFi casa", "AP Ufficio"), ((string)feed["access"]!, (string)feed["name"]!));
        Assert.NotEmpty(asked);
        Assert.All(asked, one => Assert.StartsWith("GET 192.168.1.1 ", one, StringComparison.Ordinal));
        Assert.All(asked, one => Assert.EndsWith(" chiave-casa", one, StringComparison.Ordinal));
    }

    [Fact]
    public void Only_automatic_snmp_reads_fall_back_to_consoles_with_an_address_or_seen_on_the_map()
    {
        AccessProfile console = new() { Name = "UniFi", Kind = AccessProfile.UniFi, Address = "192.168.1.1", ApiKey = "a" };
        AccessProfile here = new() { Name = "UniFi qui", Kind = AccessProfile.UniFi, ApiKey = "b" };
        AccessProfile snmp = new() { Name = "Switch", Kind = AccessProfile.Snmp, SnmpVersion = "2c", Community = "casa" };
        AccessProfile mikrotik = new() { Name = "Router", Kind = AccessProfile.MikroTik, ApiUser = "admin", ApiPassword = "c" };
        AppSettings settings = Settings(console, here, snmp, mikrotik);

        DeviceAccess automatic = AccessProfiles.Resolve(settings, string.Empty, "192.168.1.20");
        // senza l'indirizzo della console, e senza apparati sulla mappa che usano l'accesso: niente
        Assert.Equal(["UniFi"], AccessProfiles.Consoles(settings, string.Empty, automatic).Select(one => one.Profile));
        Assert.Equal(["192.168.1.1"], AccessProfiles.Consoles(settings, string.Empty, automatic).Select(one => one.Address));

        // gli apparati della mappa: solo quelli con un accesso UniFi senza indirizzo, una volta per indirizzo
        IReadOnlyList<ApiAccess> seen = AccessProfiles.Consoles(settings, string.Empty, automatic,
            [("UniFi qui", "192.168.1.2"), ("UniFi QUI", "192.168.1.2"), ("UniFi qui", "udm.example.local"), ("UniFi", "192.168.1.9"),
             ("Switch", "192.168.1.3"), ("Router", "192.168.1.4"), ("Sconosciuto", "192.168.1.5"), ("UniFi qui", "  ")]);
        Assert.Equal(
            [("UniFi", "192.168.1.1", "a"), ("UniFi qui", "192.168.1.2", "b"), ("UniFi qui", "udm.example.local", "b")],
            seen.Select(one => (one.Profile, one.Address, one.Key)));

        // un accesso scelto sulla scheda (SNMP, gia' pronto o API) non ripiega
        Assert.Empty(AccessProfiles.Consoles(settings, "Switch", AccessProfiles.Resolve(settings, "Switch", "192.168.1.20"), [("UniFi qui", "192.168.1.2")]));
        Assert.Empty(AccessProfiles.Consoles(settings, AccessProfiles.SnmpV1, AccessProfiles.Resolve(settings, AccessProfiles.SnmpV1, "192.168.1.20")));
        Assert.Empty(AccessProfiles.Consoles(settings, "UniFi", AccessProfiles.Resolve(settings, "UniFi", "192.168.1.20")));
    }

    [Fact]
    public void The_consoles_sent_by_the_page_are_short_names_and_addresses_at_most_four()
    {
        System.Text.Json.Nodes.JsonNode? sent = System.Text.Json.Nodes.JsonNode.Parse("""
            [
              { "access": "UniFi casa", "host": "192.168.1.1" },
              { "access": "unifi CASA", "host": "192.168.1.1" },
              { "access": "UniFi casa", "host": "192.168.1.1 ; altro" },
              { "access": "", "host": "192.168.1.2" },
              { "access": "UniFi casa", "host": 42 },
              "192.168.1.3",
              { "access": "UniFi ufficio", "host": " udm.example.local " },
              { "access": "UniFi 3", "host": "192.168.1.3" },
              { "access": "UniFi 4", "host": "192.168.1.4" },
              { "access": "UniFi 5", "host": "192.168.1.5" }
            ]
            """);

        Assert.Equal(
            [("UniFi casa", "192.168.1.1"), ("UniFi ufficio", "udm.example.local"), ("UniFi 3", "192.168.1.3"), ("UniFi 4", "192.168.1.4")],
            MapFeed.Consoles(sent));
        Assert.Empty(MapFeed.Consoles(null));
        Assert.Empty(MapFeed.Consoles(System.Text.Json.Nodes.JsonNode.Parse("""{ "access": "UniFi", "host": "192.168.1.1" }""")));
        Assert.Empty(MapFeed.Consoles(System.Text.Json.Nodes.JsonNode.Parse($$"""[{ "access": "{{new string('a', 65)}}", "host": "192.168.1.1" }]""")));
    }

    private static AppSettings Settings(params AccessProfile[] profiles) => new() { SnmpCommunity = "casa", AccessProfiles = [.. profiles] };

    /// <summary>Un agente SNMP che non risponde mai (SNMP spento, o un apparato che non ce l'ha).</summary>
    private sealed class Silent : ISnmpTransport
    {
        public Task<byte[]?> AskAsync(byte[] request, CancellationToken cancellationToken) => Task.FromResult<byte[]?>(null);
    }

    /// <summary>
    /// Una console UniFi finta (UniFi Network, l'API ufficiale): un sito, un AP e un UNAS; la lettura
    /// classica non c'e' (404). Ricorda metodo, indirizzo, percorso e chiave di ogni domanda.
    /// </summary>
    private sealed class UniFiConsole(List<string> asked) : HttpMessageHandler
    {
        private const string Site = "/proxy/network/integration/v1/sites/s1";

        private static readonly Dictionary<string, string> Answers = new(StringComparer.Ordinal)
        {
            ["/proxy/network/integration/v1/sites"] = """{ "totalCount": 1, "data": [ { "id": "s1", "internalReference": "default", "name": "Default" } ] }""",
            [$"{Site}/devices"] = $$"""
                { "totalCount": 2, "data": [
                  { "id": "ap1", "name": "AP Ufficio", "model": "U6 Pro", "macAddress": "{{Ap}}", "ipAddress": "192.168.1.20", "state": "ONLINE", "features": [ "accessPoint" ] },
                  { "id": "nas1", "name": "Archivio", "model": "UNAS Pro", "macAddress": "{{Nas}}", "ipAddress": "192.168.1.30", "state": "ONLINE", "features": [] } ] }
                """,
            [$"{Site}/devices/ap1"] = $$"""
                { "id": "ap1", "name": "AP Ufficio", "model": "U6 Pro", "macAddress": "{{Ap}}", "ipAddress": "192.168.1.20", "state": "ONLINE", "firmwareVersion": "6.6.77",
                  "interfaces": { "ports": [ { "idx": 1, "state": "UP", "connector": "RJ45", "maxSpeedMbps": 1000, "speedMbps": 1000 } ], "radios": [] } }
                """,
            [$"{Site}/clients"] = """{ "totalCount": 0, "data": [] }"""
        };

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Uri uri = request.RequestUri!;
            string key = request.Headers.TryGetValues("X-API-KEY", out IEnumerable<string>? values) ? string.Join(",", values) : string.Empty;
            lock (asked)
            {
                asked.Add($"{request.Method} {uri.Host} {uri.AbsolutePath} {key}".TrimEnd());
            }

            bool known = uri.Host == "192.168.1.1" && Answers.TryGetValue(uri.AbsolutePath, out string? body);
            return Task.FromResult(known
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Answers[uri.AbsolutePath], Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { Content = new StringContent("{}", Encoding.UTF8, "application/json") });
        }
    }
}
