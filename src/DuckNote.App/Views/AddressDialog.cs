using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using DuckNote.App.Dialogs;
using DuckNote.App.Theme;
using DuckNote.Notes.Scanning;

namespace DuckNote.App.Views;

/// <summary>
/// Gli indirizzi di una rete, uno per casella: usati, scritti ma muti, che rispondono ma non sono
/// scritti da nessuna parte, liberi. Parte scelto il prossimo libero, pronto da copiare; mentre
/// un'analisi gira le caselle si aggiornano da sole.
/// </summary>
public sealed class AddressDialog : Window
{
    private readonly Workspace _ws;
    private readonly Border _root;
    private readonly ComboBox _pick;
    private readonly ListBox _list;
    private readonly Button _scan;
    private readonly Button _card;
    private readonly Button _copy;
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 12, 0, 8) };
    private readonly TextBlock _what = Line(string.Empty, 12.5, "Label");
    private readonly DispatcherTimer _calm = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private List<(ListBoxItem Item, Border Box, TextBlock Text)> _cells = [];
    private AddressPlan? _plan;
    private string? _open;

    private AddressDialog(Workspace ws, IReadOnlyList<string> networks, string first)
    {
        _ws = ws;
        Title = L.T("Indirizzi di una rete");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Width = 674;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontSize = 12.5;
        SetResourceReference(FontFamilyProperty, "FText");

        _pick = new ComboBox { Style = (Style)FindResource("Combo"), Height = 30, MinWidth = 210, ItemsSource = networks };
        System.Windows.Automation.AutomationProperties.SetName(_pick, L.T("Rete"));
        _scan = new Button { Style = (Style)FindResource("SoftBtn"), Content = L.T("Analizza la rete"), Height = 30, Margin = new Thickness(8, 0, 0, 0) };
        _scan.Click += (_, _) =>
        {
            if (_plan is not null)
            {
                _ = _ws.ScanRange(_plan.Network);
            }
        };

        _list = new ListBox
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6),
            MaxHeight = 412,
            ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(WrapPanel))),
            ItemContainerStyle = Bare()
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(_list, ScrollBarVisibility.Disabled);
        System.Windows.Automation.AutomationProperties.SetName(_list, L.T("Indirizzi"));
        Border frame = new() { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), Child = _list };
        frame.SetResourceReference(Border.BackgroundProperty, "BgContent");
        frame.SetResourceReference(Border.BorderBrushProperty, "Separator");
        _what.Margin = new Thickness(2, 10, 0, 0);

        Button close = new() { Style = (Style)FindResource("QuietBtn"), Content = L.T("Chiudi"), IsCancel = true };
        close.Click += (_, _) => Motion.CloseDialog(this, _root!, false);
        _card = new Button { Style = (Style)FindResource("SoftBtn"), Content = L.T("Apri la scheda"), Margin = new Thickness(8, 0, 0, 0) };
        _card.Click += (_, _) => OpenCard();
        _copy = new Button { Style = (Style)FindResource("PrimaryBtn"), Content = L.T("Copia"), MinWidth = 90, Margin = new Thickness(8, 0, 0, 0) };
        _copy.Click += (_, _) => Copy();

        TextBlock note = Line(L.T("Libero vuol dire che non è scritto da nessuna parte e che non ha mai risposto: analizza la rete prima di darlo a qualcuno."), 11.5, "LabelTertiary");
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
                    new TextBlock { Text = Title, Style = (Style)FindResource("TxtSub") },
                    note,
                    new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 14, 0, 0), Children = { _pick, _scan } },
                    _legend,
                    frame,
                    _what,
                    new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Children = { close, _card, _copy } }
                }
            }
        };
        _root.SetResourceReference(Border.CornerRadiusProperty, "RPanel");
        _root.SetResourceReference(Border.BackgroundProperty, "BgElevated");
        _root.SetResourceReference(Border.BorderBrushProperty, "Separator");
        Content = _root;

        _list.SelectionChanged += (_, _) => ShowChosen();
        _list.MouseDoubleClick += (_, _) =>
        {
            if (_card.IsEnabled)
            {
                OpenCard();
            }
        };
        _pick.SelectionChanged += (_, _) => Draw(anew: true);

        // un'analisi manda decine di esiti al secondo: si ridisegna a passo d'uomo
        _calm.Tick += (_, _) =>
        {
            _calm.Stop();
            Draw(anew: false);
        };
        ws.HostsChanged += Later;
        ws.Session.PropertyChanged += Running;
        Closed += (_, _) =>
        {
            ws.HostsChanged -= Later;
            ws.Session.PropertyChanged -= Running;
            _calm.Stop();
        };
        Loaded += (_, _) =>
        {
            Motion.OpenDialog(_root);
            _list.Focus();
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
        _pick.SelectedItem = first;
    }

    /// <param name="near">Un indirizzo o una rete da cui partire; vuoto: la rete piu' popolata.</param>
    /// <param name="reveal">Apre la scheda di un host.</param>
    public static void Open(Window? owner, Workspace ws, string? near, Action<string> reveal)
    {
        if (ws.IsLocked)
        {
            return;
        }

        List<string> networks = [.. ws.AddressNetworks()];

        if (AddressPlan.Home(near, networks) is not { } first)
        {
            DuckDialog.Info(owner, L.T("Non c'è ancora una rete da guardare"), L.T("Scrivi nella nota un indirizzo privato, fai un gruppo con una rete come 192.168.1.0/24 o analizza un intervallo: qui compaiono i suoi indirizzi, uno per casella."));
            return;
        }

        if (!networks.Contains(first))
        {
            networks.Insert(0, first);
        }

        AddressDialog dialog = new(ws, networks, first);

        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();

        if (dialog._open is { } host)
        {
            reveal(host);
        }
    }

    private void Later() => Dispatcher.BeginInvoke(_calm.Start);

    private void Running(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Later();

    private AddressCell? Chosen => _plan is not null && _list.SelectedIndex >= 0 && _list.SelectedIndex < _plan.Cells.Count ? _plan.Cells[_list.SelectedIndex] : null;

    private void OpenCard()
    {
        if (Chosen is { } cell)
        {
            _open = cell.Ip;
            Motion.CloseDialog(this, _root, true);
        }
    }

    private void Copy()
    {
        if (Chosen is not { } cell)
        {
            return;
        }

        try
        {
            Clipboard.SetText(cell.Ip);
            _what.Text = L.F($"{cell.Ip} copiato.");
        }
        catch (ExternalException)
        {
            _what.Text = L.T("Gli appunti sono occupati da un altro programma: riprova.");
        }
    }

    private void Draw(bool anew)
    {
        if (_pick.SelectedItem is not string network || _ws.AddressesOf(network) is not { } next)
        {
            return;
        }

        int before = _list.SelectedIndex;
        _plan = next;
        _scan.IsEnabled = !_ws.Session.IsRunning;

        if (anew || _cells.Count != _plan.Cells.Count)
        {
            _cells = [.. _plan.Cells.Select(_ => Cell())];
            _list.ItemsSource = _cells.Select(cell => cell.Item).ToList();
            before = -1;
        }

        for (int i = 0; i < _cells.Count; i++)
        {
            Paint(_cells[i], _plan.Cells[i]);
        }

        if (before < 0)
        {
            _list.SelectedIndex = _plan.NextFree is { } ip ? _plan.Cells.ToList().FindIndex(cell => cell.Ip == ip) : 0;
        }

        _legend.Children.Clear();

        foreach (AddressUse use in (AddressUse[])[AddressUse.Used, AddressUse.Silent, AddressUse.Unknown, AddressUse.Free])
        {
            Border swatch = new() { Width = 12, Height = 12, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
            Tint(swatch, use);
            TextBlock words = Line($"{_plan.Count(use)} {AddressPlan.Say(use)}", 11.5, "LabelSecondary");
            words.Margin = new Thickness(6, 0, 14, 0);
            _legend.Children.Add(swatch);
            _legend.Children.Add(words);
        }

        ShowChosen();
    }

    private void ShowChosen()
    {
        for (int i = 0; i < _cells.Count && _plan is not null; i++)
        {
            bool chosen = i == _list.SelectedIndex;
            _cells[i].Box.BorderThickness = new Thickness(chosen ? 2 : 1);
            _cells[i].Box.SetResourceReference(Border.BorderBrushProperty, chosen ? "Accent" : Edge(_plan.Cells[i].Use));
        }

        if (Chosen is not { } cell)
        {
            _what.Text = string.Empty;
            _card.IsEnabled = _copy.IsEnabled = false;
            return;
        }

        _what.Text = cell.Ip == _plan!.NextFree ? L.F($"{cell.Ip} · il prossimo libero") : AddressPlan.Say(cell);
        _copy.IsEnabled = true;
        _card.IsEnabled = _ws.Session.Find(cell.Ip) is not null;
    }

    private static (ListBoxItem, Border, TextBlock) Cell()
    {
        TextBlock text = new() { FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Border box = new() { Width = 34, Height = 22, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = text };
        return (new ListBoxItem { Content = box }, box, text);
    }

    /// <summary>Le caselle si disegnano da sole: dell'elenco di Windows resta solo la scelta, coi tasti e col clic.</summary>
    private static Style Bare()
    {
        FrameworkElementFactory content = new(typeof(ContentPresenter));
        Style style = new(typeof(ListBoxItem));
        style.Setters.Add(new Setter(MarginProperty, new Thickness(1)));
        style.Setters.Add(new Setter(PaddingProperty, new Thickness(0)));
        style.Setters.Add(new Setter(FocusVisualStyleProperty, null));
        style.Setters.Add(new Setter(TemplateProperty, new ControlTemplate(typeof(ListBoxItem)) { VisualTree = content }));
        return style;
    }

    private static void Paint((ListBoxItem Item, Border Box, TextBlock Text) shown, AddressCell cell)
    {
        // in una rete piu' larga di /24 ogni blocco comincia col suo terzo numero
        shown.Text.Text = cell.Last == 0 ? "." + string.Join('.', cell.Ip.Split('.')[2..]) : cell.Last.ToString(CultureInfo.InvariantCulture);
        Tint(shown.Box, cell.Use);
        shown.Text.SetResourceReference(TextBlock.ForegroundProperty, AddressPlan.Tone(cell.Use) is { Length: > 0 } tone ? tone : "LabelTertiary");
        string words = AddressPlan.Say(cell);
        shown.Item.ToolTip = words;
        System.Windows.Automation.AutomationProperties.SetName(shown.Item, words);
    }

    private static void Tint(Border box, AddressUse use)
    {
        if (AddressPlan.Tone(use) is { Length: > 0 } tone)
        {
            box.SetResourceReference(Border.BackgroundProperty, tone + "Soft");
        }
        else
        {
            box.Background = Brushes.Transparent;
        }

        box.SetResourceReference(Border.BorderBrushProperty, Edge(use));
        box.Opacity = use == AddressUse.Reserved ? 0.45 : 1;
    }

    private static string Edge(AddressUse use) => AddressPlan.Tone(use) is { Length: > 0 } tone ? tone + "Border" : "Separator";

    private static TextBlock Line(string text, double size, string tone)
    {
        TextBlock line = new() { Text = text, FontSize = size, TextTrimming = TextTrimming.CharacterEllipsis };
        line.SetResourceReference(TextBlock.ForegroundProperty, tone);
        return line;
    }
}
