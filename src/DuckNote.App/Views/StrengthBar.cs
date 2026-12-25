using System.Security;
using System.Windows;
using System.Windows.Controls;
using DuckNote.App.Theme;
using DuckNote.App.Vault;
using DuckNote.Notes.Security;

namespace DuckNote.App.Views;

/// <summary>
/// La barra della robustezza sotto la casella della password, col consiglio per sceglierne una
/// migliore (<see cref="PasswordStrength.Judge"/>): parole comuni, anni e sequenze contano poco.
/// </summary>
public sealed class StrengthBar : StackPanel
{
    private readonly Border _track = new() { Height = 5, CornerRadius = new CornerRadius(3) };
    private readonly Border _fill = new() { Height = 5, CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
    private readonly TextBlock _words = new();

    public StrengthBar()
    {
        _track.SetResourceReference(Border.BackgroundProperty, "BgPressed");
        _track.Child = _fill;
        _words.Style = (Style)Application.Current.FindResource("TxtCaption");
        _words.Margin = new Thickness(0, 5, 0, 0);
        _words.Text = PasswordStrength.FirstHint;
        _words.TextWrapping = TextWrapping.Wrap;

        Children.Add(_track);
        Children.Add(_words);
    }

    public void Show(SecureString password)
    {
        PasswordAdvice advice = Passwords.Judge(password);

        _fill.SetResourceReference(Border.BackgroundProperty, advice.Token);
        double full = Math.Max(60, _track.ActualWidth);
        _fill.BeginAnimation(WidthProperty, Motion.Slide(_fill.ActualWidth, full * Math.Min(1, advice.Bits / 90.0), 260, Motion.Ease()));
        _words.Text = advice.Bits == 0 ? advice.Hint : L.F($"{char.ToUpperInvariant(advice.Word[0])}{advice.Word[1..]} (circa {advice.Bits} bit). {advice.Hint}");
        System.Windows.Automation.AutomationProperties.SetName(this, L.F($"Robustezza della password: {advice.Word}"));
    }
}
