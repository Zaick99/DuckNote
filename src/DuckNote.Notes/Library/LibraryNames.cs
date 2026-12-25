using System.Globalization;
using System.Text;
using DuckNote.Notes.Notebook;

namespace DuckNote.Notes.Library;

/// <summary>
/// I nomi su disco dei libri (cartelle) e delle pagine (file): validi su Windows, macOS e Linux,
/// quindi senza <c>\ / : * ? " &lt; &gt; |</c>, senza i nomi riservati di Windows (CON, NUL,
/// COM1...), senza punto o spazio in fondo e senza punto all'inizio (sarebbe un file nascosto,
/// che la lettura salta). Il nome vero (anche con i due punti) resta nel manifesto: qui si
/// sceglie solo come si chiama il file.
/// </summary>
public static class LibraryNames
{
    /// <summary>Oltre, il nome si accorcia: il percorso intero deve stare comodo anche su Windows.</summary>
    public const int MostLength = 80;

    public const string PageSuffix = ".xaml";

    public static string UntitledVolume => L.T("Libro");

    private static readonly HashSet<string> Reserved = new(
        ["CON", "PRN", "AUX", "NUL", .. Enumerable.Range(1, 9).Select(n => $"COM{n}"), .. Enumerable.Range(1, 9).Select(n => $"LPT{n}")],
        StringComparer.OrdinalIgnoreCase);

    /// <summary>Il nome di una pagina come file, senza ".xaml".</summary>
    public static string Page(string? name) => Clean(name, PageIds.Untitled);

    /// <summary>Il nome di un libro come cartella.</summary>
    public static string Volume(string? name) => Clean(name, UntitledVolume);

    public static string Clean(string? name, string fallback)
    {
        StringBuilder text = new();

        foreach (char letter in PageIds.Clean(name))
        {
            text.Append(letter is '\\' or '/' or ':' or '*' or '?' or '"' or '<' or '>' or '|' ? '-' : letter);
        }

        string clean = text.ToString().Trim().TrimStart('.').Trim();

        if (clean.Length > MostLength)
        {
            int length = char.IsHighSurrogate(clean[MostLength - 1]) ? MostLength - 1 : MostLength;
            clean = clean[..length];
        }

        clean = clean.TrimEnd('.', ' ');

        if (clean.Length == 0)
        {
            clean = fallback;
        }

        return Reserved.Contains(clean.Split('.')[0].Trim()) ? "_" + clean : clean;
    }

    /// <summary>
    /// Un nome gia' dato che va ancora bene per <paramref name="wanted"/>: lo stesso, o lo stesso
    /// con il numero che lo distingueva da un altro ("Rete (2)"). Cosi' rinominare o aggiungere una
    /// pagina non sposta i file delle altre.
    /// </summary>
    public static bool Fits(string given, string wanted)
    {
        if (given == wanted)
        {
            return true;
        }

        if (!given.StartsWith(wanted + " (", StringComparison.Ordinal) || !given.EndsWith(')'))
        {
            return false;
        }

        string number = given[(wanted.Length + 2)..^1];
        return int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n >= 2 && number == n.ToString(CultureInfo.InvariantCulture);
    }
}

/// <summary>
/// I nomi gia' presi in una cartella, senza distinguere maiuscole e minuscole (su Windows e su
/// macOS "Rete" e "rete" sono lo stesso file): il secondo "Rete" diventa "Rete (2)".
/// </summary>
public sealed class NameTable
{
    private readonly HashSet<string> _taken = new(StringComparer.OrdinalIgnoreCase);

    public bool IsTaken(string name) => _taken.Contains(name);

    public void Reserve(string name) => _taken.Add(name);

    /// <summary>Tiene <paramref name="given"/> se va ancora bene per <paramref name="wanted"/> e nessuno l'ha preso.</summary>
    public bool TryKeep(string? given, string wanted)
    {
        if (given is null || !LibraryNames.Fits(given, wanted) || _taken.Contains(given))
        {
            return false;
        }

        _taken.Add(given);
        return true;
    }

    public string Take(string wanted)
    {
        string name = wanted;

        for (int n = 2; _taken.Contains(name); n++)
        {
            name = string.Create(CultureInfo.InvariantCulture, $"{wanted} ({n})");
        }

        _taken.Add(name);
        return name;
    }
}
