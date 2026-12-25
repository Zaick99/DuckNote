namespace DuckNote.Notes.Status;

/// <summary>
/// Un avviso serio (una pagina che non si legge, due computer che hanno cambiato la stessa nota):
/// resta sullo schermo finche' non lo si chiude, e dice dove andare. Non passa nella riga
/// dell'ultimo evento, che dura pochi secondi e che un altro messaggio copre.
/// </summary>
/// <param name="Key">Che cosa racconta: uno nuovo con la stessa chiave prende il posto del vecchio.</param>
/// <param name="Title">In una riga, cosa e' successo.</param>
/// <param name="Text">Cosa vuol dire e cosa si puo' fare.</param>
/// <param name="Goal">Dove porta (vedi <see cref="NoticeGoals"/>); vuoto: da nessuna parte.</param>
/// <param name="Argument">Per <see cref="NoticeGoals.Versions"/>, l'id della pagina.</param>
public sealed record StayingNotice(string Key, string Title, string Text, string Goal = "", string Argument = "");

public static class NoticeGoals
{
    /// <summary>La cartella dei libri, nel gestore dei file.</summary>
    public const string Folder = "folder";

    /// <summary>Le versioni precedenti di una pagina.</summary>
    public const string Versions = "versions";

    /// <summary>La copia di recupero lasciata da una chiusura andata male.</summary>
    public const string Rescue = "rescue";

    /// <summary>Gli host trovati al volo restano anche alla prossima apertura.</summary>
    public const string KeepFound = "keep-found";

    public static string Label(string goal) => goal switch
    {
        Folder => L.T("Apri la cartella"),
        Versions => L.T("Versioni precedenti"),
        Rescue => L.T("Riprendi la copia"),
        KeepFound => L.T("Ricordali"),
        _ => string.Empty
    };
}
