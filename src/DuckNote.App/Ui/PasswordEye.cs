using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using DuckNote.Notes;

namespace DuckNote.App.Ui;

/// <summary>
/// L'occhio in fondo a una casella della password: chi ne sceglie una la rilegge prima di
/// affidarle la nota. Uno solo per la password e la sua ripetizione. Torna coi puntini quando la
/// casella si spegne o esce dalla vista. La PasswordBox di WPF non sa mostrare quello che contiene:
/// sopra le si mette una casella di testo, e le due restano uguali finche' l'occhio e' aperto.
/// </summary>
public static class PasswordEye
{
    /// <summary>Aggiunge l'occhio a <paramref name="box"/>; vale anche per <paramref name="alike"/>.</summary>
    public static void Give(PasswordBox box, params PasswordBox[] alike)
    {
        ArgumentNullException.ThrowIfNull(box);
        ArgumentNullException.ThrowIfNull(alike);

        TextBlock icon = new() { Style = (Style)box.FindResource("Icon"), FontSize = 14 };
        icon.SetResourceReference(TextBlock.ForegroundProperty, "LabelSecondary");
        Button eye = new()
        {
            Style = (Style)box.FindResource("Toolbtn"),
            Width = 30,
            Height = 28,
            Margin = new Thickness(0, 0, 4, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Content = icon,
            // Tab va dalla password alla sua ripetizione, senza fermarsi qui
            IsTabStop = false
        };
        Pair[] pairs = [new Pair(box, eye), .. alike.Select(one => new Pair(one, null))];
        bool open = false;

        void Reveal(bool on)
        {
            open = on;

            foreach (Pair pair in pairs)
            {
                pair.Reveal(on);
            }

            icon.Text = on ? "\uED1A" : "\uE7B3";
            string words = on ? L.T("Nascondi la password") : L.T("Mostra la password");
            eye.ToolTip = words;
            AutomationProperties.SetName(eye, words);
        }

        eye.Click += (_, _) =>
        {
            Reveal(!open);
            pairs[0].Focus();
        };
        box.IsVisibleChanged += (_, _) => Reveal(false);
        box.IsEnabledChanged += (_, _) => Reveal(false);
        Reveal(false);
    }

    /// <summary>La casella coi puntini e, sopra, quella in chiaro.</summary>
    private sealed class Pair
    {
        private readonly PasswordBox _box;
        private readonly TextBox _plain;
        private bool _open;

        public Pair(PasswordBox box, Button? eye)
        {
            _box = box;
            double right = eye is null ? box.Padding.Right : 38;
            _box.Padding = new Thickness(box.Padding.Left, box.Padding.Top, right, box.Padding.Bottom);
            _plain = new TextBox
            {
                Style = (Style)box.FindResource("HintField"),
                Height = box.Height,
                FontSize = box.FontSize,
                Padding = _box.Padding,
                IsUndoEnabled = false,
                Visibility = Visibility.Collapsed
            };
            AutomationProperties.SetName(_plain, AutomationProperties.GetName(box));

            Panel parent = (Panel)box.Parent;
            int place = parent.Children.IndexOf(box);
            Grid both = new() { Margin = box.Margin };
            box.Margin = default;
            parent.Children.RemoveAt(place);
            both.Children.Add(box);
            both.Children.Add(_plain);

            if (eye is not null)
            {
                both.Children.Add(eye);
            }

            parent.Children.Insert(place, both);

            _plain.TextChanged += (_, _) =>
            {
                if (_open && _box.Password != _plain.Text)
                {
                    _box.Password = _plain.Text;
                }
            };
            _box.PasswordChanged += (_, _) =>
            {
                if (_open && _plain.Text != _box.Password)
                {
                    _plain.Text = _box.Password;
                }
            };
            // Invio fa quello che fa nella casella coi puntini
            _plain.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter && Keyboard.PrimaryDevice.ActiveSource is { } source)
                {
                    e.Handled = true;
                    _box.RaiseEvent(new KeyEventArgs(e.KeyboardDevice, source, e.Timestamp, e.Key) { RoutedEvent = Keyboard.KeyDownEvent });
                }
            };
            // chi porta il cursore nella casella (un errore da correggere) arriva in quella che si vede
            _box.GotKeyboardFocus += (_, _) =>
            {
                if (_open)
                {
                    Focus();
                }
            };
        }

        public void Reveal(bool on)
        {
            _open = false;
            _plain.Text = on ? _box.Password : string.Empty;
            _plain.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
            _box.IsTabStop = !on;
            _open = on;
        }

        public void Focus()
        {
            if (_open)
            {
                _plain.Focus();
                _plain.CaretIndex = _plain.Text.Length;
            }
            else
            {
                _box.Focus();
            }
        }
    }
}
