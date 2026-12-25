using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace DuckNote.App.Ui;

/// <summary>
/// La voce di un filtro: il nome e quanti sono, in una pastiglia. Tutto ha gia' lo spazio che gli
/// serve (il nome in grassetto, un numero di tre cifre): scegliendola o cambiando i numeri il
/// filtro resta largo uguale.
/// </summary>
public sealed class Tally : StackPanel
{
    private readonly TextBlock _room = new() { FontWeight = FontWeights.SemiBold, Opacity = 0, IsHitTestVisible = false };
    private readonly TextBlock _name = new() { HorizontalAlignment = HorizontalAlignment.Center };
    private readonly TextBlock _number = new() { Text = "0", FontSize = 10.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _chip = new() { Width = 32, Height = 18, CornerRadius = new CornerRadius(6), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private ToggleButton? _owner;
    private int _count;

    public Tally()
    {
        Orientation = Orientation.Horizontal;
        _chip.Child = _number;
        Children.Add(new Grid { VerticalAlignment = VerticalAlignment.Center, Children = { _room, _name } });
        Children.Add(_chip);
        Loaded += (_, _) => Join();
        Paint();
    }

    public static readonly DependencyProperty LabelProperty = DependencyProperty.Register(
        nameof(Label), typeof(string), typeof(Tally), new PropertyMetadata(string.Empty, (target, e) =>
        {
            Tally tally = (Tally)target;
            tally._room.Text = tally._name.Text = (string)e.NewValue;
            tally.Announce();
        }));

    public static readonly DependencyProperty ToneProperty = DependencyProperty.Register(
        nameof(Tone), typeof(string), typeof(Tally), new PropertyMetadata(null, (target, _) => ((Tally)target).Paint()));

    public string Label
    {
        get => (string)GetValue(LabelProperty);
        set => SetValue(LabelProperty, value);
    }

    /// <summary>Il colore di quando ce ne sono: Green, Red, Orange; senza, grigio.</summary>
    public string? Tone
    {
        get => (string?)GetValue(ToneProperty);
        set => SetValue(ToneProperty, value);
    }

    public void Show(int count, bool turning)
    {
        string text = count > 999 ? "999+" : count.ToString(CultureInfo.CurrentCulture);
        int before = _count;
        _count = count;
        Announce();

        if (_number.Text == text)
        {
            return;
        }

        _number.Text = text;

        if (before > 0 != count > 0)
        {
            Paint();
        }

        if (turning && IsVisible)
        {
            Fx.Rise(_number, count > before ? 6 : -6, 220);
        }
    }

    /// <summary>Il pulsante che la porta: quando e' scelto la pastiglia sta sulla pillola dell'accento.</summary>
    private void Join()
    {
        if (_owner is not null)
        {
            return;
        }

        for (DependencyObject? at = VisualTreeHelper.GetParent(this); at is not null; at = VisualTreeHelper.GetParent(at))
        {
            if (at is ToggleButton owner)
            {
                _owner = owner;
                owner.Checked += (_, _) => Paint();
                owner.Unchecked += (_, _) => Paint();
                break;
            }
        }

        Announce();
        Paint();
    }

    private void Announce()
    {
        if (_owner is not null)
        {
            AutomationProperties.SetName(_owner, string.Create(CultureInfo.CurrentCulture, $"{Label}, {_count}"));
        }
    }

    private void Paint()
    {
        bool lit = _owner?.IsChecked == true;
        bool alive = _count > 0 && !string.IsNullOrEmpty(Tone);
        _chip.SetResourceReference(Border.BackgroundProperty, lit ? "AccentChip" : alive ? $"{Tone}Soft" : "BgHover");
        _number.SetResourceReference(TextBlock.ForegroundProperty, lit ? "AccentText" : alive ? Tone! : "LabelSecondary");
    }
}
