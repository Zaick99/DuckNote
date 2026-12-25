using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DuckNote.Notes.Calendar;

namespace DuckNote.App.Dialogs;

/// <summary>
/// Il riepilogo (facoltativo: dalla palette, o dall'avviso dell'apertura): cosa chiede
/// attenzione, per sezione, con «Apri», «Crea intervento» e «Rimanda». Quello che mostra, alla
/// chiusura, non e' piu' nuovo. Una finestra sua, come la palette.
/// </summary>
public sealed class DigestWindow : Window
{
    private readonly StackPanel _list = new();
    private readonly List<DigestRow> _rows;
    private readonly bool _network;
    private bool _done;

    /// <summary>Una riga e cosa farne: "open", "intervention" o "later".</summary>
    public event Action<DigestRow, string>? Acted;

    /// <summary>Alla chiusura: le righe mostrate (da segnare come lette).</summary>
    public event Action<IReadOnlyList<DigestRow>>? Finished;

    public DigestWindow(List<DigestRow> rows, bool network, Window owner)
    {
        _rows = rows;
        _network = network;
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Width = 660;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = owner.Left + Math.Max(0, (owner.ActualWidth - Width) / 2);
        Top = owner.Top + 50;
        Title = L.T("Riepilogo");

        TextBlock title = new() { Text = L.T("Riepilogo"), FontSize = 17, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        TextBlock day = new() { Text = DateTime.Now.ToString("dddd d MMMM", CultureInfo.CurrentCulture), FontSize = 12, Margin = new Thickness(10, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        day.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
        Button close = new() { Style = (Style)FindResource("Toolbtn"), Width = 28, Height = 28, ToolTip = L.T("Chiudi (Esc)"), Content = new TextBlock { Text = "\uE711", Style = (Style)FindResource("Icon"), FontSize = 11 } };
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
        foot.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");

        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        Border card = new()
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12),
            Margin = new Thickness(18),
            Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Direction = 270, Opacity = 0.22, Color = Colors.Black },
            Child = new DockPanel { Children = { head, foot, new ScrollViewer { MaxHeight = 520, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list } } }
        };
        card.SetResourceReference(Border.BackgroundProperty, "BgElevated");
        card.SetResourceReference(Border.BorderBrushProperty, "Separator");
        Content = card;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                Finish();
                e.Handled = true;
            }
        };
        Deactivated += (_, _) => Finish();
        Fill();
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
            TextBlock calm = new() { Text = _network ? L.T("Tutto in ordine: niente in ritardo, niente da rinnovare, nessun host spento.") : L.T("Tutto in ordine: niente in ritardo e niente da rinnovare."), FontSize = 13, Margin = new Thickness(8, 14, 8, 14), TextWrapping = TextWrapping.Wrap };
            calm.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
            _list.Children.Add(calm);
            return;
        }

        foreach (IGrouping<DigestKind, DigestRow> group in _rows.GroupBy(row => row.Kind))
        {
            TextBlock headline = new() { Text = $"{Digest.Title(group.Key).ToUpperInvariant()} · {group.Count()}", FontSize = 10.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, _list.Children.Count == 0 ? 0 : 12, 0, 4) };
            headline.SetResourceReference(TextBlock.ForegroundProperty, Tone(group.Key));
            _list.Children.Add(headline);

            foreach (DigestRow row in group)
            {
                _list.Children.Add(Row(row));
            }
        }
    }

    private Border Row(DigestRow row)
    {
        TextBlock mark = new() { Text = GlyphOf(row.Kind), Style = (Style)FindResource("Icon"), FontSize = 13, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        mark.SetResourceReference(TextBlock.ForegroundProperty, Tone(row.Kind));
        TextBlock title = new() { Text = row.Title, FontSize = 13, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        StackPanel titleLine = new() { Orientation = Orientation.Horizontal, Children = { title } };

        if (row.Fresh)
        {
            TextBlock word = new() { Text = L.T("Nuovo"), FontSize = 10, FontWeight = FontWeights.SemiBold };
            word.SetResourceReference(TextBlock.ForegroundProperty, "AccentInk");
            Border fresh = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Child = word };
            fresh.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
            titleLine.Children.Add(fresh);
        }

        TextBlock detail = new() { Text = row.Detail, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");

        StackPanel actions = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(Action(null, L.T("Apri"), "open", row, L.T("Apri")));

        if (row.Kind is DigestKind.Late or DigestKind.Today or DigestKind.Renewal or DigestKind.Down or DigestKind.Stale)
        {
            actions.Children.Add(Action("\uE9D5", null, "intervention", row, L.T("Crea intervento")));
        }

        if (row.Kind != DigestKind.Unknown)
        {
            actions.Children.Add(Action("\uE823", null, "later", row, L.T("Rimanda a domani")));
        }

        DockPanel line = new();
        DockPanel.SetDock(mark, Dock.Left);
        DockPanel.SetDock(actions, Dock.Right);
        line.Children.Add(mark);
        line.Children.Add(actions);
        line.Children.Add(new StackPanel { Children = { titleLine, detail } });
        Border box = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 8, 6), Child = line, Background = Brushes.Transparent };
        box.MouseEnter += (_, _) => box.SetResourceReference(Border.BackgroundProperty, "BgHover");
        box.MouseLeave += (_, _) => box.Background = Brushes.Transparent;
        return box;
    }

    private Button Action(string? glyph, string? label, string what, DigestRow row, string tip)
    {
        Button button = new()
        {
            Style = (Style)FindResource("Toolbtn"),
            Height = 26,
            Padding = new Thickness(8, 0, 8, 0),
            ToolTip = tip,
            Content = glyph is not null
                ? new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 12 }
                : new TextBlock { Text = label, FontSize = 12 }
        };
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
        DigestKind.Late => "\uE7BA",
        DigestKind.Today => "\uE787",
        DigestKind.Renewal => "\uE72E",
        DigestKind.Intervention => "\uE9D5",
        DigestKind.Down => "\uE7E8",
        DigestKind.Stale => "\uE72C",
        _ => "\uE946"
    };
}
