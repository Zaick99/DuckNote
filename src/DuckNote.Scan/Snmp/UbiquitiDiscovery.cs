using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DuckNote.Scan.Snmp;

/// <summary>Quello che un apparato Ubiquiti dice di se' alla scoperta (UDP 10001): modello, firmware, nome.</summary>
public sealed record UbiquitiInfo(string Model, string ShortModel, string Platform, string Firmware, string Version, string Name, string Mac)
{
    /// <summary>I testi in cui cercare il modello nel catalogo ("UDMPROSE.al324.v4.0.6..." comincia col nome corto).</summary>
    public string[] Texts => [Model, ShortModel, Platform, Firmware.Split('.')[0]];
}

/// <summary>
/// La scoperta di Ubiquiti: un pacchetto di quattro byte (01 00 00 00) alla porta UDP 10001 e
/// l'apparato risponde con una lista di campi (tipo, lunghezza, valore): MAC e indirizzo,
/// firmware, nome, modello. Serve a riconoscere il modello quando SNMP non lo dice: le console
/// UniFi (UDM, UDM SE, UCG) rispondono come Linux qualunque.
/// </summary>
public static class UbiquitiDiscovery
{
    public const int Port = 10001;

    private static readonly byte[] Request = [0x01, 0x00, 0x00, 0x00];

    /// <summary>Chiede all'apparato chi e'; null se non risponde entro il tempo o non e' Ubiquiti.</summary>
    public static async Task<UbiquitiInfo?> AskAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            using UdpClient client = new(address.AddressFamily);
            IPEndPoint target = new(address, Port);
            await client.SendAsync(Request, target, deadline.Token).ConfigureAwait(false);
            while (true)
            {
                UdpReceiveResult reply = await client.ReceiveAsync(deadline.Token).ConfigureAwait(false);
                if (reply.RemoteEndPoint.Address.Equals(address) && Parse(reply.Buffer) is { } info)
                {
                    return info;
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (SocketException)
        {
            return null;
        }
    }

    /// <summary>
    /// La risposta: versione (1 o 2), comando, lunghezza (2 byte), poi i campi. 0x01 MAC, 0x02
    /// MAC e IPv4, 0x03 firmware, 0x0B nome, 0x0C piattaforma, 0x14 modello, 0x15 modello corto,
    /// 0x16 versione. Null se non e' una risposta (la nostra stessa domanda, rumore).
    /// </summary>
    public static UbiquitiInfo? Parse(ReadOnlySpan<byte> packet)
    {
        if (packet.Length < 8 || packet[0] is not (1 or 2))
        {
            return null;
        }

        int length = (packet[2] << 8) | packet[3];
        int end = Math.Min(packet.Length, 4 + length);
        string model = string.Empty, shortModel = string.Empty, platform = string.Empty, firmware = string.Empty, version = string.Empty, name = string.Empty, mac = string.Empty;
        int fields = 0;
        int at = 4;
        while (at + 3 <= end)
        {
            byte type = packet[at];
            int size = (packet[at + 1] << 8) | packet[at + 2];
            at += 3;
            if (at + size > end)
            {
                break;
            }

            ReadOnlySpan<byte> value = packet.Slice(at, size);
            at += size;
            fields++;
            switch (type)
            {
                case 0x01 when size == 6:
                case 0x02 when size >= 6 && mac.Length == 0:
                    mac = SnmpValue.FormatMac(value[..6].ToArray());
                    break;
                case 0x03:
                    firmware = Text(value);
                    break;
                case 0x0B:
                    name = Text(value);
                    break;
                case 0x0C:
                    platform = Text(value);
                    break;
                case 0x14:
                    model = Text(value);
                    break;
                case 0x15:
                    shortModel = Text(value);
                    break;
                case 0x16:
                    version = Text(value);
                    break;
            }
        }

        return fields > 0 && (model.Length > 0 || shortModel.Length > 0 || platform.Length > 0 || firmware.Length > 0)
            ? new UbiquitiInfo(model, shortModel, platform, firmware, version, name, mac)
            : null;
    }

    private static string Text(ReadOnlySpan<byte> value)
    {
        string text = Encoding.UTF8.GetString(value).Trim('\0', ' ');
        return text.Length > 120 ? text[..120] : text;
    }
}
