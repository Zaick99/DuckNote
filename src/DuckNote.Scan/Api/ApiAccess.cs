using System.Net;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Api;

/// <summary>
/// Come leggere un apparato con l'API della sua marca invece che con SNMP: la console UniFi (la
/// chiave dell'API e il sito) o un router MikroTik (utente e password del servizio REST).
/// Address: a chi chiedere (vuoto: l'apparato stesso). Certificates: per ogni indirizzo a cui si
/// chiede, l'impronta SHA-256 del certificato visto la prima volta (le console e i router ne
/// hanno uno fatto da se'; un accesso senza indirizzo vale per tanti apparati, ognuno col suo).
/// Le chiavi e le password non si stampano mai.
/// </summary>
public sealed record ApiAccess
{
    public const string UniFi = "unifi";
    public const string MikroTik = "mikrotik";

    public string Kind { get; init; } = UniFi;

    /// <summary>Il nome dell'accesso nelle Impostazioni (per ricordare il certificato e per la scheda).</summary>
    public string Profile { get; init; } = string.Empty;

    public string Address { get; init; } = string.Empty;

    public string Key { get; init; } = string.Empty;

    public string User { get; init; } = string.Empty;

    public string Password { get; init; } = string.Empty;

    /// <summary>Il sito della console UniFi (nome o riferimento interno); vuoto: "default" o il primo.</summary>
    public string Site { get; init; } = string.Empty;

    /// <summary>Le impronte dei certificati ricordati, per indirizzo (<see cref="CertificateKey"/>).</summary>
    public IReadOnlyDictionary<string, string> Certificates { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>L'impronta ricordata per chi risponde a quell'indirizzo (vuota: nessuna, si ricorda la prima).</summary>
    public string CertificateFor(string written) =>
        Certificates.TryGetValue(CertificateKey(written), out string? fingerprint) ? ApiCertificateCheck.Normalize(fingerprint) : string.Empty;

    /// <summary>La chiave dei certificati: l'indirizzo com'e' scritto (nome o IP, con la porta), minuscolo.</summary>
    public static string CertificateKey(string? written)
    {
        string text = (written ?? string.Empty).Trim().ToLowerInvariant();
        return text.Length > 260 ? text[..260] : text;
    }

    /// <summary>Il nome che si legge: "UniFi", "MikroTik".</summary>
    public static string Label(string? kind) => kind == MikroTik ? "MikroTik" : "UniFi";

    public override string ToString() => $"API {Label(Kind)} {Address}".Trim();
}

/// <summary>
/// Come leggere un apparato: SNMP con le sue credenziali, o l'API di una marca. Profile: il nome
/// dell'accesso scelto nelle Impostazioni (vuoto: quello predefinito).
/// </summary>
public sealed record DeviceAccess
{
    public string Profile { get; init; } = string.Empty;

    public SnmpCredentials Snmp { get; init; } = new();

    public ApiAccess? Api { get; init; }

    public static DeviceAccess Of(SnmpCredentials credentials, string profile = "") => new() { Snmp = credentials, Profile = profile };

    public static DeviceAccess Of(ApiAccess api) => new() { Api = api, Profile = api.Profile };

    public override string ToString() => Api?.ToString() ?? Snmp.ToString();
}

/// <summary>
/// Il controllo del certificato di una console: un certificato vero (catena e nome validi per il
/// sistema) va sempre bene; uno fatto da se' (le console UniFi, i MikroTik) va bene la prima volta
/// e da li' solo se e' lo stesso (l'impronta resta nell'accesso, come per SSH).
/// </summary>
public sealed class ApiCertificateCheck(string? expected)
{
    public string Expected { get; } = Normalize(expected);

    /// <summary>L'impronta SHA-256 del certificato visto (vuota prima della connessione).</summary>
    public string Seen { get; private set; } = string.Empty;

    /// <summary>Il certificato non e' quello di prima: la connessione e' stata rifiutata.</summary>
    public bool Changed { get; private set; }

    /// <summary>Il certificato e' valido per il sistema: non serve ricordarlo.</summary>
    public bool Trusted { get; private set; }

    public bool Check(X509Certificate? certificate, SslPolicyErrors errors)
    {
        if (certificate is null)
        {
            return false;
        }

        Seen = Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
        if (errors == SslPolicyErrors.None)
        {
            Trusted = true;
            return true;
        }

        if (Expected.Length == 0)
        {
            return true;
        }

        Changed = !string.Equals(Seen, Expected, StringComparison.OrdinalIgnoreCase);
        return !Changed;
    }

    /// <summary>Solo le cifre esadecimali, maiuscole: "aa:bb:..." e "AABB..." sono la stessa impronta.</summary>
    public static string Normalize(string? text) => new string([.. (text ?? string.Empty).Where(Uri.IsHexDigit)]).ToUpperInvariant();

    /// <summary>Come la si mostra: a coppie, "AA:BB:CC:...".</summary>
    public static string Pretty(string? text)
    {
        string hex = Normalize(text);
        return string.Join(':', Enumerable.Range(0, hex.Length / 2).Select(i => hex.Substring(i * 2, 2)));
    }
}

/// <summary>
/// Il client HTTPS per le API degli apparati: niente proxy di sistema (sono indirizzi della rete
/// locale), niente redirezioni, tempi corti, il controllo del certificato di <see cref="ApiCertificateCheck"/>.
/// </summary>
public static class ApiHttp
{
    /// <summary>Le risposte piu' grandi di cosi' non si leggono (una console con migliaia di client sta sotto).</summary>
    public const long MostBytes = 32L * 1024 * 1024;

    public static HttpClient Create(ApiCertificateCheck check, TimeSpan? timeout = null)
    {
        SocketsHttpHandler handler = new()
        {
            UseProxy = false,
            AllowAutoRedirect = false,
            UseCookies = false,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(1),
            AutomaticDecompression = DecompressionMethods.All,
            SslOptions = new SslClientAuthenticationOptions
            {
                RemoteCertificateValidationCallback = (_, certificate, _, errors) => check.Check(certificate, errors)
            }
        };

        return new HttpClient(handler, disposeHandler: true)
        {
            Timeout = timeout ?? TimeSpan.FromSeconds(20),
            MaxResponseContentBufferSize = MostBytes
        };
    }

    /// <summary>
    /// L'indirizzo base: "https://" piu' l'host scritto (anche con la porta, "10.0.0.2:8443", e
    /// IPv6 fra quadre). Null se non e' un indirizzo o un nome.
    /// </summary>
    public static Uri? Base(string? address, string path)
    {
        string text = (address ?? string.Empty).Trim();
        if (text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            text = text[8..];
        }

        text = text.TrimEnd('/');
        if (text.Length is 0 or > 260 || text.Contains('/', StringComparison.Ordinal) || text.Contains('@', StringComparison.Ordinal) || text.Any(char.IsWhiteSpace))
        {
            return null;
        }

        // un IPv6 senza quadre ("fe80::1") e' tutto host
        if (text.Count(ch => ch == ':') > 1 && !text.StartsWith('['))
        {
            text = $"[{text}]";
        }

        return Uri.TryCreate($"https://{text}/{path.TrimStart('/')}", UriKind.Absolute, out Uri? uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;
    }

    /// <summary>L'host di un indirizzo scritto con la porta ("10.0.0.2:8443" e' 10.0.0.2).</summary>
    public static string HostOf(string? address) => Base(address, string.Empty)?.IdnHost.Trim('[', ']') ?? string.Empty;

    /// <summary>
    /// L'indirizzo scritto con l'IP gia' risolto al posto del nome (la porta resta): la connessione
    /// va proprio all'indirizzo controllato, non a quello che il nome dira' un attimo dopo.
    /// </summary>
    public static string WithAddress(string? written, System.Net.IPAddress resolved)
    {
        ArgumentNullException.ThrowIfNull(resolved);
        Uri? uri = Base(written, string.Empty);
        string host = resolved.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{resolved}]" : resolved.ToString();
        return uri is { IsDefaultPort: false } ? $"{host}:{uri.Port.ToString(System.Globalization.CultureInfo.InvariantCulture)}" : host;
    }
}
