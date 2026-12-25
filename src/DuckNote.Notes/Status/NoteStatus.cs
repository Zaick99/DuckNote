using DuckNote.Notes.Notebook;
using System.Globalization;

namespace DuckNote.Notes.Status;

/// <summary>
/// Le parole della cassaforte, le stesse dappertutto (lucchetto, menu, Cassaforte, schermata
/// di sblocco). Tre stati, mai mescolati con il salvataggio: dicono dov'e' la chiave, non se
/// l'ultima modifica e' sul disco.
/// </summary>
public static class VaultWords
{
    /// <summary>Nessuna cassaforte: la nota e' un file leggibile nella cartella dei dati.</summary>
    public static string Plain => L.T("In chiaro");

    /// <summary>La cassaforte c'e' e la chiave e' in memoria: sul disco e' cifrata, qui si legge.</summary>
    public static string Open => L.T("Cifrata e aperta");

    /// <summary>La cassaforte c'e' e la chiave non e' in memoria: serve la password.</summary>
    public static string Locked => L.T("Bloccata");

    public static string Of(bool vaultExists, bool open) => !vaultExists ? Plain : open ? Open : Locked;

    /// <summary>Che cosa vuol dire lo stato, in una riga (suggerimento e lettore di schermo).</summary>
    public static string Explain(bool vaultExists, bool open) => !vaultExists
        ? L.T("In chiaro: la nota è un file leggibile nella cartella dei dati.")
        : open
            ? L.T("Cifrata e aperta: sul disco è cifrata, la chiave resta in memoria finché non la blocchi.")
            : L.T("Bloccata: la chiave non è in memoria, per aprirla serve la password.");
}

/// <summary>Testo accanto a Libri, comune alle due finestre.</summary>
public static class OutlineStatus
{
    /// <param name="near">Niente di uguale a quello che si e' cercato: le pagine mostrate ci somigliano.</param>
    public static string Caption(int pages, bool noMatch, bool near = false) =>
        noMatch ? L.T("Nessun risultato") : near ? L.T("Risultati simili") : pages == 1 ? L.T("1 pagina") : L.F(CultureInfo.CurrentCulture, $"{pages} pagine");
}

/// <summary>Il tono dello stato del salvataggio: decide colore e icona, il testo dice il resto.</summary>
public enum SaveTone
{
    /// <summary>Niente da scrivere dall'apertura.</summary>
    Idle,

    /// <summary>Ci sono modifiche in viaggio verso il disco.</summary>
    Working,

    /// <summary>L'ultima modifica e' sul disco.</summary>
    Saved,

    /// <summary>L'ultima scrittura non e' andata: resta finche' una non riesce.</summary>
    Failed
}

/// <summary>
/// Lo stato del salvataggio della nota in parole leggibili (prima era un pallino di 7 pixel):
/// «Salvataggio…», «Salvato alle 11.39», «Salvataggio non riuscito · Riprova». L'errore resta
/// finche' una scrittura non riesce; il dettaglio dice perche' e che cosa succede alla modifica.
/// </summary>
public sealed record SaveStatus(string Text, string Detail, SaveTone Tone)
{
    /// <summary>Con un errore lo stato e' anche un pulsante: riprova subito.</summary>
    public bool CanRetry => Tone == SaveTone.Failed;

    /// <summary>Il nome per i lettori di schermo: il testo e il dettaglio insieme.</summary>
    public string Spoken => $"{Text}. {Detail}";

    /// <param name="pending">modifiche non ancora scritte, o una scrittura partita e non finita</param>
    /// <param name="lastSaved">l'ora dell'ultima scrittura riuscita (null: nessuna da quando e' aperta)</param>
    /// <param name="problem">l'errore dell'ultima scrittura, se non e' andata</param>
    /// <param name="autosave">il salvataggio automatico e' acceso</param>
    /// <param name="saveKey">la scorciatoia per salvare a mano (Ctrl+S, ⌘S)</param>
    public static SaveStatus Of(bool pending, DateTime? lastSaved, Exception? problem, bool autosave = true, string saveKey = "Ctrl+S")
    {
        if (problem is not null)
        {
            return new SaveStatus(L.T("Salvataggio non riuscito · Riprova"), Why(problem, autosave), SaveTone.Failed);
        }

        if (pending)
        {
            return autosave
                ? new SaveStatus(L.T("Salvataggio…"), L.T("Le modifiche si scrivono sul disco appena ti fermi."), SaveTone.Working)
                : new SaveStatus(L.T("Da salvare"), L.F($"Il salvataggio automatico è spento: {saveKey} salva."), SaveTone.Working);
        }

        return lastSaved is { } at
            ? new SaveStatus(L.F($"Salvato alle {Clock(at)}"), L.T("Tutte le modifiche sono sul disco."), SaveTone.Saved)
            : new SaveStatus(L.T("Salvato"), L.T("Nessuna modifica da scrivere."), SaveTone.Idle);
    }

    /// <summary>Perche' una scrittura non e' andata, e che cosa succede alla modifica.</summary>
    public static string Why(Exception problem, bool autosave = true)
    {
        // non e' il disco: la nota passerebbe i suoi limiti, e il messaggio dice che cosa togliere
        if (problem is NoteTooLargeException)
        {
            return L.F($"{problem.Message} La modifica intanto resta qui.");
        }

        string what = problem is IOException or UnauthorizedAccessException
            ? L.T("La cartella dei dati non accetta la scrittura (disco pieno o senza permessi).")
            : problem.Message.TrimEnd('.') + ".";

        return autosave
            ? L.F($"{what} La modifica resta qui e si riprova da sola; puoi anche riprovare subito.")
            : L.F($"{what} La modifica resta qui: riprova quando il disco è a posto.");
    }

    /// <summary>L'ora all'italiana, con il punto: 11.39.</summary>
    public static string Clock(DateTime at) => L.Clock(at);
}
