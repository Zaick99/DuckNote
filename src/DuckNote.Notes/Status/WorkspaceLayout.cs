namespace DuckNote.Notes.Status;

/// <summary>Si misura lo spazio rimasto alla pagina, non l'intera finestra.</summary>
public static class WorkspaceLayout
{
    public static bool StackSettings(double available) => available < 850;

    /// <summary>Le tre misure della pagina Rete.</summary>
    public enum NetworkFit
    {
        /// <summary>Gruppi, tabella e scheda dell'host affiancati.</summary>
        Wide,

        /// <summary>Gruppi e tabella; la scheda prende il posto della tabella.</summary>
        Medium,

        /// <summary>Solo la tabella: ogni comando ha la sua riga.</summary>
        Narrow
    }

    public const double NetworkGroups = 250;
    public const double NetworkCard = 340;
    public const double NetworkGap = 14;

    /// <summary>Da questa larghezza la tabella ha anche il sistema: sotto, il posto serve ai nomi (il tipo resta, il sistema e' nella scheda).</summary>
    public const double TableWithSystem = 780;

    /// <summary>
    /// Intervallo, ricerca, filtri e pulsanti stanno in fila con le colonne sotto (gruppi, tabella,
    /// scheda): qui si decide quante colonne ci sono.
    /// </summary>
    public static NetworkFit Network(double available) =>
        available >= NetworkGroups + NetworkGap + 560 + NetworkGap + NetworkCard ? NetworkFit.Wide
        : available >= NetworkGroups + NetworkGap + 520 ? NetworkFit.Medium
        : NetworkFit.Narrow;

    /// <summary>Accanto ai filtri non c'e' posto per le parole di «Messi da parte» ed «Esporta»: restano le icone.</summary>
    public static bool NetworkIcons(double available) => Network(available) switch
    {
        NetworkFit.Wide => false,
        NetworkFit.Medium => available - NetworkGroups - NetworkGap < 740,
        _ => available < 740
    };
}
