using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;
using DuckNote.Scan.Api;
using DuckNote.Scan.Snmp;

namespace DuckNote.Notes.Settings;

/// <summary>
/// Un accesso agli apparati della mappa, con un nome: SNMP (v1, v2c, v3) con le sue credenziali,
/// o l'API della marca (la console UniFi con la sua chiave, un router MikroTik con utente e
/// password del servizio REST). Sulla mappa resta solo il nome: le credenziali stanno nelle
/// impostazioni, nella cassaforte quando c'e'. "Vale per" lo assegna da solo agli apparati di
/// quegli indirizzi; quelli senza accesso usano l'SNMP predefinito.
/// </summary>
public sealed class AccessProfile
{
    public const string Snmp = "snmp";
    public const string UniFi = ApiAccess.UniFi;
    public const string MikroTik = ApiAccess.MikroTik;

    public string Name { get; set; } = string.Empty;

    /// <summary>"snmp", "unifi" o "mikrotik".</summary>
    public string Kind { get; set; } = Snmp;

    /// <summary>"1", "2c", "3" o "3+2c" (v3 e, se l'apparato non lo parla, la community).</summary>
    public string SnmpVersion { get; set; } = "2c";

    public string Community { get; set; } = string.Empty;

    public string User { get; set; } = string.Empty;

    public string AuthProtocol { get; set; } = "auto";

    public string AuthPassword { get; set; } = string.Empty;

    public string PrivProtocol { get; set; } = "auto";

    public string PrivPassword { get; set; } = string.Empty;

    public string Context { get; set; } = string.Empty;

    /// <summary>API: a chi chiedere (la console UniFi, il router MikroTik), anche con la porta; vuoto: l'apparato stesso.</summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>API UniFi: la chiave (UniFi Network, Impostazioni, Control Plane, Integrations).</summary>
    public string ApiKey { get; set; } = string.Empty;

    /// <summary>API UniFi: il sito (nome o riferimento interno); vuoto: quello predefinito.</summary>
    public string Site { get; set; } = string.Empty;

    /// <summary>API MikroTik: l'utente e la password del servizio REST.</summary>
    public string ApiUser { get; set; } = string.Empty;

    public string ApiPassword { get; set; } = string.Empty;

    /// <summary>
    /// Le impronte SHA-256 dei certificati visti la prima volta, per indirizzo (le console e i router
    /// ne hanno uno fatto da se'; un accesso senza indirizzo vale per tanti apparati, ognuno col suo).
    /// </summary>
    public Dictionary<string, string> Certificates { get; set; } = new(StringComparer.Ordinal);

    /// <summary>
    /// Gli apparati a cui vale da solo, uno per riga o con le virgole: indirizzi (10.0.0.1), reti
    /// (10.0.0.0/24), intervalli (10.0.0.1-50 o 10.0.0.1-10.0.0.50), nomi (sw-*.example.local).
    /// </summary>
    public string Hosts { get; set; } = string.Empty;

    public bool IsApi => Kind is UniFi or MikroTik;

    /// <summary>Una copia (le finestre modificano quella, le impostazioni restano com'erano fino a Salva).</summary>
    public AccessProfile Copy()
    {
        AccessProfile copy = (AccessProfile)MemberwiseClone();
        copy.Certificates = new Dictionary<string, string>(Certificates ?? [], StringComparer.Ordinal);
        return copy;
    }

    /// <summary>Quante impronte di certificati si tengono per accesso.</summary>
    public const int MostCertificates = 256;

    /// <summary>Le credenziali SNMP dell'accesso.</summary>
    public SnmpCredentials ToSnmpCredentials()
    {
        bool v3 = SnmpVersion is "3" or "3+2c" && !string.IsNullOrWhiteSpace(User);
        return new SnmpCredentials
        {
            Version = v3 ? 3 : SnmpVersion == "1" ? 1 : 2,
            Community = string.IsNullOrWhiteSpace(Community) ? SnmpCredentials.DefaultCommunity : Community.Trim(),
            User = (User ?? string.Empty).Trim(),
            Auth = SnmpCredentials.ParseAuth(AuthProtocol),
            AuthPassword = AuthPassword ?? string.Empty,
            Priv = SnmpCredentials.ParsePriv(PrivProtocol),
            PrivPassword = PrivPassword ?? string.Empty,
            Context = (Context ?? string.Empty).Trim(),
            Fallback = SnmpVersion == "3+2c"
        };
    }

    /// <summary>Come la lettura usa l'accesso: le credenziali SNMP o l'API.</summary>
    public DeviceAccess ToDeviceAccess() => IsApi
        ? DeviceAccess.Of(new ApiAccess
        {
            Kind = Kind,
            Profile = Name,
            Address = (Address ?? string.Empty).Trim(),
            Key = (ApiKey ?? string.Empty).Trim(),
            User = (ApiUser ?? string.Empty).Trim(),
            Password = ApiPassword ?? string.Empty,
            Site = (Site ?? string.Empty).Trim(),
            Certificates = new Dictionary<string, string>(Certificates ?? [], StringComparer.Ordinal)
        })
        : DeviceAccess.Of(ToSnmpCredentials(), Name);

    /// <summary>Come lo si legge nella mappa e nelle Impostazioni: "SNMPv3 · SHA/AES-128", "API UniFi · 10.0.0.1".</summary>
    public string Summary()
    {
        if (Kind == UniFi)
        {
            return Address.Trim().Length > 0 ? $"API UniFi · {Address.Trim()}" : "API UniFi";
        }

        if (Kind == MikroTik)
        {
            return Address.Trim().Length > 0 ? $"API MikroTik · {Address.Trim()}" : L.T("API MikroTik (REST)");
        }

        SnmpCredentials credentials = ToSnmpCredentials();
        return credentials.IsV3
            ? $"SNMPv3 · {SnmpCredentials.Label(credentials.EffectiveAuth)}/{SnmpCredentials.Label(credentials.EffectivePriv)}{(credentials.Fallback ? L.T(", poi v2c") : string.Empty)}"
            : credentials.Version == 1 ? "SNMP v1" : "SNMP v2c";
    }

    /// <summary>Un accesso scritto a mano (o da una versione vecchia) non rompe niente: ogni valore torna in un insieme noto.</summary>
    public AccessProfile Sane()
    {
        // il @ in testa e' degli accessi gia' pronti della scheda (@v1, @v2c, @v3): uno scritto a mano lo perde
        Name = Clip(Clip(Name, 60).TrimStart(AccessProfiles.Reserved), 60);
        Kind = Kind is UniFi or MikroTik ? Kind : Snmp;
        SnmpVersion = SnmpVersion is "1" or "3" or "3+2c" ? SnmpVersion : "2c";
        Community = Clip(Community, 128);
        User = Clip(User, 128);
        AuthProtocol = SnmpCredentials.Name(SnmpCredentials.ParseAuth(AuthProtocol));
        AuthPassword ??= string.Empty;
        PrivProtocol = SnmpCredentials.Name(SnmpCredentials.ParsePriv(PrivProtocol));
        PrivPassword ??= string.Empty;
        Context = Clip(Context, 64);
        Address = Clip(Address, 260);
        ApiKey = Clip(ApiKey, 512);
        Site = Clip(Site, 128);
        ApiUser = Clip(ApiUser, 128);
        ApiPassword ??= string.Empty;
        Certificates = SaneCertificates(Certificates);
        Hosts = (Hosts ?? string.Empty).Length > 4000 ? Hosts![..4000] : Hosts ?? string.Empty;
        return this;
    }

    /// <summary>Le impronte con un indirizzo e un'impronta valida, la chiave minuscola; le altre si perdono.</summary>
    private static Dictionary<string, string> SaneCertificates(Dictionary<string, string>? certificates)
    {
        Dictionary<string, string> sane = new(StringComparer.Ordinal);
        foreach ((string host, string fingerprint) in certificates ?? [])
        {
            string key = ApiAccess.CertificateKey(Clip(host, 260));
            string value = ApiCertificateCheck.Normalize(fingerprint);
            if (key.Length > 0 && value.Length > 0 && sane.Count < MostCertificates)
            {
                sane.TryAdd(key, value);
            }
        }

        return sane;
    }

    private static string Clip(string? text, int most)
    {
        string value = new([.. (text ?? string.Empty).Where(ch => !char.IsControl(ch))]);
        value = value.Trim();
        return value.Length > most ? value[..most] : value;
    }

    /// <summary>Le voci di "Vale per", una per riga o separate da virgole e spazi.</summary>
    public IReadOnlyList<string> HostPatterns() =>
        [.. (Hosts ?? string.Empty).Split(['\n', '\r', ',', ';', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    /// <summary>L'accesso vale da solo per questo apparato (il suo indirizzo o il nome scritto sulla scheda).</summary>
    public bool Covers(string? host)
    {
        string text = (host ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return false;
        }

        IPAddress? address = IPAddress.TryParse(text, out IPAddress? parsed) && (parsed.AddressFamily != AddressFamily.InterNetwork || text.Count(ch => ch == '.') == 3) ? parsed : null;
        foreach (string pattern in HostPatterns())
        {
            if (address is not null ? Matches(pattern, address) : NameMatches(pattern, text))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Un indirizzo contro una voce: lo stesso indirizzo, la rete col prefisso, l'intervallo.</summary>
    public static bool Matches(string pattern, IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        if (IPAddress.TryParse(pattern, out IPAddress? same) && !pattern.Contains('/', StringComparison.Ordinal))
        {
            return same.Equals(address);
        }

        int slash = pattern.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0
            && IPAddress.TryParse(pattern[..slash], out IPAddress? network)
            && network.AddressFamily == address.AddressFamily
            && int.TryParse(pattern[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int prefix))
        {
            byte[] a = address.GetAddressBytes();
            byte[] n = network.GetAddressBytes();
            if (prefix < 0 || prefix > a.Length * 8)
            {
                return false;
            }

            for (int bit = 0; bit < prefix; bit++)
            {
                int mask = 0x80 >> (bit % 8);
                if ((a[bit / 8] & mask) != (n[bit / 8] & mask))
                {
                    return false;
                }
            }

            return true;
        }

        // 10.0.0.1-50 o 10.0.0.1-10.0.0.50 (solo IPv4)
        int dash = pattern.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0 && address.AddressFamily == AddressFamily.InterNetwork && IPAddress.TryParse(pattern[..dash], out IPAddress? from) && from.AddressFamily == AddressFamily.InterNetwork)
        {
            string end = pattern[(dash + 1)..];
            uint start = Number(from);
            uint stop;
            if (IPAddress.TryParse(end, out IPAddress? to) && to.AddressFamily == AddressFamily.InterNetwork && end.Count(ch => ch == '.') == 3)
            {
                stop = Number(to);
            }
            else if (int.TryParse(end, NumberStyles.None, CultureInfo.InvariantCulture, out int last) && last is >= 0 and <= 255)
            {
                stop = (start & 0xFFFFFF00u) | (uint)last;
            }
            else
            {
                return false;
            }

            uint value = Number(address);
            return value >= Math.Min(start, stop) && value <= Math.Max(start, stop);
        }

        return false;
    }

    private static uint Number(IPAddress address)
    {
        byte[] b = address.GetAddressBytes();
        return ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];
    }

    /// <summary>Un nome contro una voce: uguale (senza badare alle maiuscole) o con l'asterisco ("sw-*").</summary>
    public static bool NameMatches(string pattern, string name)
    {
        if (!pattern.Contains('*', StringComparison.Ordinal))
        {
            return string.Equals(pattern, name, StringComparison.OrdinalIgnoreCase);
        }

        string regex = "^" + string.Join(".*", pattern.Split('*').Select(Regex.Escape)) + "$";
        return Regex.IsMatch(name, regex, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(50));
    }
}

/// <summary>Il campo di un accesso che non va.</summary>
public enum AccessField { Name, User, Key, Address, Hosts }

/// <summary>Perche' un accesso non si puo' salvare, e quale campo guardare.</summary>
public sealed record AccessProblem(AccessField Field, string Text);

/// <summary>
/// Gli accessi delle Impostazioni: quale vale per un apparato (quello scelto sulla scheda, poi il
/// primo che lo copre con "Vale per", poi l'SNMP predefinito), cosa non va in uno scritto a mano, e
/// come li vede la pagina della mappa (solo nome, tipo e riassunto: mai le credenziali).
/// </summary>
public static class AccessProfiles
{
    /// <summary>Quanti accessi si tengono.</summary>
    public const int Most = 64;

    /// <summary>
    /// Gli accessi gia' pronti della scheda: l'SNMP predefinito delle Impostazioni con la versione
    /// scelta (v1, v2c, v3). Cominciano con @, che nei nomi degli accessi non si puo' usare.
    /// </summary>
    public const string SnmpV1 = "@v1";

    public const string SnmpV2c = "@v2c";

    public const string SnmpV3 = "@v3";

    /// <summary>Un nome che comincia cosi' e' di un accesso gia' pronto della scheda.</summary>
    public const char Reserved = '@';

    /// <summary>Uno degli accessi gia' pronti della scheda (@v1, @v2c, @v3), senza badare alle maiuscole.</summary>
    public static bool IsBuiltIn(string? name) => BuiltIn(name) is not null;

    private static string? BuiltIn(string? name)
    {
        string wanted = (name ?? string.Empty).Trim();
        return new[] { SnmpV1, SnmpV2c, SnmpV3 }.FirstOrDefault(one => string.Equals(one, wanted, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// L'SNMP predefinito con la versione scelta sulla scheda: la community per v1 e v2c, l'utente
    /// per v3 (senza utente la lettura dice che manca, non ripiega sulla community).
    /// </summary>
    public static SnmpCredentials DefaultSnmp(AppSettings settings, string builtIn)
    {
        ArgumentNullException.ThrowIfNull(settings);
        SnmpCredentials basis = settings.ToSnmpCredentials();
        return BuiltIn(builtIn) switch
        {
            SnmpV1 => basis with { Version = 1, Fallback = false },
            SnmpV3 => basis with { Version = 3, Fallback = false, User = (settings.SnmpUser ?? string.Empty).Trim() },
            _ => basis with { Version = 2, Fallback = false }
        };
    }

    public static AccessProfile? Named(IEnumerable<AccessProfile> profiles, string? name)
    {
        string wanted = (name ?? string.Empty).Trim();
        return wanted.Length == 0 || wanted[0] == Reserved ? null : profiles.FirstOrDefault(one => string.Equals(one.Name, wanted, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// L'accesso di un apparato: quello scelto sulla scheda se c'e' ancora, poi il primo che copre
    /// l'indirizzo o il nome; null: il predefinito (anche per gli accessi gia' pronti, @v1 @v2c @v3).
    /// </summary>
    public static AccessProfile? For(IEnumerable<AccessProfile> profiles, string? chosen, params string?[] hosts)
    {
        if (IsBuiltIn(chosen))
        {
            return null;
        }

        List<AccessProfile> list = [.. profiles];
        return Named(list, chosen) ?? list.FirstOrDefault(one => hosts.Any(one.Covers));
    }

    /// <summary>Come leggere un apparato con le impostazioni di adesso.</summary>
    public static DeviceAccess Resolve(AppSettings settings, string? chosen, params string?[] hosts)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (BuiltIn(chosen) is { } builtIn)
        {
            return DeviceAccess.Of(DefaultSnmp(settings, builtIn));
        }

        return For(settings.AccessProfiles, chosen, hosts)?.ToDeviceAccess() ?? DeviceAccess.Of(settings.ToSnmpCredentials());
    }

    /// <summary>
    /// Le console UniFi a cui chiedere un apparato che in SNMP non risponde, se il suo accesso e'
    /// «Automatico» (chosen vuoto) e si legge in SNMP: gli accessi API UniFi con l'indirizzo della
    /// console scritto; quelli senza (la console e' l'apparato che lo usa) all'indirizzo degli
    /// apparati della mappa che si leggono con quell'accesso (seen: nome dell'accesso, indirizzo). La
    /// chiave va solo dove va gia' quando si legge con quell'accesso. Vuoto in tutti gli altri casi.
    /// </summary>
    public static IReadOnlyList<ApiAccess> Consoles(AppSettings settings, string? chosen, DeviceAccess resolved, IEnumerable<(string Access, string Host)>? seen = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(resolved);
        if ((chosen ?? string.Empty).Trim().Length > 0 || resolved.Api is not null)
        {
            return [];
        }

        List<(string Access, string Host)> mapped = [.. seen ?? []];
        List<ApiAccess> consoles = [];
        foreach (AccessProfile profile in settings.AccessProfiles.Where(one => one.Kind == AccessProfile.UniFi))
        {
            if (profile.ToDeviceAccess().Api is not { } api)
            {
                continue;
            }

            if (api.Address.Length > 0)
            {
                consoles.Add(api);
                continue;
            }

            foreach (string host in mapped
                .Where(one => string.Equals(one.Access.Trim(), profile.Name.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(one => one.Host.Trim())
                .Where(host => host.Length is > 0 and <= 253)
                .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                consoles.Add(api with { Address = host });
            }
        }

        return consoles;
    }

    /// <summary>Cosa non va in un accesso (null: niente). others: gli altri accessi, per il nome ripetuto.</summary>
    public static AccessProblem? Problem(AccessProfile profile, IEnumerable<AccessProfile> others)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string name = (profile.Name ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return new AccessProblem(AccessField.Name, L.T("Scrivi un nome per l'accesso: è quello che si sceglie sulla mappa."));
        }

        if (name[0] == Reserved)
        {
            return new AccessProblem(AccessField.Name, L.T("Un nome che comincia con @ è degli accessi già pronti della scheda: scegline un altro."));
        }

        if (others.Any(one => !ReferenceEquals(one, profile) && string.Equals(one.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            return new AccessProblem(AccessField.Name, L.F($"C'è già un accesso che si chiama «{name}»."));
        }

        if (profile.Kind == AccessProfile.Snmp && profile.SnmpVersion is "3" or "3+2c" && string.IsNullOrWhiteSpace(profile.User))
        {
            return new AccessProblem(AccessField.User, L.T("SNMPv3 vuole il nome dell'utente."));
        }

        if (profile.Kind == AccessProfile.UniFi && string.IsNullOrWhiteSpace(profile.ApiKey))
        {
            return new AccessProblem(AccessField.Key, L.T("L'API UniFi vuole la chiave: la crei in UniFi Network, Impostazioni › Control Plane › Integrations."));
        }

        if (profile.Kind == AccessProfile.MikroTik && string.IsNullOrWhiteSpace(profile.ApiUser))
        {
            return new AccessProblem(AccessField.User, L.T("L'API MikroTik vuole l'utente (e la sua password)."));
        }

        if (profile.IsApi && profile.Address.Trim().Length > 0 && ApiHttp.Base(profile.Address, string.Empty) is null)
        {
            return new AccessProblem(AccessField.Address, L.F($"«{profile.Address.Trim()}» non è un indirizzo: scrivi l'IP o il nome, con la porta se non è la 443."));
        }

        foreach (string pattern in profile.HostPatterns())
        {
            if (!LooksLikeHost(pattern))
            {
                return new AccessProblem(AccessField.Hosts, L.F($"«{pattern}» in «Vale per» non è un indirizzo, una rete, un intervallo o un nome."));
            }
        }

        return null;
    }

    private static bool LooksLikeHost(string pattern)
    {
        if (IPAddress.TryParse(pattern, out _))
        {
            return true;
        }

        int slash = pattern.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0)
        {
            return IPAddress.TryParse(pattern[..slash], out IPAddress? network)
                && int.TryParse(pattern[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out int prefix)
                && prefix <= (network.AddressFamily == AddressFamily.InterNetwork ? 32 : 128);
        }

        int dash = pattern.IndexOf('-', StringComparison.Ordinal);
        if (dash > 0 && IPAddress.TryParse(pattern[..dash], out IPAddress? from) && from.AddressFamily == AddressFamily.InterNetwork)
        {
            string end = pattern[(dash + 1)..];
            return (IPAddress.TryParse(end, out IPAddress? to) && to.AddressFamily == AddressFamily.InterNetwork)
                || (int.TryParse(end, NumberStyles.None, CultureInfo.InvariantCulture, out int last) && last <= 255);
        }

        return pattern.Length <= 253 && pattern.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '.' or '_' or '*');
    }

    /// <summary>
    /// Gli accessi come li vede la pagina della mappa: nome, tipo, versione SNMP (per metterli sotto
    /// v1, v2c o v3 nella scheda), riassunto. Niente credenziali.
    /// </summary>
    public static List<Dictionary<string, string>> ForPage(IEnumerable<AccessProfile> profiles) =>
    [
        .. profiles.Where(one => one.Name.Trim().Length > 0 && one.Name.Trim()[0] != Reserved).Select(one => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["name"] = one.Name.Trim(),
            ["kind"] = one.Kind,
            ["version"] = one.Kind == AccessProfile.Snmp ? one.SnmpVersion : string.Empty,
            ["label"] = one.Summary()
        })
    ];

    /// <summary>
    /// Un accesso nuovo come lo chiede la scheda della mappa («Nuovo accesso…»): il tipo e la
    /// versione scelti e un nome che non c'e' ancora (quello proposto, poi con 2, 3...). Le
    /// credenziali le scrive chi lo crea, nella finestra dell'accesso.
    /// </summary>
    public static AccessProfile Preset(string? kind, string? version, string? name, IEnumerable<AccessProfile> existing)
    {
        AccessProfile preset = new AccessProfile
        {
            Kind = kind ?? string.Empty,
            SnmpVersion = version ?? string.Empty,
            Name = name ?? string.Empty
        }.Sane();
        string basis = preset.Name.Length > 0 ? preset.Name : preset.Kind switch
        {
            AccessProfile.UniFi => L.T("Console UniFi"),
            AccessProfile.MikroTik => L.T("Router MikroTik"),
            _ => preset.SnmpVersion is "3" or "3+2c" ? "SNMPv3" : preset.SnmpVersion == "1" ? "SNMP v1" : "SNMP v2c"
        };

        List<AccessProfile> list = [.. existing];
        string candidate = basis;
        for (int n = 2; list.Any(one => string.Equals((one.Name ?? string.Empty).Trim(), candidate, StringComparison.OrdinalIgnoreCase)); n++)
        {
            string suffix = string.Create(CultureInfo.InvariantCulture, $" {n}");
            candidate = (basis.Length + suffix.Length > 60 ? basis[..(60 - suffix.Length)].TrimEnd() : basis) + suffix;
        }

        preset.Name = candidate;
        return preset;
    }

    /// <summary>
    /// L'SNMP predefinito come lo vede la scheda: la versione e se c'e' un utente v3 (per l'accesso
    /// gia' pronto «SNMP v3»). Ne' la community ne' il nome dell'utente.
    /// </summary>
    public static Dictionary<string, object> DefaultForPage(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new Dictionary<string, object>(StringComparer.Ordinal)
        {
            ["version"] = settings.SnmpVersion is "1" or "3" or "3+2c" ? settings.SnmpVersion : "2c",
            ["v3"] = !string.IsNullOrWhiteSpace(settings.SnmpUser)
        };
    }
}
