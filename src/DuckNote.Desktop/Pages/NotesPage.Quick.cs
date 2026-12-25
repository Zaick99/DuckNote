using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using DuckNote.Desktop.Notes;
using DuckNote.Desktop.Ui;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Outline;

namespace DuckNote.Desktop.Pages;

/// <summary>
/// Preferiti e recenti in cima alla barra laterale: i fogli fissati (tasto destro › Aggiungi ai
/// preferiti) e gli ultimi aperti, un clic e si e' li'. Mentre si cerca nei fogli si fanno da parte.
/// </summary>
public sealed partial class NotesPage
{
    private readonly StackPanel _quick = new() { Margin = new Thickness(10, 0, 10, 0), IsVisible = false };
    private readonly TextBlock _booksHead = new() { Text = "Libri", FontSize = 11.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(18, 8, 0, 4), IsVisible = false };
    private string _quickShown = string.Empty;
    private HashSet<string> _quickIds = new(StringComparer.Ordinal);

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
        string look = string.Join("|", favorites.Select(Look)) + "#" + string.Join("|", recent.Select(Look)) + "#" + _sheet?.Id + searching + _front;

        if (look == _quickShown)
        {
            return;
        }

        _quickShown = look;
        _quick.Children.Clear();
        _booksHead.Bind(TextBlock.ForegroundProperty, _booksHead.GetResourceObservable("LabelSecondary"));

        if (searching || (favorites.Count == 0 && recent.Count == 0))
        {
            _quick.IsVisible = _booksHead.IsVisible = false;
            return;
        }

        HashSet<string> before = _quickIds;
        _quickIds = new(StringComparer.Ordinal);
        Section("Preferiti", "star", "Yellow", OutlineTree.FavoritesKey, favorites, before);
        Section("Recenti", "clock", "LabelTertiary", OutlineTree.RecentKey, recent, before);
        _quick.IsVisible = _booksHead.IsVisible = true;
    }

    private string Look(Sheet sheet) => sheet.Id + sheet.Title + sheet.VolumeId + _ws.Book.VolumeById(sheet.VolumeId)?.Title;

    /// <summary>
    /// Una sezione: l'intestazione, che la apre e la chiude (e si ricorda), e i suoi fogli in una
    /// scheda sola, ognuno col colore e il nome del suo libro.
    /// </summary>
    private void Section(string title, string glyph, string tone, string key, IReadOnlyList<Sheet> sheets, HashSet<string> before)
    {
        if (sheets.Count == 0)
        {
            return;
        }

        bool open = !_open.TryGetValue(key, out bool unfolded) || unfolded;

        Glyph mark = new() { Kind = glyph, Width = 11, Height = 11, Filled = glyph == "star", VerticalAlignment = VerticalAlignment.Center };
        mark.Bind(Glyph.ForegroundProperty, mark.GetResourceObservable(tone));
        TextBlock name = new() { Text = title, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        name.Bind(TextBlock.ForegroundProperty, name.GetResourceObservable("LabelSecondary"));
        Glyph chevron = new() { Kind = "right", Width = 9, Height = 9, Thickness = 1.8, VerticalAlignment = VerticalAlignment.Center, RenderTransformOrigin = RelativePoint.Center, RenderTransform = new RotateTransform(open ? 90 : 0) };
        chevron.Bind(Glyph.ForegroundProperty, chevron.GetResourceObservable("LabelTertiary"));
        Grid words = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { mark, name, chevron } };
        Grid.SetColumn(name, 1);
        Grid.SetColumn(chevron, 2);
        Button head = new()
        {
            Theme = Find("MenuRow"),
            Height = 26,
            Focusable = true,
            Padding = new Thickness(8, 0),
            Margin = new Thickness(0, _quick.Children.Count == 0 ? 0 : 6, 0, 2),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = words
        };

        StackPanel list = new();
        Border card = new() { Child = list, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1), ClipToBounds = true };
        card.Bind(Border.BackgroundProperty, card.GetResourceObservable("BgElevated"));
        card.Bind(Border.BorderBrushProperty, card.GetResourceObservable("SeparatorSoft"));
        Border fold = new() { Child = card, ClipToBounds = true, IsVisible = open };
        IReadOnlyDictionary<string, int> colours = OutlineTree.Colours(_ws.Book.Volumes.Select(volume => volume.Id));

        foreach (Sheet sheet in sheets)
        {
            if (list.Children.Count > 0)
            {
                list.Children.Add(new Avalonia.Controls.Shapes.Rectangle { Classes = { "sep" }, Margin = new Thickness(37, 0, 0, 0) });
            }

            Button row = QuickRow(sheet, colours);
            list.Children.Add(row);
            _quickIds.Add(key + sheet.Id);

            // chi entra adesso nell'elenco arriva scivolando; gli altri restano fermi
            if (open && before.Count > 0 && !before.Contains(key + sheet.Id))
            {
                Motion.Arrive(row, 280, 12);
            }
        }

        ToolTip.SetTip(head, open ? $"Chiudi «{title}»" : $"Apri «{title}»");
        Avalonia.Automation.AutomationProperties.SetName(head, $"{title}, {sheets.Count}");
        head.Click += (_, _) =>
        {
            bool on = !(_open.TryGetValue(key, out bool now) ? now : true);
            _open[key] = on;
            ToolTip.SetTip(head, on ? $"Chiudi «{title}»" : $"Apri «{title}»");
            Turn(chevron, on);
            Roll(fold, on);
            RememberFolds(Shelf());
        };

        _quick.Children.Add(head);
        _quick.Children.Add(fold);
    }

    private Button QuickRow(Sheet sheet, IReadOnlyDictionary<string, int> colours)
    {
        NoteVolume? book = _ws.Book.VolumeById(sheet.VolumeId);
        Border tile = Tile(TileTokens[colours.GetValueOrDefault(sheet.VolumeId) % TileTokens.Length], book: false, 20);
        TextBlock name = new() { Text = sheet.Title, FontSize = 12.5, Margin = new Thickness(8, 0, 6, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        TextBlock home = new() { Text = book?.Title, FontSize = 11, MaxWidth = 78, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        home.Bind(TextBlock.ForegroundProperty, home.GetResourceObservable("LabelTertiary"));
        Grid line = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Children = { tile, name, home } };
        Grid.SetColumn(name, 1);
        Grid.SetColumn(home, 2);

        Button row = new()
        {
            Theme = Find("MenuRow"),
            Height = 32,
            Padding = new Thickness(8, 0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = line
        };
        ToolTip.SetTip(row, book is null ? sheet.Title : $"{sheet.Title} · {book.Title}");

        if (_front && ReferenceEquals(sheet, _sheet))
        {
            row.Bind(Button.BackgroundProperty, row.GetResourceObservable("AccentSoft"));
        }

        string id = sheet.Id;
        row.Click += (_, _) => ShowSheet(id);

        MenuItem open = new() { Header = "Apri", Icon = new Glyph { Kind = "sheet" } };
        open.Click += (_, _) => ShowSheet(id);
        MenuItem favorite = new() { Header = _ws.IsFavorite(id) ? "Togli dai preferiti" : "Aggiungi ai preferiti", Icon = new Glyph { Kind = "star" } };
        favorite.Click += (_, _) => _ws.ToggleFavorite(id);
        row.ContextMenu = new ContextMenu { Items = { open, favorite } };
        return row;
    }

    /// <summary>Una sezione si apre e si chiude come una tendina; quello che sta sotto scivola con lei.</summary>
    private static void Roll(Border fold, bool open)
    {
        double from = fold.IsVisible ? fold.Bounds.Height : 0;
        fold.IsVisible = true;
        double full = ((Control)fold.Child!).DesiredSize.Height;

        if (full <= 0)
        {
            fold.Height = double.NaN;
            fold.Measure(new Size(fold.Bounds.Width > 0 ? fold.Bounds.Width : 240, double.PositiveInfinity));
            full = fold.DesiredSize.Height;
        }

        Motion.Tween((fold, "roll"), from, open ? full : 0, 220, value =>
        {
            fold.Height = Math.Max(0, value);
            fold.Opacity = full <= 0 ? 1 : Math.Clamp(value / full, 0, 1);
        }, () =>
        {
            fold.Height = double.NaN;
            fold.Opacity = 1;
            fold.IsVisible = open;
        }, open ? Curves.CubicOut : Curves.CubicInOut);
    }
}
