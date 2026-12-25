using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace DuckNote.Notes.Scanning;

/// <summary>Quello che DuckNote sa di un indirizzo, per la griglia di una rete.</summary>
/// <param name="Up">Risponde; false: non risponde; null: mai controllato.</param>
/// <param name="Written">Scritto nella nota, su una mappa o in un gruppo.</param>
/// <param name="Seen">Ha risposto almeno una volta.</param>
public sealed record KnownAddress(string Ip, bool? Up, bool Written, bool Seen, string Name = "");

public enum AddressUse
{
    /// <summary>Nessuno lo ha scritto e nessuno ha risposto.</summary>
    Free,

    /// <summary>Scritto, e risponde (o non si e' ancora controllato).</summary>
    Used,

    /// <summary>Scritto, ma non risponde: spento, o un documento da aggiornare.</summary>
    Silent,

    /// <summary>Risponde (o ha risposto) ma non e' scritto da nessuna parte.</summary>
    Unknown,

    /// <summary>L'indirizzo della rete e quello di broadcast.</summary>
    Reserved
}

public sealed record AddressCell(string Ip, int Last, AddressUse Use, string Name);

/// <summary>
/// Una rete, un indirizzo per casella: quali sono presi, quali scritti ma muti, quali rispondono e
/// non sono scritti, quali liberi. E' il foglio di calcolo degli indirizzi, che si tiene da solo.
/// </summary>
public sealed class AddressPlan
{
    /// <summary>Fino a /22 (1024 caselle): di piu' non si guarda in una griglia.</summary>
    public const int WidestPrefix = 22;

    private readonly uint _network;

    private AddressPlan(uint network, int prefix, IReadOnlyList<AddressCell> cells)
    {
        _network = network;
        Prefix = prefix;
        Cells = cells;
    }

    public int Prefix { get; }

    public string Network => string.Create(CultureInfo.InvariantCulture, $"{Text(_network)}/{Prefix}");

    public IReadOnlyList<AddressCell> Cells { get; }

    public int Count(AddressUse use) => Cells.Count(cell => cell.Use == use);

    /// <summary>Il primo indirizzo libero, dal basso. Null se la rete e' piena.</summary>
    public string? NextFree => Cells.FirstOrDefault(cell => cell.Use == AddressUse.Free)?.Ip;

    /// <summary>
    /// Le reti di cui vale la pena guardare gli indirizzi: quelle scritte (intervalli, gruppi, zone
    /// della mappa) e la /24 di ogni indirizzo privato conosciuto. Prima le piu' popolate.
    /// </summary>
    public static IReadOnlyList<string> Networks(IEnumerable<string> ranges, IEnumerable<string> addresses)
    {
        Dictionary<string, int> found = new(StringComparer.Ordinal);
        List<(uint Network, int Prefix, string Text)> written = [];

        foreach (string range in ranges.SelectMany(text => text.Split([',', ' ', '\n', ';'], StringSplitOptions.RemoveEmptyEntries)))
        {
            if (Parse(range) is { } net && found.TryAdd(Name(net), 0))
            {
                written.Add((net.Network, net.Prefix, Name(net)));
            }
        }

        foreach (string address in addresses)
        {
            if (Number(address) is not { } ip || !IsPrivate(ip))
            {
                continue;
            }

            string home = written.FirstOrDefault(net => (ip & Mask(net.Prefix)) == net.Network).Text ?? Name((ip & Mask(24), 24));
            found[home] = found.GetValueOrDefault(home) + 1;
        }

        return [.. found.OrderByDescending(net => net.Value).ThenBy(net => Parse(net.Key)!.Value.Network).Select(net => net.Key)];

        static string Name((uint Network, int Prefix) net) => string.Create(CultureInfo.InvariantCulture, $"{Text(net.Network)}/{net.Prefix}");
    }

    /// <summary>
    /// La rete da cui partire: quella chiesta (una rete, o quella che contiene l'indirizzo), se no
    /// la piu' popolata. Null se non c'e' niente da guardare.
    /// </summary>
    public static string? Home(string? near, IReadOnlyList<string> networks)
    {
        if (near is { Length: > 0 })
        {
            if (Parse(near) is { } asked)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{Text(asked.Network)}/{asked.Prefix}");
            }

            if (Number(near) is { } ip)
            {
                return networks.FirstOrDefault(known => Parse(known) is { } net && (ip & Mask(net.Prefix)) == net.Network)
                    ?? string.Create(CultureInfo.InvariantCulture, $"{Text(ip & Mask(24))}/24");
            }
        }

        return networks.FirstOrDefault();
    }

    public static AddressPlan? Of(string network, IEnumerable<KnownAddress> known)
    {
        if (Parse(network) is not { } net)
        {
            return null;
        }

        Dictionary<uint, KnownAddress> taken = [];

        foreach (KnownAddress one in known)
        {
            if (Number(one.Ip) is { } ip && (ip & Mask(net.Prefix)) == net.Network)
            {
                // lo stesso indirizzo scritto due volte (nella nota e trovato): vale quel che si sa di piu'
                taken[ip] = taken.TryGetValue(ip, out KnownAddress? other)
                    ? new KnownAddress(one.Ip, one.Up ?? other.Up, one.Written || other.Written, one.Seen || other.Seen, one.Name.Length > 0 ? one.Name : other.Name)
                    : one;
            }
        }

        int size = 1 << (32 - net.Prefix);
        List<AddressCell> cells = new(size);

        for (uint i = 0; i < size; i++)
        {
            uint ip = net.Network + i;
            KnownAddress? one = taken.GetValueOrDefault(ip);
            AddressUse use = one switch
            {
                null => i == 0 || i == size - 1 ? AddressUse.Reserved : AddressUse.Free,
                { Written: true, Up: false } => AddressUse.Silent,
                { Written: true } => AddressUse.Used,
                { Up: true } or { Seen: true } => AddressUse.Unknown,
                _ => AddressUse.Free
            };
            cells.Add(new AddressCell(Text(ip), (int)(ip & 0xFF), use, one?.Name ?? string.Empty));
        }

        return new AddressPlan(net.Network, net.Prefix, cells);
    }

    /// <summary>Una casella in parole, per il suggerimento e per i lettori di schermo.</summary>
    public static string Say(AddressCell cell) => (cell.Name.Length > 0 ? $"{cell.Ip} · {cell.Name}" : cell.Ip) + " · " + Say(cell.Use);

    public static string Say(AddressUse use) => use switch
    {
        AddressUse.Used => L.In("indirizzi", "in uso"),
        AddressUse.Silent => L.In("indirizzi", "scritto, non risponde"),
        AddressUse.Unknown => L.In("indirizzi", "risponde, non è scritto"),
        AddressUse.Reserved => L.In("indirizzi", "riservato"),
        _ => L.In("indirizzi", "libero")
    };

    /// <summary>Il colore di una casella, col nome della tavolozza; vuoto: solo il bordo.</summary>
    public static string Tone(AddressUse use) => use switch
    {
        AddressUse.Used => "Green",
        AddressUse.Silent => "Red",
        AddressUse.Unknown => "Blue",
        _ => string.Empty
    };

    private static (uint Network, int Prefix)? Parse(string text)
    {
        string[] parts = text.Trim().Split('/');

        if (parts.Length != 2 || Number(parts[0]) is not { } ip
            || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int prefix) || prefix is < WidestPrefix or > 30)
        {
            return null;
        }

        return (ip & Mask(prefix), prefix);
    }

    private static uint Mask(int prefix) => uint.MaxValue << (32 - prefix);

    private static bool IsPrivate(uint ip) =>
        ip >> 24 == 10 || ip >> 20 == 0xAC1 || ip >> 16 == 0xC0A8 || ip >> 22 == (100 << 2 | 1) || ip >> 24 == 127;

    private static uint? Number(string address) =>
        address.Count(c => c == '.') == 3 && IPAddress.TryParse(address, out IPAddress? parsed) && parsed.AddressFamily == AddressFamily.InterNetwork
            ? (uint)IPAddress.NetworkToHostOrder(BitConverter.ToInt32(parsed.GetAddressBytes()))
            : null;

    private static string Text(uint ip) =>
        string.Create(CultureInfo.InvariantCulture, $"{ip >> 24}.{(ip >> 16) & 0xFF}.{(ip >> 8) & 0xFF}.{ip & 0xFF}");
}
