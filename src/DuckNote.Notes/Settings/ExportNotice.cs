namespace DuckNote.Notes.Settings;

/// <summary>
/// Le parole per le esportazioni (CSV, SVG, PNG): con la cassaforte attiva il file esportato e'
/// una copia in chiaro fuori dal contenitore, e chi esporta lo deve sapere prima di salvarlo.
/// </summary>
public static class ExportNotice
{
    /// <summary>Il titolo del dialogo di salvataggio.</summary>
    public static string Title(string what, bool sealedNote) =>
        sealedNote ? L.F($"{what} · la copia sarà in chiaro, fuori dalla cassaforte") : what;

    /// <summary>Prima di scegliere dove salvare, quando c'e' la cassaforte.</summary>
    public static readonly string Explain =
        L.T("La cassaforte protegge la nota dentro DuckNote. Il file esportato è una copia in chiaro: chi può aprire la cartella in cui lo salvi può leggerlo. Tienilo dove serve e cancellalo quando non serve più.");

    /// <summary>La conferma dopo il salvataggio.</summary>
    public static string Done(string file, bool sealedNote) =>
        sealedNote ? L.F($"{file}: copia in chiaro, fuori dalla cassaforte.") : file;
}
