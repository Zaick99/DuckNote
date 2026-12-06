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
            return Address.Trim().Length > 0 ? $"API MikroTik · {Address.Trim()}" : "API MikroTik (REST)";
        }

        SnmpCredentials credentials = ToSnmpCredentials();
        return credentials.IsV3
            ? $"SNMPv3 · {SnmpCredentials.Label(credentials.EffectiveAuth)}/{SnmpCredentials.Label(credentials.EffectivePriv)}{(credentials.Fallback ? ", poi v2c" : string.Empty)}"
            : credentials.Version == 1 ? "SNMP v1" : "SNMP v2c";
    }

    /// <summary>Un accesso scritto a mano (o da una versione vecchia) non rompe niente: ogni valore torna in un insieme noto.</summary>
    public AccessProfile Sane()
    {
        Name = Clip(Name, 60);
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

/// <summary>
/// Gli accessi delle Impostazioni: quale vale per un apparato (quello scelto sulla scheda, poi il
/// primo che lo copre con "Vale per", poi l'SNMP predefinito), cosa non va in uno scritto a mano, e
/// come li vede la pagina della mappa (solo nome, tipo e riassunto: mai le credenziali).
/// </summary>
public static class AccessProfiles
{
    /// <summary>Quanti accessi si tengono.</summary>
    public const int Most = 64;

    public static AccessProfile? Named(IEnumerable<AccessProfile> profiles, string? name)
    {
        string wanted = (name ?? string.Empty).Trim();
        return wanted.Length == 0 ? null : profiles.FirstOrDefault(one => string.Equals(one.Name, wanted, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>L'accesso di un apparato: quello scelto sulla scheda se c'e' ancora, poi il primo che copre l'indirizzo o il nome; null: il predefinito.</summary>
    public static AccessProfile? For(IEnumerable<AccessProfile> profiles, string? chosen, params string?[] hosts)
    {
        List<AccessProfile> list = [.. profiles];
        return Named(list, chosen) ?? list.FirstOrDefault(one => hosts.Any(one.Covers));
    }

    /// <summary>Come leggere un apparato con le impostazioni di adesso.</summary>
    public static DeviceAccess Resolve(AppSettings settings, string? chosen, params string?[] hosts)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return For(settings.AccessProfiles, chosen, hosts)?.ToDeviceAccess() ?? DeviceAccess.Of(settings.ToSnmpCredentials());
    }

    /// <summary>Cosa non va in un accesso (null: niente). others: gli altri accessi, per il nome ripetuto.</summary>
    public static string? Problem(AccessProfile profile, IEnumerable<AccessProfile> others)
    {
        ArgumentNullException.ThrowIfNull(profile);
        string name = (profile.Name ?? string.Empty).Trim();
        if (name.Length == 0)
        {
            return "Scrivi un nome per l'accesso: è quello che si sceglie sulla mappa.";
        }

        if (others.Any(one => !ReferenceEquals(one, profile) && string.Equals(one.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"C'è già un accesso che si chiama «{name}».";
        }

        if (profile.Kind == AccessProfile.Snmp && profile.SnmpVersion is "3" or "3+2c" && string.IsNullOrWhiteSpace(profile.User))
        {
            return "SNMPv3 vuole il nome dell'utente.";
        }

        if (profile.Kind == AccessProfile.UniFi && string.IsNullOrWhiteSpace(profile.ApiKey))
        {
            return "L'API UniFi vuole la chiave: la crei in UniFi Network, Impostazioni › Control Plane › Integrations.";
        }

        if (profile.Kind == AccessProfile.MikroTik && string.IsNullOrWhiteSpace(profile.ApiUser))
        {
            return "L'API MikroTik vuole l'utente (e la sua password).";
        }

        if (profile.IsApi && profile.Address.Trim().Length > 0 && ApiHttp.Base(profile.Address, string.Empty) is null)
        {
            return $"«{profile.Address.Trim()}» non è un indirizzo: scrivi l'IP o il nome, con la porta se non è la 443.";
        }

        foreach (string pattern in profile.HostPatterns())
        {
            if (!LooksLikeHost(pattern))
            {
                return $"«{pattern}» in «Vale per» non è un indirizzo, una rete, un intervallo o un nome.";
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

    /// <summary>Gli accessi come li vede la pagina della mappa: nome, tipo, riassunto. Niente credenziali.</summary>
    public static List<Dictionary<string, string>> ForPage(IEnumerable<AccessProfile> profiles) =>
    [
        .. profiles.Where(one => one.Name.Trim().Length > 0).Select(one => new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["name"] = one.Name.Trim(),
            ["kind"] = one.Kind,
            ["label"] = one.Summary()
        })
    ];
}
