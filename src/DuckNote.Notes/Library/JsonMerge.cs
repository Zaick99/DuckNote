using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DuckNote.Notes.Library;

/// <summary>
/// L'unione di due versioni di un dato della nota (mappa, calendario, gruppi, cestino) partite
/// dalla stessa: quello che ha cambiato una sola delle due vale; di quello che hanno cambiato
/// tutte e due vale il primo. Gli elenchi di cose con un "id" si uniscono cosa per cosa, quelli
/// di sole parole (i giorni gia' fatti, le etichette) parola per parola.
/// </summary>
public static class JsonMerge
{
    /// <param name="common">La versione da cui sono partite; null se non si sa: allora non manca mai niente.</param>
    /// <param name="mine">Quella che vale quando hanno cambiato la stessa cosa.</param>
    /// <param name="theirs">L'altra.</param>
    public static byte[]? Merge(byte[]? common, byte[]? mine, byte[]? theirs)
    {
        if (Same(mine, theirs) || Same(common, theirs))
        {
            return mine;
        }

        if (common is not null && Same(common, mine))
        {
            return theirs;
        }

        if (mine is null || theirs is null)
        {
            // una l'ha tolto e l'altra l'ha cambiato: si tiene quello che c'e'
            return mine ?? theirs;
        }

        try
        {
            JsonNode? merged = Merge(common is null ? null : JsonNode.Parse(common), JsonNode.Parse(mine), JsonNode.Parse(theirs));
            return merged is null ? mine : Encoding.UTF8.GetBytes(merged.ToJsonString());
        }
        catch (Exception problem) when (problem is JsonException or ArgumentException or InvalidOperationException)
        {
            // un dato che non e' JSON, o con la stessa chiave due volte (l'ha scritto qualcos'altro)
            return mine;
        }
    }

    private static bool Same(byte[]? one, byte[]? other) =>
        one is null ? other is null : other is not null && one.AsSpan().SequenceEqual(other);

    private static JsonNode? Merge(JsonNode? common, JsonNode? mine, JsonNode? theirs)
    {
        if (JsonNode.DeepEquals(mine, theirs) || JsonNode.DeepEquals(common, theirs))
        {
            return mine?.DeepClone();
        }

        if (common is not null && JsonNode.DeepEquals(common, mine))
        {
            return theirs?.DeepClone();
        }

        if (mine is JsonObject my && theirs is JsonObject their)
        {
            JsonObject before = common as JsonObject ?? [];
            JsonObject merged = [];

            foreach (string name in my.Select(pair => pair.Key).Concat(their.Select(pair => pair.Key)).Distinct(StringComparer.Ordinal))
            {
                bool inMine = my.TryGetPropertyValue(name, out JsonNode? left);
                bool inTheirs = their.TryGetPropertyValue(name, out JsonNode? right);

                if (inMine && inTheirs)
                {
                    merged[name] = Merge(before[name], left, right);
                }
                else if (Survives(before[name], inMine ? left : right))
                {
                    merged[name] = (inMine ? left : right)?.DeepClone();
                }
            }

            return merged;
        }

        if (mine is JsonArray one && theirs is JsonArray other && (common is null or JsonArray) && ById(one) is { } mineById && ById(other) is { } theirsById
            && ById(common as JsonArray ?? []) is { } commonById)
        {
            JsonArray merged = [];

            foreach ((string id, JsonNode node) in mineById)
            {
                if (theirsById.Find(id) is { } match)
                {
                    merged.Add(Merge(commonById.Find(id), node, match));
                }
                else if (Survives(commonById.Find(id), node))
                {
                    merged.Add(node.DeepClone());
                }
            }

            foreach ((string id, JsonNode node) in theirsById)
            {
                if (mineById.Find(id) is null && Survives(commonById.Find(id), node))
                {
                    merged.Add(node.DeepClone());
                }
            }

            return merged;
        }

        if (mine is JsonArray some && theirs is JsonArray others && Words(some) is { } myWords && Words(others) is { } theirWords)
        {
            List<string> before = common is JsonArray old ? Words(old) ?? [] : [];
            return new JsonArray([.. myWords.Where(word => theirWords.Contains(word) || !before.Contains(word))
                .Concat(theirWords.Where(word => !myWords.Contains(word) && !before.Contains(word))).Select(word => (JsonNode)word)]);
        }

        return mine?.DeepClone();
    }

    /// <summary>Le parole di un elenco; null se non e' fatto di sole parole, una diversa dall'altra.</summary>
    private static List<string>? Words(JsonArray list)
    {
        List<string> words = [];

        foreach (JsonNode? node in list)
        {
            if (node is not JsonValue value || !value.TryGetValue(out string? word) || words.Contains(word))
            {
                return null;
            }

            words.Add(word);
        }

        return words;
    }

    /// <summary>Una cosa che ha una versione sola: resta se e' nuova o cambiata, se ne va se l'altra l'ha tolta com'era.</summary>
    private static bool Survives(JsonNode? common, JsonNode? left) => common is null || !JsonNode.DeepEquals(common, left);

    /// <summary>L'elenco per id; null se non e' un elenco di cose con un id diverso ciascuna.</summary>
    private static Items? ById(JsonArray list)
    {
        Items items = [];

        foreach (JsonNode? node in list)
        {
            if (node is not JsonObject thing || thing["id"] is not JsonValue value || !items.Put(value.ToJsonString(), thing))
            {
                return null;
            }
        }

        return items;
    }

    private sealed class Items : List<(string Id, JsonNode Node)>
    {
        private readonly Dictionary<string, JsonNode> _index = new(StringComparer.Ordinal);

        public bool Put(string id, JsonNode node)
        {
            if (!_index.TryAdd(id, node))
            {
                return false;
            }

            Add((id, node));
            return true;
        }

        public JsonNode? Find(string id) => _index.GetValueOrDefault(id);
    }
}
