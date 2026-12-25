namespace DuckNote.Notes.Status;

/// <summary>Si misura lo spazio rimasto alla pagina, non l'intera finestra.</summary>
public static class WorkspaceLayout
{
    public static bool StackSettings(double available) => available < 850;
    public static bool SplitNetworkCommands(double available) => available < 960;
}
