using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input.Platform;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Scanning;

namespace DuckNote.Desktop.Views;

/// <summary>
/// Gli indirizzi di una rete, uno per casella: usati, scritti ma muti, che rispondono ma non sono
/// scritti da nessuna parte, liberi. Parte scelto il prossimo libero, pronto da copiare; mentre
/// un'analisi gira le caselle si aggiornano da sole.
/// </summary>
internal static class AddressDialog
{
    /// <param name="near">Un indirizzo o una rete da cui partire; vuoto: la rete piu' popolata.</param>
    /// <param name="reveal">Apre la scheda di un host.</param>
    public static async Task Open(Window? owner, Workspace ws, string? near, Action<string> reveal)
    {
        if (owner is null || ws.IsLocked)
        {
            return;
        }

        List<string> networks = [.. ws.AddressNetworks()];
        string? first = AddressPlan.Home(near, networks);

        if (first is null)
        {
            await Message.Tell(owner, L.T("Non c'è ancora una rete da guardare"), L.T("Scrivi nella nota un indirizzo privato, fai un gruppo con una rete come 192.168.1.0/24 o analizza un intervallo: qui compaiono i suoi indirizzi, uno per casella."));
            return;
        }

        if (!networks.Contains(first))
        {
            networks.Insert(0, first);
        }

        Window window = Dialog.Make(L.T("Indirizzi di una rete"), 640);
        AddressPlan? plan = null;
        string? open = null;
        List<(ListBoxItem Item, Border Box, TextBlock Text)> cells = [];

        ComboBox pick = new() { ItemsSource = networks, MinWidth = 210, Height = 32 };
        pick.Bind(ComboBox.FontFamilyProperty, pick.GetResourceObservable("Mono"));
        Avalonia.Automation.AutomationProperties.SetName(pick, L.T("Rete"));
        Button scan = Dialog.Button(L.T("Analizza la rete"), "Soft", () =>
        {
            if (plan is not null)
            {
                _ = ws.ScanRange(plan.Network);
            }
        });
        StackPanel legend = new() { Orientation = Orientation.Horizontal, Spacing = 14, Margin = new Thickness(2, 12, 0, 8) };
        ListBox list = new()
        {
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Padding = new Thickness(6),
            SelectionMode = SelectionMode.Single,
            ItemsPanel = new FuncTemplate<Panel?>(() => new WrapPanel())
        };
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        Avalonia.Automation.AutomationProperties.SetName(list, L.T("Indirizzi"));
        TextBlock what = Dialog.Tinted(new TextBlock { FontSize = 12.5, Margin = new Thickness(2, 10, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis }, "Label");

        Button copy = Dialog.Button(L.T("Copia"), "Primary", async () =>
        {
            if (Chosen() is { } cell && window.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(cell.Ip);
                what.Text = L.F($"{cell.Ip} copiato.");
            }
        });
        Button card = Dialog.Button(L.T("Apri la scheda"), "Soft", () =>
        {
            if (Chosen() is { } cell)
            {
                open = cell.Ip;
                window.Close();
            }
        });

        list.SelectionChanged += (_, _) => ShowChosen();
        list.DoubleTapped += (_, _) =>
        {
            if (card.IsEnabled && Chosen() is { } cell)
            {
                open = cell.Ip;
                window.Close();
            }
        };
        pick.SelectionChanged += (_, _) => Draw(anew: true);

        // un'analisi manda decine di esiti al secondo: si ridisegna a passo d'uomo
        DispatcherTimer calm = new() { Interval = TimeSpan.FromMilliseconds(200) };
        calm.Tick += (_, _) =>
        {
            calm.Stop();
            Draw(anew: false);
        };
        void Later() => Dispatcher.UIThread.Post(calm.Start);
        void Running(object? sender, System.ComponentModel.PropertyChangedEventArgs e) => Later();
        ws.HostsChanged += Later;
        ws.Session.PropertyChanged += Running;
        window.Closed += (_, _) =>
        {
            ws.HostsChanged -= Later;
            ws.Session.PropertyChanged -= Running;
            calm.Stop();
        };

        Border frame = new() { CornerRadius = new CornerRadius(12), BorderThickness = new Thickness(1), ClipToBounds = true, Child = new ScrollViewer { MaxHeight = 412, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = list } };
        frame.Bind(Border.BackgroundProperty, frame.GetResourceObservable("BgContent"));
        frame.Bind(Border.BorderBrushProperty, frame.GetResourceObservable("Separator"));

        window.Content = new StackPanel
        {
            Margin = new Thickness(24, 22),
            Children =
            {
                Dialog.Heading(window.Title ?? string.Empty),
                Dialog.Caption(L.T("Libero vuol dire che non è scritto da nessuna parte e che non ha mai risposto: analizza la rete prima di darlo a qualcuno.")),
                new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 14, 0, 0), Children = { pick, scan } },
                legend,
                frame,
                what,
                Dialog.Buttons(Dialog.Button(L.T("Chiudi"), "Quiet", window.Close), card, copy)
            }
        };
        window.Opened += (_, _) => list.Focus();
        pick.SelectedItem = first;
        await window.ShowDialog(owner);

        if (open is not null)
        {
            reveal(open);
        }

        AddressCell? Chosen() => plan is not null && list.SelectedIndex >= 0 && list.SelectedIndex < plan.Cells.Count ? plan.Cells[list.SelectedIndex] : null;

        void Draw(bool anew)
        {
            if (pick.SelectedItem is not string network || ws.AddressesOf(network) is not { } next)
            {
                return;
            }

            int before = list.SelectedIndex;
            plan = next;
            scan.IsEnabled = !ws.Session.IsRunning;

            if (anew || cells.Count != plan.Cells.Count)
            {
                cells = [.. plan.Cells.Select(Cell)];
                list.ItemsSource = cells.Select(cell => cell.Item).ToList();
                before = -1;
            }

            for (int i = 0; i < cells.Count; i++)
            {
                Paint(cells[i], plan.Cells[i]);
            }

            if (before < 0)
            {
                int free = plan.NextFree is { } ip ? plan.Cells.ToList().FindIndex(cell => cell.Ip == ip) : 0;
                list.SelectedIndex = free;
            }

            legend.Children.Clear();

            foreach (AddressUse use in (AddressUse[])[AddressUse.Used, AddressUse.Silent, AddressUse.Unknown, AddressUse.Free])
            {
                Border swatch = new() { Width = 12, Height = 12, CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Center };
                Tint(swatch, use);
                legend.Children.Add(new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Spacing = 6,
                    Children = { swatch, Dialog.Tinted(new TextBlock { Text = $"{plan.Count(use)} {AddressPlan.Say(use)}", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center }, "LabelSecondary") }
                });
            }

            ShowChosen();
        }

        void ShowChosen()
        {
            for (int i = 0; i < cells.Count && plan is not null; i++)
            {
                cells[i].Box.BorderThickness = new Thickness(i == list.SelectedIndex ? 2 : 1);

                if (i == list.SelectedIndex)
                {
                    cells[i].Box.Bind(Border.BorderBrushProperty, cells[i].Box.GetResourceObservable("Accent"));
                }
                else
                {
                    Edge(cells[i].Box, plan.Cells[i].Use);
                }
            }

            if (Chosen() is not { } cell)
            {
                what.Text = string.Empty;
                card.IsEnabled = copy.IsEnabled = false;
                return;
            }

            what.Text = cell.Ip == plan!.NextFree ? L.F($"{cell.Ip} · il prossimo libero") : AddressPlan.Say(cell);
            copy.IsEnabled = true;
            card.IsEnabled = ws.Session.Find(cell.Ip) is not null;
        }
    }

    private static (ListBoxItem, Border, TextBlock) Cell(AddressCell cell)
    {
        TextBlock text = new() { FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        Border box = new() { Width = 34, Height = 22, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Child = text };
        return (new ListBoxItem { Content = box, Padding = new Thickness(0), Margin = new Thickness(1), MinHeight = 0, MinWidth = 0, CornerRadius = new CornerRadius(6) }, box, text);
    }

    private static void Paint((ListBoxItem Item, Border Box, TextBlock Text) shown, AddressCell cell)
    {
        // in una rete piu' larga di /24 ogni blocco comincia col suo terzo numero
        shown.Text.Text = cell.Last == 0 ? "." + string.Join('.', cell.Ip.Split('.')[2..]) : cell.Last.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Tint(shown.Box, cell.Use);
        string tone = AddressPlan.Tone(cell.Use);
        shown.Text.Bind(TextBlock.ForegroundProperty, shown.Text.GetResourceObservable(tone.Length > 0 ? tone : "LabelTertiary"));
        string words = AddressPlan.Say(cell);
        ToolTip.SetTip(shown.Item, words);
        Avalonia.Automation.AutomationProperties.SetName(shown.Item, words);
    }

    private static void Tint(Border box, AddressUse use)
    {
        string tone = AddressPlan.Tone(use);

        if (tone.Length > 0)
        {
            box.Bind(Border.BackgroundProperty, box.GetResourceObservable(tone + "Soft"));
        }
        else
        {
            box.Background = Brushes.Transparent;
        }

        Edge(box, use);
        box.Opacity = use == AddressUse.Reserved ? 0.45 : 1;
    }

    private static void Edge(Border box, AddressUse use) =>
        box.Bind(Border.BorderBrushProperty, box.GetResourceObservable(AddressPlan.Tone(use) is { Length: > 0 } tone ? tone + "Border" : "Separator"));
}
