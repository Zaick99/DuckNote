using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using DuckNote.Notes.Settings;

namespace DuckNote.App.Ui;

/// <summary>
/// La finestra si riapre com'era: misure, posto e ingrandita. Si annota appena si ferma (non solo
/// alla chiusura: lo spegnimento di Windows o un aggiornamento non lo perdono), e le misure solo
/// quando non e' ingrandita, cosi' ripristinandola torna quella di prima. Il posto e' in pixel
/// dello schermo, chiesto a Windows: con monitor a scale diverse le unita' di WPF non bastano.
/// </summary>
public static class WindowMemory
{
    private const uint NearestOrNone = 0;
    private const uint Nearest = 2;
    private const uint NoSize = 0x0001;
    private const uint NoOrder = 0x0004;
    private const uint NoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor;
        public Rect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromRect(ref Rect rect, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);

    public static void Attach(Window window, AppSettings settings)
    {
        window.Width = settings.WindowWidth;
        window.Height = settings.WindowHeight;

        // la finestra di Windows c'e', ma non si vede ancora: si mette al suo posto e poi, se era
        // ingrandita, WPF la mostra gia' cosi' sul monitor giusto
        window.SourceInitialized += (_, _) =>
        {
            Place(window, settings);

            if (settings.WindowState != WindowPlace.Normal)
            {
                window.WindowState = WindowState.Maximized;
            }
        };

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
            settle.Stop();
            settle.Start();
        }

        window.ContentRendered += (_, _) =>
        {
            window.LocationChanged += (_, _) => Moved();
            window.SizeChanged += (_, _) => Moved();
            window.StateChanged += (_, _) => Moved();
        };
        window.Closing += (_, _) =>
        {
            settle.Stop();
            Note(window, settings);
        };
    }

    private static void Place(Window window, AppSettings settings)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;

        if (settings.WindowLeft is not { } x || settings.WindowTop is not { } y || hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out Rect now))
        {
            return;
        }

        // lo schermo di allora c'e' ancora?
        Rect saved = new() { Left = x, Top = y, Right = x + (now.Right - now.Left), Bottom = y + (now.Bottom - now.Top) };

        if (Work(MonitorFromRect(ref saved, NearestOrNone)) is null)
        {
            return;
        }

        // prima il posto: su un monitor a un'altra scala WPF rifa' le misure; poi si controlla
        SetWindowPos(hwnd, IntPtr.Zero, x, y, 0, 0, NoSize | NoOrder | NoActivate);

        if (!GetWindowRect(hwnd, out now) || Work(MonitorFromWindow(hwnd, Nearest)) is not { } work)
        {
            return;
        }

        ScreenArea moved = new(x, y, now.Right - now.Left, now.Bottom - now.Top);

        if (WindowPlace.Restore(moved, [work]) is { } place && (place != moved || now.Left != x || now.Top != y))
        {
            SetWindowPos(hwnd, IntPtr.Zero, place.X, place.Y, place.Width, place.Height, NoOrder | NoActivate);
        }
    }

    /// <summary>Annota com'e' adesso; vero se qualcosa e' cambiato.</summary>
    private static bool Note(Window window, AppSettings settings)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        (int, int, int?, int?, string) before = Look(settings);

        if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out Rect now))
        {
            return false;
        }

        if (window.WindowState == WindowState.Normal)
        {
            settings.WindowState = WindowPlace.Normal;
            settings.WindowWidth = (int)Math.Round(window.ActualWidth);
            settings.WindowHeight = (int)Math.Round(window.ActualHeight);
            settings.WindowLeft = now.Left;
            settings.WindowTop = now.Top;
        }
        else if (window.WindowState == WindowState.Maximized)
        {
            settings.WindowState = WindowPlace.Maximized;

            // ingrandita e spostata su un altro monitor (Win+Maiusc+freccia): si riapre su quello
            if (Work(MonitorFromWindow(hwnd, Nearest)) is { } work && settings.WindowLeft is { } x && settings.WindowTop is { } y)
            {
                double scale = System.Windows.Media.VisualTreeHelper.GetDpi(window).DpiScaleX;
                ScreenArea followed = WindowPlace.Follow(new(x, y, (int)(settings.WindowWidth * scale), (int)(settings.WindowHeight * scale)), work);
                (settings.WindowLeft, settings.WindowTop) = (followed.X, followed.Y);
            }
        }

        // ridotta a icona non e' un modo di riaprirsi: resta quello di prima
        return Look(settings) != before;
    }

    private static ScreenArea? Work(IntPtr monitor)
    {
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };
        return monitor != IntPtr.Zero && GetMonitorInfo(monitor, ref info)
            ? new ScreenArea(info.Work.Left, info.Work.Top, info.Work.Right - info.Work.Left, info.Work.Bottom - info.Work.Top)
            : null;
    }

    private static (int, int, int?, int?, string) Look(AppSettings settings) =>
        (settings.WindowWidth, settings.WindowHeight, settings.WindowLeft, settings.WindowTop, settings.WindowState);
}
