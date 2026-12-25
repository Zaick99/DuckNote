using System.Security.Cryptography;
using System.Text;

namespace DuckNote.Notes.Settings;

/// <summary>
/// Dove vivono i dati: %APPDATA%\duck\DuckNote su Windows, ~/Library/Application Support/duck/DuckNote
/// su macOS, ~/.config/duck/DuckNote su Linux, accanto alle altre app duck, oppure la
/// cartella in DUCKNOTE_HOME (per tenere nota e cassaforte su una chiavetta accanto
/// all'eseguibile). I dati delle versioni che scrivevano in %APPDATA%\DuckNote vengono
/// spostati al primo avvio.
/// </summary>
public static class AppPaths
{
    private static readonly (string Folder, string Library, string Name) Space = AppSpaces.Resolve(
        Resolve(SystemData(), null),
        LibraryFolderFor(Documents(), null),
        AppSpaces.Root(SystemData()),
        Environment.GetEnvironmentVariable("DUCKNOTE_HOME"));

    /// <summary>La cartella dei dati: quella dello spazio di lavoro attivo (vedi <see cref="AppSpaces"/>).</summary>
    public static string Folder { get; } = Space.Folder;

    /// <summary>Il nome dello spazio di lavoro attivo; vuoto: il principale (o DUCKNOTE_HOME).</summary>
    public static string SpaceName { get; } = Space.Name;

    /// <summary>Dove stanno gli spazi e il loro registro; null con DUCKNOTE_HOME (niente spazi).</summary>
    public static string? SpacesRoot { get; } = string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DUCKNOTE_HOME")) ? AppSpaces.Root(SystemData()) : null;

    /// <summary>La cartella Documenti, dove nascono le cartelle dei libri degli spazi.</summary>
    public static string DocumentsFolder => Documents();

    public static string Note => Path.Combine(Folder, "note.xaml");

    public static string NoteBackup => Note + ".bak";

    public static string Settings => Path.Combine(Folder, "settings.json");

    public static string LastScan => Path.Combine(Folder, "lastscan.json");

    public static string Store => Path.Combine(Folder, "store.bin");

    public static string Oui => Path.Combine(Folder, "oui.txt");

    public static string Lock => Path.Combine(Folder, "aperto.lock");

    /// <summary>
    /// Dove si tiene la nota (in chiaro, senza cassaforte) quando alla chiusura non si riesce a
    /// scriverla: accanto alla nota, o nella cartella temporanea. L'ultimo e' il nome delle versioni
    /// fino alla 0.0.48, uguale per tutti gli spazi: lo guarda solo il principale.
    /// </summary>
    public static IReadOnlyList<string> RescueNotes => Rescues(Note, Folder, SpaceName.Length == 0, ".dn");

    /// <summary>Lo stesso per la cassaforte: le copie sono cifrate come il contenitore.</summary>
    public static IReadOnlyList<string> RescueStores => Rescues(Store, Folder, SpaceName.Length == 0, ".bin");

    /// <summary>
    /// Nella cartella temporanea, che e' di tutti gli spazi, il nome porta l'impronta della cartella
    /// dei dati: il testo di uno spazio non si propone (e non si toglie) in un altro.
    /// </summary>
    public static IReadOnlyList<string> Rescues(string file, string folder, bool main, string extension)
    {
        string place = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
        string print = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(OperatingSystem.IsLinux() ? place : place.ToUpperInvariant())))[..12];
        string temporary = Path.GetTempPath();
        string own = Path.Combine(temporary, $"DuckNote-recupero-{print}{extension}");
        return main ? [file + ".recupero", own, Path.Combine(temporary, "DuckNote-recupero" + extension)] : [file + ".recupero", own];
    }

    /// <summary>
    /// La cartella del motore web della mappa su Windows (WebView2), che ne vuole una sua anche
    /// in modalita' privata: fra i dati locali (%LOCALAPPDATA%\duck\DuckNote\WebView2), non nella
    /// cartella del programma, che puo' essere in sola lettura. Dentro non resta niente della nota.
    /// </summary>
    public static string WebEngine { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "duck", "DuckNote", "WebView2");

    /// <summary>
    /// La cartella dei libri: un libro per cartella, una pagina per file (vedi
    /// DuckNote.Notes.Library.LibraryFolder). In Documenti\DuckNote (~/Documents/DuckNote su
    /// macOS), dove la si trova e la si copia; con DUCKNOTE_HOME nella sua sottocartella Libri,
    /// cosi' su una chiavetta sta tutto insieme.
    /// </summary>
    public static string Library { get; } = Space.Library;

    public static string LibraryFolderFor(string documents, string? home) =>
        !string.IsNullOrWhiteSpace(home) ? Path.Combine(home, "Libri") : Path.Combine(documents, "DuckNote");

    /// <summary>
    /// Documenti: su Windows quella del sistema (anche se spostata, per esempio in OneDrive); su
    /// macOS e Linux ~/Documents (.NET li' risponderebbe la cartella home).
    /// </summary>
    private static string Documents()
    {
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        if (OperatingSystem.IsWindows() && Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) is { Length: > 0 } documents)
        {
            return documents;
        }

        return Path.Combine(home, "Documents");
    }

    public static void Ensure() => Directory.CreateDirectory(Folder);

    /// <summary>
    /// La cartella dei dati delle applicazioni del sistema. Su macOS e' Application Support nella
    /// Libreria dell'utente (.NET li' risponderebbe ~/.config, che e' l'uso di Linux).
    /// </summary>
    private static string SystemData() => OperatingSystem.IsMacOS()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support")
        : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

    /// <summary>
    /// La cartella dei dati. Con DUCKNOTE_HOME quella; altrimenti appData\duck\DuckNote. Se
    /// esiste solo la cartella delle versioni precedenti (appData\DuckNote) la si sposta li';
    /// se lo spostamento non riesce (un file aperto, permessi) si resta su quella vecchia,
    /// perche' una nota che sparisce e' peggio di una cartella con il nome di prima.
    /// </summary>
    public static string Resolve(string appData, string? home)
    {
        if (!string.IsNullOrWhiteSpace(home))
        {
            return home;
        }

        string wanted = Path.Combine(appData, "duck", "DuckNote");
        string old = Path.Combine(appData, "DuckNote");

        if (Directory.Exists(wanted) || !Directory.Exists(old))
        {
            return wanted;
        }

        try
        {
            Directory.CreateDirectory(Path.Combine(appData, "duck"));
            Directory.Move(old, wanted);
            return wanted;
        }
        catch (Exception problem) when (problem is IOException or UnauthorizedAccessException)
        {
            return old;
        }
    }
}
