using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DuckNote.Notes.Calendar;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// Il riepilogo (facoltativo: dalla palette, o dall'avviso dell'apertura): cosa chiede
/// attenzione, per sezione, con «Apri», «Crea intervento» e «Rimanda». Quello che mostra, alla
/// chiusura, non e' piu' nuovo. Una finestra sua, come la palette.
/// </summary>
public sealed class DigestWindow : Window
{
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly List<DigestRow> _rows;
    private readonly bool _network;
    private bool _done;

    /// <summary>Una riga e cosa farne: "open", "intervention" o "later".</summary>
    public event Action<DigestRow, string>? Acted;

    /// <summary>Alla chiusura: le righe mostrate (da segnare come lette).</summary>
    public event Action<IReadOnlyList<DigestRow>>? Finished;

    public DigestWindow(List<DigestRow> rows, bool network)
    {
        _rows = rows;
        _network = network;
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        CanResize = false;
        ShowInTaskbar = false;
        Width = 640;
        SizeToContent = SizeToContent.Height;
        Title = L.T("Riepilogo");

        TextBlock title = new() { Text = L.T("Riepilogo"), FontSize = 17, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        TextBlock day = new() { Text = DateTime.Now.ToString("dddd d MMMM", CultureInfo.CurrentCulture), FontSize = 12, Margin = new Thickness(10, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        day.Bind(TextBlock.ForegroundProperty, day.GetResourceObservable("LabelTertiary"));
        Button close = new() { Theme = Themes.Of("Tool"), Width = 28, Height = 28, Content = new Glyph { Kind = "close", Width = 12, Height = 12 } };
        ToolTip.SetTip(close, L.T("Chiudi (Esc)"));
        close.Click += (_, _) => Finish();
        DockPanel head = new() { Margin = new Thickness(6, 2, 2, 8) };
        DockPanel.SetDock(close, Dock.Right);
        head.Children.Add(close);
        head.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { title, day } });

        TextBlock foot = new()
        {
            Text = network
                ? L.T("Dal calendario e dagli ultimi controlli: il riepilogo non avvia controlli nuovi.")
                : L.T("Solo appunti: il riepilogo non dice lo stato della rete."),
            FontSize = 11.5,
            Margin = new Thickness(8, 8, 8, 2),
            TextWrapping = TextWrapping.Wrap
        };
        foot.Bind(TextBlock.ForegroundProperty, foot.GetResourceObservable("LabelTertiary"));

        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        Border card = new()
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12),
            Margin = new Thickness(18),
            BoxShadow = BoxShadows.Parse("0 12 32 0 #33000000"),
            Child = new DockPanel { Children = { head, foot, new ScrollViewer { MaxHeight = 520, Content = _list } } }
        };
        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("BgElevated"));
        card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("Separator"));
        Content = card;

        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Finish();
                e.Handled = true;
            }
        }, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => Finish();
        Opened += (_, _) =>
        {
            Motion.Pop(card, 220);
            Motion.Cascade(_list.Children.OfType<Control>().ToList());
        };
        Fill();
    }

    public void ShowOver(Window owner)
    {
        double scale = owner.RenderScaling;
        Position = new PixelPoint(owner.Position.X + Math.Max(0, (int)((owner.Bounds.Width - Width) / 2 * scale)), owner.Position.Y + (int)(60 * scale));
        WindowStartupLocation = WindowStartupLocation.Manual;
        Show(owner);
    }

    private void Finish()
    {
        if (_done)
        {
            return;
        }

        _done = true;
        Finished?.Invoke(_rows);
        Close();
    }

    private void Fill()
    {
        _list.Children.Clear();

        if (_rows.Count == 0)
        {
            TextBlock calm = new() { Text = _network ? L.T("Tutto in ordine: niente in ritardo, niente da rinnovare, nessun host spento.") : L.T("Tutto in ordine: niente in ritardo e niente da rinnovare."), FontSize = 13, Margin = new Thickness(8, 14), TextWrapping = TextWrapping.Wrap };
            calm.Bind(TextBlock.ForegroundProperty, calm.GetResourceObservable("LabelSecondary"));
            _list.Children.Add(calm);
            return;
        }

        foreach (IGrouping<DigestKind, DigestRow> group in _rows.GroupBy(row => row.Kind))
        {
            TextBlock headline = new() { Text = $"{Digest.Title(group.Key).ToUpperInvariant()} · {group.Count()}", FontSize = 10.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(8, _list.Children.Count == 0 ? 0 : 12, 0, 4) };
            headline.Bind(TextBlock.ForegroundProperty, headline.GetResourceObservable(Tone(group.Key)));
            _list.Children.Add(headline);

            foreach (DigestRow row in group)
            {
                _list.Children.Add(Row(row));
            }
        }
    }

    private Control Row(DigestRow row)
    {
        Glyph mark = new() { Kind = GlyphOf(row.Kind), Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 10, 0) };
        mark.Bind(Glyph.ForegroundProperty, mark.GetResourceObservable(Tone(row.Kind)));
        TextBlock title = new() { Text = row.Title, FontSize = 13, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        TextBlock detail = new() { Text = row.Detail, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
        detail.Bind(TextBlock.ForegroundProperty, detail.GetResourceObservable("LabelSecondary"));
        StackPanel titleLine = new() { Orientation = Orientation.Horizontal, Children = { title } };

        if (row.Fresh)
        {
            TextBlock word = new() { Text = L.T("Nuovo"), FontSize = 10, FontWeight = FontWeight.SemiBold };
            word.Bind(TextBlock.ForegroundProperty, word.GetResourceObservable("AccentInk"));
            Border fresh = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = word };
            fresh.Bind(Border.BackgroundProperty, fresh.GetResourceObservable("AccentSoft"));
            titleLine.Children.Add(fresh);
        }

        StackPanel words = new() { Spacing = 1, Children = { titleLine, detail } };

        StackPanel actions = new() { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(Action(L.T("Apri"), "open", row, L.T("Apri")));

        if (row.Kind is DigestKind.Late or DigestKind.Today or DigestKind.Renewal or DigestKind.Down or DigestKind.Stale)
        {
            actions.Children.Add(Action("todo", "intervention", row, L.T("Crea intervento")));
        }

        if (row.Kind != DigestKind.Unknown)
        {
            actions.Children.Add(Action("clock", "later", row, L.T("Rimanda a domani")));
        }

        DockPanel line = new();
        DockPanel.SetDock(mark, Dock.Left);
        DockPanel.SetDock(actions, Dock.Right);
        line.Children.Add(mark);
        line.Children.Add(actions);
        line.Children.Add(words);
        Border box = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6), Child = line };
        box.PointerEntered += (_, _) => box.Bind(Border.BackgroundProperty, box.GetResourceObservable("BgHover"));
        box.PointerExited += (_, _) => box.Background = Brushes.Transparent;
        return box;
    }

    private Button Action(string glyphOrLabel, string what, DigestRow row, string tip)
    {
        Button button = new() { Theme = Themes.Of("Tool"), Height = 26, Padding = new Thickness(8, 0) };
        button.Content = glyphOrLabel == L.T("Apri")
            ? new TextBlock { Text = L.T("Apri"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center }
            : new Glyph { Kind = glyphOrLabel == "clock" ? "undo" : glyphOrLabel, Width = 12, Height = 12 };
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) =>
        {
            if (what == "later")
            {
                _rows.Remove(row);
                Acted?.Invoke(row, what);
                Fill();
                return;
            }

            Acted?.Invoke(row, what);
            Finish();
        };
        return button;
    }

    private static string Tone(DigestKind kind) => kind switch
    {
        DigestKind.Late or DigestKind.Down => "Red",
        DigestKind.Today or DigestKind.Renewal => "Orange",
        DigestKind.Intervention => "Accent",
        _ => "LabelTertiary"
    };

    private static string GlyphOf(DigestKind kind) => kind switch
    {
        DigestKind.Late => "warning",
        DigestKind.Today => "calendar",
        DigestKind.Renewal => "shield",
        DigestKind.Intervention => "todo",
        DigestKind.Down => "power",
        DigestKind.Stale => "refresh",
        _ => "info"
    };
}
