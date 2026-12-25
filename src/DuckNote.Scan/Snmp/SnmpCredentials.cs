namespace DuckNote.Scan.Snmp;

/// <summary>
/// L'autenticazione di SNMPv3 (USM, RFC 3414 e 7860): l'HMAC che firma ogni messaggio. Auto la
/// cerca da solo: l'agente risponde "firma sbagliata" a ogni tentativo che non e' il suo.
/// </summary>
public enum SnmpAuth
{
    Auto,
    None,
    Md5,
    Sha1,
    Sha224,
    Sha256,
    Sha384,
    Sha512
}

/// <summary>
/// La cifratura di SNMPv3: DES (RFC 3414), AES-128 (RFC 3826), AES-192/256 con la chiave
/// allungata come nella bozza Blumenthal (net-snmp) o come fa Cisco (bozza Reeder). Auto la
/// cerca da solo, dalla piu' comune.
/// </summary>
public enum SnmpPriv
{
    Auto,
    None,
    Des,
    Aes128,
    Aes192,
    Aes256,
    Aes192Cisco,
    Aes256Cisco
}

/// <summary>
/// Come presentarsi agli agenti SNMP: la community (v1 e v2c) o l'utente di SNMPv3 con le sue
/// password. Con Fallback si prova v3 e, se l'apparato non lo parla o non conosce l'utente, la
/// community. Le password non escono mai di qui: niente ToString con i segreti.
/// </summary>
public sealed record SnmpCredentials
{
    public const string DefaultCommunity = "public";

    /// <summary>2: v2c (e v1 per chi parla solo quello); 1: solo v1 (apparati vecchi); 3: SNMPv3.</summary>
    public int Version { get; init; } = 2;

    public string Community { get; init; } = DefaultCommunity;

    public string User { get; init; } = string.Empty;

    public SnmpAuth Auth { get; init; } = SnmpAuth.Auto;

    public string AuthPassword { get; init; } = string.Empty;

    public SnmpPriv Priv { get; init; } = SnmpPriv.Auto;

    /// <summary>Vuota: la stessa dell'autenticazione (UniFi e tanti altri ne chiedono una sola).</summary>
    public string PrivPassword { get; init; } = string.Empty;

    /// <summary>Il contesto di SNMPv3 (vuoto quasi sempre; "vlan-10" per le tabelle per VLAN di Cisco).</summary>
    public string Context { get; init; } = string.Empty;

    /// <summary>Se v3 non va (nessuna risposta, utente sconosciuto) si prova la community.</summary>
    public bool Fallback { get; init; }

    /// <summary>SNMPv3 con un utente scritto.</summary>
    public bool IsV3 => Version == 3 && User.Length > 0;

    /// <summary>Senza password niente firma: noAuthNoPriv (solo l'utente).</summary>
    public SnmpAuth EffectiveAuth => AuthPassword.Length == 0 ? SnmpAuth.None : Auth;

    /// <summary>Senza firma niente cifratura (USM non la permette).</summary>
    public SnmpPriv EffectivePriv => EffectiveAuth == SnmpAuth.None ? SnmpPriv.None : Priv;

    public string EffectivePrivPassword => PrivPassword.Length > 0 ? PrivPassword : AuthPassword;

    public static SnmpCredentials FromCommunity(string? community) =>
        new() { Community = string.IsNullOrWhiteSpace(community) ? DefaultCommunity : community.Trim() };

    /// <summary>Le stesse credenziali con la community al posto di v3 (per il ripiego).</summary>
    public SnmpCredentials AsCommunity() => FromCommunity(Community);

    /// <summary>Come le si scrive nelle impostazioni: "auto", "none", "md5", "sha", "sha224"...</summary>
    public static SnmpAuth ParseAuth(string? text) => (text ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "none" => SnmpAuth.None,
        "md5" => SnmpAuth.Md5,
        "sha" or "sha1" or "sha-1" => SnmpAuth.Sha1,
        "sha224" or "sha-224" => SnmpAuth.Sha224,
        "sha256" or "sha-256" => SnmpAuth.Sha256,
        "sha384" or "sha-384" => SnmpAuth.Sha384,
        "sha512" or "sha-512" => SnmpAuth.Sha512,
        _ => SnmpAuth.Auto
    };

    public static string Name(SnmpAuth auth) => auth switch
    {
        SnmpAuth.None => "none",
        SnmpAuth.Md5 => "md5",
        SnmpAuth.Sha1 => "sha",
        SnmpAuth.Sha224 => "sha224",
        SnmpAuth.Sha256 => "sha256",
        SnmpAuth.Sha384 => "sha384",
        SnmpAuth.Sha512 => "sha512",
        _ => "auto"
    };

    public static SnmpPriv ParsePriv(string? text) => (text ?? string.Empty).Trim().ToLowerInvariant() switch
    {
        "none" => SnmpPriv.None,
        "des" => SnmpPriv.Des,
        "aes" or "aes128" or "aes-128" => SnmpPriv.Aes128,
        "aes192" or "aes-192" => SnmpPriv.Aes192,
        "aes256" or "aes-256" => SnmpPriv.Aes256,
        "aes192c" or "aes-192-c" => SnmpPriv.Aes192Cisco,
        "aes256c" or "aes-256-c" => SnmpPriv.Aes256Cisco,
        _ => SnmpPriv.Auto
    };

    public static string Name(SnmpPriv priv) => priv switch
    {
        SnmpPriv.None => "none",
        SnmpPriv.Des => "des",
        SnmpPriv.Aes128 => "aes",
        SnmpPriv.Aes192 => "aes192",
        SnmpPriv.Aes256 => "aes256",
        SnmpPriv.Aes192Cisco => "aes192c",
        SnmpPriv.Aes256Cisco => "aes256c",
        _ => "auto"
    };

    /// <summary>Il nome che si legge (nelle impostazioni e nei messaggi): "SHA-256", "AES-128".</summary>
    public static string Label(SnmpAuth auth) => auth switch
    {
        SnmpAuth.None => L.T("Nessuna"),
        SnmpAuth.Md5 => "MD5",
        SnmpAuth.Sha1 => "SHA",
        SnmpAuth.Sha224 => "SHA-224",
        SnmpAuth.Sha256 => "SHA-256",
        SnmpAuth.Sha384 => "SHA-384",
        SnmpAuth.Sha512 => "SHA-512",
        _ => L.T("Automatica")
    };

    public static string Label(SnmpPriv priv) => priv switch
    {
        SnmpPriv.None => L.T("Nessuna"),
        SnmpPriv.Des => "DES",
        SnmpPriv.Aes128 => "AES-128",
        SnmpPriv.Aes192 => "AES-192",
        SnmpPriv.Aes256 => "AES-256",
        SnmpPriv.Aes192Cisco => "AES-192 (Cisco)",
        SnmpPriv.Aes256Cisco => "AES-256 (Cisco)",
        _ => L.T("Automatica")
    };

    /// <summary>Le password non si stampano: nei log e nei messaggi d'errore resta solo chi e' l'utente.</summary>
    public override string ToString() => IsV3
        ? $"SNMPv3 {User} ({Label(EffectiveAuth)}, {Label(EffectivePriv)})"
        : Version == 1 ? "SNMP v1" : "SNMP v2c";
}
