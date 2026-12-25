using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DuckNote.App.Dialogs;
using DuckNote.App.Theme;
using DuckNote.Notes.Library;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Sheets;

namespace DuckNote.App.Views;

/// <summary>
/// Le versioni precedenti di una pagina: a sinistra quando, a destra il testo com'era, con in
/// arancio le righe che adesso non ci sono. Si torna a una versione (quella di adesso si tiene) o
/// la si apre come pagina nuova, accanto.
/// </summary>
public sealed class VersionsDialog : Window
{
    private readonly Workspace _ws;
    private readonly string _page;
    private readonly SheetDoc? _now;
    private readonly Border _root;
    private readonly Button _back;
    private readonly Button _beside;
    private readonly TextBlock _what = Line(string.Empty, 11.5, "LabelSecondary");
    private readonly StackPanel _text = new() { Margin = new Thickness(14, 0, 14, 14) };
    private readonly ScrollViewer _reading;
    private TrashedPage? _chosen;
    private PageVersion? _at;
    private bool _take;
    private bool _besideNow;
    private int _asked;

    private VersionsDialog(Workspace ws, string page, string title, IReadOnlyList<PageVersion> versions)
    {
        _ws = ws;
        _page = page;
        _now = ws.Book.Snapshot().Pages.FirstOrDefault(known => known.Id == page) is { } now ? SheetXaml.Read(now.Xaml) : null;
        Title = L.F($"Versioni di «{title}»");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Width = 816;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontSize = 12.5;
        SetResourceReference(FontFamilyProperty, "FText");

        ListBox list = new()
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6),
            ItemContainerStyle = (Style)FindResource("PopupListItem")
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        System.Windows.Automation.AutomationProperties.SetName(list, L.T("Versioni"));

        foreach (PageVersion version in versions)
        {
            TextBlock why = Line(VersionText.Why(version.Reason), 11, "LabelTertiary");
            why.TextWrapping = TextWrapping.Wrap;
            list.Items.Add(new ListBoxItem { Tag = version, Content = new StackPanel { Children = { Line(VersionText.When(version.When, DateTime.Now), 12.5, "Label", FontWeights.Medium), why } } });
        }

        list.SelectionChanged += async (_, _) => await Read((list.SelectedItem as ListBoxItem)?.Tag as PageVersion);

        _what.Margin = new Thickness(14, 10, 14, 6);
        _what.TextWrapping = TextWrapping.Wrap;
        _reading = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = _text };

        Border left = new() { BorderThickness = new Thickness(0, 0, 1, 0), Child = list };
        left.SetResourceReference(Border.BorderBrushProperty, "Separator");
        DockPanel right = new();
        DockPanel.SetDock(_what, Dock.Top);
        right.Children.Add(_what);
        right.Children.Add(_reading);
        Grid.SetColumn(right, 1);
        Grid panes = new()
        {
            Height = 400,
            ColumnDefinitions = { new ColumnDefinition { Width = new GridLength(236) }, new ColumnDefinition() },
            Children = { left, right }
        };
        Border frame = new() { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Margin = new Thickness(0, 12, 0, 0), Child = panes };
        frame.SetResourceReference(Border.BackgroundProperty, "BgContent");
        frame.SetResourceReference(Border.BorderBrushProperty, "Separator");

        Button close = new() { Style = (Style)FindResource("QuietBtn"), Content = L.T("Chiudi"), IsCancel = true };
        close.Click += (_, _) => Motion.CloseDialog(this, _root!, false);
        _beside = new Button { Style = (Style)FindResource("SoftBtn"), Content = L.T("Apri come pagina nuova"), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        _beside.Click += (_, _) => Take(beside: true);
        _back = new Button { Style = (Style)FindResource("PrimaryBtn"), Content = L.T("Torna a questa versione"), Margin = new Thickness(8, 0, 0, 0), IsEnabled = false };
        _back.Click += (_, _) => Take(beside: false);

        TextBlock note = Line(L.T("In arancio le righe che adesso non ci sono. Tornando indietro, la pagina di adesso resta fra le versioni."), 11.5, "LabelTertiary");
        note.TextWrapping = TextWrapping.Wrap;
        note.Margin = new Thickness(0, 3, 0, 0);

        _root = new Border
        {
            Margin = new Thickness(18),
            BorderThickness = new Thickness(1),
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } },
            Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Direction = 270, Opacity = 0.35, Color = Colors.Black },
            Child = new StackPanel
            {
                Margin = new Thickness(22, 18, 22, 16),
                Children =
                {
                    new TextBlock { Text = Title, Style = (Style)FindResource("TxtSub"), TextTrimming = TextTrimming.CharacterEllipsis },
                    note,
                    frame,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Children = { close, _beside, _back } }
                }
            }
        };
        _root.SetResourceReference(Border.CornerRadiusProperty, "RPanel");
        _root.SetResourceReference(Border.BackgroundProperty, "BgElevated");
        _root.SetResourceReference(Border.BorderBrushProperty, "Separator");
        Content = _root;

        Loaded += (_, _) =>
        {
            Motion.OpenDialog(_root);
            list.SelectedIndex = 0;
            (list.ItemContainerGenerator.ContainerFromIndex(0) as UIElement ?? list).Focus();
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
    }

    public static async Task Open(Window? owner, Workspace ws, string page)
    {
        if (ws.IsLocked)
        {
            return;
        }

        IReadOnlyList<PageVersion> versions = await ws.Versions(page);
        string title = PageIds.Title(ws.Book.ById(page)?.Name ?? versions.FirstOrDefault()?.Name);

        if (versions.Count == 0)
        {
            DuckDialog.Info(owner, L.F($"«{title}» non ha ancora versioni precedenti"), L.T("Mentre scrivi DuckNote ne tiene una ogni dieci minuti, per 30 giorni, nella cartella dei libri."));
            return;
        }

        VersionsDialog dialog = new(ws, page, title, versions);

        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();

        if (dialog is { _take: true, _chosen: { } old, _at: { } version } && await ws.PutBack(page, old, dialog._besideNow, version.When))
        {
            ws.Say(dialog._besideNow ? L.T("La versione è una pagina nuova, accanto a quella di adesso.") : L.F($"La pagina è di nuovo quella di {VersionText.When(version.When, DateTime.Now)}."));
        }
    }

    private void Take(bool beside)
    {
        if (_chosen is not null)
        {
            _take = true;
            _besideNow = beside;
            Motion.CloseDialog(this, _root, true);
        }
    }

    private async Task Read(PageVersion? version)
    {
        if (version is null)
        {
            return;
        }

        int turn = ++_asked;
        TrashedPage? old = await _ws.Version(_page, version.Key);

        // si e' gia' passati a un'altra
        if (turn != _asked)
        {
            return;
        }

        _chosen = old;
        _at = version;
        _text.Children.Clear();
        _reading.ScrollToTop();

        if (old is null)
        {
            _what.Text = L.T("Questa versione non si legge.");
            _back.IsEnabled = _beside.IsEnabled = false;
            return;
        }

        VersionView view = VersionText.Compare(SheetXaml.Read(old.Xaml), _now);
        _what.Text = view.Summary;
        _back.IsEnabled = !view.Same;
        _beside.IsEnabled = true;

        foreach (VersionLine line in view.Lines)
        {
            _text.Children.Add(Row(line));
        }

        if (view.Cut)
        {
            _text.Children.Add(Line(L.T("Il resto della pagina non è mostrato, ma c'è tutto."), 11.5, "LabelTertiary"));
        }
    }

    private static Border Row(VersionLine line)
    {
        (double size, FontWeight weight) = line.Kind switch
        {
            LineKind.Heading1 => (16.0, FontWeights.Bold),
            LineKind.Heading2 => (14.5, FontWeights.Bold),
            LineKind.Heading3 => (13.0, FontWeights.SemiBold),
            _ => (12.5, FontWeights.Normal)
        };
        string mark = line.Kind switch
        {
            LineKind.Bullet => "•  ",
            LineKind.Number => "–  ",
            LineKind.Todo => line.Done ? "☑  " : "☐  ",
            LineKind.Quote => "›  ",
            _ => string.Empty
        };
        TextBlock text = Line(mark + line.Text, size, "Label", weight);
        text.TextWrapping = TextWrapping.Wrap;
        text.TextTrimming = TextTrimming.None;

        if (line.Kind == LineKind.Code)
        {
            text.SetResourceReference(TextBlock.FontFamilyProperty, "FMono");
        }

        Border row = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(-8, 0, -8, 0), Child = text };

        if (line.Gone)
        {
            row.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
            System.Windows.Automation.AutomationProperties.SetHelpText(row, L.T("Adesso non c'è"));
        }

        return row;
    }

    private static TextBlock Line(string text, double size, string tone, FontWeight? weight = null)
    {
        TextBlock line = new() { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis };
        line.SetResourceReference(TextBlock.ForegroundProperty, tone);
        return line;
    }
}
