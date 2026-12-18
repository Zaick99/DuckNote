using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DuckNote.App.Ui;

/// <summary>
/// La finestra senza bordo (WindowStyle None, AllowsTransparency) a tutto schermo: lasciata a
/// Windows prenderebbe tutto il monitor, barra delle applicazioni compresa, e sborderebbe del
/// bordo di ridimensionamento su ogni lato. Il fondo della finestra (la scheda del monitoraggio,
/// i pulsanti in basso, l'ultima riga del foglio) finirebbe sotto la barra. Qui, a ogni
/// WM_GETMINMAXINFO, la finestra ingrandita prende esattamente l'area di lavoro del monitor su
/// cui sta: niente fuori dallo schermo, niente sotto la barra.
/// </summary>
public static class WorkArea
{
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 2;
    private const uint AbmGetState = 4;
    private const uint AbmGetTaskbarPos = 5;
    private const int AbsAutoHide = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point Reserved;
        public Point MaxSize;
        public Point MaxPosition;
        public Point MinTrackSize;
        public Point MaxTrackSize;
    }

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

    [StructLayout(LayoutKind.Sequential)]
    private struct AppBarData
    {
        public int Size;
        public IntPtr Window;
        public uint CallbackMessage;
        public uint Edge;
        public Rect Bounds;
        public IntPtr Param;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("shell32.dll")]
    private static extern UIntPtr SHAppBarMessage(uint message, ref AppBarData data);

    /// <summary>Da chiamare a SourceInitialized (prima non c'e' la finestra di Windows).</summary>
    public static void Attach(Window window)
    {
        if (PresentationSource.FromVisual(window) is HwndSource source)
        {
            source.AddHook(Hook);
        }
    }

    private static IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        // il resto (le misure minime della finestra) lo scrive WPF subito dopo: handled resta false
        if (message == WmGetMinMaxInfo && lParam != IntPtr.Zero)
        {
            Fit(hwnd, lParam);
        }

        return IntPtr.Zero;
    }

    private static void Fit(IntPtr hwnd, IntPtr lParam)
    {
        IntPtr monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        MonitorInfo info = new() { Size = Marshal.SizeOf<MonitorInfo>() };

        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            return;
        }

        Rect work = info.Work;
        Hidden(info.Monitor, ref work);

        MinMaxInfo limits = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        // la posizione e' rispetto all'angolo del monitor, non del desktop
        limits.MaxPosition = new Point { X = work.Left - info.Monitor.Left, Y = work.Top - info.Monitor.Top };
        limits.MaxSize = new Point { X = work.Right - work.Left, Y = work.Bottom - work.Top };
        Marshal.StructureToPtr(limits, lParam, false);
    }

    /// <summary>
    /// La barra che si nasconde da sola ha l'area di lavoro uguale al monitor: si lascia libero un
    /// filo sul suo lato, se no la finestra ingrandita la copre e non torna piu' fuori.
    /// </summary>
    private static void Hidden(Rect screen, ref Rect work)
    {
        AppBarData bar = new() { Size = Marshal.SizeOf<AppBarData>() };

        try
        {
            if (((uint)SHAppBarMessage(AbmGetState, ref bar) & AbsAutoHide) == 0
                || work.Left != screen.Left || work.Top != screen.Top || work.Right != screen.Right || work.Bottom != screen.Bottom)
            {
                return;
            }

            if (SHAppBarMessage(AbmGetTaskbarPos, ref bar) == UIntPtr.Zero)
            {
                return;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return;
        }

        // la barra sta su questo monitor? (con piu' schermi puo' essere su un altro)
        bool here = bar.Bounds.Left < screen.Right && bar.Bounds.Right > screen.Left
                 && bar.Bounds.Top < screen.Bottom && bar.Bounds.Bottom > screen.Top;

        if (!here)
        {
            return;
        }

        const int Thread = 2;

        switch (bar.Edge)
        {
            case 0: work.Left += Thread; break;     // ABE_LEFT
            case 1: work.Top += Thread; break;      // ABE_TOP
            case 2: work.Right -= Thread; break;    // ABE_RIGHT
            default: work.Bottom -= Thread; break;  // ABE_BOTTOM
        }
    }
}
