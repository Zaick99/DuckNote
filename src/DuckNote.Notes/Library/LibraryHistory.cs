using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DuckNote.Notes.Library;

/// <summary>
/// Quante volte ogni computer ha cambiato la nota. Sta nel manifesto della cartella dei libri e
/// nella copia intera: confrontando le due storie si sa quale contiene l'altra (la piu' nuova) e
/// quando invece sono andate avanti ognuna per conto suo (una cartella sincronizzata fra due
/// computer), e allora si uniscono invece di buttarne via una.
/// </summary>
public sealed class LibraryHistory
{
    private const int MostComputers = 64;

    private readonly SortedDictionary<string, long> _changes = new(StringComparer.Ordinal);

    public bool IsEmpty => _changes.Count == 0;

    public long this[string computer] => _changes.GetValueOrDefault(computer);

    /// <summary>Questo computer ha cambiato la nota.</summary>
    public void Bump(string computer) => _changes[computer] = this[computer] + 1;

    /// <summary>Contiene tutto quello che contiene <paramref name="other"/> (o sono uguali).</summary>
    public bool Covers(LibraryHistory other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return other._changes.All(pair => this[pair.Key] >= pair.Value);
    }

    /// <summary>Dopo un'unione: quello che avevano tutte e due.</summary>
    public void Take(LibraryHistory other)
    {
        ArgumentNullException.ThrowIfNull(other);

        foreach ((string computer, long changes) in other._changes)
        {
            _changes[computer] = Math.Max(this[computer], changes);
        }
    }

    public LibraryHistory Copy()
    {
        LibraryHistory copy = new();
        copy.Take(this);
        return copy;
    }

    public JsonObject Write()
    {
        JsonObject written = [];

        foreach ((string computer, long changes) in _changes)
        {
            written[computer] = changes;
        }

        return written;
    }

    public static LibraryHistory Read(JsonNode? node)
    {
        LibraryHistory history = new();

        foreach ((string computer, JsonNode? changes) in (node as JsonObject ?? []).Take(MostComputers))
        {
            if (computer.Length is > 0 and <= 32 && computer.All(char.IsAsciiLetterOrDigit)
                && changes is JsonValue value && value.TryGetValue(out long count) && count > 0)
            {
                history._changes[computer] = count;
            }
        }

        return history;
    }
}

/// <summary>
/// Il segno che DuckNote lascia nella copia intera della nota: la storia che aveva la cartella
/// quando l'ha scritta e l'impronta del contenuto. Una versione di prima che riscrive la copia si
/// porta dietro il segno senza capirlo: l'impronta non torna, e si sa che l'ha cambiata lei.
/// </summary>
public sealed record CopyMark(LibraryHistory History, string Digest)
{
    /// <summary>La storia di ogni dato (mappa, calendario, gruppi, cestino) nella copia: ognuno va avanti per conto suo.</summary>
    public IReadOnlyDictionary<string, LibraryHistory> Data { get; init; } = new Dictionary<string, LibraryHistory>();

    /// <summary>I punti di partenza di mappa e calendario per la prossima unione.</summary>
    public LibraryBases Bases { get; init; } = new();

    public byte[] Write()
    {
        JsonObject written = new() { ["v"] = 1, ["storia"] = History.Write(), ["impronta"] = Digest };

        if (Data.Count > 0)
        {
            written["dati"] = new JsonObject(Data.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => KeyValuePair.Create(pair.Key, (JsonNode?)pair.Value.Write())));
        }

        if (!Bases.IsEmpty)
        {
            written["basi"] = Bases.Write();
        }

        return Encoding.UTF8.GetBytes(written.ToJsonString());
    }

    public static CopyMark? Read(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 })
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(bytes) is JsonObject root && root["impronta"] is JsonValue digest && digest.TryGetValue(out string? text)
                ? new CopyMark(LibraryHistory.Read(root["storia"]), text)
                {
                    Data = (root["dati"] as JsonObject ?? []).ToDictionary(pair => pair.Key, pair => LibraryHistory.Read(pair.Value)),
                    Bases = LibraryBases.Read(root["basi"])
                }
                : null;
        }
        catch (Exception problem) when (problem is JsonException or ArgumentException)
        {
            return null;
        }
    }
}
