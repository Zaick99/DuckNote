using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DuckNote.App.Ui;

/// <summary>
/// I campi in testa a una pagina (lo stile <c>BarField</c>): l'icona davanti, e la croce in fondo
/// che li svuota e ci lascia il cursore.
/// </summary>
public static class BarField
{
    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(string), typeof(BarField), new PropertyMetadata(string.Empty, (target, _) =>
        {
            if (target is TextBox field)
            {
                field.TextChanged -= OnText;
                field.TextChanged += OnText;
                SetFilled(field, field.Text.Length > 0);
            }
        }));

    /// <summary>C'e' scritto qualcosa: la croce si vede.</summary>
    public static readonly DependencyProperty FilledProperty = DependencyProperty.RegisterAttached(
        "Filled", typeof(bool), typeof(BarField), new PropertyMetadata(false));

    public static RoutedCommand Clear { get; } = new(nameof(Clear), typeof(BarField));

    static BarField()
    {
        CommandManager.RegisterClassCommandBinding(typeof(TextBox), new CommandBinding(Clear, (sender, e) =>
        {
            TextBox field = (TextBox)sender;
            field.Clear();
            field.Focus();
            e.Handled = true;
        }, (_, e) => e.CanExecute = true));
    }

    public static void SetIcon(DependencyObject target, string value) => target.SetValue(IconProperty, value);
    public static string GetIcon(DependencyObject target) => (string)target.GetValue(IconProperty);
    public static void SetFilled(DependencyObject target, bool value) => target.SetValue(FilledProperty, value);
    public static bool GetFilled(DependencyObject target) => (bool)target.GetValue(FilledProperty);

    private static void OnText(object sender, TextChangedEventArgs e)
    {
        if (sender is TextBox field)
        {
            SetFilled(field, field.Text.Length > 0);
        }
    }
}
