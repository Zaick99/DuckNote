using System.Text.Json;
using DuckNote.Notes.Settings;
using DuckNote.Scan.Api;
using DuckNote.Scan.Snmp;

namespace DuckNote.Notes.Tests;

/// <summary>
/// Gli accessi per apparato delle Impostazioni: a chi valgono da soli ("Vale per": indirizzi, reti,
/// intervalli, nomi), quale si usa per un apparato, cosa non va in uno scritto male, le credenziali
/// che ne vengono fuori, e che le chiavi non arrivino mai alla pagina ne' in chiaro con la cassaforte.
/// </summary>
public class AccessProfileTests
{
    [Theory]
    [InlineData("10.0.0.1", "10.0.0.1", true)]
    [InlineData("10.0.0.1", "10.0.0.2", false)]
    [InlineData("10.0.0.0/24", "10.0.0.77", true)]
    [InlineData("10.0.0.0/24", "10.0.1.1", false)]
    [InlineData("10.0.0.1-50", "10.0.0.50", true)]
    [InlineData("10.0.0.1-50", "10.0.0.51", false)]
    [InlineData("10.0.0.10-10.0.1.5", "10.0.0.200", true)]
    [InlineData("10.0.0.0/24", "::ffff:10.0.0.5", true)]
    [InlineData("fd00::/64", "fd00::12", true)]
    [InlineData("fd00::/64", "fd01::12", false)]
    [InlineData("sw-*.example.local", "SW-piano1.example.local", true)]
    [InlineData("sw-*.example.local", "ap-sala.example.local", false)]
    [InlineData("nas", "NAS", true)]
    [InlineData("10.0.0.0/24", "10.1", false)]
    [InlineData("10.0.0.1, 10.0.0.2\n192.168.1.0/24", "192.168.1.9", true)]
    [InlineData("", "10.0.0.1", false)]
    public void Vale_per_covers_addresses_networks_ranges_and_names(string patterns, string host, bool covered)
    {
        Assert.Equal(covered, new AccessProfile { Name = "Prova", Hosts = patterns }.Covers(host));
    }

    [Fact]
    public void The_access_chosen_on_the_card_wins_then_the_first_that_covers_the_device()
    {
        AccessProfile switches = new() { Name = "Switch", Hosts = "10.0.0.0/24" };
        AccessProfile core = new() { Name = "Core", Hosts = "10.0.0.1" };
        AccessProfile router = new() { Name = "Router", Kind = AccessProfile.MikroTik, ApiUser = "lettura" };
        List<AccessProfile> profiles = [switches, core, router];

        Assert.Same(router, AccessProfiles.For(profiles, " router ", "10.0.0.1"));
        Assert.Same(switches, AccessProfiles.For(profiles, string.Empty, "10.0.0.1"));
        // un accesso scelto che non c'e' piu': si torna a "Vale per"
        Assert.Same(switches, AccessProfiles.For(profiles, "Cancellato", "10.0.0.9"));
        // l'indirizzo non e' coperto, il nome scritto sulla scheda si'
        AccessProfile names = new() { Name = "Nomi", Hosts = "core-*" };
        Assert.Same(names, AccessProfiles.For([switches, names], null, "core-1", "192.168.5.5"));
        Assert.Null(AccessProfiles.For(profiles, null, "192.168.1.1"));
    }

    [Fact]
    public void Without_an_access_the_device_is_read_with_the_default_snmp()
    {
        AppSettings settings = new() { SnmpCommunity = "casa" };
        settings.AccessProfiles.Add(new AccessProfile
        {
            Name = "UniFi",
            Kind = AccessProfile.UniFi,
            Address = " 192.168.1.1 ",
            ApiKey = " chiave ",
            Site = " default ",
            Hosts = "192.168.1.0/24"
        });

        DeviceAccess outside = AccessProfiles.Resolve(settings, null, "10.0.0.5");
        Assert.Null(outside.Api);
        Assert.Equal(("casa", string.Empty), (outside.Snmp.Community, outside.Profile));

        DeviceAccess inside = AccessProfiles.Resolve(settings, null, "192.168.1.20");
        Assert.NotNull(inside.Api);
        Assert.Equal((ApiAccess.UniFi, "UniFi", "192.168.1.1", "chiave", "default"), (inside.Api.Kind, inside.Profile, inside.Api.Address, inside.Api.Key, inside.Api.Site));
    }

    [Theory]
    [InlineData("3", true, false, 3)]
    [InlineData("3+2c", true, true, 3)]
    [InlineData("2c", false, false, 2)]
    [InlineData("1", false, false, 1)]
    public void The_snmp_version_of_an_access_gives_its_credentials(string version, bool v3, bool fallback, int expected)
    {
        AccessProfile profile = new()
        {
            Name = "Prova",
            SnmpVersion = version,
            Community = " ufficio ",
            User = " lettura ",
            AuthProtocol = "sha256",
            AuthPassword = "segreta-auth",
            PrivProtocol = "aes",
            Context = " vlan-10 "
        };

        SnmpCredentials credentials = profile.ToSnmpCredentials();

        Assert.Equal((v3, fallback, expected), (credentials.IsV3, credentials.Fallback, credentials.Version));
        Assert.Equal(("ufficio", "lettura", "vlan-10"), (credentials.Community, credentials.User, credentials.Context));
        Assert.Equal((SnmpAuth.Sha256, SnmpPriv.Aes128), (credentials.Auth, credentials.Priv));
        Assert.Equal(2, new AccessProfile { SnmpVersion = "3", User = string.Empty }.ToSnmpCredentials().Version);
        Assert.Equal(SnmpCredentials.DefaultCommunity, new AccessProfile().ToSnmpCredentials().Community);
    }

    [Fact]
    public void Each_access_says_what_it_is_in_one_line()
    {
        Assert.Equal("SNMPv3 · SHA-256/AES-128, poi v2c",
            new AccessProfile { SnmpVersion = "3+2c", User = "lettura", AuthProtocol = "sha256", AuthPassword = "x", PrivProtocol = "aes" }.Summary());
        Assert.Equal("SNMP v2c", new AccessProfile().Summary());
        Assert.Equal("SNMP v1", new AccessProfile { SnmpVersion = "1" }.Summary());
        Assert.Equal("API UniFi · 192.168.1.1", new AccessProfile { Kind = AccessProfile.UniFi, Address = "192.168.1.1" }.Summary());
        Assert.Equal("API MikroTik (REST)", new AccessProfile { Kind = AccessProfile.MikroTik }.Summary());
    }

    [Fact]
    public void What_is_wrong_with_an_access_is_said_before_saving()
    {
        AccessProfile good = new() { Name = "Switch", Hosts = "10.0.0.0/24, 10.0.1.1-20, sw-*.example.local" };
        List<AccessProfile> all = [good];

        Assert.Null(AccessProfiles.Problem(good, all));
        Assert.Contains("nome", AccessProfiles.Problem(new AccessProfile { Name = " " }, all), StringComparison.Ordinal);
        Assert.Contains("già un accesso", AccessProfiles.Problem(new AccessProfile { Name = "SWITCH" }, all), StringComparison.Ordinal);
        Assert.Contains("utente", AccessProfiles.Problem(new AccessProfile { Name = "v3", SnmpVersion = "3" }, all), StringComparison.Ordinal);
        Assert.Contains("chiave", AccessProfiles.Problem(new AccessProfile { Name = "UniFi", Kind = AccessProfile.UniFi }, all), StringComparison.Ordinal);
        Assert.Contains("utente", AccessProfiles.Problem(new AccessProfile { Name = "Router", Kind = AccessProfile.MikroTik }, all), StringComparison.Ordinal);
        Assert.Contains("non è un indirizzo",
            AccessProfiles.Problem(new AccessProfile { Name = "UniFi", Kind = AccessProfile.UniFi, ApiKey = "k", Address = "https://192.168.1.1/manage" }, all), StringComparison.Ordinal);
        Assert.Contains("«10.0.0.0/40»",
            AccessProfiles.Problem(new AccessProfile { Name = "Reti", Hosts = "10.0.0.0/40" }, all), StringComparison.Ordinal);
        Assert.Contains("«sw?»", AccessProfiles.Problem(new AccessProfile { Name = "Nomi", Hosts = "sw?" }, all), StringComparison.Ordinal);
    }

    [Fact]
    public void A_hand_written_access_is_made_sane_and_fingerprints_keep_only_hex()
    {
        AccessProfile profile = new()
        {
            Name = "  Rou\u0007ter  ",
            Kind = "telnet",
            SnmpVersion = "4",
            AuthProtocol = "SHA-512",
            PrivProtocol = "chissà",
            Community = null!,
            Address = null!,
            Certificates = new Dictionary<string, string>
            {
                [" Router.Example.Local:8443 "] = "aa:bb:cc:dd",
                ["10.0.0.2"] = "xyz"
            }
        };

        profile.Sane();

        Assert.Equal(("Router", AccessProfile.Snmp, "2c", "sha512", "auto"), (profile.Name, profile.Kind, profile.SnmpVersion, profile.AuthProtocol, profile.PrivProtocol));
        Assert.Equal(string.Empty, profile.Community + profile.Address);
        // la chiave e' l'indirizzo minuscolo, l'impronta solo le cifre; quella senza cifre si perde
        Assert.Equal(["router.example.local:8443"], profile.Certificates.Keys);
        Assert.Equal("AABBCCDD", profile.Certificates["router.example.local:8443"]);
    }

    [Fact]
    public void The_list_of_accesses_has_no_holes_no_repeated_names_and_a_limit()
    {
        List<AccessProfile?> written = [null, new() { Name = "Switch" }, new() { Name = " switch " }, new() { Name = "" }, new() { Name = "Router" }];
        for (int i = 0; i < 80; i++)
        {
            written.Add(new AccessProfile { Name = $"Accesso {i}" });
        }

        List<AccessProfile> sane = AppSettings.SaneProfiles(written);

        Assert.Equal(AccessProfiles.Most, sane.Count);
        Assert.Equal(["Switch", "Router", "Accesso 0"], sane.Take(3).Select(one => one.Name));
    }

    [Fact]
    public void The_map_page_sees_only_name_kind_and_summary()
    {
        List<AccessProfile> profiles =
        [
            new() { Name = "Switch", SnmpVersion = "3", User = "MARCATORE-UTENTE", AuthPassword = "MARCATORE-AUTH", PrivPassword = "MARCATORE-PRIV", Community = "MARCATORE-COMMUNITY" },
            new() { Name = "UniFi", Kind = AccessProfile.UniFi, ApiKey = "MARCATORE-CHIAVE", Address = "192.168.1.1" },
            new() { Name = "Router", Kind = AccessProfile.MikroTik, ApiUser = "MARCATORE-API", ApiPassword = "MARCATORE-PASSWORD" }
        ];

        List<Dictionary<string, string>> page = AccessProfiles.ForPage(profiles);
        string json = JsonSerializer.Serialize(page);

        Assert.DoesNotContain("MARCATORE", json, StringComparison.Ordinal);
        Assert.All(page, one => Assert.Equal(["name", "kind", "label"], one.Keys));
        Assert.Equal(["Switch", "UniFi", "Router"], page.Select(one => one["name"]));
        Assert.Equal("API UniFi · 192.168.1.1", page[1]["label"]);
    }

    [Fact]
    public void With_the_vault_the_accesses_and_their_keys_never_reach_settings_json()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ducknote-access-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "settings.json");
            AppSettings settings = new();
            settings.AccessProfiles.Add(new AccessProfile { Name = "MARCATORE-NOME", Kind = AccessProfile.UniFi, ApiKey = "MARCATORE-CHIAVE", Address = "192.168.1.1" });
            settings.AccessProfiles.Add(new AccessProfile
            {
                Name = "Router",
                Kind = AccessProfile.MikroTik,
                ApiUser = "lettura",
                ApiPassword = "MARCATORE-PASSWORD",
                Certificates = new Dictionary<string, string> { ["192.168.88.1"] = "AABB" }
            });
            Assert.True(ReservedSettings.Any(settings));

            // senza cassaforte stanno in settings.json, e si rileggono uguali
            Assert.True(settings.Save(path));
            AppSettings loaded = AppSettings.Load(path);
            Assert.Equal(["MARCATORE-NOME", "Router"], loaded.AccessProfiles.Select(one => one.Name));
            Assert.Equal(("MARCATORE-CHIAVE", "AABB"), (loaded.AccessProfiles[0].ApiKey, loaded.AccessProfiles[1].Certificates["192.168.88.1"]));

            // con la cassaforte: vanno a lei, settings.json li scrive vuoti, in memoria restano
            string reserved = ReservedSettings.Take(settings);
            Assert.True(settings.Save(path));
            Assert.DoesNotContain("MARCATORE", File.ReadAllText(path), StringComparison.Ordinal);
            Assert.Equal(2, settings.AccessProfiles.Count);

            // al blocco escono dalla memoria; allo sblocco tornano
            ReservedSettings.Clear(settings);
            Assert.Empty(settings.AccessProfiles);
            ReservedSettings.Read(settings, reserved);
            Assert.Equal(["MARCATORE-NOME", "Router"], settings.AccessProfiles.Select(one => one.Name));
            Assert.Equal("MARCATORE-PASSWORD", settings.AccessProfiles[1].ApiPassword);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void A_copy_does_not_share_the_fingerprints()
    {
        AccessProfile profile = new() { Name = "Router", Certificates = new Dictionary<string, string> { ["10.0.0.1"] = "AA" } };

        AccessProfile copy = profile.Copy();
        copy.Certificates["10.0.0.2"] = "BB";

        Assert.Single(profile.Certificates);
    }
}
