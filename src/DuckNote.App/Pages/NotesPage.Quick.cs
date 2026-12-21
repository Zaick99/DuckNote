using System.Windows;
using System.Windows.Controls;
using DuckNote.App.Editor;

namespace DuckNote.App.Pages;

/// <summary>
/// Preferiti e recenti in cima alla barra laterale: i fogli fissati (tasto destro › Aggiungi ai
/// preferiti) e gli ultimi aperti, un clic e si e' li'. Mentre si cerca nei fogli si fanno da parte.
/// </summary>
public partial class NotesPage
{
    private string _quickShown = string.Empty;

    private void ShowQuick()
    {
        (IReadOnlyList<Sheet> favorites, IReadOnlyList<Sheet> recent) = _ws.Shelf();
        bool searching = OutlineFilter.Visibility == Visibility.Visible && OutlineFilter.Text.Length > 0;
        string look = string.Join("|", favorites.Select(sheet => sheet.Id + sheet.Title)) + "#" + string.Join("|", recent.Select(sheet => sheet.Id + sheet.Title)) + "#" + _sheet?.Id + searching;

        if (look == _quickShown)
        {
            return;
        }

        _quickShown = look;
        QuickPanel.Children.Clear();

        if (searching || (favorites.Count == 0 && recent.Count == 0))
        {
            QuickPanel.Visibility = Visibility.Collapsed;
            return;
        }

        Group("Preferiti", "\uE735", "Yellow", favorites);
        Group("Recenti", "\uE81C", "LabelTertiary", recent);
        QuickPanel.Visibility = Visibility.Visible;
    }

    private void Group(string title, string glyph, string tone, IReadOnlyList<Sheet> sheets)
    {
        if (sheets.Count == 0)
        {
            return;
        }

        TextBlock head = new() { Text = title, Style = (Style)FindResource("TxtCaption"), FontWeight = FontWeights.SemiBold, Margin = new Thickness(10, QuickPanel.Children.Count == 0 ? 2 : 8, 0, 2) };
        QuickPanel.Children.Add(head);

        foreach (Sheet sheet in sheets)
        {
            TextBlock mark = new() { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
            mark.SetResourceReference(TextBlock.ForegroundProperty, tone);
            TextBlock name = new() { Text = sheet.Title, FontSize = 12.5, Margin = new Thickness(8, 0, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            name.SetResourceReference(TextBlock.ForegroundProperty, "Label");
            Button row = new()
            {
                Style = (Style)FindResource("Toolbtn"),
                Height = 26,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 0, 8, 0),
                ToolTip = _ws.Book.VolumeById(sheet.VolumeId) is { } book ? $"{sheet.Title} · {book.Title}" : sheet.Title,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { mark, name } }
            };

            if (ReferenceEquals(sheet, _sheet))
            {
                row.SetResourceReference(BackgroundProperty, "AccentSoft");
            }

            string id = sheet.Id;
            row.Click += (_, _) => ShowSheet(id);
            QuickPanel.Children.Add(row);
        }
    }

    private void OnFavorite(object sender, RoutedEventArgs e)
    {
        if (ChosenSheet() is not { } sheet)
        {
            return;
        }

        bool on = _ws.ToggleFavorite(sheet.Id);
        _ws.Say(on ? $"\"{sheet.Title}\" è fra i preferiti, in cima alla barra laterale." : $"\"{sheet.Title}\" non è più fra i preferiti.");
    }
}
