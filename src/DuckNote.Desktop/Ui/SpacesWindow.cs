using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using DuckNote.Notes.Settings;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// Gli spazi di lavoro (vedi <see cref="AppSpaces"/>): quali ci sono, qual e' attivo, «Passa» a
/// un altro e «Crea e passa». Il cambio lo fa la finestra di DuckNote: salva e si riapre nello
/// spazio scelto, cosi' in memoria non resta niente di quello di prima.
/// </summary>
public sealed class SpacesWindow : Window
{
    private readonly TextBox _name = new() { PlaceholderText = L.T("Nome del nuovo spazio: un cliente, una sede"), MaxLength = 40 };
    private bool _done;

    /// <summary>Lo spazio scelto (id; vuoto: il principale).</summary>
    public event Action<string>? Switch;

    /// <summary>Il nome di uno spazio nuovo, da creare e aprire.</summary>
    public event Action<string>? Create;

    public SpacesWindow(AppSpaces spaces)
    {
        WindowDecorations = WindowDecorations.None;
        TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        Background = Brushes.Transparent;
        CanResize = false;
        ShowInTaskbar = false;
        Width = 560;
        SizeToContent = SizeToContent.Height;
        Title = L.T("Spazi di lavoro");

        TextBlock title = new() { Text = L.T("Spazi di lavoro"), FontSize = 17, FontWeight = FontWeight.SemiBold };
        TextBlock note = new()
        {
            Text = L.T("Ogni spazio ha nota, cassaforte, impostazioni, accessi, calendario e libri suoi: due clienti con gli stessi indirizzi non si mescolano. Il cambio salva e riapre DuckNote."),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 10)
        };
        note.Bind(TextBlock.ForegroundProperty, note.GetResourceObservable("LabelSecondary"));

        StackPanel list = new() { Spacing = 2 };
        list.Children.Add(Row(AppSpaces.MainName, L.T("La cartella di sempre"), string.Empty, spaces.Current.Length == 0));

        foreach (WorkSpace space in spaces.Spaces)
        {
            list.Children.Add(Row(space.Name, space.Library, space.Id, space.Id == spaces.Current));
        }

        Button make = new() { Theme = Themes.Of("Primary"), Content = L.T("Crea e passa"), Margin = new Thickness(8, 0, 0, 0), IsEnabled = spaces.Spaces.Count < AppSpaces.Most };
        make.Click += (_, _) => Make();
        _name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Make();
                e.Handled = true;
            }
        };
        DockPanel adder = new() { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(make, Dock.Right);
        adder.Children.Add(make);
        adder.Children.Add(_name);

        Border card = new()
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16),
            Margin = new Thickness(18),
            BoxShadow = BoxShadows.Parse("0 12 32 0 #33000000"),
            Child = new StackPanel { Children = { title, note, list, adder } }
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
        Opened += (_, _) => Motion.Pop(card, 220);
    }

    public void ShowOver(Window owner)
    {
        double scale = owner.RenderScaling;
        Position = new PixelPoint(owner.Position.X + Math.Max(0, (int)((owner.Bounds.Width - Width) / 2 * scale)), owner.Position.Y + (int)(80 * scale));
        WindowStartupLocation = WindowStartupLocation.Manual;
        Show(owner);
    }

    private void Make()
    {
        string name = (_name.Text ?? string.Empty).Trim();

        if (name.Length == 0)
        {
            _name.Focus();
            return;
        }

        Finish();
        Create?.Invoke(name);
    }

    private void Finish()
    {
        if (!_done)
        {
            _done = true;
            Close();
        }
    }

    private Control Row(string name, string detail, string id, bool active)
    {
        Glyph mark = new() { Kind = "book", Width = 14, Height = 14, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        mark.Bind(Glyph.ForegroundProperty, mark.GetResourceObservable(active ? "Accent" : "LabelSecondary"));
        TextBlock title = new() { Text = name, FontSize = 13, FontWeight = active ? FontWeight.SemiBold : FontWeight.Medium };
        TextBlock where = new() { Text = detail, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
        where.Bind(TextBlock.ForegroundProperty, where.GetResourceObservable("LabelTertiary"));

        Control right;

        if (active)
        {
            TextBlock now = new() { Text = L.T("Attivo"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            now.Bind(TextBlock.ForegroundProperty, now.GetResourceObservable("Accent"));
            right = now;
        }
        else
        {
            Button go = new() { Theme = Themes.Of("Soft"), Content = L.T("Passa"), Height = 26, Padding = new Thickness(12, 0) };
            go.Click += (_, _) =>
            {
                Finish();
                Switch?.Invoke(id);
            };
            right = go;
        }

        DockPanel line = new();
        DockPanel.SetDock(mark, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        line.Children.Add(mark);
        line.Children.Add(right);
        line.Children.Add(new StackPanel { Spacing = 1, Children = { title, where } });
        Border box = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6), Child = line };

        if (active)
        {
            box.Bind(Border.BackgroundProperty, box.GetResourceObservable("AccentSoft"));
        }

        return box;
    }
}
