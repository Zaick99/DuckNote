using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DuckNote.App.Theme;
using DuckNote.Notes.Status;

namespace DuckNote.App.Ui;

/// <summary>
/// Il riquadro del monitoraggio in fondo alla barra laterale: il quadrante col tempo che manca,
/// ogni quanto si controlla (si cambia da li'), i tasti Pausa/Avvia e Controlla adesso, e la barra
/// degli host. Le parole e i numeri li prepara <see cref="MonitorFace"/>, uguali sul Mac.
/// </summary>
public sealed class MonitorCard : Border
{
    private readonly Dial _dial = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { FontSize = 12.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _pace = new() { Height = 20, MinWidth = 0, Padding = new Thickness(5, 0, 5, 0), Margin = new Thickness(-5, 1, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Focusable = false };
    private readonly TextBlock _paceText = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _paceArrow = new() { Text = "\uE70D", FontSize = 7, Margin = new Thickness(5, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _run = new() { Width = 28, Height = 28, Focusable = false };
    private readonly TextBlock _runGlyph = new() { FontSize = 11 };
    private readonly Button _check = new() { Width = 28, Height = 28, Margin = new Thickness(4, 0, 0, 0), Focusable = false, Padding = new Thickness(0) };
    private readonly TextBlock _checkGlyph = new() { Text = "\uE72C", FontSize = 12.5, RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = new RotateTransform() };
    private readonly StackPanel _keys = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly HostsBar _bar = new() { Margin = new Thickness(0, 9, 0, 0) };
    private readonly Legend _up = new("Green", 0);
    private readonly Legend _down = new("Red", 11);
    private readonly Legend _rest = new("LabelQuaternary", 11);
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
    private MonitorFace? _face;
    private int _seconds = 60;

    public MonitorCard()
    {
        SetResourceReference(StyleProperty, "WellBox");
        Padding = new Thickness(10, 9, 9, 9);
        _title.SetResourceReference(TextBlock.ForegroundProperty, "Label");
        _title.SetResourceReference(TextBlock.FontFamilyProperty, "FText");
        _paceText.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
        _pace.SetResourceReference(StyleProperty, "Toolbtn");
        _check.SetResourceReference(StyleProperty, "Toolbtn");

        foreach (TextBlock glyph in (TextBlock[])[_paceArrow, _runGlyph, _checkGlyph])
        {
            glyph.SetResourceReference(TextBlock.FontFamilyProperty, "FIcons");
        }

        _pace.Content = Row(_paceText, _paceArrow);
        _run.Content = _runGlyph;
        _check.Content = _checkGlyph;
        _keys.Children.Add(_run);
        _keys.Children.Add(_check);
        _legend.Children.Add(_up);
        _legend.Children.Add(_down);
        _legend.Children.Add(_rest);

        StackPanel words = new() { Margin = new Thickness(10, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(_title);
        words.Children.Add(_pace);
        Grid head = new();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(words, 1);
        Grid.SetColumn(_keys, 2);
        head.Children.Add(_dial);
        head.Children.Add(words);
        head.Children.Add(_keys);
        StackPanel all = new();
        all.Children.Add(head);
        all.Children.Add(_bar);
        all.Children.Add(_legend);
        Child = all;

        _run.Click += (_, _) =>
        {
            if (_face?.ShowsStop == true)
            {
                Stopped?.Invoke();
            }
            else
            {
                Toggled?.Invoke(_face?.Mood != MonitorMood.Waiting && _face?.Mood != MonitorMood.Checking);
            }
        };
        _check.Click += (_, _) =>
        {
            // la freccia fa un giro
            ((RotateTransform)_checkGlyph.RenderTransform).BeginAnimation(RotateTransform.AngleProperty, Motion.Slide(0, 360, 440, Motion.Ease()));
            Asked?.Invoke();
        };
        _pace.Click += (_, _) => OpenPaces();
    }

    /// <summary>Avvia (vero) o metti in pausa il monitoraggio.</summary>
    public event Action<bool>? Toggled;

    /// <summary>Ferma l'analisi in corso.</summary>
    public event Action? Stopped;

    /// <summary>Controlla adesso.</summary>
    public event Action? Asked;

    /// <summary>Ogni quanti secondi, scelto dal menu.</summary>
    public event Action<int>? Paced;

    public void Show(MonitorFace face, DateTime? next, int seconds, double progress)
    {
        MonitorFace? before = _face;
        _face = face;
        _seconds = seconds;

        Fx.Reword(_title, face.Title);
        Fx.Reword(_paceText, face.Pace);
        // il suggerimento sta sul quadrante: su tutto il riquadro si aprirebbe a turno con quelli dei tasti
        _dial.ToolTip = face.Tip.Length > 0 ? face.Tip : null;
        _dial.Show(face.Mood, face.Tone, next, TimeSpan.FromSeconds(seconds), progress);
        _bar.Show(face);
        _up.Show(face.Up, face.Up == 1 ? L.T("attivo") : L.T("attivi"), true);
        _down.Show(face.Down, face.Down == 1 ? L.T("spento") : L.T("spenti"), true);
        _rest.Show(face.Rest, L.T("in attesa"), face.Rest > 0);

        // fermo o chiuso non c'e' un ritmo da scegliere: resta la scritta
        _pace.IsHitTestVisible = face.CanPace;
        _paceArrow.Visibility = face.CanPace ? Visibility.Visible : Visibility.Collapsed;
        _keys.Visibility = face.Mood == MonitorMood.Locked ? Visibility.Collapsed : Visibility.Visible;
        Fx.Reveal(_legend, face.Mood != MonitorMood.Locked);
        Fx.Reveal(_bar, face.Mood != MonitorMood.Locked);

        if (_check.IsEnabled != face.CanCheck)
        {
            // un controllo che parte lo spegne piano, non di colpo sotto il mouse
            double from = _check.Opacity;
            _check.IsEnabled = face.CanCheck;
            _check.BeginAnimation(OpacityProperty, Motion.Slide(from, face.CanCheck ? 1 : 0.4, before is null ? 0 : 200, Motion.Ease()));
        }

        ToolTipService.SetShowOnDisabled(_check, true);
        _check.ToolTip = face.CanCheck ? L.T("Controlla adesso") : face.Mood == MonitorMood.Checking ? L.T("Un controllo è già in corso") : L.T("Nessun host da controllare");
        AutomationProperties.SetName(_check, L.T("Controlla adesso"));

        if (before is null || Key(before) != Key(face))
        {
            Dress(Key(face));

            if (before is not null && IsVisible)
            {
                Fx.Pop(_runGlyph);
            }
        }
    }

    private static string Key(MonitorFace face) => face.ShowsStop ? "stop" : face.Mood is MonitorMood.Waiting or MonitorMood.Checking ? "pause" : "play";

    /// <summary>Il tasto di sinistra: Avvia, d'accento, quando e' fermo; Pausa e Ferma restano discreti.</summary>
    private void Dress(string key)
    {
        _runGlyph.Text = key switch { "play" => "\uE768", "stop" => "\uE71A", _ => "\uE769" };
        _run.SetResourceReference(StyleProperty, key == "play" ? "PrimaryBtn" : "Toolbtn");
        _run.Padding = new Thickness(0);
        _run.MinWidth = 0;
        string says = key switch { "play" => L.T("Avvia il monitoraggio: controlla da solo, a intervalli"), "stop" => L.T("Ferma l'analisi"), _ => L.T("Metti in pausa il monitoraggio") };
        _run.ToolTip = says;
        AutomationProperties.SetName(_run, says);
        AutomationProperties.SetName(_pace, L.T("Ogni quanto controllare"));
        _pace.ToolTip = L.T("Ogni quanto controllare");
    }

    private void OpenPaces()
    {
        ContextMenu menu = new() { PlacementTarget = _pace, Placement = PlacementMode.Top };

        foreach (int seconds in MonitorFace.Paces.Append(_seconds).Distinct().Order())
        {
            string says = MonitorFace.Every(seconds);
            MenuItem item = new() { Header = char.ToUpper(says[0], CultureInfo.CurrentCulture) + says[1..], IsChecked = seconds == _seconds };
            item.Click += (_, _) => Paced?.Invoke(seconds);
            menu.Items.Add(item);
        }

        menu.IsOpen = true;
    }

    private static StackPanel Row(params UIElement[] children)
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal };

        foreach (UIElement child in children)
        {
            row.Children.Add(child);
        }

        return row;
    }

    /// <summary>Una voce sotto la barra: il pallino, quanti, cosa.</summary>
    private sealed class Legend : StackPanel
    {
        private readonly TextBlock _count = new() { FontSize = 11, FontWeight = FontWeights.SemiBold };
        private readonly TextBlock _word = new() { FontSize = 11, Margin = new Thickness(3, 0, 0, 0) };

        public Legend(string tone, double left)
        {
            Orientation = Orientation.Horizontal;
            Margin = new Thickness(left, 0, 0, 0);
            Ellipse dot = new() { Width = 6, Height = 6, Margin = new Thickness(0, 1, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.SetResourceReference(Shape.FillProperty, tone);
            _count.SetResourceReference(TextBlock.ForegroundProperty, "Label");
            _word.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
            Children.Add(dot);
            Children.Add(_count);
            Children.Add(_word);
        }

        public void Show(int count, string word, bool on)
        {
            Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            _word.Text = word;
            Fx.Reword(_count, count.ToString(CultureInfo.CurrentCulture));
        }
    }
}
