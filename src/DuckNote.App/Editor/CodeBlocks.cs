using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using DuckNote.Notes.Code;

namespace DuckNote.App.Editor;

/// <summary>
/// I blocchi di codice nel documento aperto. Un blocco e' un paragrafo con lo sfondo (Looks);
/// sopra al suo testo c'e' uno spazio vuoto dove la pagina disegna la barra (CodeBar): chiudi e
/// apri, nome dello script, lingua dei colori, Copia, Elimina.
/// <para>
/// Nome e lingua stanno in una proprieta' del paragrafo (<see cref="HeadProperty"/>), non nel
/// testo: il codice resta solo codice, e chi lo copia, lo cerca o ne conta le righe non incontra
/// la barra. La proprieta' viaggia col paragrafo: cancellato e rimesso con Ctrl+Z ha ancora il
/// suo nome. Chiuso o aperto invece si legge dal vestito del paragrafo (<see cref="IsFolded"/>):
/// il codice di un blocco chiuso c'e' ancora (si cerca, si copia, si salva), scritto cosi'
/// piccolo da non occupare posto. Essendo vestito, Annulla lo rimette com'era insieme al resto.
/// </para>
/// <para>
/// Nel file la testa e' un collegamento in cima al blocco: lo scrive il salvataggio
/// (<see cref="CodeXaml"/>), e leggendo lo si riprende (<see cref="Adopt"/>).
/// </para>
/// </summary>
public static class CodeBlocks
{
    /// <summary>Nome e lingua del blocco (Folded non si guarda: vedi <see cref="IsFolded"/>).</summary>
    public static readonly DependencyProperty HeadProperty = DependencyProperty.RegisterAttached(
        "Head",
        typeof(CodeHead),
        typeof(CodeBlocks),
        new FrameworkPropertyMetadata(CodeHead.Plain, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>Dove comincia la barra, sotto il bordo alto del blocco.</summary>
    public const double BarTop = 1;

    /// <summary>Lo spazio in cima a un blocco aperto: barra, filo e respiro prima del codice.</summary>
    public const double OpenTop = BarTop + CodeBar.Tall + 6;

    /// <summary>Lo spazio in cima a un blocco chiuso: la barra e poco altro.</summary>
    public const double FoldedTop = BarTop + CodeBar.Tall + 1;

    public static readonly Thickness OpenPadding = new(12, OpenTop, 12, 9);
    public static readonly Thickness FoldedPadding = new(12, FoldedTop, 12, 0);

    /// <summary>Le righe di un blocco chiuso: ci sono, ma alte quasi niente.</summary>
    private const double HiddenLine = 0.01;
    private const double HiddenSize = 0.1;

    public static bool IsCode(Paragraph? block) => Looks.Is(block, Look.Code);

    /// <summary>La testa del blocco: nome e lingua dalla proprieta', chiuso dal vestito.</summary>
    public static CodeHead HeadOf(Paragraph? block) =>
        block is null ? CodeHead.Plain : (block.GetValue(HeadProperty) as CodeHead ?? CodeHead.Plain) with { Folded = IsFolded(block) };

    /// <summary>
    /// Nome e lingua nuovi. Va fatto dentro un blocco di modifica dell'editor (TextCommands.Change):
    /// per WPF e' una modifica del documento, con il suo passo di Annulla.
    /// </summary>
    public static void SetHead(Paragraph block, CodeHead head)
    {
        CodeHead kept = head.Tidy() with { Folded = false };
        CodeHead now = block.GetValue(HeadProperty) as CodeHead ?? CodeHead.Plain;

        if (kept == now with { Folded = false })
        {
            return;
        }

        if (kept.IsPlain)
        {
            block.ClearValue(HeadProperty);
        }
        else
        {
            block.SetValue(HeadProperty, kept);
        }
    }

    public static bool IsFolded(Paragraph? block) =>
        block is not null && block.ReadLocalValue(Block.LineHeightProperty) is double line && line < 1 && block.Background is not null;

    /// <summary>
    /// Chiude o apre il blocco, cambiandogli il vestito: il codice scritto minuscolo e
    /// trasparente (i colori della lingua li toglie e li rimette CodePainter), lo spazio della
    /// sola barra. Anche questo dentro un blocco di modifica.
    /// </summary>
    public static void Fold(Paragraph block, bool folded)
    {
        if (folded)
        {
            block.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            block.LineHeight = HiddenLine;
            block.FontSize = HiddenSize;
            block.Foreground = Brushes.Transparent;
            block.Padding = FoldedPadding;
            return;
        }

        block.ClearValue(Block.LineStackingStrategyProperty);
        block.ClearValue(Block.LineHeightProperty);
        block.ClearValue(TextElement.FontSizeProperty);
        block.Foreground = Palette.CodeFore;
        block.Padding = OpenPadding;
    }

    /// <summary>
    /// Il blocco vestito come vuole il suo stato: lo spazio per la barra (le note di prima, un
    /// blocco incollato, avevano il margine piccolo) e, se chiuso, tutto il resto. Torna true se
    /// ha cambiato qualcosa.
    /// </summary>
    public static bool Wear(Paragraph block)
    {
        bool folded = IsFolded(block);
        Thickness wanted = folded ? FoldedPadding : OpenPadding;

        if (folded && (!ReferenceEquals(block.Foreground, Brushes.Transparent) || !Same(block.FontSize, HiddenSize)
            || block.LineStackingStrategy != LineStackingStrategy.BlockLineHeight))
        {
            Fold(block, true);
            return true;
        }

        if (block.Padding != wanted)
        {
            block.Padding = wanted;
            return true;
        }

        return false;
    }

    /// <summary>
    /// La testa scritta nel file (un collegamento ducknote://codice in cima al blocco, seguito da
    /// un a capo) torna proprieta' del paragrafo, e il blocco chiuso si chiude. Succede leggendo
    /// una nota e incollando un blocco copiato con la sua testa. Una testa che non sta in cima
    /// (un blocco incollato a meta' di un altro) si toglie e basta: il blocco tiene la sua.
    /// Torna true se ne ha trovata una.
    /// </summary>
    public static bool Adopt(Paragraph block)
    {
        Hyperlink[] links = Heads(block);

        if (links.Length == 0)
        {
            return false;
        }

        CodeHead? head = ReferenceEquals(links[0], block.Inlines.FirstInline) ? CodeHead.Parse(links[0].NavigateUri) : null;

        foreach (Hyperlink link in links)
        {
            Unhead(block, link);
        }

        if (block.Inlines.FirstInline is null)
        {
            block.Inlines.Add(new Run(string.Empty));
        }

        if (head is not null)
        {
            SetHead(block, head);

            if (head.Folded)
            {
                Fold(block, true);
            }
        }

        return true;
    }

    /// <summary>
    /// Una testa finita in una riga che non e' codice (un blocco incollato in mezzo a una riga
    /// prende lo stile della riga): si toglie, il codice resta come testo. Torna true se c'era.
    /// </summary>
    public static bool DropStrays(Paragraph row)
    {
        if (IsCode(row))
        {
            return false;
        }

        Hyperlink[] links = Heads(row);

        foreach (Hyperlink link in links)
        {
            Unhead(row, link);
        }

        return links.Length > 0;
    }

    /// <summary>I collegamenti-testa diretti di una riga (le teste non stanno mai dentro altro).</summary>
    private static Hyperlink[] Heads(Paragraph row) =>
        [.. row.Inlines.OfType<Hyperlink>().Where(link => CodeHead.IsAddress(link.NavigateUri))];

    /// <summary>Toglie la testa e l'a capo che la segue.</summary>
    private static void Unhead(Paragraph row, Hyperlink link)
    {
        Inline? next = link.NextInline;
        row.Inlines.Remove(link);

        if (next is LineBreak)
        {
            row.Inlines.Remove(next);
        }
    }

    /// <summary>I blocchi di codice di un documento, in ordine di lettura.</summary>
    public static Paragraph[] In(FlowDocument? document) => [.. Doc.Rows(document).Where(IsCode)];

    /// <summary>
    /// Riscrive il codice del blocco, una riga per pezzo con un a capo fra l'una e l'altra, e torna
    /// il punto a quella riga e colonna. Senza colori: li rimette CodePainter alla prima pittura.
    /// </summary>
    public static TextPointer Write(Paragraph block, IReadOnlyList<string> lines, int line, int column)
    {
        block.Inlines.Clear();
        TextPointer? spot = null;

        for (int i = 0; i < Math.Max(1, lines.Count); i++)
        {
            string text = i < lines.Count ? lines[i] : string.Empty;

            if (i > 0)
            {
                block.Inlines.Add(new LineBreak());
            }

            Run run = new(text);
            block.Inlines.Add(run);

            if (i == line)
            {
                spot = run.ContentStart.GetPositionAtOffset(Math.Clamp(column, 0, text.Length));
            }
        }

        return spot ?? block.ContentEnd;
    }

    /// <summary>Il codice del blocco, righe separate da \n, tale e quale (anche le righe vuote in fondo).</summary>
    public static string Text(Paragraph block) => string.Join('\n', Styler.CodeLines(block));

    // ------------------------------------------------------------------ quel che la barra mostra

    /// <summary>Quante righe e che lingua sembra: li segna CodePainter a ogni pittura, la barra li legge.</summary>
    public sealed record Facts(int Lines, CodeLanguage Guessed);

    private static readonly ConditionalWeakTable<Paragraph, Facts> Known = [];

    public static void Remember(Paragraph block, int lines, CodeLanguage guessed) =>
        Known.AddOrUpdate(block, new Facts(lines, guessed));

    public static Facts FactsOf(Paragraph block)
    {
        if (Known.TryGetValue(block, out Facts? facts))
        {
            return facts;
        }

        string[] lines = [.. Styler.CodeLines(block)];
        facts = new Facts(Count(lines), CodeLanguages.Guess(lines));
        Known.AddOrUpdate(block, facts);

        return facts;
    }

    /// <summary>Le righe di codice: un blocco vuoto ne ha zero, come sul Mac.</summary>
    public static int Count(IReadOnlyList<string> lines) =>
        lines.Count == 0 || (lines.Count == 1 && lines[0].Length == 0) ? 0 : lines.Count;

    /// <summary>"1 riga", "12 righe".</summary>
    public static string Lines(int count) => count == 1 ? L.T("1 riga") : L.F($"{count} righe");

    /// <summary>Il titolo del blocco chiuso senza nome: la lingua scelta, o quella che sembra, o "Codice".</summary>
    public static string Label(CodeHead head, CodeLanguage guessed) =>
        head.Name.Length > 0 ? head.Name
        : head.Chosen is { } chosen ? CodeLanguages.Label(chosen)
        : guessed != CodeLanguage.Plain ? CodeLanguages.Label(guessed)
        : L.T("Codice");

    private static bool Same(double a, double b) => Math.Abs(a - b) < 0.0001;
}
