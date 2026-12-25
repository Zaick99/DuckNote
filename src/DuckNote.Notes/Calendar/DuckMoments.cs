namespace DuckNote.Notes.Calendar;

/// <summary>
/// Le occasioni in cui la papera del marchio fa un saltello: le feste (un saluto all'apertura) e
/// «tutto fatto» (l'ultima cosa di oggi o in ritardo appena spuntata). Poche e discrete: con
/// «riduci movimento» niente saltello.
/// </summary>
public static class DuckMoments
{
    /// <summary>Il saluto del giorno, se e' un giorno di festa; null negli altri.</summary>
    public static string? Greeting(DateOnly day) => (day.Month, day.Day) switch
    {
        (12, 24) or (12, 25) or (12, 26) => L.T("Buon Natale dalla papera di DuckNote."),
        (12, 31) or (1, 1) => L.T("Buon anno dalla papera di DuckNote."),
        _ => null
    };

    /// <summary>
    /// Il numero del calendario e' sceso a zero spuntando (non aprendo la nota, non bloccandola):
    /// <paramref name="before"/> negativo vuol dire «non ancora contato».
    /// </summary>
    public static bool AllDone(int before, int after) => before > 0 && after == 0;
}
