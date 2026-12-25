using Avalonia.Controls;
using Avalonia.Threading;
using DuckNote.Desktop.Ui;

namespace DuckNote.Desktop;

/// <summary>
/// Le pagine pronte prima di aprirle. La prima volta che una pagina si vede deve costruire i suoi
/// controlli, impaginare e disegnare: qualche decimo di secondo in cui la finestra restava vuota o
/// mostrava un disegno a meta'. Dopo l'avvio, quando il foglio e' sullo schermo, ognuna fa questo
/// lavoro una volta sola sotto al foglio, trasparente e senza mouse; poi si nasconde di nuovo.
/// </summary>
public sealed partial class MainWindow
{
    private readonly Queue<string> _cold = new(["network", "map", "calendar", "settings"]);
    private readonly DispatcherTimer _warmPace = new() { Interval = TimeSpan.FromMilliseconds(160) };
    private readonly DispatcherTimer _warmLimit = new() { Interval = TimeSpan.FromMilliseconds(1500) };
    private string? _warming;

    private void WireWarm()
    {
        _notes.Painted += () =>
        {
            if (_cold.Count > 0 && _warming is null)
            {
                _warmPace.Start();
            }
        };
        _warmPace.Tick += (_, _) => WarmNext();
        _warmLimit.Tick += (_, _) => Cooled();

        foreach (IWebPage page in _pages.Values.OfType<IWebPage>())
        {
            page.Warmed += () =>
            {
                if (_warming is { } key && ReferenceEquals(_pages[key], page))
                {
                    Cooled();
                }
            };
        }
    }

    private void WarmNext()
    {
        _warmPace.Stop();

        // solo mentre si guarda il foglio: sopra a un'altra pagina la vista web prenderebbe i clic
        if (_warming is not null || _ws.IsLocked || _current != "notes" || !_cold.TryDequeue(out string? key))
        {
            return;
        }

        Control page = _pages[key];
        _warming = key;
        page.Opacity = 0;
        page.IsHitTestVisible = false;
        page.IsVisible = true;
        _warmLimit.Start();

        if (page is IWebPage web)
        {
            web.Warm();
        }
        else
        {
            // un giro di impaginazione, a finestra ferma
            Dispatcher.UIThread.Post(Cooled, DispatcherPriority.Background);
        }
    }

    /// <summary>La pagina e' pronta: si nasconde (se intanto non la si e' aperta) e tocca alla prossima.</summary>
    private void Cooled()
    {
        _warmLimit.Stop();

        if (_warming is not { } key)
        {
            return;
        }

        Rest(_pages[key]);
        _pages[key].IsVisible = false;
        _warming = null;
        _warmPace.Start();
    }

    /// <summary>Si apre una pagina: se era quella in preparazione torna normale; pronta o no, non serve piu' prepararla.</summary>
    private void Rouse(string key)
    {
        if (_warming is { } warming)
        {
            _warmLimit.Stop();
            Rest(_pages[warming]);
            _pages[warming].IsVisible = false;
            _warming = null;
        }

        if (_cold.Contains(key))
        {
            string[] left = [.. _cold.Where(one => one != key)];
            _cold.Clear();

            foreach (string one in left)
            {
                _cold.Enqueue(one);
            }
        }
    }

    private static void Rest(Control page)
    {
        page.Opacity = 1;
        page.IsHitTestVisible = true;
    }
}
