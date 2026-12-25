using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;

namespace DuckNote.App.Ui;

/// <summary>
/// Al posto della mappa o del calendario quando il motore WebView2 non c'e' (Windows vecchi o
/// ridotti) o non parte: cosa manca, come rimediare, e che i dati sono al sicuro.
/// </summary>
public sealed class EngineNotice : Border
{
    private readonly TextBlock _title = Line("Label");
    private readonly TextBlock _text = Line("LabelSecondary");
    private readonly TextBlock _safe = Line("LabelSecondary");
    private readonly TextBlock _detail = Line("LabelTertiary");

    public EngineNotice()
    {
        Visibility = Visibility.Collapsed;
        SetResourceReference(BackgroundProperty, "BgWindow");
        _title.FontSize = 17;
        _title.FontWeight = FontWeights.Bold;
        _text.Margin = new Thickness(0, 8, 0, 0);
        _safe.Margin = new Thickness(0, 6, 0, 0);
        _detail.Margin = new Thickness(0, 12, 0, 0);
        _detail.FontSize = 11;
        Child = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
            Children = { _title, _text, _safe, _detail }
        };
    }

    public void Show(Exception problem, string title, string safe)
    {
        bool absent = problem is WebView2RuntimeNotFoundException;
        _title.Text = title;
        _text.Text = absent
            ? L.T("Serve Microsoft Edge WebView2, già in Windows 10 e 11 aggiornati; se manca si installa gratis da Microsoft («WebView2 Runtime»). Poi riapri DuckNote.")
            : L.T("Il motore della pagina (Microsoft Edge WebView2) ha dato un errore. Aggiorna Windows e WebView2 Runtime, poi riapri DuckNote.");
        _safe.Text = safe;
        _detail.Text = problem.Message;
        _detail.Visibility = absent ? Visibility.Collapsed : Visibility.Visible;
        Visibility = Visibility.Visible;
    }

    private static TextBlock Line(string color)
    {
        TextBlock line = new() { TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 460 };
        line.SetResourceReference(TextBlock.ForegroundProperty, color);
        return line;
    }
}
