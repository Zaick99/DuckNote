using System.Diagnostics;
using System.Text.Json;
using DuckNote.Core.Crypto;
using DuckNote.Core.Vault;
using Xunit.Abstractions;

namespace DuckNote.Core.Tests;

/// <summary>
/// La derivazione: quella standard contro i vettori del codice C di riferimento (generati da
/// argon2-cffi, vedi Fixtures/Argon2/riferimento.json), quella storica che resta com'era (e
/// diversa dallo standard coi segmenti lunghi), e il formato che dice quale si usa.
/// </summary>
public class KdfFormatTests(ITestOutputHelper output)
{
    private static readonly string Fixtures = Path.Combine(AppContext.BaseDirectory, "Fixtures");

    public static TheoryData<string> Vectors()
    {
        TheoryData<string> names = [];
        using JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Fixtures, "Argon2", "riferimento.json")));

        foreach (JsonElement vector in doc.RootElement.GetProperty("vettori").EnumerateArray())
        {
            names.Add(vector.GetProperty("nome").GetString()!);
        }

        return names;
    }

    private static (byte[] Password, byte[] Salt, int Memory, int Passes, int Lanes, int Length, string Expected, JsonElement Raw) Vector(string name)
    {
        JsonDocument doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(Fixtures, "Argon2", "riferimento.json")));
        JsonElement v = doc.RootElement.GetProperty("vettori").EnumerateArray().Single(item => item.GetProperty("nome").GetString() == name);
        return (Convert.FromBase64String(v.GetProperty("password").GetString()!), Convert.FromBase64String(v.GetProperty("salt").GetString()!),
            v.GetProperty("memoriaKib").GetInt32(), v.GetProperty("passaggi").GetInt32(), v.GetProperty("corsie").GetInt32(),
            v.GetProperty("lunghezza").GetInt32(), v.GetProperty("argon2id").GetString()!, v.Clone());
    }

    [Theory]
    [MemberData(nameof(Vectors))]
    public void The_standard_derivation_matches_the_reference_C_code(string name)
    {
        var v = Vector(name);
        Stopwatch clock = Stopwatch.StartNew();
        byte[] tag = Argon2idRfc9106.Hash(v.Password, v.Salt, v.Memory, v.Passes, v.Lanes, v.Length);
        output.WriteLine($"{name}: {clock.Elapsed.TotalSeconds:F2} s");

        Assert.Equal(v.Expected, Convert.ToHexString(tag).ToLowerInvariant());
    }

    [Fact]
    public void The_legacy_derivation_is_not_standard_once_a_segment_is_longer_than_two_blocks()
    {
        // stessa password, salt e costi della nota PowerShell: 8192 KiB in una corsia, segmenti di 2048 blocchi
        var v = Vector("fixture-powershell");
        byte[] legacy = LegacyArgon2id.Hash(v.Password, v.Salt, null, null, v.Memory, v.Passes, v.Lanes, v.Length);

        Assert.NotEqual(v.Expected, Convert.ToHexString(legacy).ToLowerInvariant());
    }

    [Fact]
    public void The_PowerShell_key_comes_from_the_legacy_derivation_and_not_from_the_standard_one()
    {
        var v = Vector("fixture-powershell");
        string expectedKek = JsonDocument.Parse(File.ReadAllText(Path.Combine(Fixtures, "PowerShell", "vault-atteso.json"))).RootElement.GetProperty("Kek").GetString()!;
        int iterations = v.Raw.GetProperty("pbkdf2Iterazioni").GetInt32();

        byte[] legacy = KeyDerivation.DeriveKeyEncryptionKey([.. v.Password], v.Salt, new KdfParameters(v.Memory, v.Passes, v.Lanes, iterations, KdfAlgorithm.LegacyDuck));
        byte[] standard = KeyDerivation.DeriveKeyEncryptionKey([.. v.Password], v.Salt, new KdfParameters(v.Memory, v.Passes, v.Lanes, iterations, KdfAlgorithm.Argon2idRfc9106));

        Assert.Equal(expectedKek, Convert.ToBase64String(legacy));
        Assert.NotEqual(expectedKek, Convert.ToBase64String(standard));
        // la chiave standard e' quella che il codice di riferimento ricava con PBKDF2 dopo Argon2id
        Assert.Equal(v.Raw.GetProperty("pbkdf2").GetString(), Convert.ToHexString(standard).ToLowerInvariant());
    }

    [Fact]
    public void A_version_2_container_reads_as_legacy_and_writes_back_byte_for_byte()
    {
        byte[] original = File.ReadAllBytes(Path.Combine(Fixtures, "PowerShell", "store.bin"));
        VaultHeader header = VaultHeader.Parse(original)!;

        Assert.Equal(2, header.FormatVersion);
        Assert.Equal(KdfAlgorithm.LegacyDuck, header.Kdf.Algorithm);
        Assert.Equal(original, header.Serialise());
    }

    [Fact]
    public void A_version_3_container_declares_its_derivation()
    {
        VaultHeader header = new(KdfParameters.Default, new byte[16], new byte[80], new byte[32]);
        byte[] raw = header.Serialise();
        VaultHeader again = VaultHeader.Parse(raw)!;

        Assert.Equal(3, raw[8]);
        Assert.Equal((byte)KdfAlgorithm.Argon2idRfc9106, raw[9]);
        Assert.Equal(3, again.FormatVersion);
        Assert.Equal(KdfParameters.Default, again.Kdf);

        // una derivazione che questa versione non conosce: il file non si legge, non si indovina
        raw[9] = 99;
        Assert.Null(VaultHeader.Parse(raw));
    }

    [Fact]
    public void New_containers_use_the_standard_derivation_with_the_same_costs()
    {
        Assert.Equal(KdfAlgorithm.Argon2idRfc9106, KdfParameters.Default.Algorithm);
        Assert.Equal((256 * 1024, 3, 4, 600_000), (KdfParameters.Default.MemoryKib, KdfParameters.Default.Passes, KdfParameters.Default.Lanes, KdfParameters.Default.Pbkdf2Iterations));
        KdfParameters legacy = KdfParameters.Default with { Algorithm = KdfAlgorithm.LegacyDuck };
        Assert.Equal(KdfParameters.Default, legacy.Upgraded());
    }

    [Fact]
    public void Unlock_times_at_production_costs_are_measured_for_both_derivations()
    {
        byte[] salt = new byte[32];
        Stopwatch clock = Stopwatch.StartNew();
        KeyDerivation.DeriveKeyEncryptionKey("una passphrase di prova"u8.ToArray(), salt, KdfParameters.Default with { Algorithm = KdfAlgorithm.LegacyDuck });
        double legacy = clock.Elapsed.TotalSeconds;
        clock.Restart();
        KeyDerivation.DeriveKeyEncryptionKey("una passphrase di prova"u8.ToArray(), salt, KdfParameters.Default);
        double standard = clock.Elapsed.TotalSeconds;

        output.WriteLine($"256 MiB, 3 passaggi, 4 corsie + PBKDF2 600.000: storica {legacy:F2} s, standard {standard:F2} s ({Environment.ProcessorCount} processori)");
        Assert.InRange(standard, 0, 60);
    }
}
