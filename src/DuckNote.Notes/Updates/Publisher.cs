namespace DuckNote.Notes.Updates;

/// <summary>
/// Chi firma una versione e chi firma la nuova: un aggiornamento prende il posto dell'app solo se
/// arriva dallo stesso editore. Sul Mac contano il Team ID (firma Developer ID) e l'identificativo
/// del pacchetto; su Windows il certificato Authenticode. Un'app senza editore (firma ad hoc, o
/// nessuna firma) non ha niente da confrontare: per lei bastano l'impronta pubblicata e la firma
/// integra. Un'app con un editore non accetta una versione senza, o di un altro.
/// </summary>
public static class Publisher
{
    /// <summary>Team ID e identificativo dal testo di "codesign -dv" (che lo scrive sull'errore).</summary>
    public static (string? Team, string? Identifier) FromCodesign(string? output)
    {
        string? team = null;
        string? identifier = null;

        foreach (string raw in (output ?? string.Empty).Split('\n'))
        {
            string line = raw.Trim();

            if (line.StartsWith("TeamIdentifier=", StringComparison.Ordinal))
            {
                string value = line["TeamIdentifier=".Length..].Trim();
                team = value.Length == 0 || value.Equals("not set", StringComparison.OrdinalIgnoreCase) ? null : value;
            }
            else if (line.StartsWith("Identifier=", StringComparison.Ordinal))
            {
                identifier = line["Identifier=".Length..].Trim();
            }
        }

        return (team, identifier);
    }

    /// <summary>
    /// Null se la nuova versione puo' prendere il posto di quella in uso, altrimenti il perche'.
    /// </summary>
    public static string? SameOnMac((string? Team, string? Identifier) current, (string? Team, string? Identifier) next)
    {
        if (current.Identifier is { Length: > 0 } id && !string.Equals(id, next.Identifier, StringComparison.Ordinal))
        {
            return L.F($"la nuova versione non è DuckNote (identificativo {next.Identifier ?? L.T("assente")} invece di {id})");
        }

        if (current.Team is { Length: > 0 } team && !string.Equals(team, next.Team, StringComparison.Ordinal))
        {
            return next.Team is null
                ? L.T("la nuova versione non è firmata dallo stesso sviluppatore (manca la firma Developer ID)")
                : L.F($"la nuova versione è firmata da un altro sviluppatore ({next.Team} invece di {team})");
        }

        return null;
    }

    /// <summary>
    /// Su Windows: <paramref name="current"/> e <paramref name="next"/> sono l'impronta del
    /// certificato che firma i due eseguibili (null se non sono firmati, o la firma non regge).
    /// </summary>
    public static string? SameOnWindows(string? current, string? next)
    {
        if (current is null)
        {
            return null;
        }

        return next is null
            ? L.T("la nuova versione non è firmata, o la sua firma non è valida")
            : string.Equals(current, next, StringComparison.OrdinalIgnoreCase) ? null : L.T("la nuova versione è firmata da un altro editore");
    }
}
