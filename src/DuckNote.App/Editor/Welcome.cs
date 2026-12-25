using System.Windows.Documents;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Sheets;

namespace DuckNote.App.Editor;

/// <summary>Le note che DuckNote scrive da se': quella di benvenuto e l'avviso di contenitore rovinato.</summary>
public static class Welcome
{
    /// <summary>Il titolo della prima pagina.</summary>
    public static string Title => L.T(WelcomePage.Name);

    public static FlowDocument Note()
    {
        FlowDocument note = Doc.Empty();

        foreach ((LineKind kind, string text) in WelcomePage.Lines)
        {
            Add(note, kind switch
            {
                LineKind.Heading2 => Look.Heading2,
                LineKind.Todo => Look.Todo,
                LineKind.Bullet => Look.Bullet,
                LineKind.Quote => Look.Quote,
                _ => Look.Text
            }, text);
        }

        return note;
    }

    public static FlowDocument Damaged()
    {
        FlowDocument note = Doc.Empty();

        Add(note, Look.Heading1, L.T("Il contenitore non si è lasciato leggere"));
        Add(note, Look.Text,
            L.T("La verifica di integrità non torna: il file è stato troncato, alterato, o scritto da una versione diversa."));
        Add(note, Look.Text,
            L.T("La nota NON viene sovrascritta e il salvataggio resta sospeso, così quel che c'è dentro non va perso."));
        Add(note, Look.Text, L.T("Accanto al contenitore c'è una copia di poco precedente:"));
        Add(note, Look.Code, @"%APPDATA%\duck\DuckNote\store.bin.bak");
        Add(note, Look.Text, L.T("Chiudi DuckNote, rinominala in store.bin e riapri."));

        return note;
    }

    private static void Add(FlowDocument note, Look look, string line)
    {
        Paragraph row = Doc.Row(line);
        note.Blocks.Add(row);

        if (look != Look.Text)
        {
            Styler.Dress(row, look);
        }
    }
}
