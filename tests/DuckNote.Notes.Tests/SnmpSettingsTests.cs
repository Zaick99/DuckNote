using DuckNote.Notes.Settings;
using DuckNote.Scan.Snmp;

namespace DuckNote.Notes.Tests;

/// <summary>
/// Le impostazioni di SNMP: la versione (community, utente v3, v3 con la community di riserva),
/// le credenziali che ne vengono fuori, e l'utente v3 con le sue password fra i valori riservati
/// (con la cassaforte non si scrivono in chiaro in settings.json).
/// </summary>
public class SnmpSettingsTests
{
    [Fact]
    public void Version_2c_uses_the_community_even_with_a_v3_user_written()
    {
        AppSettings settings = new() { SnmpCommunity = " casa ", SnmpUser = "duck", SnmpAuthPassword = "segreta-auth" };

        SnmpCredentials credentials = settings.ToSnmpCredentials();

        Assert.False(credentials.IsV3);
        Assert.Equal("casa", credentials.Community);
        Assert.Null(settings.ToScanOptions().SnmpV3);
    }

    [Theory]
    [InlineData("3", false)]
    [InlineData("3+2c", true)]
    public void Version_3_uses_the_user_and_3_plus_2c_keeps_the_community_in_reserve(string version, bool fallback)
    {
        AppSettings settings = new()
        {
            SnmpVersion = version,
            SnmpUser = " duck ",
            SnmpAuthProtocol = "sha",
            SnmpAuthPassword = "segreta-auth",
            SnmpPrivProtocol = "aes",
            SnmpContext = " vlan-10 "
        };

        SnmpCredentials credentials = settings.ToSnmpCredentials();

        Assert.True(credentials.IsV3);
        Assert.Equal(("duck", SnmpAuth.Sha1, SnmpPriv.Aes128, "vlan-10", fallback), (credentials.User, credentials.Auth, credentials.Priv, credentials.Context, credentials.Fallback));
        // la cifratura senza password sua usa quella dell'autenticazione (come vuole UniFi)
        Assert.Equal("segreta-auth", credentials.EffectivePrivPassword);
        Assert.Equal("duck", settings.ToScanOptions().SnmpV3?.User);
        // le password non si stampano
        Assert.DoesNotContain("segreta", credentials.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Version_3_without_a_user_falls_back_to_the_community()
    {
        AppSettings settings = new() { SnmpVersion = "3", SnmpUser = "  " };

        Assert.False(settings.ToSnmpCredentials().IsV3);
    }

    [Fact]
    public void A_hand_written_settings_file_is_made_sane()
    {
        AppSettings settings = new()
        {
            SnmpVersion = "4",
            SnmpAuthProtocol = "SHA-256",
            SnmpPrivProtocol = "AES-256",
            SnmpUser = null!,
            SnmpAuthPassword = null!,
            SnmpPrivPassword = null!,
            SnmpContext = null!
        };

        settings.Sane();

        Assert.Equal(("2c", "sha256", "aes256"), (settings.SnmpVersion, settings.SnmpAuthProtocol, settings.SnmpPrivProtocol));
        Assert.Equal(string.Empty, settings.SnmpUser + settings.SnmpAuthPassword + settings.SnmpPrivPassword + settings.SnmpContext);

        settings.SnmpAuthProtocol = "chissa";
        settings.SnmpPrivProtocol = "rot13";
        settings.Sane();
        Assert.Equal(("auto", "auto"), (settings.SnmpAuthProtocol, settings.SnmpPrivProtocol));
    }

    [Fact]
    public void The_v3_user_and_passwords_are_reserved_values()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ducknote-snmp-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string path = Path.Combine(folder, "settings.json");
            AppSettings settings = new()
            {
                SnmpVersion = "3",
                SnmpUser = "MARCATORE-UTENTE",
                SnmpAuthProtocol = "sha",
                SnmpAuthPassword = "MARCATORE-AUTH",
                SnmpPrivPassword = "MARCATORE-PRIV",
                SnmpContext = "MARCATORE-CONTESTO"
            };
            Assert.True(ReservedSettings.Any(settings));

            // con la cassaforte: utente, password e contesto vanno a lei; la versione e i protocolli no
            string reserved = ReservedSettings.Take(settings);
            Assert.True(settings.Save(path));
            string written = File.ReadAllText(path);
            Assert.DoesNotContain("MARCATORE", written);
            Assert.Contains("\"SnmpVersion\": \"3\"", written);
            Assert.Contains("\"SnmpAuthProtocol\": \"sha\"", written);
            Assert.Equal("MARCATORE-AUTH", settings.SnmpAuthPassword);

            // al blocco escono dalla memoria; allo sblocco tornano
            ReservedSettings.Clear(settings);
            Assert.Equal(string.Empty, settings.SnmpUser + settings.SnmpAuthPassword + settings.SnmpPrivPassword + settings.SnmpContext);
            ReservedSettings.Read(settings, reserved);
            Assert.Equal(("MARCATORE-UTENTE", "MARCATORE-AUTH", "MARCATORE-PRIV", "MARCATORE-CONTESTO"),
                (settings.SnmpUser, settings.SnmpAuthPassword, settings.SnmpPrivPassword, settings.SnmpContext));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}
