using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using DuckNote.Desktop.Ui;

namespace DuckNote.Desktop;

/// <summary>
/// Il menu delle sezioni: quattro voci uguali, icona e nome, in cima alla barra laterale. E' uno
/// solo: quando la barra si chiude passa nel titolo, accanto al marchio, con le sole icone, cosi'
/// le sezioni restano a un clic senza prendere altro posto. La pillola arancione scivola sotto la
/// voce scelta; l'analisi in corso si vede sulla voce Rete, e in nessun altro posto.
/// </summary>
public sealed partial class MainWindow
{
    private const double ScanWide = 30;

    private readonly TranslateTransform _pillSlide = new();
    private readonly ScaleTransform _pillPinch = new();
    private double? _scan;

    private RadioButton[] Tabs => [.. MainTabs.Children.OfType<RadioButton>()];

    private void WireNav()
    {
        NavPill.RenderTransform = new TransformGroup { Children = { _pillPinch, _pillSlide } };
        ((Panel)Content!).Children.Remove(NavMenu);
        SideNavHost.Content = NavMenu;
        MainTabs.AddHandler(KeyDownEvent, OnTabKey, RoutingStrategies.Tunnel);
        MainTabs.PropertyChanged += (_, e) =>
        {
            // il menu ha cambiato misura (o posto): la pillola si rimette sotto la sua voce senza correre
            if (e.Property == BoundsProperty)
            {
                MovePill(animate: false);
            }
        };
    }

    /// <summary>La voce della pagina in primo piano; nelle Impostazioni nessuna.</summary>
    private void ShowNav(string key)
    {
        foreach (RadioButton tab in Tabs)
        {
            tab.IsChecked = Equals(tab.Tag, key);
            tab.IsTabStop = tab.IsChecked == true || (key == "settings" && tab == NavNotes);
        }

        MovePill(animate: true);
        ShowScanTone();
    }

    private void MovePill(bool animate)
    {
        RadioButton[] tabs = Tabs;
        int index = Array.FindIndex(tabs, tab => tab.IsChecked == true);
        double cell = MainTabs.Bounds.Width / Math.Max(1, tabs.Length);

        if (index < 0 || cell <= 0)
        {
            if (index < 0 && NavPill.Opacity > 0)
            {
                Motion.Tween((NavPill, "fade"), NavPill.Opacity, 0, animate ? 180 : 0, value => NavPill.Opacity = value);
            }

            return;
        }

        double to = cell * index;
        NavPill.Width = cell;

        if (NavPill.Opacity < 1)
        {
            // torna da una pagina senza voce: compare gia' al suo posto
            bool hidden = NavPill.Opacity < 0.05;
            Motion.Tween((NavPill, "fade"), NavPill.Opacity, 1, animate ? 200 : 0, value => NavPill.Opacity = value);
            animate &= !hidden;
        }

        if (!animate)
        {
            Motion.Stop((NavPill, "slide"));
            _pillSlide.X = to;
            _pillPinch.ScaleX = _pillPinch.ScaleY = 1;
            return;
        }

        double from = _pillSlide.X;

        if (Math.Abs(from - to) < 0.5)
        {
            return;
        }

        Func<double, double> back = Curves.BackOut(0.28);
        Motion.Tween((NavPill, "slide"), 0, 1, 340, t =>
        {
            _pillSlide.X = from + ((to - from) * back(t));
            // a meta' strada si stringe un poco, e arrivando torna piena
            double pinch = 1 - (0.12 * Math.Sin(Math.PI * t));
            _pillPinch.ScaleX = _pillPinch.ScaleY = pinch;
        }, () =>
        {
            _pillSlide.X = MainTabs.Bounds.Width / tabs.Length * index;
            _pillPinch.ScaleX = _pillPinch.ScaleY = 1;
        }, Curves.Linear);
    }

    /// <summary>Il menu nella barra laterale, o nel titolo quando la barra e' chiusa.</summary>
    private void DockNav(bool inSidebar, bool animate)
    {
        ContentControl home = inSidebar ? SideNavHost : TitleNavHost;

        if (ReferenceEquals(home.Content, NavMenu))
        {
            return;
        }

        bool focused = NavMenu.IsKeyboardFocusWithin;
        (inSidebar ? TitleNavHost : SideNavHost).Content = null;
        NavMenu.Classes.Set("compact", !inSidebar);
        home.Content = NavMenu;

        if (animate)
        {
            Motion.Show(NavMenu, inSidebar ? 8 : -6, 260);
        }

        if (focused)
        {
            Tabs.FirstOrDefault(tab => tab.IsChecked == true)?.Focus(NavigationMethod.Directional);
        }
    }

    // ------------------------------------------------------------------ numeri e analisi

    /// <summary>Il numero sull'angolo di una voce: quando cambia fa un piccolo scatto.</summary>
    private static void Badge(Border badge, TextBlock text, int count)
    {
        string shown = count > 99 ? "99+" : count.ToString(CultureInfo.CurrentCulture);
        bool news = count > 0 && (!badge.IsVisible || text.Text != shown);
        badge.IsVisible = count > 0;
        text.Text = shown;

        if (news)
        {
            Motion.Pop(badge);
        }
    }

    private static void NavTip(RadioButton tab, string tip)
    {
        ToolTip.SetTip(tab, tip);
        Avalonia.Automation.AutomationProperties.SetHelpText(tab, tip);
    }

    /// <summary>Attivi, spenti e analisi in corso, nel suggerimento della voce Rete.</summary>
    private void ShowNetworkTip()
    {
        (_, int up, int down, _) = DuckNote.App.Scanning.GroupViews.Followed(_ws.Session.Rows, _ws.Groups);

        NavTip(NavNetwork, _scan is { } progress
            ? L.F(CultureInfo.CurrentCulture, $"Analisi in corso, {progress:P0}. {_ws.Session.Message}")
            : up + down == 0
                ? L.T("Dispositivi e controlli di rete")
                : $"{(up == 1 ? L.T("1 host attivo") : L.F($"{up} host attivi"))}, {(down == 1 ? L.T("1 spento") : L.F($"{down} spenti"))}");
    }

    /// <summary>L'avanzamento dell'analisi (0..1) sulla voce Rete; null quando e' finita.</summary>
    private void ShowScan(double? progress)
    {
        bool was = _scan is not null;
        _scan = progress;
        ShowNetworkTip();

        if (progress is null)
        {
            if (was)
            {
                // arriva in fondo, e poi se ne va
                Motion.Tween((NavScan, "fill"), NavScanFill.Width, ScanWide, 200, value => NavScanFill.Width = value,
                    () => Motion.Tween((NavScan, "fade"), NavScan.Opacity, 0, 220, value => NavScan.Opacity = value, () => NavScan.IsVisible = _scan is not null));
            }

            return;
        }

        if (!was)
        {
            NavScanFill.Width = 0;
            NavScan.IsVisible = true;
            Motion.Tween((NavScan, "fade"), 0, 1, 200, value => NavScan.Opacity = value);
            ShowScanTone();
        }

        double to = ScanWide * Math.Clamp(progress.Value, 0, 1);
        Motion.Tween((NavScan, "fill"), NavScanFill.Width, to, 260, value => NavScanFill.Width = value);
    }

    /// <summary>Sulla pillola arancione la barra si scrive scura: arancio su arancio non si vedrebbe.</summary>
    private void ShowScanTone() =>
        NavScanFill.Bind(Border.BackgroundProperty, NavScanFill.GetResourceObservable(NavNetwork.IsChecked == true ? "AccentText" : "Accent"));

    // ------------------------------------------------------------------ mouse e tastiera

    private void OnTab(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string key } && key != _current) Navigate(key);
    }

    private void OnTabKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is not RadioButton current || e.KeyModifiers != KeyModifiers.None) return;
        RadioButton[] tabs = Tabs;
        int index = Array.IndexOf(tabs, current);
        if (index < 0) return;
        int next = e.Key switch
        {
            Key.Left => (index + tabs.Length - 1) % tabs.Length,
            Key.Right => (index + 1) % tabs.Length,
            Key.Home => 0,
            Key.End => tabs.Length - 1,
            Key.Enter => index,
            _ => -1
        };
        if (next < 0 || tabs[next].Tag is not string key) return;
        e.Handled = true;
        if (key != _current) Navigate(key);
        tabs[next].Focus(NavigationMethod.Directional);
    }
}
