using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DuckNote.App.Theme;
using DuckNote.App.Ui;

namespace DuckNote.App;

/// <summary>
/// Il menu delle sezioni: quattro voci uguali, icona e nome, in cima alla barra laterale. E' uno
/// solo: quando la barra si nasconde passa nel titolo, accanto al marchio, con le sole icone, cosi'
/// le sezioni restano a un clic senza prendere altro posto. La pillola arancione scivola sotto la
/// voce scelta; l'analisi in corso si vede sulla voce Rete, e in nessun altro posto.
/// </summary>
public partial class MainWindow
{
    private const double ScanWide = 30;

    private bool _pillShown;
    private double? _scan;

    private RadioButton[] Tabs => [.. MainTabs.Children.OfType<RadioButton>()];

    private void WireNav()
    {
        ((Panel)NavMenu.Parent).Children.Remove(NavMenu);
        SideNavHost.Content = NavMenu;
        // il menu ha cambiato misura (o posto): la pillola si rimette sotto la sua voce senza correre
        MainTabs.SizeChanged += (_, _) => MovePill(animate: false);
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
        double cell = MainTabs.ActualWidth / Math.Max(1, tabs.Length);

        if (index < 0)
        {
            if (_pillShown)
            {
                _pillShown = false;
                Glide(NavPill, OpacityProperty, NavPill.Opacity, 0, animate ? 180 : 0);
            }

            return;
        }

        if (cell <= 0)
        {
            return;
        }

        NavPill.Width = cell;

        if (!_pillShown)
        {
            // torna da una pagina senza voce: compare gia' al suo posto
            _pillShown = true;
            Glide(NavPill, OpacityProperty, 0, 1, animate ? 200 : 0);
            animate = false;
        }

        Motion.MovePill(NavSlide, NavPinch, cell * index, immediate: !animate);
    }

    /// <summary>Il menu nella barra laterale, o nel titolo quando la barra e' nascosta.</summary>
    private void DockNav(bool inSidebar, bool animate)
    {
        ContentControl home = inSidebar ? SideNavHost : TitleNavHost;

        if (ReferenceEquals(home.Content, NavMenu))
        {
            return;
        }

        bool focused = NavMenu.IsKeyboardFocusWithin;
        (inSidebar ? TitleNavHost : SideNavHost).Content = null;
        MainTabs.Tag = inSidebar ? null : "compact";
        home.Content = NavMenu;

        if (animate)
        {
            TranslateTransform shift = new();
            NavMenu.RenderTransform = shift;
            Glide(NavMenu, OpacityProperty, 0, 1, 220);
            Glide(shift, TranslateTransform.YProperty, inSidebar ? 8 : -6, 0, 260);
        }

        if (focused)
        {
            Dispatcher.BeginInvoke(() => Tabs.FirstOrDefault(tab => tab.IsChecked == true)?.Focus(), DispatcherPriority.Input);
        }
    }

    // ---------------------------------------------------------------- numeri e analisi

    /// <summary>Il numero sull'angolo di una voce: quando cambia fa un piccolo scatto.</summary>
    private static void Badge(Border badge, TextBlock text, int count)
    {
        string shown = count > 99 ? "99+" : count.ToString(CultureInfo.CurrentCulture);
        bool news = count > 0 && (badge.Visibility != Visibility.Visible || text.Text != shown);
        badge.Visibility = count > 0 ? Visibility.Visible : Visibility.Collapsed;
        text.Text = shown;

        if (news && !Motion.Still)
        {
            Fx.Pop(badge);
        }
    }

    private static void NavTip(RadioButton tab, string tip)
    {
        tab.ToolTip = tip;
        AutomationProperties.SetHelpText(tab, tip);
    }

    /// <summary>Attivi, spenti e analisi in corso, nel suggerimento della voce Rete.</summary>
    private void ShowNetworkTip()
    {
        (_, int up, int down, _) = Scanning.GroupViews.Followed(_ws.Session.Rows, _ws.Groups);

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
                Glide(NavScanFill, WidthProperty, NavScanFill.ActualWidth, ScanWide, 200, null,
                    () => Glide(NavScan, OpacityProperty, 1, 0, 220, null, () =>
                    {
                        if (_scan is null)
                        {
                            NavScan.Visibility = Visibility.Collapsed;
                        }
                    }));
            }

            return;
        }

        double from = NavScanFill.ActualWidth;

        if (!was)
        {
            from = 0;
            NavScan.Visibility = Visibility.Visible;
            Glide(NavScan, OpacityProperty, 0, 1, 200);
            ShowScanTone();
        }

        Glide(NavScanFill, WidthProperty, from, ScanWide * Math.Clamp(progress.Value, 0, 1), 260);
    }

    /// <summary>Sulla pillola arancione la barra si scrive scura: arancio su arancio non si vedrebbe.</summary>
    private void ShowScanTone() =>
        NavScanFill.SetResourceReference(Border.BackgroundProperty, NavNetwork.IsChecked == true ? "AccentText" : "Accent");

    // ---------------------------------------------------------------- mouse e tastiera

    private void OnTab(object? sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string key } && key != _current) Navigate(key);
    }

    private void OnTabKey(object? sender, KeyEventArgs e)
    {
        if (e.OriginalSource is not RadioButton current || Keyboard.Modifiers != ModifierKeys.None) return;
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
        tabs[next].Focus();
    }
}
