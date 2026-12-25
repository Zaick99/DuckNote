using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using DuckNote.App.Theme;
using DuckNote.Notes.Notebook;

namespace DuckNote.App.Views;

/// <summary>
/// L'anteprima di un'importazione da Markdown (vedi <see cref="ImportPlan"/>): i libri e i fogli
/// trovati, da togliere o tenere, dove vanno, cosa non si e' tradotto alla lettera, e se
/// controllare in rete gli indirizzi scritti. Nella nota entra qualcosa solo con «Importa».
/// </summary>
public sealed class ImportDialog : Window
{
    private readonly ImportPlan _plan;
    private readonly Border _root;
    private readonly Button _go;
    private readonly FrameworkElement _checks;
    private readonly TextBlock _checkNote = Line(string.Empty, 11.5, "LabelTertiary");
    private readonly List<(CheckBox Box, ImportedBook Book)> _books = [];
    private readonly List<(CheckBox Box, ImportedPage Page)> _pages = [];
    private bool _syncing;

    private ImportDialog(ImportPlan plan, string name, IReadOnlyList<NoteVolume> volumes, string? current)
    {
        _plan = plan;
        Title = L.T("Importa da Markdown");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Width = 580;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FontSize = 12.5;
        SetResourceReference(FontFamilyProperty, "FText");

        TextBlock icon = new() { Text = "\uE896", Style = (Style)FindResource("Icon"), HorizontalAlignment = HorizontalAlignment.Center };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "Blue");
        StackPanel head = new()
        {
            Orientation = Orientation.Horizontal,
            Children =
            {
                new Border { Style = (Style)FindResource("ChipBlue"), Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Padding = new Thickness(0), Child = icon },
                new StackPanel
                {
                    Margin = new Thickness(10, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Children = { new TextBlock { Text = L.F($"Importa «{name}»"), Style = (Style)FindResource("TxtSub"), MaxWidth = 440, TextTrimming = TextTrimming.CharacterEllipsis }, Line(plan.Summary, 11.5, "LabelTertiary") }
                }
            }
        };

        StackPanel list = new() { Margin = new Thickness(10, 6, 10, 8) };

        foreach (ImportedBook book in plan.Import.Books)
        {
            CheckBox whole = new() { Content = Line(book.Name, 12.5, "Label", FontWeights.SemiBold), Margin = new Thickness(0, 6, 0, 2) };
            whole.Click += (_, _) => Choose(() => _plan.Choose(book, whole.IsChecked == true));
            _books.Add((whole, book));
            list.Children.Add(whole);

            foreach (ImportedPage page in book.Pages)
            {
                StackPanel text = new() { Children = { Line(page.Name, 12.5, "Label") } };

                if (page.Preview.Length > 0)
                {
                    text.Children.Add(Line(page.Preview, 11, "LabelTertiary"));
                }

                // il testo si accorcia coi puntini invece di allargare la casella
                text.SetBinding(MaxWidthProperty, new System.Windows.Data.Binding(nameof(ActualWidth)) { Source = list, Converter = Narrower.By(64) });
                CheckBox box = new() { Content = text, Margin = new Thickness(20, 3, 0, 3) };
                box.Click += (_, _) => Choose(() => _plan.Choose(page, box.IsChecked == true));
                System.Windows.Automation.AutomationProperties.SetName(box, page.Name);
                _pages.Add((box, page));
                list.Children.Add(box);
            }
        }

        Border frame = new()
        {
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 14, 0, 0),
            Child = new ScrollViewer { MaxHeight = 280, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = list }
        };
        frame.SetResourceReference(Border.BackgroundProperty, "BgContent");
        frame.SetResourceReference(Border.BorderBrushProperty, "Separator");

        StackPanel body = new() { Children = { head, frame } };

        if (plan.CanChooseBook && volumes.Count > 0)
        {
            ComboBox where = new() { Style = (Style)FindResource("Combo"), Height = 30, MinWidth = 220 };
            where.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = L.F($"Un libro nuovo: «{plan.Import.Books[0].Name}»") }, Tag = null });

            foreach (NoteVolume volume in volumes)
            {
                where.Items.Add(new ComboBoxItem { Content = new TextBlock { Text = volume.Title }, Tag = volume.Id });
            }

            where.SelectionChanged += (_, _) => _plan.VolumeId = (where.SelectedItem as ComboBoxItem)?.Tag as string;
            where.SelectedIndex = current is null ? 0 : 1 + Math.Max(0, volumes.ToList().FindIndex(volume => volume.Id == current));
            DockPanel row = new() { Margin = new Thickness(2, 14, 0, 0) };
            DockPanel.SetDock(where, Dock.Right);
            row.Children.Add(where);
            row.Children.Add(Line(L.T("Dove vanno"), 12.5, "Label", FontWeights.SemiBold, centre: true));
            body.Children.Add(row);
        }

        CheckBox check = new() { Style = (Style)FindResource("Switch"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0) };
        check.Click += (_, _) => _plan.Check = check.IsChecked == true;
        System.Windows.Automation.AutomationProperties.SetName(check, L.T("Controlla in rete gli indirizzi"));
        _checkNote.TextWrapping = TextWrapping.Wrap;
        _checkNote.Margin = new Thickness(0, 3, 0, 0);
        DockPanel checks = new() { Margin = new Thickness(2, 14, 0, 0) };
        DockPanel.SetDock(check, Dock.Right);
        checks.Children.Add(check);
        checks.Children.Add(new StackPanel { Children = { Line(L.T("Controlla in rete gli indirizzi"), 12.5, "Label", FontWeights.SemiBold), _checkNote } });
        _checks = checks;
        body.Children.Add(checks);

        if (plan.Import.Notes.Count > 0)
        {
            StackPanel notes = new();

            foreach (string note in plan.Import.Notes)
            {
                TextBlock line = Line("·  " + note, 11.5, "LabelSecondary");
                line.TextWrapping = TextWrapping.Wrap;
                line.Margin = new Thickness(0, 2, 0, 0);
                notes.Children.Add(line);
            }

            body.Children.Add(Line(L.T("DA SAPERE"), 11, "LabelTertiary", FontWeights.SemiBold, margin: new Thickness(2, 14, 0, 3)));
            body.Children.Add(new ScrollViewer { MaxHeight = 96, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(2, 0, 0, 0), Content = notes });
        }

        Button cancel = new() { Style = (Style)FindResource("QuietBtn"), Content = L.T("Annulla"), IsCancel = true, Margin = new Thickness(0, 0, 8, 0) };
        cancel.Click += (_, _) => Motion.CloseDialog(this, _root!, false);
        _go = new Button { Style = (Style)FindResource("PrimaryBtn"), IsDefault = true };
        _go.Click += (_, _) => Motion.CloseDialog(this, _root!, true);
        body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0), Children = { cancel, _go } });

        body.Margin = new Thickness(22, 18, 22, 16);
        _root = new Border
        {
            Margin = new Thickness(18),
            BorderThickness = new Thickness(1),
            Opacity = 0,
            RenderTransformOrigin = new Point(0.5, 0.5),
            RenderTransform = new TransformGroup { Children = { new ScaleTransform(), new TranslateTransform() } },
            Effect = new DropShadowEffect { BlurRadius = 28, ShadowDepth = 8, Direction = 270, Opacity = 0.35, Color = Colors.Black },
            Child = body
        };
        _root.SetResourceReference(Border.CornerRadiusProperty, "RPanel");
        _root.SetResourceReference(Border.BackgroundProperty, "BgElevated");
        _root.SetResourceReference(Border.BorderBrushProperty, "Separator");
        Content = _root;
        Choose(() => { });

        Loaded += (_, _) =>
        {
            Motion.OpenDialog(_root);
            _go.Focus();
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (e.ButtonState == MouseButtonState.Pressed)
            {
                DragMove();
            }
        };
    }

    /// <summary>Mostra l'anteprima; vero se si importa (le scelte sono nel piano).</summary>
    public static bool Ask(Window? owner, ImportPlan plan, string name, IReadOnlyList<NoteVolume> volumes, string? current)
    {
        ImportDialog dialog = new(plan, name, volumes, current);

        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
        }

        return dialog.ShowDialog() == true;
    }

    /// <summary>Una scelta: le caselle dei libri, il pulsante e gli indirizzi la seguono.</summary>
    private void Choose(Action change)
    {
        if (_syncing)
        {
            return;
        }

        _syncing = true;
        change();

        foreach ((CheckBox box, ImportedBook book) in _books)
        {
            box.IsChecked = _plan.StateOf(book);
        }

        foreach ((CheckBox box, ImportedPage page) in _pages)
        {
            box.IsChecked = _plan.IsChosen(page);
        }

        _go.Content = _plan.Action;
        _go.IsEnabled = _plan.Count > 0;
        _checkNote.Text = _plan.CheckNote;
        _checks.Visibility = _plan.Hosts > 0 ? Visibility.Visible : Visibility.Collapsed;
        _syncing = false;
    }

    private static TextBlock Line(string text, double size, string tone, FontWeight? weight = null, bool centre = false, Thickness margin = default)
    {
        TextBlock line = new() { Text = text, FontSize = size, FontWeight = weight ?? FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, Margin = margin };

        if (centre)
        {
            line.VerticalAlignment = VerticalAlignment.Center;
        }

        line.SetResourceReference(TextBlock.ForegroundProperty, tone);
        return line;
    }

    /// <summary>La larghezza di un contenitore meno un margine fisso.</summary>
    private sealed class Narrower(double by) : System.Windows.Data.IValueConverter
    {
        public static Narrower By(double by) => new(by);

        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            value is double width ? Math.Max(0, width - by) : double.PositiveInfinity;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }
}
