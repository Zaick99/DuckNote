using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using DuckNote.Notes.Settings;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// La finestra si riapre com'era: misure, posto, ingrandita o a tutto schermo. Si annota appena
/// si ferma (non solo alla chiusura: un riavvio del Mac o un aggiornamento non lo perdono), e le
/// misure solo quando non e' ingrandita, cosi' uscendo dal tutto schermo torna quella di prima.
/// </summary>
public static class WindowMemory
{
    public static void Attach(Window window, AppSettings settings)
    {
        window.Width = settings.WindowWidth;
        window.Height = settings.WindowHeight;
        Place(window, settings);

        WindowState wanted = settings.WindowState switch
        {
            WindowPlace.Maximized => WindowState.Maximized,
            WindowPlace.FullScreen => WindowState.FullScreen,
            _ => WindowState.Normal
        };
        window.WindowState = wanted;

        // le misure arrivano anche a meta' di un ingrandimento, prima dello stato nuovo: si annota
        // quando la finestra e' ferma da un po'
        DispatcherTimer settle = new() { Interval = TimeSpan.FromMilliseconds(600) };
        settle.Tick += (_, _) =>
        {
            settle.Stop();

            if (Note(window, settings))
            {
                _ = settings.SaveAside();
            }
        };

        void Moved()
        {
            if (window.IsVisible)
            {
                settle.Stop();
                settle.Start();
            }
        }

        window.Opened += (_, _) =>
        {
            // il sistema puo' ignorare il tutto schermo chiesto prima che la finestra ci sia
            if (wanted != WindowState.Normal && window.WindowState != wanted)
            {
                Dispatcher.UIThread.Post(() => window.WindowState = wanted, DispatcherPriority.Background);
            }

            window.PositionChanged += (_, _) => Moved();
            window.Resized += (_, _) => Moved();
            window.PropertyChanged += (_, e) =>
            {
                if (e.Property == Window.WindowStateProperty)
                {
                    Moved();
                }
            };
        };
        window.Closing += (_, _) =>
        {
            // chiusa mentre ancora si muoveva: lo stato di adesso e' quello che conta
            settle.Stop();
            Note(window, settings);
        };
    }

    private static void Place(Window window, AppSettings settings)
    {
        window.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        if (settings.WindowLeft is not { } x || settings.WindowTop is not { } y)
        {
            return;
        }

        double scale = window.DesktopScaling;
        ScreenArea saved = new(x, y, (int)(settings.WindowWidth * scale), (int)(settings.WindowHeight * scale));

        if (WindowPlace.Restore(saved, window.Screens.All.Select(screen => Area(screen.WorkingArea))) is not { } place)
        {
            return;
        }

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = new PixelPoint(place.X, place.Y);
        window.Width = Math.Max(window.MinWidth, place.Width / scale);
        window.Height = Math.Max(window.MinHeight, place.Height / scale);
    }

    /// <summary>Annota com'e' adesso; vero se qualcosa e' cambiato.</summary>
    private static bool Note(Window window, AppSettings settings)
    {
        (int, int, int?, int?, string) before = Look(settings);
        double scale = window.DesktopScaling;

        switch (window.WindowState)
        {
            case WindowState.Normal:
                settings.WindowState = WindowPlace.Normal;
                settings.WindowWidth = (int)Math.Round(window.ClientSize.Width);
                settings.WindowHeight = (int)Math.Round(window.ClientSize.Height);
                settings.WindowLeft = window.Position.X;
                settings.WindowTop = window.Position.Y;
                break;

            case WindowState.Maximized or WindowState.FullScreen:
                settings.WindowState = window.WindowState == WindowState.Maximized ? WindowPlace.Maximized : WindowPlace.FullScreen;

                if (window.Screens.ScreenFromWindow(window) is { } screen && settings.WindowLeft is { } x && settings.WindowTop is { } y)
                {
                    ScreenArea normal = new(x, y, (int)(settings.WindowWidth * scale), (int)(settings.WindowHeight * scale));
                    ScreenArea followed = WindowPlace.Follow(normal, Area(screen.WorkingArea));
                    (settings.WindowLeft, settings.WindowTop) = (followed.X, followed.Y);
                }

                break;
        }

        // ridotta nel Dock non e' un modo di riaprirsi: resta quello di prima
        return Look(settings) != before;
    }

    private static (int, int, int?, int?, string) Look(AppSettings settings) =>
        (settings.WindowWidth, settings.WindowHeight, settings.WindowLeft, settings.WindowTop, settings.WindowState);

    private static ScreenArea Area(PixelRect rect) => new(rect.X, rect.Y, rect.Width, rect.Height);
}
