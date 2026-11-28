using System.Runtime.CompilerServices;

namespace DuckNote.Notes.Tests;

/// <summary>
/// I test non toccano mai la cartella dei dati vera: prima di ogni altra cosa DUCKNOTE_HOME punta a
/// una cartella temporanea di questo processo (AppPaths la legge una volta sola, al primo accesso).
/// </summary>
internal static class TestHome
{
    public static string Folder { get; } = Path.Combine(Path.GetTempPath(), "ducknote-prove-" + Environment.ProcessId);

    [ModuleInitializer]
    internal static void Use()
    {
        Directory.CreateDirectory(Folder);
        Environment.SetEnvironmentVariable("DUCKNOTE_HOME", Folder);
    }
}
