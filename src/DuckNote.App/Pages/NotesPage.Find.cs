using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using DuckNote.App.Editor;
using DuckNote.App.Ui;

namespace DuckNote.App.Pages;

public partial class NotesPage
{
    /// <summary>Ctrl+F apre la ricerca nella pagina, Ctrl+Maiusc+F quella nei fogli, F3 e Maiusc+F3 camminano, Esc chiude: lo chiama la finestra.</summary>
    public bool HandleShortcut(KeyEventArgs e)
    {
        if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control)
        {
            OpenFind();
            return true;
        }

        if (e.Key == Key.F && Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift))
        {
            ShowFilter(true);
            return true;
        }

        if (!_finding)
        {
            return false;
        }

        if (e.Key == Key.Escape)
        {
            CloseFind();
            return true;
        }

        if (e.Key == Key.F3)
        {
            Hop(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1);
            return true;
        }

        return false;
    }

    /// <summary>La ricerca nel foglio e' aperta. Mentre esce di scena il riquadro si vede ancora: non basta guardare quello.</summary>
    private bool _finding;

    private void OnFindToggle(object sender, RoutedEventArgs e)
    {
        if (_finding)
        {
            CloseFind();
        }
        else
        {
            OpenFind();
        }
    }

    private void OpenFind()
    {
        string picked = Editor.Selection.Text.Trim('\r', '\n', ' ', '\t');

        if (picked.Length is > 0 and <= 120 && !picked.Contains('\n'))
        {
            FindBox.Text = picked;
        }

        _finding = true;
        Fx.SlideVisible(FindBar, true, -14);
        FindBox.Focus();
        FindBox.SelectAll();
        Search(jump: false);
    }

    private void CloseFind()
    {
        _finding = false;
        Unmark();
        Fx.SlideVisible(FindBar, false, -14);
        Editor.Focus();
    }

    private void OnFindClose(object sender, RoutedEventArgs e) => CloseFind();

    private void OnFindText(object sender, TextChangedEventArgs e) => Search(jump: true);

    private void OnFindCase(object sender, RoutedEventArgs e) => Search(jump: false);

    private void OnFindNext(object sender, RoutedEventArgs e) => Hop(1);

    private void OnFindPrev(object sender, RoutedEventArgs e) => Hop(-1);

    private void OnFindKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Hop(Keyboard.Modifiers == ModifierKeys.Shift ? -1 : 1);
            e.Handled = true;
        }
    }

    private void OnFindSwapToggle(object sender, RoutedEventArgs e)
    {
        bool shown = FindSwap.IsChecked == true;
        Fx.Reveal(SwapRow, shown);
        (shown ? (Control)SwapBox : FindBox).Focus();
    }

    private void Search(bool jump)
    {
        _finder.Look(FindBox.Text, FindCase.IsChecked == true);
        Tally();

        if (jump && FindBox.Text.Length > 0)
        {
            Hop(1);
        }
    }

    private void Hop(int direction)
    {
        bool exact = FindCase.IsChecked == true;

        if (_finder.Needle != FindBox.Text)
        {
            _finder.Look(FindBox.Text, exact);
        }

        if (_finder.Step(direction, Editor.Selection.Start) is { } hit)
        {
            Reveal(hit);
        }
        else if (FindBox.Text.Length > 0)
        {
            Unmark();
            Fx.Shake(FindBox);
        }
        else
        {
            Unmark();
        }

        Tally();
    }

    private TextRange? _found;
    private bool _markWired;

    /// <summary>Mette (o toglie) il riquadro sopra la parola trovata, dov'e' adesso sullo schermo.</summary>
    private void PlaceMark()
    {
        if (_found is not { } hit || FindBar.Visibility != Visibility.Visible || hit.Start.Paragraph?.Parent is null)
        {
            FindMark.Visibility = Visibility.Collapsed;
            return;
        }

        try
        {
            Rect from = hit.Start.GetCharacterRect(LogicalDirection.Forward);
            Rect to = hit.End.GetCharacterRect(LogicalDirection.Backward);

            // su una riga sola il riquadro copre la parola; se va a capo, la prima riga
            double width = Math.Abs(to.Top - from.Top) < 1 ? Math.Max(6, to.Right - from.Left) : 24;
            Point corner = Editor.TranslatePoint(new Point(from.Left, from.Top), FindLayer);
            Point other = Editor.TranslatePoint(new Point(from.Left + width, from.Bottom), FindLayer);

            Canvas.SetLeft(FindMark, corner.X - 2);
            Canvas.SetTop(FindMark, corner.Y - 1);
            FindMark.Width = Math.Max(6, other.X - corner.X) + 4;
            FindMark.Height = Math.Max(8, other.Y - corner.Y) + 2;
            FindMark.Visibility = Visibility.Visible;
        }
        catch (InvalidOperationException)
        {
            FindMark.Visibility = Visibility.Collapsed;
        }
    }

    private void Unmark()
    {
        _found = null;
        FindMark.Visibility = Visibility.Collapsed;
    }

    private void Reveal(TextRange hit)
    {
        // la parola sta in un blocco di codice chiuso: il blocco si apre per mostrarla
        foreach (Paragraph? row in (Paragraph?[])[hit.Start.Paragraph, hit.End.Paragraph])
        {
            if (row is not null && CodeBlocks.IsFolded(row))
            {
                Unfold(row);
            }
        }

        Editor.Selection.Select(hit.Start, hit.End);
        _found = hit;

        if (Doc.Scroller(Editor) is not { } view)
        {
            return;
        }

        if (!_markWired)
        {
            // il riquadro segue il testo mentre scorre (anche durante lo scorrimento animato)
            _markWired = true;
            view.ScrollChanged += (_, _) => PlaceMark();
            Editor.SizeChanged += (_, _) => PlaceMark();
        }

        Editor.UpdateLayout();
        PlaceMark();
        Rect spot = hit.Start.GetCharacterRect(LogicalDirection.Forward);
        double wanted = view.VerticalOffset + spot.Top - view.ViewportHeight / 3;
        Theme.Motion.ScrollTo(view, Math.Clamp(wanted, 0, Math.Max(0, view.ScrollableHeight)));
    }

    private void Tally() =>
        FindCount.Text = FindBox.Text.Length == 0 ? string.Empty
            : _finder.Count == 0 ? "0"
            : string.Create(CultureInfo.CurrentCulture, $"{_finder.Current}/{_finder.Count}");

    private void OnSwapOne(object sender, RoutedEventArgs e)
    {
        if (_finder.Here() is null)
        {
            Hop(1);
        }

        if (!_finder.Swap(SwapBox.Text))
        {
            _ws.Say(L.T("Nessuna occorrenza da sostituire."));
            return;
        }

        Tally();
        Hop(1);
    }

    private void OnSwapAll(object sender, RoutedEventArgs e)
    {
        if (FindBox.Text.Length == 0)
        {
            return;
        }

        _finder.Look(FindBox.Text, FindCase.IsChecked == true);
        int done = _finder.SwapAll(SwapBox.Text);
        Tally();

        _ws.Say(done switch
        {
            0 => L.T("Nessuna occorrenza da sostituire."),
            1 => L.T("Una occorrenza sostituita."),
            _ => L.F($"{done} occorrenze sostituite.")
        });
    }
}
