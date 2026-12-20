using DuckNote.Notes.Updates;

namespace DuckNote.Desktop.Updates;

/// <summary>L'aggiornamento di questo avvio, uno per tutta l'app (finestra, Impostazioni, chiusura).</summary>
internal static class AppUpdates
{
    public static Version Current { get; } = typeof(AppUpdates).Assembly.GetName().Version ?? new Version(0, 0, 0);

    /// <summary>
    /// Il commit da cui e' fatta questa build (i primi 7 caratteri), dalla versione completa che il
    /// compilatore scrive ("0.0.45+44444bd..."); vuoto se la build non lo sa.
    /// </summary>
    public static string Commit { get; } = UpdateFeed.CommitOf(
        (Attribute.GetCustomAttribute(typeof(AppUpdates).Assembly, typeof(System.Reflection.AssemblyInformationalVersionAttribute)) as System.Reflection.AssemblyInformationalVersionAttribute)?.InformationalVersion);

    public static UpdateSession Session { get; } = new(new MacInstaller(), Current);
}
