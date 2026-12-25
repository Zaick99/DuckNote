using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DuckNote.App.Editor;
using DuckNote.App.Theme;
using DuckNote.App.Ui;
using DuckNote.Notes.Notebook;
using DuckNote.Notes.Outline;

namespace DuckNote.App.Pages;

/// <summary>
/// Preferiti e recenti in cima alla barra laterale: i fogli fissati (tasto destro › Aggiungi ai
/// preferiti) e gli ultimi aperti, un clic e si e' li'. Mentre si cerca nei fogli si fanno da parte.
/// </summary>
public partial class NotesPage
{
    private string _quickShown = string.Empty;

    private HashSet<string> _quickIds = new(StringComparer.Ordinal);

    private void ShowQuick()
    {
        (IReadOnlyList<Sheet> favorites, IReadOnlyList<Sheet> recent) = _ws.Shelf();
        bool searching = OutlineFilter.Visibility == Visibility.Visible && OutlineFilter.Text.Length > 0;
        string look = string.Join("|", favorites.Select(Sketch)) + "#" + string.Join("|", recent.Select(Sketch)) + "#" + _sheet?.Id + searching + _front;

        if (look == _quickShown)
        {
            return;
        }

        _quickShown = look;
        QuickPanel.Children.Clear();

        if (searching || (favorites.Count == 0 && recent.Count == 0))
        {
            QuickPanel.Visibility = BooksHead.Visibility = Visibility.Collapsed;
            return;
        }

        HashSet<string> before = _quickIds;
        _quickIds = new(StringComparer.Ordinal);
        Section("Preferiti", "\uE735", "Yellow", OutlineTree.FavoritesKey, favorites, before);
        Section("Recenti", "\uE81C", "LabelTertiary", OutlineTree.RecentKey, recent, before);
        QuickPanel.Visibility = BooksHead.Visibility = Visibility.Visible;
    }

    private string Sketch(Sheet sheet) => sheet.Id + sheet.Title + sheet.VolumeId + _ws.Book.VolumeById(sheet.VolumeId)?.Title;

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

        bool open = !_openBranches.TryGetValue(key, out bool unfolded) || unfolded;

        TextBlock mark = new() { Text = glyph, Style = (Style)FindResource("Icon"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
        mark.SetResourceReference(TextBlock.ForegroundProperty, tone);
        TextBlock name = new() { Text = title, FontSize = 11.5, FontWeight = FontWeights.SemiBold, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
        RotateTransform turn = new(open ? 90 : 0);
        Path chevron = new()
        {
            Data = Geometry.Parse("M0,0 L4,4 L0,8"),
            StrokeThickness = 1.6,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            VerticalAlignment = VerticalAlignment.Center,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = turn
        };
        chevron.SetResourceReference(Shape.StrokeProperty, "LabelTertiary");
        DockPanel words = new() { LastChildFill = true, Margin = new Thickness(0, 0, 3, 0) };
        DockPanel.SetDock(mark, Dock.Left);
        DockPanel.SetDock(chevron, Dock.Right);
        words.Children.Add(mark);
        words.Children.Add(chevron);
        words.Children.Add(name);
        Button head = new()
        {
            Style = (Style)FindResource("QuickRow"),
            Height = 26,
            Margin = new Thickness(0, QuickPanel.Children.Count == 0 ? 0 : 6, 0, 2),
            Content = words,
            ToolTip = open ? $"Chiudi \"{title}\"" : $"Apri \"{title}\""
        };
        System.Windows.Automation.AutomationProperties.SetName(head, $"{title}, {sheets.Count}");

        StackPanel list = new();
        Border card = new() { Child = list, CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1) };
        card.SetResourceReference(Border.BackgroundProperty, "BgElevated");
        card.SetResourceReference(Border.BorderBrushProperty, "SeparatorSoft");
        Border fold = new() { Child = card, ClipToBounds = true, Visibility = open ? Visibility.Visible : Visibility.Collapsed };
        IReadOnlyDictionary<string, int> colours = OutlineTree.Colours(_ws.Book.Volumes.Select(volume => volume.Id));

        foreach (Sheet sheet in sheets)
        {
            if (list.Children.Count > 0)
            {
                Border line = new() { Height = 1, Margin = new Thickness(37, 0, 0, 0) };
                line.SetResourceReference(Border.BackgroundProperty, "SeparatorSoft");
                list.Children.Add(line);
            }

            Button row = QuickRow(sheet, colours);
            list.Children.Add(row);
            _quickIds.Add(key + sheet.Id);

            // chi entra adesso nell'elenco arriva scivolando; gli altri restano fermi
            if (open && !Motion.Still && before.Count > 0 && !before.Contains(key + sheet.Id))
            {
                Fx.Arrive(row);
            }
        }

        head.Click += (_, _) =>
        {
            bool on = !(!_openBranches.TryGetValue(key, out bool now) || now);
            _openBranches[key] = on;
            head.ToolTip = on ? $"Chiudi \"{title}\"" : $"Apri \"{title}\"";
            turn.BeginAnimation(RotateTransform.AngleProperty, Motion.Slide(turn.Angle, on ? 90 : 0, 200, Motion.Ease()));
            Roll(fold, on);
            RememberFolds(Shelf());
        };

        QuickPanel.Children.Add(head);
        QuickPanel.Children.Add(fold);
    }

    private Button QuickRow(Sheet sheet, IReadOnlyDictionary<string, int> colours)
    {
        NoteVolume? book = _ws.Book.VolumeById(sheet.VolumeId);
        string tone = OutlineItem.ToneOf(colours.TryGetValue(sheet.VolumeId, out int colour) ? colour : 0);
        Path paper = new()
        {
            Data = Geometry.Parse("M4,1.5 H10 L13,4.5 V14.5 H4 Z M9.8,1.7 V4.7 H12.8 M6.3,8 H10.7 M6.3,11 H10.7"),
            Stretch = Stretch.Uniform,
            Width = 12,
            Height = 12,
            StrokeThickness = 1.25,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round
        };
        paper.SetResourceReference(Shape.StrokeProperty, tone);
        Border tile = new() { Width = 20, Height = 20, CornerRadius = new CornerRadius(5.5), VerticalAlignment = VerticalAlignment.Center, Child = paper };
        tile.SetResourceReference(Border.BackgroundProperty, tone + "Soft");
        TextBlock name = new() { Text = sheet.Title, FontSize = 12.5, Margin = new Thickness(8, 0, 6, 0), TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        name.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        TextBlock home = new() { Text = book?.Title, FontSize = 11, MaxWidth = 78, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        home.SetResourceReference(TextBlock.ForegroundProperty, "LabelTertiary");
        DockPanel line = new() { LastChildFill = true };
        DockPanel.SetDock(tile, Dock.Left);
        DockPanel.SetDock(home, Dock.Right);
        line.Children.Add(tile);
        line.Children.Add(home);
        line.Children.Add(name);

        Button row = new()
        {
            Style = (Style)FindResource("QuickRow"),
            Height = 32,
            Content = line,
            ToolTip = book is null ? sheet.Title : $"{sheet.Title} · {book.Title}"
        };
        System.Windows.Automation.AutomationProperties.SetName(row, sheet.Title);

        if (_front && ReferenceEquals(sheet, _sheet))
        {
            row.SetResourceReference(BackgroundProperty, "AccentSoft");
        }

        string id = sheet.Id;
        row.Click += (_, _) => ShowSheet(id);

        MenuItem open = new() { Header = "Apri" };
        open.Click += (_, _) => ShowSheet(id);
        MenuItem favorite = new() { Header = _ws.IsFavorite(id) ? "Togli dai preferiti" : "Aggiungi ai preferiti", Icon = new TextBlock { Text = "\uE734", Style = (Style)FindResource("Icon"), FontSize = 12 } };
        favorite.Click += (_, _) => _ws.ToggleFavorite(id);
        row.ContextMenu = new ContextMenu { Items = { open, favorite } };
        return row;
    }

    /// <summary>Una sezione si apre e si chiude come una tendina; quello che sta sotto scivola con lei.</summary>
    private static void Roll(Border fold, bool open)
    {
        double from = fold.Visibility == Visibility.Visible ? fold.ActualHeight : 0;
        fold.BeginAnimation(HeightProperty, null);
        fold.BeginAnimation(OpacityProperty, null);
        fold.Tag = open;

        if (Motion.Still)
        {
            fold.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        fold.Visibility = Visibility.Visible;
        fold.Child.Measure(new Size(fold.ActualWidth > 0 ? fold.ActualWidth : 240, double.PositiveInfinity));
        double full = fold.Child.DesiredSize.Height;
        DoubleAnimation roll = Motion.Slide(from, open ? full : 0, 220, Motion.Ease(mode: open ? EasingMode.EaseOut : EasingMode.EaseInOut));
        roll.Completed += (_, _) =>
        {
            // un altro clic nel frattempo: conta l'ultimo
            if (!Equals(fold.Tag, open))
            {
                return;
            }

            fold.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
            fold.BeginAnimation(HeightProperty, null);
            fold.BeginAnimation(OpacityProperty, null);
        };
        fold.BeginAnimation(OpacityProperty, Motion.Slide(full <= 0 ? 1 : Math.Clamp(from / full, 0, 1), open ? 1 : 0, 220, Motion.Ease()));
        fold.BeginAnimation(HeightProperty, roll);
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
