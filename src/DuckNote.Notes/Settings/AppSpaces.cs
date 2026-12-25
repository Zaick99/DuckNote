using System.Text.Json;
using System.Text.Json.Nodes;

namespace DuckNote.Notes.Settings;

/// <summary>Uno spazio di lavoro: un nome, la sua cartella dei dati e quella dei libri.</summary>
public sealed record WorkSpace(string Id, string Name, string Folder, string Library);

/// <summary>
/// Gli spazi di lavoro, per chi segue piu' clienti o sedi: ognuno ha la sua cartella dei dati
/// (impostazioni, accessi, nota, cassaforte, calendario, ultime analisi) e la sua cartella dei
/// libri, e due spazi non si vedono. Il principale e' la cartella di sempre; gli altri stanno
/// accanto, in «DuckNote Spazi» (non dentro: cancellare i dati di uno spazio non tocca gli
/// altri), dove sta anche questo registro (spazi.json: quali ci sono e quale e' attivo). Con
/// DUCKNOTE_HOME gli spazi non valgono: comanda quella cartella. Niente sincronizzazione.
/// </summary>
public sealed class AppSpaces
{
    public const string FileName = "spazi.json";

    public static string MainName => L.T("Principale");

    public const int Most = 30;

    /// <summary>L'id dello spazio attivo; vuoto: il principale.</summary>
    public string Current { get; set; } = string.Empty;

    public List<WorkSpace> Spaces { get; } = [];

    public WorkSpace? Active => Spaces.FirstOrDefault(space => space.Id == Current);

    /// <summary>La cartella degli spazi (e del registro), accanto a quella dei dati principale.</summary>
    public static string Root(string appData) => Path.Combine(appData, "duck", "DuckNote Spazi");

    public static AppSpaces Read(string root)
    {
        AppSpaces spaces = new();

        try
        {
            string path = Path.Combine(root, FileName);

            if (!File.Exists(path) || new FileInfo(path).Length > 256 * 1024)
            {
                return spaces;
            }

            if (JsonNode.Parse(File.ReadAllText(path)) is not JsonObject json)
            {
                return spaces;
            }

            foreach (JsonNode? node in json["spaces"] as JsonArray ?? [])
            {
                if (node is not JsonObject one
                    || Text(one, "id") is not { Length: > 0 and <= 32 } id || !id.All(char.IsAsciiLetterOrDigit)
                    || Text(one, "folder") is not { Length: > 0 } folder || !Path.IsPathFullyQualified(folder)
                    || Text(one, "library") is not { Length: > 0 } library || !Path.IsPathFullyQualified(library)
                    || spaces.Spaces.Any(other => other.Id == id) || spaces.Spaces.Count >= Most)
                {
                    continue;
                }

                spaces.Spaces.Add(new WorkSpace(id, Clean(Text(one, "name")), folder, library));
            }

            string current = Text(json, "current") ?? string.Empty;
            spaces.Current = spaces.Spaces.Any(space => space.Id == current) ? current : string.Empty;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException or JsonException)
        {
            // un registro che non si legge: si resta nello spazio principale
        }

        return spaces;
    }

    public bool Write(string root)
    {
        try
        {
            Directory.CreateDirectory(root);
            JsonObject json = new()
            {
                ["current"] = Current,
                ["spaces"] = new JsonArray([.. Spaces.Select(space => (JsonNode)new JsonObject
                {
                    ["id"] = space.Id,
                    ["name"] = space.Name,
                    ["folder"] = space.Folder,
                    ["library"] = space.Library
                })])
            };
            string path = Path.Combine(root, FileName);
            string temp = path + ".tmp";
            File.WriteAllText(temp, json.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Uno spazio nuovo: la cartella dei dati in <paramref name="root"/> e quella dei libri in
    /// Documenti, «DuckNote nome», con un numero se il nome c'e' gia'. Null oltre il massimo.
    /// </summary>
    public WorkSpace? Add(string name, string root, string documents)
    {
        string clean = Clean(name);

        if (clean.Length == 0 || Spaces.Count >= Most)
        {
            return null;
        }

        string stem = Notebook.BookMarkdown.FileName(clean);
        string folder = Path.Combine(root, stem);
        string library = Path.Combine(documents, $"DuckNote {stem}");

        for (int n = 2; Spaces.Any(space => space.Folder == folder || space.Library == library) || Directory.Exists(folder); n++)
        {
            folder = Path.Combine(root, $"{stem} ({n})");
            library = Path.Combine(documents, $"DuckNote {stem} ({n})");
        }

        WorkSpace space = new(Notebook.PageIds.Fresh(), clean, folder, library);
        Spaces.Add(space);
        return space;
    }

    /// <summary>
    /// Dove sono i dati e i libri, e come si chiama lo spazio (vuoto: il principale). Con
    /// <paramref name="home"/> (DUCKNOTE_HOME) quella cartella e i suoi Libri, senza spazi.
    /// </summary>
    public static (string Folder, string Library, string Name) Resolve(string mainFolder, string mainLibrary, string root, string? home)
    {
        if (!string.IsNullOrWhiteSpace(home))
        {
            return (home, Path.Combine(home, "Libri"), string.Empty);
        }

        return Read(root).Active is { } space ? (space.Folder, space.Library, space.Name) : (mainFolder, mainLibrary, string.Empty);
    }

    private static string? Text(JsonObject json, string name) => json[name] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static string Clean(string? name)
    {
        string clean = string.Concat((name ?? string.Empty).Where(letter => !char.IsControl(letter))).Trim();
        return clean.Length > 40 ? clean[..40].TrimEnd() : clean;
    }
}
