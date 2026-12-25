using DuckNote.Notes.Settings;

namespace DuckNote.Notes.Tests;

/// <summary>Chi cambia il custode dei segreti (globale) gira da solo, mai insieme alle altre prove.</summary>
[CollectionDefinition("SecretSeal", DisableParallelization = true)]
public sealed class SecretSealCollection;

/// <summary>Le password e le chiavi in settings.json, senza la cassaforte: sigillate, mai perse.</summary>
[Collection("SecretSeal")]
public sealed class SecretSealTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ducknote-seal-" + Guid.NewGuid().ToString("N"));
    private readonly ISecretKeeper _before = SecretSeal.Keeper;

    public SecretSealTests()
    {
        Directory.CreateDirectory(_dir);
        SecretSeal.Keeper = Keeper("uno.key");
    }

    public void Dispose()
    {
        SecretSeal.Keeper = _before;
        Directory.Delete(_dir, recursive: true);
    }

    private KeyedKeeper Keeper(string file) => new("file", new FileKeyStore(Path.Combine(_dir, file)));

    private string SettingsPath => Path.Combine(_dir, "settings.json");

    private static AppSettings WithSecrets()
    {
        AppSettings settings = new() { SnmpAuthPassword = "segreto-snmp-auth", SnmpPrivPassword = "segreto-snmp-priv" };
        settings.AccessProfiles.Add(new AccessProfile { Name = "Console UniFi", Kind = AccessProfile.UniFi, ApiKey = "chiave-api-di-prova" });
        return settings;
    }

    /// <summary>Le prime scritture insieme: una chiave sola, e nessun segreto che resta in chiaro.</summary>
    [Fact]
    public void Writing_together_the_first_time_makes_one_key()
    {
        for (int round = 0; round < 20; round++)
        {
            string file = $"insieme-{round}.key";
            // due copie dell'app: ognuna col suo custode, sullo stesso file
            KeyedKeeper[] copies = [Keeper(file), Keeper(file)];
            byte[][] made = new byte[8][];
            Parallel.For(0, made.Length, i => made[i] = copies[i % 2].Protect("segreto"u8.ToArray()));

            KeyedKeeper after = Keeper(file);
            Assert.All(made, bytes => Assert.Equal("segreto"u8.ToArray(), after.Unprotect(bytes)));
        }
    }

    /// <summary>Un file della chiave rimasto a meta' non lascia i segreti in chiaro da li' in poi.</summary>
    [Fact]
    public void A_broken_key_file_is_made_again()
    {
        File.WriteAllBytes(Path.Combine(_dir, "rotta.key"), [1, 2, 3]);
        SecretSeal.Keeper = Keeper("rotta.key");

        string seal = SecretSeal.Seal("segreto-snmp");

        Assert.True(SecretSeal.IsSealed(seal));
        Assert.Equal("segreto-snmp", SecretSeal.Unseal(seal));
        Assert.Equal(32, new FileInfo(Path.Combine(_dir, "rotta.key")).Length);
    }

    /// <summary>La community di fabbrica non e' un segreto: su un altro computer non risulta da riscrivere.</summary>
    [Fact]
    public void The_factory_community_is_not_sealed()
    {
        Assert.True(WithSecrets().Save(SettingsPath));
        Assert.Contains("\"SnmpCommunity\": \"public\"", File.ReadAllText(SettingsPath), StringComparison.Ordinal);
    }

    [Fact]
    public void Secrets_go_to_disk_sealed_and_come_back()
    {
        Assert.True(WithSecrets().Save(SettingsPath));
        string text = File.ReadAllText(SettingsPath);

        Assert.DoesNotContain("segreto-snmp-auth", text);
        Assert.DoesNotContain("chiave-api-di-prova", text);
        Assert.Contains("dn-sealed:v1:file:", text);

        AppSettings again = AppSettings.Load(SettingsPath);
        Assert.Equal("segreto-snmp-auth", again.SnmpAuthPassword);
        Assert.Equal("segreto-snmp-priv", again.SnmpPrivPassword);
        Assert.Equal("chiave-api-di-prova", Assert.Single(again.AccessProfiles).ApiKey);
        Assert.False(again.SecretsUnreadable);
    }

    [Fact]
    public void An_old_plain_settings_file_is_sealed_at_the_next_save()
    {
        File.WriteAllText(SettingsPath, """{ "SnmpAuthPassword": "vecchia-password" }""");

        AppSettings old = AppSettings.Load(SettingsPath);
        Assert.Equal("vecchia-password", old.SnmpAuthPassword);
        Assert.True(old.Save(SettingsPath));

        Assert.DoesNotContain("vecchia-password", File.ReadAllText(SettingsPath));
        Assert.Equal("vecchia-password", AppSettings.Load(SettingsPath).SnmpAuthPassword);
    }

    [Fact]
    public void A_secret_that_does_not_open_here_is_kept_as_it_was()
    {
        Assert.True(WithSecrets().Save(SettingsPath));
        string sealedText = File.ReadAllText(SettingsPath);

        // un altro computer: un'altra chiave
        SecretSeal.Keeper = Keeper("due.key");
        AppSettings elsewhere = AppSettings.Load(SettingsPath);

        Assert.True(elsewhere.SecretsUnreadable);
        Assert.Equal(string.Empty, elsewhere.SnmpAuthPassword);
        Assert.Equal(string.Empty, Assert.Single(elsewhere.AccessProfiles).ApiKey);

        // salvando altro, i segreti che non si aprivano restano scritti identici
        elsewhere.EditorZoom = 120;
        Assert.True(elsewhere.Save(SettingsPath));
        string after = File.ReadAllText(SettingsPath);
        foreach (string line in sealedText.Split('\n').Where(line => line.Contains("dn-sealed:", StringComparison.Ordinal)))
        {
            Assert.Contains(line.Trim().TrimEnd(','), after);
        }

        // tornati al primo computer, tutto si riapre
        SecretSeal.Keeper = Keeper("uno.key");
        AppSettings home = AppSettings.Load(SettingsPath);
        Assert.Equal("segreto-snmp-auth", home.SnmpAuthPassword);
        Assert.Equal("chiave-api-di-prova", Assert.Single(home.AccessProfiles).ApiKey);
        Assert.Equal(120, home.EditorZoom);
    }
}
