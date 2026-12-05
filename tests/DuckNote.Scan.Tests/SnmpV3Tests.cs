using System.Security.Cryptography;
using System.Text;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Tests;

/// <summary>
/// SNMPv3: le chiavi (i vettori della RFC 3414, gli altri calcolati con Python), lo SHA-224 fatto a
/// mano, le cifrature confrontate con OpenSSL, e le conversazioni con un agente v3 finto scritto a
/// parte: scoperta, firma e cifratura, protocolli trovati da soli, errori detti per nome,
/// orologio riallineato, ripiego sulla community.
/// </summary>
public class SnmpV3Tests
{
    private static readonly byte[] RfcEngine = Convert.FromHexString("000000000000000000000002");

    private static readonly uint[][] SystemGroup =
    [
        SnmpPdu.Oid("1.3.6.1.2.1.1.1.0"),
        SnmpPdu.Oid("1.3.6.1.2.1.1.5.0")
    ];

    // ------------------------------------------------------------------ chiavi

    [Theory]
    [InlineData(SnmpAuth.Md5, "9faf3283884e92834ebc9847d8edd963", "526f5eed9fcce26f8964c2930787d82b")]
    [InlineData(SnmpAuth.Sha1, "9fb5cc0381497b3793528939ff788d5d79145211", "6695febc9288e36282235fc7151f128497b38f3f")]
    [InlineData(SnmpAuth.Sha224, "282a5867ee9aac639ad59df9572c7d3ac0fbc13a905b6df07dbbf00b", "0bd8827c6e29f8065e08e09237f177e410f69b90e1782be682075674")]
    [InlineData(SnmpAuth.Sha256, "ab51014d1e077f6017df2b12bee5f5aa72993177e9bb569c4dff5a4ca0b4afac", "8982e0e549e866db361a6b625d84cccc11162d453ee8ce3a6445c2d6776f0f8b")]
    [InlineData(SnmpAuth.Sha384, "e06eccdf2c68a06ed034723c9c26e0db3b669e1e2efed49150b55377a2e98f383c86fb836857444654b287c93f51ff64", "3b298f16164a11184279d5432bf169e2d2a48307de02b3d3f7e2b4f36eb6f0455a53689a3937eea07319a633d2ccba78")]
    [InlineData(SnmpAuth.Sha512, "7e4396de5aadc77be853819b98c9406265b3a9c37cc3176569847a4e4f6fba63dd3a73d04924d31a63f95a601f9385af6be4ed1b37f87d040f7c6ed6f8d38a91", "22a5a36cedfcc085807a128d7bc6c2382167ad6c0dbc5fdff856740f3d84c099ad1ea87a8db096714d9788bd544047c9021e4229ce27e4c0a69250adfcffbb0b")]
    public void Keys_come_from_the_password_and_the_engine_like_the_rfc(SnmpAuth auth, string ku, string kul)
    {
        // RFC 3414 A.3: "maplesyrup" e l'engine 00..02; gli SHA-2 calcolati con hashlib di Python
        byte[] key = SnmpUsm.PasswordToKey(auth, "maplesyrup");

        Assert.Equal(ku, Convert.ToHexStringLower(key));
        Assert.Equal(kul, Convert.ToHexStringLower(SnmpUsm.Localize(auth, key, RfcEngine)));
        Assert.Equal(kul, Convert.ToHexStringLower(SnmpUsm.AuthKey(auth, "maplesyrup", RfcEngine)));
    }

    [Theory]
    [InlineData(SnmpAuth.Sha1, SnmpPriv.Aes256, "6695febc9288e36282235fc7151f128497b38f3f505e07eb9af25568fa1f5dbe")]
    [InlineData(SnmpAuth.Sha1, SnmpPriv.Aes192, "6695febc9288e36282235fc7151f128497b38f3f505e07eb")]
    [InlineData(SnmpAuth.Sha1, SnmpPriv.Aes256Cisco, "6695febc9288e36282235fc7151f128497b38f3f9b8b6d78936ba6e7d19dfd9c")]
    [InlineData(SnmpAuth.Md5, SnmpPriv.Aes256, "526f5eed9fcce26f8964c2930787d82bfa24a92467426c2f4b09192be10dfaec")]
    [InlineData(SnmpAuth.Md5, SnmpPriv.Aes256Cisco, "526f5eed9fcce26f8964c2930787d82b79eff44a90650ee0a3a40abfac5acc12")]
    [InlineData(SnmpAuth.Sha1, SnmpPriv.Aes128, "6695febc9288e36282235fc7151f1284")]
    [InlineData(SnmpAuth.Md5, SnmpPriv.Des, "526f5eed9fcce26f8964c2930787d82b")]
    public void Long_privacy_keys_are_extended_like_net_snmp_and_cisco(SnmpAuth auth, SnmpPriv priv, string expected)
    {
        Assert.Equal(expected, Convert.ToHexStringLower(SnmpUsm.PrivKey(auth, priv, "maplesyrup", RfcEngine)));
    }

    [Fact]
    public void The_signature_has_the_length_of_rfc_7860()
    {
        Assert.Equal([12, 12, 16, 24, 32, 48], new[] { SnmpAuth.Md5, SnmpAuth.Sha1, SnmpAuth.Sha224, SnmpAuth.Sha256, SnmpAuth.Sha384, SnmpAuth.Sha512 }.Select(SnmpUsm.MacLength));
        Assert.Equal(12, SnmpUsm.Sign(SnmpAuth.Md5, new byte[16], "hello"u8).Length);
        Assert.Equal(48, SnmpUsm.Sign(SnmpAuth.Sha512, new byte[64], "hello"u8).Length);
    }

    // ------------------------------------------------------------------ SHA-224

    [Fact]
    public void Sha224_gives_the_standard_digests_and_hmacs()
    {
        Assert.Equal("23097d223405d8228642a477bda255b32aadbce4bda0b3f7e36c9da7", Convert.ToHexStringLower(Sha224.Hash("abc"u8)));
        Assert.Equal("4e8f0ce90b64661a2b5e84be6d93a7d9b76871062f1814433d04a03d", Convert.ToHexStringLower(Sha224.Hash(Encoding.ASCII.GetBytes(new string('a', 1000)))));

        // RFC 4231, prove 1 e 2
        Assert.Equal("896fb1128abbdf196832107cd49df33f47b4b1169912ba4f53684b22", Convert.ToHexStringLower(Sha224.Hmac(Enumerable.Repeat((byte)0x0b, 20).ToArray(), "Hi There"u8)));
        Assert.Equal("a30e01098bc6dbbf45690f3a7e9e6d0f8bbea2a39e6148008fd05e44", Convert.ToHexStringLower(Sha224.Hmac("Jefe"u8, "what do ya want for nothing?"u8)));
    }

    [Fact]
    public void The_hand_made_core_with_the_sha256_start_is_the_real_sha256()
    {
        Random random = new(7);
        foreach (int length in new[] { 0, 1, 55, 56, 63, 64, 65, 119, 120, 128, 1000, 4097 })
        {
            byte[] data = new byte[length];
            random.NextBytes(data);
            Sha224 hash = new(Sha224.Start256, 32);
            hash.Append(data.AsSpan(0, length / 3));
            hash.Append(data.AsSpan(length / 3));

            Assert.Equal(SHA256.HashData(data), hash.Finish());
        }
    }

    // ------------------------------------------------------------------ cifrature

    [Fact]
    public void Aes_cfb_encrypts_like_openssl()
    {
        // openssl enc -aes-128-cfb / -aes-256-cfb -nopad; IV = riavvii 7, orologio 1234, sale 0102..08
        byte[] plain = [.. Enumerable.Range(0, 37).Select(i => (byte)i)];
        byte[] key = SnmpUsm.PrivKey(SnmpAuth.Sha1, SnmpPriv.Aes128, "maplesyrup", RfcEngine);
        byte[] cipher = SnmpUsm.Encrypt(SnmpPriv.Aes128, key, 7, 1234, 0x0102030405060708, plain, out byte[] salt);

        Assert.Equal("975caae903580371d59b5ba20182f92b45426ffb57419eae5887b89b417be9f741870f2b6d", Convert.ToHexStringLower(cipher));
        Assert.Equal("0102030405060708", Convert.ToHexStringLower(salt));
        Assert.Equal(plain, SnmpUsm.Decrypt(SnmpPriv.Aes128, key, 7, 1234, salt, cipher));

        byte[] key256 = SnmpUsm.PrivKey(SnmpAuth.Sha1, SnmpPriv.Aes256, "maplesyrup", RfcEngine);
        byte[] cipher256 = SnmpUsm.Encrypt(SnmpPriv.Aes256, key256, 7, 1234, 0x0102030405060708, plain, out _);
        Assert.Equal("665dff44d3a09a02ecda50d073fad377a80d165ca959ee5dcd75b395316d2628aabc22b02e", Convert.ToHexStringLower(cipher256));
    }

    [Fact]
    public void Des_cbc_encrypts_like_openssl()
    {
        // chiave e pre-IV dalla chiave MD5 della RFC; sale = riavvii 7 e contatore 0x0a0b0c0d; 37 byte riempiti a 40
        byte[] plain = [.. Enumerable.Range(0, 37).Select(i => (byte)i)];
        byte[] key = SnmpUsm.PrivKey(SnmpAuth.Md5, SnmpPriv.Des, "maplesyrup", RfcEngine);
        byte[] cipher = SnmpUsm.Encrypt(SnmpPriv.Des, key, 7, 0, 0x0a0b0c0d, plain, out byte[] salt);

        Assert.Equal("9135521506deb8d897c9db8e22185f3dfd2593d63a22f379bee673a6fee1da00aba6f41ad000b8b4", Convert.ToHexStringLower(cipher));
        Assert.Equal("000000070a0b0c0d", Convert.ToHexStringLower(salt));
        Assert.Equal(plain, SnmpUsm.Decrypt(SnmpPriv.Des, key, 7, 0, salt, cipher)![..37]);

        // un cifrato DES che non e' fatto di blocchi interi non e' DES
        Assert.Null(SnmpUsm.Decrypt(SnmpPriv.Des, key, 7, 0, salt, cipher[..37]));
        Assert.Null(SnmpUsm.Decrypt(SnmpPriv.Aes128, key, 7, 0, salt[..4], cipher));
    }

    [Theory]
    [InlineData("")]
    [InlineData("30")]
    [InlineData("3003020103")]
    [InlineData("302602010104067075626C6963A019020101020100020100300E300C06082B060102010101000500")]
    [InlineData("30110201033003020101040130040130")]
    public void Broken_or_old_packets_are_not_v3_messages(string hex)
    {
        Assert.Null(SnmpV3.Parse(Convert.FromHexString(hex), SnmpKeys.None));
    }

    // ------------------------------------------------------------------ conversazioni

    [Fact]
    public async Task A_unifi_user_with_sha_and_aes_and_one_password_reads_the_whole_switch()
    {
        ManualClock clock = new();
        FakeV3Agent agent = new(SnmpFakes.Switch(clock), clock);
        agent.Users["duck"] = new FakeUser("duck", "sha1", "una password lunga", "aes128");
        SnmpCredentials credentials = new() { Version = 3, User = "duck", Auth = SnmpAuth.Sha1, AuthPassword = "una password lunga", Priv = SnmpPriv.Aes128 };
        SnmpReadOptions options = new() { Time = clock, Delay = (span, _) => { clock.Advance(span); return Task.CompletedTask; } };

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, credentials, time: clock), "192.168.1.1", null, options);

        Assert.True(report.Ok, report.Error);
        Assert.Equal(SnmpPdu.Version3, report.Version);
        Assert.Equal("sw-core", report.Name);
        Assert.Equal(5, report.Interfaces.Count);
        Assert.Equal(3, report.Neighbors.Count);
        Assert.Equal(1_000_000, report.Interfaces[0].InBps!.Value, 0);

        // la scoperta in chiaro, poi tutto firmato e cifrato
        Assert.Equal(0x04, agent.Flags[0]);
        Assert.All(agent.Flags.Skip(1), flags => Assert.Equal(0x07, flags));
        Assert.Equal([SnmpV3.UnknownEngineIds], agent.Reports);
    }

    [Theory]
    [InlineData("md5", "des", SnmpAuth.Md5, SnmpPriv.Des)]
    [InlineData("sha256", "aes256", SnmpAuth.Sha256, SnmpPriv.Aes256)]
    [InlineData("sha512", "aes192", SnmpAuth.Sha512, SnmpPriv.Aes192)]
    [InlineData("sha1", "aes256c", SnmpAuth.Sha1, SnmpPriv.Aes256Cisco)]
    [InlineData("sha384", "aes128", SnmpAuth.Sha384, SnmpPriv.Aes128)]
    public async Task Every_pair_of_protocols_talks(string auth, string priv, SnmpAuth myAuth, SnmpPriv myPriv)
    {
        ManualClock clock = new();
        FakeV3Agent agent = Agent(clock, new FakeUser("ops", auth, "authentication", priv, "privacy-password"));
        SnmpSession session = new(agent, new SnmpCredentials { Version = 3, User = "ops", Auth = myAuth, AuthPassword = "authentication", Priv = myPriv, PrivPassword = "privacy-password" }, time: clock);

        IReadOnlyList<SnmpBinding>? system = await session.GetAsync(SystemGroup);

        Assert.NotNull(system);
        Assert.Equal("Switch v3", system[0].Value.AsText());
        Assert.Equal(SnmpPdu.Version3, session.Version);
    }

    [Fact]
    public async Task Automatic_finds_the_protocols_and_the_next_reading_does_not_search_again()
    {
        ManualClock clock = new();
        FakeV3Agent agent = Agent(clock, new FakeUser("ops", "md5", "authentication", "des", "privacy-password"));
        SnmpCredentials auto = new() { Version = 3, User = "ops", AuthPassword = "authentication", PrivPassword = "privacy-password" };
        SnmpSession session = new(agent, auto, time: clock);

        IReadOnlyList<SnmpBinding>? system = await session.GetAsync(SystemGroup);

        Assert.NotNull(system);
        Assert.Equal((SnmpAuth.Md5, SnmpPriv.Des), (session.Working.Auth, session.Working.Priv));
        // SHA: firma sbagliata; MD5 con AES-128: l'agente decifra spazzatura e tace (o dice "non decifro"); MD5 con DES: si'
        Assert.Contains(SnmpV3.WrongDigests, agent.Reports);
        int first = session.Requests;

        // la lettura dopo parte coi protocolli trovati: scoperta e una richiesta
        SnmpSession again = new(agent, session.Working, time: clock);
        Assert.NotNull(await again.GetAsync(SystemGroup));
        Assert.Equal(2, again.Requests);
        Assert.True(first > 2);
    }

    [Fact]
    public async Task Without_privacy_or_without_password_the_levels_are_lower()
    {
        ManualClock clock = new();
        FakeV3Agent agent = Agent(clock, new FakeUser("signer", "sha256", "authentication"), new FakeUser("guest"));

        SnmpSession signer = new(agent, new SnmpCredentials { Version = 3, User = "signer", Auth = SnmpAuth.Sha256, AuthPassword = "authentication", Priv = SnmpPriv.None }, time: clock);
        Assert.NotNull(await signer.GetAsync(SystemGroup));
        Assert.Equal(0x05, agent.Flags[^1]);

        SnmpSession guest = new(agent, new SnmpCredentials { Version = 3, User = "guest" }, time: clock);
        Assert.NotNull(await guest.GetAsync(SystemGroup));
        Assert.Equal(0x04, agent.Flags[^1]);
    }

    [Theory]
    [InlineData("ops", "wrong-password", "privacy-password", SnmpReport.V3Auth)]
    [InlineData("nobody", "authentication", "privacy-password", SnmpReport.V3User)]
    [InlineData("ops", "authentication", "wrong-privacy", SnmpReport.V3Priv)]
    public async Task What_is_wrong_is_said_by_name(string user, string password, string privacy, string error)
    {
        ManualClock clock = new();
        FakeV3Agent agent = Agent(clock, new FakeUser("ops", "sha1", "authentication", "aes128", "privacy-password"));
        SnmpCredentials credentials = new() { Version = 3, User = user, Auth = SnmpAuth.Sha1, AuthPassword = password, Priv = SnmpPriv.Aes128, PrivPassword = privacy };

        SnmpReport report = await SnmpTopology.ReadAsync(new SnmpSession(agent, credentials, time: clock), "10.0.0.2", null, new SnmpReadOptions { Time = clock });

        Assert.False(report.Ok);
        Assert.Equal(error, report.Error);
    }

    [Fact]
    public async Task A_user_who_may_not_read_at_that_level_is_told_apart()
    {
        ManualClock clock = new();
        FakeV3Agent agent = Agent(clock, new FakeUser("ops", "sha1", "authentication", "aes128", "authentication", MinimumLevel: 2));
        SnmpSession session = new(agent, new SnmpCredentials { Version = 3, User = "ops", Auth = SnmpAuth.Sha1, AuthPassword = "authentication", Priv = SnmpPriv.None }, time: clock);

        Assert.Null(await session.GetAsync(SystemGroup));
        Assert.Equal(SnmpReport.V3Access, session.Failure);
    }

    [Fact]
    public async Task The_clock_is_realigned_when_the_agent_says_it_is_out_of_the_window()
    {
        ManualClock clock = new();
        FakeV3Agent agent = new(SmallAgent(), clock) { QuietDiscovery = true };
        agent.Users["ops"] = new FakeUser("ops", "sha1", "authentication", "aes128");
        SnmpSession session = new(agent, new SnmpCredentials { Version = 3, User = "ops", Auth = SnmpAuth.Sha1, AuthPassword = "authentication", Priv = SnmpPriv.Aes128 }, time: clock);

        // la scoperta non dice l'orologio: la prima richiesta e' fuori finestra, si riallinea e si riprova
        Assert.NotNull(await session.GetAsync(SystemGroup));
        Assert.Equal([SnmpV3.UnknownEngineIds, SnmpV3.NotInTimeWindows], agent.Reports);

        // il tempo passa da noi come da lui: niente da riallineare
        clock.Advance(TimeSpan.FromMinutes(30));
        Assert.NotNull(await session.GetAsync(SystemGroup));
        Assert.Equal(2, agent.Reports.Count);

        // l'agente si riavvia: lo dice, ci si riallinea
        agent.Boots++;
        Assert.NotNull(await session.GetAsync(SystemGroup));
        Assert.Equal(SnmpV3.NotInTimeWindows, agent.Reports[^1]);
    }

    [Fact]
    public async Task A_forged_answer_does_not_count()
    {
        ManualClock clock = new();
        FakeV3Agent agent = Agent(clock, new FakeUser("ops", "sha1", "authentication", "aes128"));
        agent.ForgeMac = true;
        SnmpSession session = new(agent, new SnmpCredentials { Version = 3, User = "ops", Auth = SnmpAuth.Sha1, AuthPassword = "authentication", Priv = SnmpPriv.Aes128 }, time: clock);

        Assert.Null(await session.GetAsync(SystemGroup));
    }

    [Fact]
    public async Task Without_v3_on_the_device_the_community_is_used_only_if_allowed()
    {
        FakeAgent old = SmallAgent();
        SnmpCredentials v3 = new() { Version = 3, User = "ops", AuthPassword = "authentication", Community = "public" };

        SnmpSession strict = new(old, v3);
        Assert.Null(await strict.GetAsync(SystemGroup));
        Assert.Equal(SnmpReport.NoAnswer, strict.Failure);

        SnmpSession lenient = new(old, v3 with { Fallback = true });
        IReadOnlyList<SnmpBinding>? system = await lenient.GetAsync(SystemGroup);
        Assert.NotNull(system);
        Assert.Equal(SnmpPdu.Version2c, lenient.Version);
    }

    [Fact]
    public async Task The_vlan_tables_use_their_context()
    {
        ManualClock clock = new();
        FakeV3Agent agent = Agent(clock, new FakeUser("ops", "sha1", "authentication", "aes128"));
        agent.Contexts.Add("vlan-10");
        SnmpSession session = new(agent, new SnmpCredentials { Version = 3, User = "ops", Auth = SnmpAuth.Sha1, AuthPassword = "authentication", Priv = SnmpPriv.Aes128 }, time: clock);
        Assert.NotNull(await session.GetAsync(SystemGroup));

        Assert.NotNull(await session.ForVlan(10).GetAsync(SystemGroup));
        SnmpSession unknown = session.ForVlan(20);
        Assert.Null(await unknown.GetAsync(SystemGroup));
        Assert.Equal(SnmpReport.V3Context, unknown.Failure);
    }

    [Fact]
    public void Passwords_are_never_printed()
    {
        SnmpCredentials credentials = new() { Version = 3, User = "ops", Auth = SnmpAuth.Sha256, AuthPassword = "segreto-1", PrivPassword = "segreto-2", Priv = SnmpPriv.Aes128 };

        Assert.DoesNotContain("segreto", credentials.ToString(), StringComparison.Ordinal);
        Assert.Equal("SNMPv3 ops (SHA-256, AES-128)", credentials.ToString());
        Assert.Equal(SnmpPriv.None, (credentials with { AuthPassword = string.Empty }).EffectivePriv);
        Assert.Equal("segreto-1", (credentials with { PrivPassword = string.Empty }).EffectivePrivPassword);
    }

    [Theory]
    [InlineData("SHA", SnmpAuth.Sha1)]
    [InlineData("sha-256", SnmpAuth.Sha256)]
    [InlineData("md5", SnmpAuth.Md5)]
    [InlineData("", SnmpAuth.Auto)]
    [InlineData("qualcosa", SnmpAuth.Auto)]
    public void Auth_names_from_the_settings(string text, SnmpAuth expected)
    {
        Assert.Equal(expected, SnmpCredentials.ParseAuth(text));
        Assert.Equal(expected, SnmpCredentials.ParseAuth(SnmpCredentials.Name(expected)));
    }

    [Theory]
    [InlineData("AES", SnmpPriv.Aes128)]
    [InlineData("aes-256-c", SnmpPriv.Aes256Cisco)]
    [InlineData("des", SnmpPriv.Des)]
    [InlineData("none", SnmpPriv.None)]
    [InlineData("", SnmpPriv.Auto)]
    public void Priv_names_from_the_settings(string text, SnmpPriv expected)
    {
        Assert.Equal(expected, SnmpCredentials.ParsePriv(text));
        Assert.Equal(expected, SnmpCredentials.ParsePriv(SnmpCredentials.Name(expected)));
    }

    // ------------------------------------------------------------------ aiuti

    private static FakeAgent SmallAgent()
    {
        FakeAgent agent = new();
        agent.Text("1.3.6.1.2.1.1.1.0", "Switch v3");
        agent.Text("1.3.6.1.2.1.1.5.0", "sw-v3");
        return agent;
    }

    private static FakeV3Agent Agent(ManualClock clock, params FakeUser[] users)
    {
        FakeV3Agent agent = new(SmallAgent(), clock);
        foreach (FakeUser user in users)
        {
            agent.Users[user.Name] = user;
        }

        return agent;
    }
}
