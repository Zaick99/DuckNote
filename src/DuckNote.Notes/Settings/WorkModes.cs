namespace DuckNote.Notes.Settings;

/// <summary>
/// Come si lavora con DuckNote: quanto fa da solo verso la rete. Si sceglie al primo avvio (e
/// nelle Impostazioni, Monitoraggio); chi scrive un verbale puo' volere soltanto scriverlo.
/// </summary>
public static class WorkModes
{
    /// <summary>Solo appunti: niente parte da solo verso gli indirizzi scritti; gli strumenti di rete restano a mano.</summary>
    public const string Notes = "notes";

    /// <summary>Controlli manuali: gli host si controllano quando lo chiedi tu (Rete, il tasto destro, la mappa).</summary>
    public const string Manual = "manual";

    /// <summary>Monitoraggio: gli host della nota si controllano da soli, a intervalli, e la mappa rilegge i suoi apparati.</summary>
    public const string Monitor = "monitor";

    public static readonly IReadOnlyList<string> All = [Notes, Manual, Monitor];

    public static string Clean(string? mode) => All.Contains(mode) ? mode! : Monitor;

    /// <summary>Se DuckNote puo' contattare da solo gli indirizzi della nota (monitoraggio, indirizzi appena scritti, letture della mappa).</summary>
    public static bool AllowsAutomatic(string? mode) => Clean(mode) == Monitor;

    public static string Label(string? mode) => Clean(mode) switch
    {
        Notes => L.T("Solo appunti"),
        Manual => L.T("Controlli manuali"),
        _ => L.T("Monitoraggio")
    };

    /// <summary>In poche parole, per scegliere: tutte e tre stanno in un avviso.</summary>
    public static string Brief(string? mode) => Clean(mode) switch
    {
        Notes => L.T("si scrive e basta, DuckNote non contatta nessuno."),
        Manual => L.T("gli indirizzi si controllano quando lo chiedi tu."),
        _ => L.T("DuckNote controlla da solo, a intervalli, gli host delle pagine.")
    };

    public static string Describe(string? mode) => Clean(mode) switch
    {
        Notes => L.T("Si scrive e basta: DuckNote non contatta da solo nessun indirizzo scritto nella nota e la scheda del monitoraggio lascia la barra laterale. Rete e Mappa restano a portata, a mano."),
        Manual => L.T("Gli host si controllano quando lo chiedi tu, da Rete, dalla mappa o col tasto destro su un indirizzo. Niente parte da solo."),
        _ => L.T("Gli host scritti nella nota si controllano da soli a intervalli, gli indirizzi appena scritti subito, e la mappa rilegge i suoi apparati.")
    };
}
