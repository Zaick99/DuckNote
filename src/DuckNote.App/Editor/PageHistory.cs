using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;

namespace DuckNote.App.Editor;

/// <summary>
/// La cronologia di Annulla di una pagina, tenuta mentre se ne guarda un'altra. L'editor di WPF e'
/// uno solo e cambiando documento ne comincia una vuota: tornando alla pagina, Ctrl+Z non faceva
/// niente. I passi pero' indicano posizioni nel documento, che e' rimasto lo stesso: si rimettono.
/// <para>
/// Solo se nel frattempo il documento non e' cambiato (una pagina presa da un altro computer, gli
/// indirizzi ridipinti): WPF, con un passo che non torna, chiude il programma. E solo se i nomi
/// interni di WPF sono quelli che qui si conoscono: se no la cronologia riparte vuota, come prima.
/// </para>
/// </summary>
public static class PageHistory
{
    private const BindingFlags Inside = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

    private static readonly Assembly Wpf = typeof(TextBoxBase).Assembly;

    private static readonly Type? Manager = Wpf.GetType("MS.Internal.Documents.UndoManager");

    private static readonly FieldInfo?[] Stacks =
        [.. new[] { "_undoStack", "_redoStack", "_topUndoIndex", "_bottomUndoIndex" }.Select(name => Manager?.GetField(name, Inside))];

    private static readonly FieldInfo? Opened = Manager?.GetField("_openedUnit", Inside);

    private static readonly FieldInfo? Units = Wpf.GetType("MS.Internal.Documents.ParentUndoUnit")?.GetField("_units", Inside);

    /// <summary>La cronologia di cui un passo fa parte: li' mette quello che serve a ripeterlo.</summary>
    private static readonly FieldInfo? Container = Units?.DeclaringType?.GetField("_container", Inside);

    /// <summary>Un passo rimette anche la selezione, con l'oggetto dell'editor che l'ha registrato: al ritorno e' un altro.</summary>
    private static readonly FieldInfo? Selection = Wpf.GetType("System.Windows.Documents.TextParentUndoUnit")?.GetField("_selection", Inside);

    private static readonly PropertyInfo? Text = typeof(TextPointer).GetProperty("TextContainer", Inside);

    private static readonly PropertyInfo? Generation = Text?.PropertyType.GetProperty("PositionGeneration", Inside);

    private static readonly bool Known = Stacks.All(field => field is not null) && Opened is not null && Units is not null && Container is not null && Selection is not null && Generation is not null;

    private sealed class Kept(object?[] stacks, bool[] undo, bool[] redo, object generation, int length)
    {
        public object?[] Stacks { get; } = stacks;

        public bool[] Undo { get; } = undo;

        public bool[] Redo { get; } = redo;

        public object Generation { get; set; } = generation;

        public int Length { get; } = length;
    }

    private static readonly ConditionalWeakTable<FlowDocument, Kept> Table = [];

    /// <summary>Si sta per lasciare la pagina: i passi (e lo specchio di chi li ha fatti) si tengono col suo documento.</summary>
    public static void Leave(RichTextBox editor, IReadOnlyList<bool> undo, IReadOnlyList<bool> redo)
    {
        FlowDocument document = editor.Document;
        Table.Remove(document);

        if (!Known || (!editor.CanUndo && !editor.CanRedo) || Unrecorded.ManagerOf(editor) is not { } manager || Opened!.GetValue(manager) is not null)
        {
            return;
        }

        Table.Add(document, new Kept([.. Stacks.Select(field => field!.GetValue(manager))], [.. undo], [.. redo], GenerationOf(document), LengthOf(document)));
    }

    /// <summary>La pagina e' di nuovo nell'editor: i suoi passi tornano, se il documento e' quello lasciato.</summary>
    /// <returns>Lo specchio dei passi, da Annulla e da Ripeti; null se si riparte da capo.</returns>
    public static (bool[] Undo, bool[] Redo)? Return(RichTextBox editor)
    {
        FlowDocument document = editor.Document;

        if (!Table.TryGetValue(document, out Kept? kept))
        {
            return null;
        }

        Table.Remove(document);

        if (!Matches(document, kept) || Unrecorded.ManagerOf(editor) is not { } manager)
        {
            return null;
        }

        foreach (IEnumerable stack in kept.Stacks.OfType<IEnumerable>())
        {
            Hand(stack, manager, editor.Selection);
        }

        for (int i = 0; i < Stacks.Length; i++)
        {
            Stacks[i]!.SetValue(manager, kept.Stacks[i]);
        }

        return (kept.Undo, kept.Redo);
    }

    /// <summary>
    /// Una modifica che lascia il testo com'era (vedi <see cref="Unrecorded"/>) a una pagina che non
    /// si sta guardando, per esempio il salvataggio: i suoi passi valgono ancora.
    /// </summary>
    public static void Through(FlowDocument document, Action change)
    {
        if (!Table.TryGetValue(document, out Kept? kept) || !Matches(document, kept))
        {
            change();
            return;
        }

        change();

        if (LengthOf(document) == kept.Length)
        {
            kept.Generation = GenerationOf(document);
        }
    }

    private static bool Matches(FlowDocument document, Kept kept) =>
        kept.Generation.Equals(GenerationOf(document)) && LengthOf(document) == kept.Length;

    private static object GenerationOf(FlowDocument document) => Generation!.GetValue(Text!.GetValue(document.ContentStart))!;

    private static int LengthOf(FlowDocument document) => document.ContentStart.GetOffsetToPosition(document.ContentEnd);

    /// <summary>
    /// La cronologia e la selezione di adesso al posto di quelle dell'editor di allora (la selezione
    /// anche nei passi dentro ai passi; la cronologia di quelli e' il passo che li contiene).
    /// </summary>
    private static void Hand(IEnumerable units, object? manager, TextSelection selection)
    {
        foreach (object? unit in units)
        {
            if (unit is null)
            {
                continue;
            }

            if (Selection!.DeclaringType!.IsInstanceOfType(unit))
            {
                Selection.SetValue(unit, selection);
            }

            if (Units!.DeclaringType!.IsInstanceOfType(unit))
            {
                if (manager is not null)
                {
                    Container!.SetValue(unit, manager);
                }

                if (Units.GetValue(unit) is IEnumerable within)
                {
                    Hand(within, null, selection);
                }
            }
        }
    }
}
