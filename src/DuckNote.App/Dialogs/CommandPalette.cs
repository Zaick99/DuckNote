using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DuckNote.Notes.Search;
using DuckNote.App.Ui;

namespace DuckNote.App.Dialogs;

/// <summary>
/// La palette dei comandi (Ctrl+P): una finestra sua sopra quella di DuckNote (le pagine web
/// coprirebbero qualunque cosa disegnata dentro), con la casella e i risultati per gruppo. Frecce,
/// Invio ed Esc; un clic fuori la chiude. L'indice lo porta chi la apre e se ne va con lei.
/// </summary>
public sealed class CommandPalette : Window
{
    private readonly PaletteIndex _index;
    private readonly TextBox _box = new() { FontSize = 15, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(6, 6, 6, 6) };
    private readonly StackPanel _list = new();
    private readonly TextBlock _empty = new() { Text = L.T("Niente con queste parole."), Margin = new Thickness(12, 10, 12, 10), FontSize = 12, Visibility = Visibility.Collapsed };
    private readonly ScrollViewer _scroll = new() { MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly List<(Border Row, PaletteHit Hit)> _rows = [];
    private int _chosen = -1;
    private bool _done;

    /// <summary>La voce scelta e le parole cercate (per trovarle anche dentro il foglio).</summary>
    public event Action<PaletteEntry, string>? Chosen;

    public CommandPalette(PaletteIndex index, Window owner)
    {
        _index = index;
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Width = 620;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = owner.Left + Math.Max(0, (owner.ActualWidth - Width) / 2);
        Top = owner.Top + 60;
        Title = L.T("Vai a");

        _box.SetResourceReference(ForegroundProperty, "Label");
        _box.SetResourceReference(TextBox.CaretBrushProperty, "Accent");
        _empty.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
        TextBlock hint = new() { Text = L.T("Cerca pagine, apparati, mappe, scadenze, host o comandi"), FontSize = 15, Margin = new Thickness(9, 6, 0, 0), IsHitTestVisible = false };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
        Grid field = new() { Children = { hint, _box } };
        _box.TextChanged += (_, _) =>
        {
            hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        };

        Border rule = new() { Height = 1, Margin = new Thickness(0, 6, 0, 6) };
        rule.SetResourceReference(Border.BackgroundProperty, "Separator");
        _scroll.Content = new StackPanel { Children = { _list, _empty } };
        DockPanel.SetDock(field, Dock.Top);
        DockPanel.SetDock(rule, Dock.Top);

        Border card = new()
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Margin = new Thickness(18),
            Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Direction = 270, Opacity = 0.22, Color = Colors.Black },
            Child = new DockPanel { Children = { field, rule, _scroll } }
        };
        card.SetResourceReference(Border.BackgroundProperty, "BgElevated");
        card.SetResourceReference(Border.BorderBrushProperty, "Separator");
        Content = card;

        PreviewKeyDown += OnKeys;
        Deactivated += (_, _) => Finish();
        Loaded += (_, _) => _box.Focus();
        Refresh();
    }

    private void Finish()
    {
        if (_done)
        {
            return;
        }

        _done = true;
        _index.Clear();
        Close();
    }

    private void OnKeys(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Finish();
                e.Handled = true;
                break;
            case Key.Down:
                Move(1);
                e.Handled = true;
                break;
            case Key.Up:
                Move(-1);
                e.Handled = true;
                break;
            case Key.Enter:
                Choose(_chosen);
                e.Handled = true;
                break;
        }
    }

    private void Move(int step)
    {
        if (_rows.Count > 0)
        {
            Pick((_chosen + step + _rows.Count) % _rows.Count);
        }
    }

    private void Pick(int at)
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            _rows[i].Row.SetResourceReference(Border.BackgroundProperty, i == at ? "AccentSoft" : "Transparent");
        }

        _chosen = at;

        if (at >= 0 && at < _rows.Count)
        {
            _rows[at].Row.BringIntoView();
        }
    }

    private void Choose(int at)
    {
        if (at < 0 || at >= _rows.Count)
        {
            return;
        }

        PaletteEntry entry = _rows[at].Hit.Entry;
        string query = _box.Text;
        Finish();
        Chosen?.Invoke(entry, query);
    }

    private void Refresh()
    {
        _list.Children.Clear();
        _rows.Clear();
        PaletteKind? group = null;

        IReadOnlyList<PaletteHit> hits = _index.Find(_box.Text);

        if (hits.Count > 0 && hits[0].Near)
        {
            TextBlock near = new() { Text = L.T("Niente di uguale: questi somigliano"), FontSize = 11.5, Margin = new Thickness(10, 4, 0, 2) };
            near.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
            _list.Children.Add(near);
        }

        foreach (PaletteHit hit in hits)
        {
            if (hit.Entry.Kind != group)
            {
                group = hit.Entry.Kind;
                TextBlock head = new() { Text = PaletteIndex.GroupName(hit.Entry.Kind).ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, _list.Children.Count == 0 ? 2 : 10, 0, 3) };
                head.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
                _list.Children.Add(head);
            }

            int at = _rows.Count;
            Border row = Row(hit);
            row.MouseLeftButtonUp += (_, _) => Choose(at);
            row.MouseEnter += (_, _) => Pick(at);
            _rows.Add((row, hit));
            _list.Children.Add(row);
        }

        Fx.Appear(_empty, _rows.Count == 0, 4, 180);
        Pick(_rows.Count > 0 ? 0 : -1);
    }

    private Border Row(PaletteHit hit)
    {
        TextBlock glyph = new() { Text = GlyphOf(hit.Entry.Kind), FontSize = 13, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Top, Style = (Style)FindResource("Icon") };
        glyph.SetResourceReference(TextBlock.ForegroundProperty, hit.Entry.Kind == PaletteKind.Command ? "Accent" : "LabelSecondary");
        TextBlock title = new() { Text = hit.Entry.Title, FontSize = 13, FontWeight = FontWeights.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        TextBlock detail = new() { Text = hit.Entry.Detail, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Visibility = hit.Entry.Detail.Length > 0 ? Visibility.Visible : Visibility.Collapsed };
        detail.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
        TextBlock snippet = new() { Text = hit.Snippet, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, Visibility = hit.Snippet.Length > 0 ? Visibility.Visible : Visibility.Collapsed };
        snippet.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");

        DockPanel line = new();
        DockPanel.SetDock(glyph, Dock.Left);
        line.Children.Add(glyph);
        line.Children.Add(new StackPanel { Children = { title, detail, snippet } });

        return new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6, 10, 6), Child = line, Cursor = Cursors.Hand, Background = Brushes.Transparent };
    }

    private static string GlyphOf(PaletteKind kind) => kind switch
    {
        PaletteKind.Command => "\uE76C",
        PaletteKind.Sheet => "\uE8A5",
        PaletteKind.Device => "\uE7F4",
        PaletteKind.Map => "\uE707",
        PaletteKind.Item => "\uE787",
        _ => "\uE774"
    };
}
