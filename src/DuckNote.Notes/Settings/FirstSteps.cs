namespace DuckNote.Notes.Settings;

/// <summary>Le domande dei primi avvii.</summary>
public enum FirstStep
{
    None,

    /// <summary>Il computer parla italiano, DuckNote no: lo sa fare.</summary>
    Language,

    /// <summary>Quanto DuckNote fa da solo verso la rete (<see cref="WorkModes"/>).</summary>
    WorkMode,

    /// <summary>Una password per la nota.</summary>
    Vault
}

/// <summary>
/// Le domande dei primi avvii: una alla volta, sopra la pagina di benvenuto, e ognuna una volta
/// sola. Chiuderla con la X e' una risposta («va bene cosi'»): non torna all'avvio dopo.
/// </summary>
public static class FirstSteps
{
    /// <summary>Con che chiave stanno fra gli avvisi: aprire le Impostazioni, dove ci sono tutte, le ritira.</summary>
    public const string Key = "first/";

    /// <param name="vault">La nota ha gia' una password.</param>
    /// <param name="system">La lingua del computer ("it").</param>
    public static FirstStep Next(AppSettings settings, bool vault, string system) =>
        !settings.LanguageAsked && system == L.Italian && settings.Language != L.Italian ? FirstStep.Language
        : !settings.WorkModeChosen ? FirstStep.WorkMode
        : !settings.SecurityPrompted && !vault ? FirstStep.Vault
        : FirstStep.None;

    /// <summary>Quella domanda ha avuto la sua risposta, qualunque sia.</summary>
    public static void Answer(AppSettings settings, FirstStep step)
    {
        switch (step)
        {
            case FirstStep.Language:
                settings.LanguageAsked = true;
                break;
            case FirstStep.WorkMode:
                settings.WorkModeChosen = true;
                break;
            case FirstStep.Vault:
                settings.SecurityPrompted = true;
                break;
        }
    }

    /// <summary>
    /// Il titolo e il testo della domanda, le risposte sono pulsanti. Quella sulla lingua e' in italiano comunque: la fa a
    /// chi lo parla, da un'app in inglese.
    /// </summary>
    public static (string Title, string Text) Words(FirstStep step, string mode) => step switch
    {
        FirstStep.Language => ("DuckNote parla anche italiano", "Si riavvia da solo, con le stesse pagine. La lingua si cambia quando vuoi, nelle Impostazioni (Settings)."),
        FirstStep.WorkMode => (L.T("Come vuoi lavorare con DuckNote?"),
            string.Join('\n', WorkModes.All.Select(one => $"{WorkModes.Label(one)}: {WorkModes.Brief(one)}{(WorkModes.Clean(mode) == one ? " " + L.T("(adesso)") : string.Empty)}"))),
        FirstStep.Vault => (L.T("Una password per la nota?"), L.T("Adesso è un file leggibile nella cartella dei dati. Con una password diventa una cassaforte cifrata. Si può fare anche dopo, in Impostazioni › Cassaforte.")),
        _ => (string.Empty, string.Empty)
    };
}
