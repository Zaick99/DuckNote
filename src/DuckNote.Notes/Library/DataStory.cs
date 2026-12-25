using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DuckNote.Notes.Library;

/// <summary>
/// La storia di un dato della nota (mappa, calendario, gruppi, cestino) in testa al suo file nella
/// cartella: <c>{"storia":{"3f9a…":12},…</c>. La sincronizzazione porta un file alla volta, quindi
/// l'elenco dei libri non puo' dire a che punto e' la mappa: lo dice la mappa. Le versioni di prima
/// la leggono lo stesso, e' una voce in piu'.
/// <para>
/// Un dato tolto (la mappa vuota, il cestino svuotato) lascia un file con solo la storia: cosi' si
/// distingue da un file che non e' ancora arrivato.
/// </para>
/// </summary>
internal static class DataStory
{
    private static readonly byte[] Opening = "{\"storia\":{"u8.ToArray();

    /// <summary>Un dato tolto.</summary>
    public static readonly byte[] Nothing = "{}"u8.ToArray();

    public static byte[] Join(LibraryHistory history, byte[] data)
    {
        if (history.IsEmpty || data.Length < 2 || data[0] != '{')
        {
            return data;
        }

        byte[] story = Encoding.UTF8.GetBytes("{\"storia\":" + history.Write().ToJsonString());
        bool nothing = data.AsSpan().SequenceEqual(Nothing);
        return nothing ? [.. story, (byte)'}'] : [.. story, (byte)',', .. data.AsSpan(1)];
    }

    /// <summary>Il dato com'era prima di <see cref="Join"/>, byte per byte, e la sua storia (vuota se non ne ha una).</summary>
    public static (byte[] Data, LibraryHistory History) Split(byte[] file)
    {
        if (!file.AsSpan().StartsWith(Opening))
        {
            return (file, new LibraryHistory());
        }

        // la storia e' fatta di soli numeri: finisce alla prima graffa chiusa
        int end = file.AsSpan().IndexOf((byte)'}');

        if (end < 0 || end + 1 >= file.Length || file[end + 1] is not ((byte)',' or (byte)'}'))
        {
            return (file, new LibraryHistory());
        }

        LibraryHistory history;

        try
        {
            history = LibraryHistory.Read(JsonNode.Parse(file.AsSpan(Opening.Length - 1, end - Opening.Length + 2)));
        }
        catch (JsonException)
        {
            return (file, new LibraryHistory());
        }

        return (file[end + 1] == '}' ? Nothing : [(byte)'{', .. file.AsSpan(end + 2)], history);
    }
}
