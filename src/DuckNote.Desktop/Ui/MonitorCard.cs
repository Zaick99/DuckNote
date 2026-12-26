using System.Globalization;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using DuckNote.Notes.Status;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// Il riquadro del monitoraggio in fondo alla barra laterale: il quadrante col tempo che manca,
/// ogni quanto si controlla (si cambia da li'), i tasti Pausa/Avvia e Controlla adesso, e la barra
/// degli host. Le parole e i numeri li prepara <see cref="MonitorFace"/>, uguali su Windows.
/// </summary>
public sealed class MonitorCard : Border
{
    private readonly Dial _dial = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { FontSize = 12.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _pace = new() { Height = 20, MinWidth = 0, Padding = new Thickness(5, 0), Margin = new Thickness(-5, 1, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _paceText = new() { FontSize = 11, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Glyph _paceArrow = new() { Kind = "down", Width = 7, Height = 7, Margin = new Thickness(4, 1, 0, 0) };
    private readonly Button _run = new() { Width = 28, Height = 28 };
    private readonly Glyph _runGlyph = new() { Width = 11, Height = 11 };
    private readonly Button _check = new() { Width = 28, Height = 28, Margin = new Thickness(4, 0, 0, 0) };
    private readonly Glyph _checkGlyph = new() { Kind = "refresh", Width = 13, Height = 13 };
    private readonly StackPanel _keys = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly HostsBar _bar = new() { Margin = new Thickness(0, 9, 0, 0) };
    private readonly Legend _up = new("Green");
    private readonly Legend _down = new("Red");
    private readonly Legend _rest = new("LabelQuaternary");
    private readonly StackPanel _legend = new() { Orientation = Orientation.Horizontal, Spacing = 11, Margin = new Thickness(0, 6, 0, 0) };
    private MonitorFace? _face;
    private int _seconds = 60;

    public MonitorCard()
    {
        Classes.Add("well");
        Padding = new Thickness(10, 9, 9, 9);
        _title.Bind(TextBlock.ForegroundProperty, _title.GetResourceObservable("Label"));
        _paceText.Bind(TextBlock.ForegroundProperty, _paceText.GetResourceObservable("LabelSecondary"));

        _pace.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _paceText, _paceArrow } };
        _run.Content = _runGlyph;
        _check.Content = _checkGlyph;
        // un controllo che parte lo spegne piano, non di colpo sotto il mouse
        _check.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = TimeSpan.FromMilliseconds(200) }];
        _keys.Children.AddRange([_run, _check]);
        _legend.Children.AddRange([_up, _down, _rest]);

        StackPanel words = new() { Margin = new Thickness(10, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center, Children = { _title, _pace } };
        Grid head = new() { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(words, 1);
        Grid.SetColumn(_keys, 2);
        head.Children.AddRange([_dial, words, _keys]);
        Child = new StackPanel { Children = { head, _bar, _legend } };

        AttachedToVisualTree += (_, _) =>
        {
            _pace.Theme ??= Find("Tool");
            _check.Theme ??= Find("Tool");
            Dress();
        };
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
            Spin();
            Asked?.Invoke();
        };
        _pace.Click += (_, _) => OpenPaces();
    }

    /// <summary>Lo stile del riquadro e' quello di ogni Border.</summary>
    protected override Type StyleKeyOverride => typeof(Border);

    /// <summary>Avvia (vero) o metti in pausa il monitoraggio.</summary>
    public event Action<bool>? Toggled;

    /// <summary>Ferma l'analisi in corso.</summary>
    public event Action? Stopped;

    /// <summary>Controlla adesso.</summary>
    public event Action? Asked;

    /// <summary>Ogni quanti secondi, scelto dal menu.</summary>
    public event Action<int>? Paced;

    public Dial Clock => _dial;
    public HostsBar Bar => _bar;
    public Button RunButton => _run;
    public Button CheckButton => _check;
    public Button PaceButton => _pace;

    public void Show(MonitorFace face, DateTime? next, int seconds, double progress)
    {
        MonitorFace? before = _face;
        _face = face;
        _seconds = seconds;

        Motion.Reword(_title, face.Title);
        Motion.Reword(_paceText, face.Pace);
        // il suggerimento sta sul quadrante: su tutto il riquadro si aprirebbe a turno con quelli dei tasti
        ToolTip.SetTip(_dial, face.Tip.Length > 0 ? face.Tip : null);
        _dial.Show(face.Mood, face.Tone, next, TimeSpan.FromSeconds(seconds), progress);
        _bar.Show(face);
        _up.Show(face.Up, face.Up == 1 ? L.T("attivo") : L.T("attivi"), true);
        _down.Show(face.Down, face.Down == 1 ? L.T("spento") : L.T("spenti"), true);
        _rest.Show(face.Rest, L.T("in attesa"), face.Rest > 0);

        // fermo o chiuso non c'e' un ritmo da scegliere: resta la scritta
        _pace.IsHitTestVisible = _paceArrow.IsVisible = face.CanPace;
        _keys.IsVisible = face.Mood != MonitorMood.Locked;
        Motion.Reveal(_legend, face.Mood != MonitorMood.Locked);
        Motion.Reveal(_bar, face.Mood != MonitorMood.Locked);
        _check.IsEnabled = face.CanCheck;
        ToolTip.SetTip(_check, face.CanCheck ? L.T("Controlla adesso") : face.Mood == MonitorMood.Checking ? L.T("Un controllo è già in corso") : L.T("Nessun host da controllare"));
        AutomationProperties.SetName(_check, L.T("Controlla adesso"));

        if (before is null || Key(before) != Key(face))
        {
            Dress();

            if (before is not null && IsEffectivelyVisible)
            {
                Motion.Pop(_runGlyph);
            }
        }
    }

    private static string Key(MonitorFace face) => face.ShowsStop ? "stop" : face.Mood is MonitorMood.Waiting or MonitorMood.Checking ? "pause" : "play";

    /// <summary>Il tasto di sinistra: Avvia, d'accento, quando e' fermo; Pausa e Ferma restano discreti.</summary>
    private void Dress()
    {
        if (_face is null)
        {
            return;
        }

        string key = Key(_face);
        _runGlyph.Kind = key;
        _runGlyph.Filled = key != "pause";
        _runGlyph.Thickness = key == "pause" ? 2.1 : 1.45;
        _run.Theme = Find(key == "play" ? "Primary" : "Tool");
        _run.Padding = default;
        _run.MinWidth = 0;
        string says = key switch { "play" => L.T("Avvia il monitoraggio: controlla da solo, a intervalli"), "stop" => L.T("Ferma l'analisi"), _ => L.T("Metti in pausa il monitoraggio") };
        ToolTip.SetTip(_run, says);
        AutomationProperties.SetName(_run, says);
        AutomationProperties.SetName(_pace, L.T("Ogni quanto controllare"));
        ToolTip.SetTip(_pace, L.T("Ogni quanto controllare"));
    }

    private void OpenPaces()
    {
        ContextMenu menu = new() { Placement = PlacementMode.TopEdgeAlignedLeft, PlacementTarget = _pace };

        foreach (int seconds in MonitorFace.Paces.Append(_seconds).Distinct().Order())
        {
            MenuItem item = new()
            {
                Header = char.ToUpper(MonitorFace.Every(seconds)[0], CultureInfo.CurrentCulture) + MonitorFace.Every(seconds)[1..],
                Icon = seconds == _seconds ? new Glyph { Kind = "check", Width = 12, Height = 12 } : null
            };
            item.Click += (_, _) => Paced?.Invoke(seconds);
            menu.Items.Add(item);
        }

        menu.Open(_pace);
    }

    /// <summary>La freccia di «Controlla adesso» fa un giro.</summary>
    private void Spin()
    {
        RotateTransform turn = new();
        _checkGlyph.RenderTransformOrigin = RelativePoint.Center;
        _checkGlyph.RenderTransform = turn;
        Motion.Tween((_checkGlyph, "turn"), 0, 360, 440, value => turn.Angle = value);
    }

    private ControlTheme? Find(string key) => this.TryFindResource(key, out object? found) && found is ControlTheme theme ? theme : null;

    /// <summary>Una voce sotto la barra: il pallino, quanti, cosa.</summary>
    private sealed class Legend : StackPanel
    {
        private readonly TextBlock _count = new() { FontSize = 11, FontWeight = FontWeight.SemiBold };
        private readonly TextBlock _word = new() { FontSize = 11, Margin = new Thickness(3, 0, 0, 0) };

        public Legend(string tone)
        {
            Orientation = Orientation.Horizontal;
            Avalonia.Controls.Shapes.Ellipse dot = new() { Width = 6, Height = 6, Margin = new Thickness(0, 1, 5, 0), VerticalAlignment = VerticalAlignment.Center };
            dot.Bind(Avalonia.Controls.Shapes.Shape.FillProperty, dot.GetResourceObservable(tone));
            _count.Bind(TextBlock.ForegroundProperty, _count.GetResourceObservable("Label"));
            _word.Bind(TextBlock.ForegroundProperty, _word.GetResourceObservable("LabelSecondary"));
            Children.AddRange([dot, _count, _word]);
        }

        public void Show(int count, string word, bool on)
        {
            IsVisible = on;
            _word.Text = word;
            Motion.Reword(_count, count.ToString(CultureInfo.CurrentCulture));
        }
    }
}
