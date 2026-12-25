using System.Globalization;
using System.Net;
using System.Net.Sockets;
using DuckNote.Scan.Probes;

namespace DuckNote.Scan;

/// <summary>
/// Accendere un apparato da lontano (Wake-on-LAN): il pacchetto magico, sei byte 0xFF e poi il MAC
/// ripetuto sedici volte, in UDP alle porte 9 e 7, sul broadcast generale e su quello di ogni rete
/// locale (e, per un indirizzo fuori dalle reti locali, sul broadcast della sua /24). Arriva solo
/// dove il broadcast passa: di solito le reti a cui il computer e' collegato.
/// </summary>
public static class WakeOnLan
{
    private static readonly int[] Ports = [9, 7];

    /// <summary>I sei byte del MAC (le cifre separate da :, - o . oppure tutte attaccate), o null se non e' un MAC.</summary>
    public static byte[]? ParseMac(string? text)
    {
        string digits = new([.. (text ?? string.Empty).Trim().Where(ch => ch is not (':' or '-' or '.' or ' '))]);

        if (digits.Length != 12 || !digits.All(Uri.IsHexDigit))
        {
            return null;
        }

        byte[] mac = Convert.FromHexString(digits);

        // tutto zero o tutto FF non e' l'indirizzo di un apparato
        return mac.All(b => b == 0) || mac.All(b => b == 0xFF) ? null : mac;
    }

    /// <summary>Il MAC scritto come lo scrive la pagina Rete: AA:BB:CC:DD:EE:FF.</summary>
    public static string Format(byte[] mac) => string.Join(':', mac.Select(b => b.ToString("X2", CultureInfo.InvariantCulture)));

    /// <summary>Il pacchetto magico: 6 byte 0xFF e il MAC sedici volte (102 byte).</summary>
    public static byte[] Packet(byte[] mac)
    {
        if (mac.Length != 6)
        {
            throw new ArgumentException(L.T("Un MAC ha sei byte."), nameof(mac));
        }

        byte[] packet = new byte[6 + 16 * 6];
        Array.Fill(packet, (byte)0xFF, 0, 6);

        for (int i = 0; i < 16; i++)
        {
            Buffer.BlockCopy(mac, 0, packet, 6 + i * 6, 6);
        }

        return packet;
    }

    /// <summary>
    /// Dove si manda: il broadcast generale, quello di ogni rete locale e, per un indirizzo IPv4
    /// che non sta in una rete locale, il broadcast della sua /24 (un router puo' lasciarlo passare).
    /// </summary>
    /// <param name="local">I broadcast delle reti locali (di solito quelli di questo computer).</param>
    /// <param name="onLink">L'indirizzo sta in una rete locale (di solito: lo dice questo computer).</param>
    public static IReadOnlyList<IPAddress> Targets(
        string? host, IReadOnlyList<IPAddress>? local = null, Func<IPAddress, bool>? onLink = null)
    {
        List<IPAddress> targets = [IPAddress.Broadcast];

        foreach (IPAddress broadcast in local ?? LocalNetwork.Broadcasts())
        {
            if (!targets.Contains(broadcast))
            {
                targets.Add(broadcast);
            }
        }

        if (IPAddress.TryParse(host, out IPAddress? address) && address.AddressFamily == AddressFamily.InterNetwork
            && !IPAddress.IsLoopback(address) && !(onLink ?? LocalNetwork.IsOnLink)(address))
        {
            byte[] octets = address.GetAddressBytes();
            IPAddress subnet = new([octets[0], octets[1], octets[2], 255]);

            if (!targets.Contains(subnet))
            {
                targets.Add(subnet);
            }
        }

        return targets;
    }

    /// <summary>
    /// Manda il pacchetto magico per il MAC dato, tre volte a ogni destinazione e porta. Torna a
    /// quante destinazioni e' partito (0: il MAC non va, o nessun invio e' riuscito).
    /// </summary>
    public static async Task<int> SendAsync(string mac, string? host = null, CancellationToken cancellationToken = default)
    {
        if (ParseMac(mac) is not { } bytes)
        {
            return 0;
        }

        byte[] packet = Packet(bytes);
        int reached = 0;
        using UdpClient client = new(AddressFamily.InterNetwork) { EnableBroadcast = true };

        foreach (IPAddress target in Targets(host))
        {
            bool sent = false;

            foreach (int port in Ports)
            {
                for (int round = 0; round < 3; round++)
                {
                    try
                    {
                        await client.SendAsync(packet, new IPEndPoint(target, port), cancellationToken).ConfigureAwait(false);
                        sent = true;
                    }
                    catch (SocketException)
                    {
                        // una rete che non lascia partire il broadcast: si prova con le altre
                    }
                }
            }

            reached += sent ? 1 : 0;
        }

        return reached;
    }
}
