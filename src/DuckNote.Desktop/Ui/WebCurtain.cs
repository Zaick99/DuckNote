using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DuckNote.Desktop.Theme;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// Il sipario di una pagina web (foglio, mappa, calendario). La vista del motore web compare di
/// colpo, e per qualche fotogramma mostra quello che aveva: niente, o il disegno di prima. Qui
/// resta trasparente finche' la pagina non dice «painted» (il disegno di adesso e' sullo schermo);
/// intanto si vede il suo sfondo, dello stesso colore, e poi il contenuto entra in dissolvenza.
/// Se la pagina non risponde il sipario si alza da solo: non resta mai chiuso.
/// </summary>
internal sealed class WebCurtain
{
    private readonly NativeWebView _web;
    private readonly string _paper;
    private readonly DispatcherTimer _late = new();
    private bool _down;

    public WebCurtain(NativeWebView web, string paper)
    {
        _web = web;
        _paper = paper;
        _late.Tick += (_, _) => Lift();
        _web.AdapterCreated += (_, _) => Apply();
        // il motore dipinge da se' lo sfondo prima della pagina: dev'essere quello del tema
        Palette.Changed += _ => Tint();
        Tint();
    }

    /// <summary>La pagina sta per comparire: giu' il sipario, prima che la vista si mostri.</summary>
    public void Drop()
    {
        _down = true;
        Apply();
        Wait(4000);
    }

    /// <summary>Alla pagina si e' chiesto di entrare: da qui la risposta e' questione di fotogrammi.</summary>
    public void Expect() => Wait(700);

    public void Lift()
    {
        _late.Stop();

        if (_down)
        {
            _down = false;
            Apply();
        }
    }

    private void Wait(int ms)
    {
        _late.Stop();

        if (_down)
        {
            _late.Interval = TimeSpan.FromMilliseconds(ms);
            _late.Start();
        }
    }

    private void Tint() => _web.Background = new SolidColorBrush(Palette.Of(Palette.Effective).GetValueOrDefault(_paper, Colors.Transparent));

    private void Apply()
    {
        if (OperatingSystem.IsMacOS())
        {
            NativeFocus.Fade(_web, _down ? 0 : 1);
            return;
        }

        // altrove una vista nativa non ha trasparenza: aspetta fuori dalla finestra
        _web.RenderTransform = _down ? new TranslateTransform(0, 20000) : null;

        // la vista segue le misure, non lo spostamento: glielo si dice
        foreach (NativeControlHost host in _web.GetVisualDescendants().OfType<NativeControlHost>())
        {
            host.TryUpdateNativeControlPosition();
        }
    }
}
