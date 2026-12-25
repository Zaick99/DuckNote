using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using DuckNote.Notes;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// L'occhio in fondo a una casella della password: chi ne sceglie una la rilegge prima di
/// affidarle la nota. Uno solo per la password e la sua ripetizione. Torna coi puntini quando la
/// casella si spegne, si svuota o esce dalla vista.
/// </summary>
public static class PasswordEye
{
    /// <summary>La casella con il suo occhio, che vale anche per <paramref name="alike"/>.</summary>
    public static Control Over(TextBox box, params TextBox[] alike)
    {
        Glyph icon = new() { Kind = "show", Width = 15, Height = 15 };
        icon.Bind(Glyph.ForegroundProperty, icon.GetResourceObservable("LabelSecondary"));
        Button eye = new()
        {
            Theme = Views.Dialog.Theme("Tool"),
            Content = icon,
            Width = 30,
            Height = 28,
            MinWidth = 30,
            Margin = new Thickness(0, 0, 4, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        box.Padding = new Thickness(10, 6, 38, 6);
        bool open = false;

        void Reveal(bool on)
        {
            open = on;

            foreach (TextBox one in (TextBox[])[box, .. alike])
            {
                Show(one, on);
            }

            icon.Kind = on ? "hide" : "show";
            string words = on ? L.T("Nascondi la password") : L.T("Mostra la password");
            ToolTip.SetTip(eye, words);
            AutomationProperties.SetName(eye, words);
        }

        eye.Click += (_, _) =>
        {
            Reveal(!open);
            box.Focus();
            box.CaretIndex = box.Text?.Length ?? 0;
        };
        box.PropertyChanged += (_, e) =>
        {
            if (open && ((e.Property == InputElementEnabled && !box.IsEffectivelyEnabled)
                || (e.Property == TextBox.TextProperty && string.IsNullOrEmpty(box.Text) && !box.IsKeyboardFocusWithin)))
            {
                Reveal(false);
            }
        };
        box.DetachedFromVisualTree += (_, _) => Reveal(false);
        Reveal(false);
        return new Grid { Children = { box, eye } };
    }

    /// <summary>
    /// In chiaro o coi puntini. Non con RevealPassword: quello Avalonia lo spegne da solo appena la
    /// casella perde il cursore, e la ripetizione non si vedrebbe mai.
    /// </summary>
    public static void Show(TextBox box, bool on) => box.PasswordChar = on ? default : '●';

    private static readonly AvaloniaProperty InputElementEnabled = Avalonia.Input.InputElement.IsEffectivelyEnabledProperty;
}
