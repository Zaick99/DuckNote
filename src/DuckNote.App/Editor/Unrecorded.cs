using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace DuckNote.App.Editor;

/// <summary>
/// Modifiche al foglio aperto che non sono di chi scrive: il salvataggio che mette i segnaposti
/// al posto dei riquadri e poi li rimette, la larghezza di un riquadro mentre lo si trascina, i
/// colori riallacciati al tema. WPF, con l'editor a video, registrerebbe ognuna come un passo di
/// Annulla (un passo per ogni ritocco, e annullare la tolta di un riquadro lo rimetterebbe come
/// copia vuota); fuori dall'editor la cronologia si svuoterebbe. Qui, per la durata della
/// modifica, la cronologia dell'editor smette di registrare senza perdere niente di quello che ha.
/// <para>
/// Vale solo per modifiche che lasciano il testo com'era (stessi caratteri, stessi elementi agli
/// stessi posti: cambiano proprieta', o si toglie e si rimette la stessa cosa), perche' i passi
/// gia' registrati puntano alle posizioni nel documento.
/// </para>
/// </summary>
public static class Unrecorded
{
    private static readonly Type? Manager = typeof(TextBoxBase).Assembly.GetType("MS.Internal.Documents.UndoManager");

    private static readonly MethodInfo? Find =
        Manager?.GetMethod("GetUndoManager", BindingFlags.NonPublic | BindingFlags.Static, null, [typeof(DependencyObject)], null);

    private static readonly FieldInfo? Enabled = Manager?.GetField("_isEnabled", BindingFlags.NonPublic | BindingFlags.Instance);

    private static int _depth;

    /// <summary>L'editor delle note: la cronologia da tenere ferma e' la sua.</summary>
    public static RichTextBox? Editor { get; set; }

    /// <summary>Si sta facendo una modifica che non va nella cronologia (lo specchio di Annulla non la conta).</summary>
    public static bool Active => _depth > 0;

    /// <summary>Esegue la modifica senza che entri nella cronologia di Annulla del foglio aperto.</summary>
    public static void Run(FlowDocument? document, Action change)
    {
        object? manager = Editor is { } editor && document is not null && ReferenceEquals(editor.Document, document) ? ManagerOf(editor) : null;
        bool was = manager is not null && Enabled!.GetValue(manager) is true;

        _depth++;

        try
        {
            if (was)
            {
                Enabled!.SetValue(manager, false);
            }

            // di una pagina che non e' nell'editor si tiene la cronologia per quando ci torna
            if (manager is null && document is not null)
            {
                PageHistory.Through(document, change);
            }
            else
            {
                change();
            }
        }
        finally
        {
            if (was)
            {
                Enabled!.SetValue(manager, true);
            }

            _depth--;
        }
    }

    /// <summary>Come sopra, per un elemento del foglio (il documento e' quello in cui sta).</summary>
    public static void Run(TextElement element, Action change) =>
        Run(Editor is { } editor && element.ContentStart.IsInSameDocument(editor.Document.ContentStart) ? editor.Document : null, change);

    public static T Run<T>(FlowDocument? document, Func<T> change)
    {
        T result = default!;
        Run(document, () => { result = change(); });
        return result;
    }

    /// <summary>La cronologia dell'editor (un oggetto interno di WPF); null se non si trova.</summary>
    internal static object? ManagerOf(RichTextBox editor)
    {
        if (Find is null || Enabled is null)
        {
            return null;
        }

        try
        {
            return Find.Invoke(null, [editor]);
        }
        catch (TargetInvocationException)
        {
            return null;
        }
    }
}
