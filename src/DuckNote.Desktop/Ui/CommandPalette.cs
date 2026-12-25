using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DuckNote.Notes.Search;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// La palette dei comandi (⌘P): una finestra sua sopra quella di DuckNote (le pagine web native
/// coprirebbero qualunque cosa disegnata dentro), con la casella e i risultati per gruppo. Frecce,
/// Invio ed Esc; un clic fuori la chiude. L'indice lo porta chi la apre e se ne va con lei.
/// </summary>
public sealed class CommandPalette : Window
{
    private readonly PaletteIndex _index;
    private readonly TextBox _box = new() { FontSize = 15, PlaceholderText = L.T("Cerca pagine, apparati, mappe, scadenze, host o comandi"), BorderThickness = new Thickness(0), Background = Brushes.Transparent, Padding = new Thickness(8, 6) };
    private readonly StackPanel _list = new() { Spacing = 1 };
    private readonly ScrollViewer _scroll = new() { MaxHeight = 420, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    private readonly TextBlock _empty = new() { Text = L.T("Niente con queste parole."), Margin = new Thickness(12, 10), FontSize = 12, IsVisible = false };
    private readonly List<(Border Row, PaletteHit Hit)> _rows = [];
    private int _chosen = -1;
    private bool _done;

    /// <summary>La voce scelta e le parole cercate (per trovarle anche dentro il foglio).</summary>
    public event Action<PaletteEntry, string>? Chosen;

    public CommandPalette(PaletteIndex index)
    {
        _index = index;
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        CanResize = false;
        ShowInTaskbar = false;
        Width = 600;
        SizeToContent = SizeToContent.Height;
        Title = L.T("Vai a");

        _empty.Bind(TextBlock.ForegroundProperty, _empty.GetResourceObservable("LabelTertiary"));
        _scroll.Content = new StackPanel { Children = { _list, _empty } };

        Border rule = new() { Height = 1, Margin = new Thickness(0, 6) };
        rule.Bind(Border.BackgroundProperty, rule.GetResourceObservable("Separator"));
        DockPanel.SetDock(_box, Dock.Top);
        DockPanel.SetDock(rule, Dock.Top);

        Border card = new()
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8),
            Margin = new Thickness(18),
            BoxShadow = BoxShadows.Parse("0 12 32 0 #33000000"),
            Child = new DockPanel { Children = { _box, rule, _scroll } }
        };
        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("BgElevated"));
        card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("Separator"));
        Content = card;

        _box.TextChanged += (_, _) => Refresh();
        AddHandler(KeyDownEvent, OnKeys, RoutingStrategies.Tunnel);
        Deactivated += (_, _) => Finish();
        Opened += (_, _) =>
        {
            Listen();
            Motion.Pop(card, 220);
            // la pagina web da cui si arriva puo' riprendersi la tastiera un attimo dopo
            Avalonia.Threading.Dispatcher.UIThread.Post(Listen, Avalonia.Threading.DispatcherPriority.Background);
        };
        Refresh();
    }

    /// <summary>Sopra la finestra che la apre, in alto al centro.</summary>
    public void ShowOver(Window owner)
    {
        double scale = owner.RenderScaling;
        int x = owner.Position.X + (int)((owner.Bounds.Width - Width) / 2 * scale);
        int y = owner.Position.Y + (int)(70 * scale);
        Position = new PixelPoint(Math.Max(0, x), Math.Max(0, y));
        WindowStartupLocation = WindowStartupLocation.Manual;
        Show(owner);
    }

    /// <summary>La tastiera e' della palette: anche quando un attimo prima era dentro una pagina web.</summary>
    private void Listen()
    {
        if (_done)
        {
            return;
        }

        Activate();
        NativeFocus.Take(this);
        _box.Focus();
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

    private void OnKeys(object? sender, KeyEventArgs e)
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
        if (_rows.Count == 0)
        {
            return;
        }

        Pick((_chosen + step + _rows.Count) % _rows.Count);
    }

    private void Pick(int at)
    {
        for (int i = 0; i < _rows.Count; i++)
        {
            Border row = _rows[i].Row;
            row.Bind(Border.BackgroundProperty, row.GetResourceObservable(i == at ? "AccentSoft" : "Transparent"));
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
        string query = _box.Text ?? string.Empty;
        Finish();
        Chosen?.Invoke(entry, query);
    }

    private void Refresh()
    {
        _list.Children.Clear();
        _rows.Clear();
        PaletteKind? group = null;

        IReadOnlyList<PaletteHit> hits = _index.Find(_box.Text ?? string.Empty);

        if (hits.Count > 0 && hits[0].Near)
        {
            TextBlock near = new() { Text = L.T("Niente di uguale: questi somigliano"), FontSize = 11.5, Margin = new Thickness(10, 4, 0, 2) };
            near.Bind(TextBlock.ForegroundProperty, near.GetResourceObservable("LabelSecondary"));
            _list.Children.Add(near);
        }

        foreach (PaletteHit hit in hits)
        {
            if (hit.Entry.Kind != group)
            {
                group = hit.Entry.Kind;
                TextBlock head = new() { Text = PaletteIndex.GroupName(hit.Entry.Kind).ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(10, _list.Children.Count == 0 ? 2 : 10, 0, 3) };
                head.Bind(TextBlock.ForegroundProperty, head.GetResourceObservable("LabelTertiary"));
                _list.Children.Add(head);
            }

            int at = _rows.Count;
            Border row = Row(hit);
            row.PointerPressed += (_, _) => Choose(at);
            row.PointerEntered += (_, _) => Pick(at);
            _rows.Add((row, hit));
            _list.Children.Add(row);
        }

        Motion.Appear(_empty, _rows.Count == 0, 4, 180);
        Pick(_rows.Count > 0 ? 0 : -1);
    }

    private static Border Row(PaletteHit hit)
    {
        Glyph glyph = new() { Kind = GlyphOf(hit.Entry.Kind), Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 10, 0) };
        glyph.Bind(Glyph.ForegroundProperty, glyph.GetResourceObservable(hit.Entry.Kind == PaletteKind.Command ? "Accent" : "LabelSecondary"));
        TextBlock title = new() { Text = hit.Entry.Title, FontSize = 13, FontWeight = FontWeight.Medium, TextTrimming = TextTrimming.CharacterEllipsis };
        TextBlock detail = new() { Text = hit.Entry.Detail, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = hit.Entry.Detail.Length > 0 };
        detail.Bind(TextBlock.ForegroundProperty, detail.GetResourceObservable("LabelSecondary"));
        TextBlock snippet = new() { Text = hit.Snippet, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = hit.Snippet.Length > 0 };
        snippet.Bind(TextBlock.ForegroundProperty, snippet.GetResourceObservable("LabelTertiary"));

        DockPanel line = new();
        DockPanel.SetDock(glyph, Dock.Left);
        line.Children.Add(glyph);
        line.Children.Add(new StackPanel { Spacing = 1, Children = { title, detail, snippet } });

        return new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6), Child = line, Cursor = new Cursor(StandardCursorType.Hand) };
    }

    private static string GlyphOf(PaletteKind kind) => kind switch
    {
        PaletteKind.Command => "right",
        PaletteKind.Sheet => "note",
        PaletteKind.Device => "map",
        PaletteKind.Map => "map",
        PaletteKind.Item => "calendar",
        _ => "network"
    };
}
