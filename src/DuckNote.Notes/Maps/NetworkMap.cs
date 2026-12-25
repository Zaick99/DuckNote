using System.Text.Json;
using System.Text.Json.Nodes;
using DuckNote.Notes.Hosts;

namespace DuckNote.Notes.Maps;

/// <summary>
/// Le mappe della rete di una nota, come le scrive la pagina della mappa (mappa.json nel file
/// della nota, cifrato con lei): { "v": 1, "current": id, "maps": [ { "id", "name", "nodes",
/// "links", "zones", "view" } ] }. Qui non si disegna niente: si controlla che quello che arriva
/// dalla pagina sia una mappa, se ne leggono gli indirizzi (DuckNote li controlla come quelli
/// scritti nei fogli) e si contano gli apparati.
/// </summary>
public static class NetworkMap
{
    /// <summary>Oltre questa misura non e' una mappa disegnata a mano: non si tiene.</summary>
    public const int MaxBytes = 16 * 1024 * 1024;

    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 16 };

    /// <summary>
    /// Il JSON della pagina, se e' davvero un documento di mappe: compatto, in UTF-8. Null se non
    /// lo e' (testo rovinato, un oggetto senza "maps", troppo grande).
    /// </summary>
    public static byte[]? Clean(string? json)
    {
        if (string.IsNullOrWhiteSpace(json) || json.Length > MaxBytes)
        {
            return null;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json, Options);
            JsonElement root = document.RootElement;

            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("maps", out JsonElement maps)
                || maps.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            using MemoryStream stream = new();

            using (Utf8JsonWriter writer = new(stream))
            {
                root.WriteTo(writer);
            }

            return stream.ToArray();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// Un accesso rinominato nelle Impostazioni: gli apparati di tutte le mappe che lo usavano (lo
    /// stesso nome, senza badare a maiuscole e spazi ai lati) prendono quello nuovo. Il documento
    /// nuovo e quanti apparati sono cambiati; (null, 0) se nessuno o se il documento non si legge.
    /// Gli accessi gia' pronti della scheda (@v1, @v2c, @v3) non si rinominano.
    /// </summary>
    public static (byte[]? Json, int Count) RenameAccess(byte[]? json, string? from, string? to)
    {
        string old = (from ?? string.Empty).Trim();
        string next = (to ?? string.Empty).Trim();

        if (json is not { Length: > 0 } || json.Length > MaxBytes || old.Length == 0 || next.Length == 0
            || old.StartsWith('@') || next.StartsWith('@') || string.Equals(old, next, StringComparison.Ordinal))
        {
            return (null, 0);
        }

        try
        {
            if (JsonNode.Parse(json, documentOptions: Options) is not JsonObject root || root["maps"] is not JsonArray maps)
            {
                return (null, 0);
            }

            int count = 0;

            foreach (JsonNode? map in maps)
            {
                if (map is not JsonObject { } one || one["nodes"] is not JsonArray nodes)
                {
                    continue;
                }

                foreach (JsonNode? node in nodes)
                {
                    if (node is JsonObject device
                        && device["access"] is JsonValue value
                        && value.TryGetValue(out string? access)
                        && string.Equals(access.Trim(), old, StringComparison.OrdinalIgnoreCase)
                        && !string.Equals(access, next, StringComparison.Ordinal))
                    {
                        device["access"] = next;
                        count++;
                    }
                }
            }

            if (count == 0)
            {
                return (null, 0);
            }

            using MemoryStream stream = new();

            using (Utf8JsonWriter writer = new(stream))
            {
                root.WriteTo(writer);
            }

            return (stream.ToArray(), count);
        }
        catch (JsonException)
        {
            return (null, 0);
        }
    }

    /// <summary>
    /// Una sola mappa con niente dentro (ne' apparati, ne' cavi, ne' zone, ne' VLAN, ne' persone,
    /// e il nome di serie): e' quella che la pagina mostra a una nota senza mappe, e non vale la
    /// pena di scriverla nel file. Una mappa con solo le VLAN o le persone, o solo rinominata, e'
    /// lavoro di chi scrive: si tiene.
    /// </summary>
    public static bool IsBlank(byte[]? json)
    {
        int maps = 0;
        bool empty = true;

        Visit(json, map =>
        {
            maps++;
            empty &= Count(map, "nodes") == 0 && Count(map, "links") == 0 && Count(map, "zones") == 0
                && Count(map, "vlans") == 0 && Count(map, "people") == 0 && !Renamed(map);
        });

        return maps <= 1 && empty;
    }

    private static bool Renamed(JsonElement map) =>
        map.TryGetProperty("name", out JsonElement name) && name.ValueKind == JsonValueKind.String
        && name.GetString() is { Length: > 0 } text && !L.Same(text.Trim(), "Rete"); // il nome che la pagina da' alla prima mappa

    /// <summary>
    /// Gli indirizzi degli apparati di tutte le mappe, uno per tipo, nell'ordine in cui stanno:
    /// solo quelli che sono davvero un indirizzo (un IP o un nome di rete), non le parole qualsiasi.
    /// </summary>
    public static IReadOnlyList<string> Hosts(byte[]? json)
    {
        List<string> hosts = [];
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);

        Visit(json, map =>
        {
            if (!map.TryGetProperty("nodes", out JsonElement nodes) || nodes.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (JsonElement node in nodes.EnumerateArray())
            {
                if (node.ValueKind == JsonValueKind.Object
                    && node.TryGetProperty("host", out JsonElement host)
                    && host.ValueKind == JsonValueKind.String
                    && HostTokens.Only(host.GetString()) is { } value
                    && seen.Add(value))
                {
                    hosts.Add(value);
                }
            }
        });

        return hosts;
    }

    /// <summary>
    /// Gli apparati di tutte le mappe per il calendario (legare una voce a un apparato): mappa,
    /// nome della mappa, apparato, nome, indirizzo e tipo. Al piu' <paramref name="most"/>.
    /// </summary>
    public static List<Dictionary<string, string>> DeviceList(byte[]? json, int most = 2000)
    {
        List<Dictionary<string, string>> devices = [];

        Visit(json, map =>
        {
            string mapId = Text(map, "id");
            string mapName = Text(map, "name");

            if (!map.TryGetProperty("nodes", out JsonElement nodes) || nodes.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (JsonElement node in nodes.EnumerateArray())
            {
                if (devices.Count >= most)
                {
                    return;
                }

                if (node.ValueKind == JsonValueKind.Object && Text(node, "id") is { Length: > 0 } id)
                {
                    devices.Add(new Dictionary<string, string>(StringComparer.Ordinal)
                    {
                        ["map"] = mapId,
                        ["mapName"] = mapName,
                        ["node"] = id,
                        ["name"] = Text(node, "name"),
                        ["host"] = Text(node, "host"),
                        ["kind"] = Text(node, "kind")
                    });
                }
            }
        });

        return devices;
    }

    /// <summary>Le reti scritte sulle zone di tutte le mappe ("192.168.1.0/24").</summary>
    public static IReadOnlyList<string> Networks(byte[]? json)
    {
        List<string> networks = [];

        Visit(json, map =>
        {
            if (map.TryGetProperty("zones", out JsonElement zones) && zones.ValueKind == JsonValueKind.Array)
            {
                networks.AddRange(zones.EnumerateArray().Where(zone => zone.ValueKind == JsonValueKind.Object)
                    .Select(zone => Text(zone, "cidr")).Where(cidr => cidr.Contains('/')));
            }
        });

        return networks;
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;

    /// <summary>Quanti apparati ci sono in tutte le mappe.</summary>
    public static int Devices(byte[]? json)
    {
        int devices = 0;
        Visit(json, map => devices += Count(map, "nodes"));
        return devices;
    }

    /// <summary>Le mappe: id, nome e quanti apparati (per la palette dei comandi).</summary>
    public static List<(string Id, string Name, int Devices)> Maps(byte[]? json)
    {
        List<(string Id, string Name, int Devices)> maps = [];
        Visit(json, map => maps.Add((Text(map, "id"), Text(map, "name"), Count(map, "nodes"))));
        return maps;
    }

    /// <summary>Quante mappe, quanti apparati e quanti cavi in tutto.</summary>
    public static (int Maps, int Devices, int Cables) Totals(byte[]? json)
    {
        int maps = 0;
        int devices = 0;
        int cables = 0;
        Visit(json, map =>
        {
            maps++;
            devices += Count(map, "nodes");
            cables += Count(map, "links");
        });
        return (maps, devices, cables);
    }

    private static int Count(JsonElement map, string name) =>
        map.TryGetProperty(name, out JsonElement items) && items.ValueKind == JsonValueKind.Array ? items.GetArrayLength() : 0;

    private static void Visit(byte[]? json, Action<JsonElement> each)
    {
        if (json is not { Length: > 0 } || json.Length > MaxBytes)
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(json, Options);

            if (document.RootElement.ValueKind == JsonValueKind.Object
                && document.RootElement.TryGetProperty("maps", out JsonElement maps)
                && maps.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement map in maps.EnumerateArray())
                {
                    if (map.ValueKind == JsonValueKind.Object)
                    {
                        each(map);
                    }
                }
            }
        }
        catch (JsonException)
        {
            // una mappa che non si legge non ha indirizzi; la pagina la ripulisce quando la apre
        }
    }
}
