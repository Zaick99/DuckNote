using DuckNote.Notes.Sheets;

namespace DuckNote.Notes.Notebook;

/// <summary>
/// La pagina di benvenuto, uguale nelle due app: che cosa c'e' e dove, e tre cose da provare. Non
/// porta indirizzi veri: quelli d'esempio finivano nell'elenco della rete di chi iniziava. Finche'
/// nessuno la tocca segue la lingua dell'app (vedi <see cref="IsUntouched"/>).
/// </summary>
public static class WelcomePage
{
    public const string Name = "Benvenuto in DuckNote";

    private static readonly (LineKind Kind, string Text)[] Source =
    [
        (LineKind.Text, "Note tecniche, rete, mappa e calendario nella stessa finestra."),
        (LineKind.Text, ""),
        (LineKind.Heading2, "Tre cose da provare"),
        (LineKind.Todo, "Scrivi qui sotto l'indirizzo del tuo router: DuckNote lo riconosce, e col tasto destro lo controlla"),
        (LineKind.Todo, "Clicca sul quadratino di questa riga: è fatta"),
        (LineKind.Todo, "Metti una tabella, un disegno o un'immagine, dalla barra in alto"),
        (LineKind.Text, ""),
        (LineKind.Heading2, "Che cosa c'è"),
        (LineKind.Bullet, "Note: libri e pagine, nella barra a sinistra. Tutto si salva da solo"),
        (LineKind.Bullet, "Rete: chi c'è, che cos'è e se risponde"),
        (LineKind.Bullet, "Mappa: gli apparati e i cavi, disegnati da te o trovati dalla rete"),
        (LineKind.Bullet, "Calendario: scadenze, interventi e ferie, coi promemoria"),
        (LineKind.Text, ""),
        (LineKind.Heading2, "Quando ti serve"),
        (LineKind.Bullet, "Una password che cifra tutto: Impostazioni › Cassaforte"),
        (LineKind.Bullet, "Quanto DuckNote controlla da solo: Impostazioni › Monitoraggio"),
        (LineKind.Text, ""),
        (LineKind.Quote, "Questa pagina è tua: scrivici sopra, o eliminala."),
        (LineKind.Text, "")
    ];

    /// <summary>Le righe della pagina nella lingua dell'app.</summary>
    public static IEnumerable<(LineKind Kind, string Text)> Lines => Source.Select(line => (line.Kind, L.T(line.Text)));

    /// <summary>I testi della pagina e il suo nome, come stanno nel catalogo delle lingue.</summary>
    public static IEnumerable<string> Texts => Source.Select(line => line.Text).Where(text => text.Length > 0).Append(Name);

    /// <summary>
    /// La pagina di benvenuto scritta nell'altra lingua e mai toccata: chi cambia lingua la
    /// ritrova in quella nuova. Una parola cambiata, una spunta messa: e' di chi scrive, e resta.
    /// </summary>
    public static bool IsForeign(string title, Func<SheetDoc?> page) =>
        L.Same(title, Name) && title != L.T(Name) && page() is { } doc && IsUntouched(doc);

    /// <summary>Vero se le righe sono quelle della pagina, in una qualsiasi delle lingue, e nessuna spunta e' messa.</summary>
    public static bool IsUntouched(SheetDoc doc)
    {
        SheetLine[] written = [.. doc.Lines().Where(line => line.Pieces.Count > 0)];
        (LineKind Kind, string Text)[] source = [.. Source.Where(line => line.Text.Length > 0)];
        return doc.Blocks.All(block => block is SheetLine)
            && written.Length == source.Length
            && written.Zip(source).All(pair => pair.First.Kind == pair.Second.Kind && !pair.First.Done
                && pair.First.Pieces.All(piece => piece is TextPiece) && L.Same(pair.First.Text, pair.Second.Text));
    }
}
