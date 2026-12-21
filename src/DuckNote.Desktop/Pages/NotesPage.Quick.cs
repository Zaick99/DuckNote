using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DuckNote.Desktop.Notes;
using DuckNote.Desktop.Ui;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// Preferiti e recenti in cima alla barra laterale: i fogli fissati (tasto destro › Aggiungi ai
/// preferiti) e gli ultimi aperti, un clic e si e' li'. Mentre si cerca nei fogli si fanno da parte.
/// </summary>
public sealed partial class NotesPage
{
    private readonly StackPanel _quick = new() { Margin = new Thickness(10, 0, 10, 4), IsVisible = false };
    private string _quickShown = string.Empty;

    private bool _writing;

    /// <summary>La modalita' scrittura: il testo in una colonna comoda al centro (la barra laterale la toglie la finestra).</summary>
    public void Writing(bool on)
    {
        _writing = on;
        Call($"dn.writing({(on ? "true" : "false")})");
    }

    private void ShowQuick()
    {
        (IReadOnlyList<Sheet> favorites, IReadOnlyList<Sheet> recent) = _ws.Shelf();
        bool searching = (_filter.Text ?? string.Empty).Length > 0;
        string look = string.Join("|", favorites.Select(sheet => sheet.Id + sheet.Title)) + "#" + string.Join("|", recent.Select(sheet => sheet.Id + sheet.Title)) + "#" + _sheet?.Id + searching;

        if (look == _quickShown)
        {
            return;
        }

        _quickShown = look;
        _quick.Children.Clear();

        if (searching || (favorites.Count == 0 && recent.Count == 0))
        {
            _quick.IsVisible = false;
            return;
        }

        Group("Preferiti", "star", "Yellow", favorites);
        Group("Recenti", "clock", "LabelTertiary", recent);
        _quick.IsVisible = true;
    }

    private void Group(string title, string glyph, string tone, IReadOnlyList<Sheet> sheets)
    {
        if (sheets.Count == 0)
        {
            return;
        }

        TextBlock head = new() { Text = title, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(10, _quick.Children.Count == 0 ? 2 : 8, 0, 2) };
        head.Bind(TextBlock.ForegroundProperty, head.GetResourceObservable("LabelSecondary"));
        _quick.Children.Add(head);

        foreach (Sheet sheet in sheets)
        {
            Glyph mark = new() { Kind = glyph, Width = 11, Height = 11, VerticalAlignment = VerticalAlignment.Center };
            mark.Bind(Glyph.ForegroundProperty, mark.GetResourceObservable(tone));
            TextBlock name = new() { Text = sheet.Title, FontSize = 12.5, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Button row = new()
            {
                Theme = Find("Tool"),
                Height = 26,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 0, 8, 0),
                Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { mark, name } }
            };
            ToolTip.SetTip(row, _ws.Book.VolumeById(sheet.VolumeId) is { } book ? $"{sheet.Title} · {book.Title}" : sheet.Title);

            if (ReferenceEquals(sheet, _sheet))
            {
                row.Bind(Button.BackgroundProperty, row.GetResourceObservable("AccentSoft"));
            }

            string id = sheet.Id;
            row.Click += (_, _) => ShowSheet(id);
            _quick.Children.Add(row);
        }
    }
}
