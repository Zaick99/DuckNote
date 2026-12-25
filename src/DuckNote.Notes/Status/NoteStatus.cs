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
    public const string Plain = "In chiaro";

    /// <summary>La cassaforte c'e' e la chiave e' in memoria: sul disco e' cifrata, qui si legge.</summary>
    public const string Open = "Cifrata e aperta";

    /// <summary>La cassaforte c'e' e la chiave non e' in memoria: serve la password.</summary>
    public const string Locked = "Bloccata";

    public static string Of(bool vaultExists, bool open) => !vaultExists ? Plain : open ? Open : Locked;

    /// <summary>Che cosa vuol dire lo stato, in una riga (suggerimento e lettore di schermo).</summary>
    public static string Explain(bool vaultExists, bool open) => !vaultExists
        ? "In chiaro: la nota è un file leggibile nella cartella dei dati."
        : open
            ? "Cifrata e aperta: sul disco è cifrata, la chiave resta in memoria finché non la blocchi."
            : "Bloccata: la chiave non è in memoria, per aprirla serve la password.";
}

/// <summary>Testo accanto a Libri, comune alle due finestre.</summary>
public static class OutlineStatus
{
    public static string Caption(int pages, bool noMatch) =>
        noMatch ? "Nessun risultato" : pages == 1 ? "1 foglio" : string.Create(CultureInfo.CurrentCulture, $"{pages} fogli");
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
            return new SaveStatus("Salvataggio non riuscito · Riprova", Why(problem, autosave), SaveTone.Failed);
        }

        if (pending)
        {
            return autosave
                ? new SaveStatus("Salvataggio…", "Le modifiche si scrivono sul disco appena ti fermi.", SaveTone.Working)
                : new SaveStatus("Da salvare", $"Il salvataggio automatico è spento: {saveKey} salva.", SaveTone.Working);
        }

        return lastSaved is { } at
            ? new SaveStatus($"Salvato alle {Clock(at)}", "Tutte le modifiche sono sul disco.", SaveTone.Saved)
            : new SaveStatus("Salvato", "Nessuna modifica da scrivere.", SaveTone.Idle);
    }

    /// <summary>Perche' una scrittura non e' andata, e che cosa succede alla modifica.</summary>
    public static string Why(Exception problem, bool autosave = true)
    {
        string what = problem is IOException or UnauthorizedAccessException
            ? "La cartella dei dati non accetta la scrittura (disco pieno o senza permessi)."
            : problem.Message.TrimEnd('.') + ".";

        return autosave
            ? $"{what} La modifica resta qui e si riprova da sola; puoi anche riprovare subito."
            : $"{what} La modifica resta qui: riprova quando il disco è a posto.";
    }

    /// <summary>L'ora all'italiana, con il punto: 11.39.</summary>
    public static string Clock(DateTime at) => at.ToString("HH.mm", CultureInfo.InvariantCulture);
}
