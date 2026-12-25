using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DuckNote.Notes.Settings;

namespace DuckNote.App.Dialogs;

/// <summary>
/// Gli spazi di lavoro (vedi <see cref="AppSpaces"/>): quali ci sono, qual e' attivo, «Passa» a
/// un altro e «Crea e passa». Il cambio lo fa la finestra di DuckNote: salva e si riapre nello
/// spazio scelto, cosi' in memoria non resta niente di quello di prima.
/// </summary>
public sealed class SpacesWindow : Window
{
    private readonly TextBox _name = new() { MaxLength = 40, Height = 30, VerticalContentAlignment = VerticalAlignment.Center };
    private bool _done;

    /// <summary>Lo spazio scelto (id; vuoto: il principale).</summary>
    public event Action<string>? Switch;

    /// <summary>Il nome di uno spazio nuovo, da creare e aprire.</summary>
    public event Action<string>? Create;

    public SpacesWindow(AppSpaces spaces, Window owner)
    {
        Owner = owner;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Width = 580;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = owner.Left + Math.Max(0, (owner.ActualWidth - Width) / 2);
        Top = owner.Top + 70;
        Title = L.T("Spazi di lavoro");

        TextBlock title = new() { Text = L.T("Spazi di lavoro"), FontSize = 17, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        TextBlock note = new()
        {
            Text = L.T("Ogni spazio ha nota, cassaforte, impostazioni, accessi, calendario e libri suoi: due clienti con gli stessi indirizzi non si mescolano. Il cambio salva e riapre DuckNote."),
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 10)
        };
        note.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");

        StackPanel list = new();
        list.Children.Add(Row(AppSpaces.MainName, L.T("La cartella di sempre"), string.Empty, spaces.Current.Length == 0));

        foreach (WorkSpace space in spaces.Spaces)
        {
            list.Children.Add(Row(space.Name, space.Library, space.Id, space.Id == spaces.Current));
        }

        _name.Style = (Style)FindResource("Field");
        TextBlock hint = new() { Text = L.T("Nome del nuovo spazio: un cliente, una sede"), FontSize = 12, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
        _name.TextChanged += (_, _) => hint.Visibility = _name.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _name.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Make();
                e.Handled = true;
            }
        };
        Button make = new() { Style = (Style)FindResource("PrimaryBtn"), Content = L.T("Crea e passa"), Height = 30, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(8, 0, 0, 0), IsEnabled = spaces.Spaces.Count < AppSpaces.Most };
        make.Click += (_, _) => Make();
        DockPanel adder = new() { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(make, Dock.Right);
        adder.Children.Add(make);
        adder.Children.Add(new Grid { Children = { _name, hint } });

        Border card = new()
        {
            CornerRadius = new CornerRadius(14),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(16),
            Margin = new Thickness(18),
            Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 6, Direction = 270, Opacity = 0.22, Color = Colors.Black },
            Child = new StackPanel { Children = { title, note, list, adder } }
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
    }

    private void Make()
    {
        string name = _name.Text.Trim();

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

    private Border Row(string name, string detail, string id, bool active)
    {
        TextBlock mark = new() { Text = "\uE8F1", Style = (Style)FindResource("Icon"), FontSize = 13, Margin = new Thickness(0, 2, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        mark.SetResourceReference(TextBlock.ForegroundProperty, active ? "Accent" : "LabelSecondary");
        TextBlock title = new() { Text = name, FontSize = 13, FontWeight = active ? FontWeights.SemiBold : FontWeights.Medium };
        title.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        TextBlock where = new() { Text = detail, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis };
        where.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");

        FrameworkElement right;

        if (active)
        {
            TextBlock now = new() { Text = L.T("Attivo"), FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            now.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            right = now;
        }
        else
        {
            Button go = new() { Style = (Style)FindResource("SoftBtn"), Content = L.T("Passa"), Height = 26, Padding = new Thickness(12, 0, 12, 0) };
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
        line.Children.Add(new StackPanel { Children = { title, where } });
        Border box = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 6, 8, 6), Child = line };

        if (active)
        {
            box.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        }

        return box;
    }
}
