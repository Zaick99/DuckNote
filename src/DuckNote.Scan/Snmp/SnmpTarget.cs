using System.Net;
using System.Net.Sockets;

namespace DuckNote.Scan.Snmp;

/// <summary>
/// A chi si puo' chiedere via SNMP: solo agli indirizzi della rete locale (privati, link-local,
/// CGNAT, ULA, loopback). La community viaggia in chiaro: non deve uscire verso Internet, nemmeno
/// per un nome scritto male nella mappa.
/// </summary>
public static class SnmpTarget
{
    /// <summary>
    /// L'indirizzo dell'apparato: l'IP scritto o quello del nome. Null se non e' della rete
    /// locale, se il nome non si risolve o se fra i suoi indirizzi ce n'e' anche uno di fuori.
    /// </summary>
    public static async Task<IPAddress?> ResolveAsync(string? host, CancellationToken cancellationToken = default)
    {
        string text = (host ?? string.Empty).Trim();
        if (text.Length is 0 or > 253)
        {
            return null;
        }

        if (text.Contains(':', StringComparison.Ordinal) || text.All(ch => char.IsAsciiDigit(ch) || ch == '.'))
        {
            // un IPv4 vuole i quattro numeri: "10.1" per .NET e' 10.0.0.1, qui non e' niente
            bool v4 = !text.Contains(':', StringComparison.Ordinal);
            return (!v4 || text.Count(ch => ch == '.') == 3) && IPAddress.TryParse(text, out IPAddress? literal) && IsLocal(literal)
                ? Unmapped(literal)
                : null;
        }

        if (!text.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '.' or '_'))
        {
            return null;
        }

        IPAddress[] found;
        try
        {
            found = await Dns.GetHostAddressesAsync(text, cancellationToken).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            return null;
        }
        catch (ArgumentException)
        {
            return null;
        }

        IPAddress[] all = [.. found.Select(Unmapped)];
        return all.Length > 0 && all.All(IsLocal)
            ? all.FirstOrDefault(one => one.AddressFamily == AddressFamily.InterNetwork) ?? all[0]
            : null;
    }

    /// <summary>Un indirizzo della rete locale: 10/8, 172.16/12, 192.168/16, 100.64/10, 169.254/16, 127/8, fc00::/7, fe80::/10, ::1.</summary>
    public static bool IsLocal(IPAddress address)
    {
        address = Unmapped(address);
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            byte[] b = address.GetAddressBytes();
            return b[0] == 10
                || (b[0] == 172 && b[1] is >= 16 and <= 31)
                || (b[0] == 192 && b[1] == 168)
                || (b[0] == 100 && b[1] is >= 64 and <= 127)
                || (b[0] == 169 && b[1] == 254)
                || b[0] == 127;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            byte[] b = address.GetAddressBytes();
            return IPAddress.IsLoopback(address)
                || (b[0] & 0xFE) == 0xFC
                || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80);
        }

        return false;
    }

    private static IPAddress Unmapped(IPAddress address) => address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
}
