using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Platform;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// Il foglio della nota visto dal Mac. I tasti vanno al "first responder" della finestra: dopo un
/// clic su un pulsante di Avalonia e' la vista di Avalonia, e il fuoco dato dentro alla pagina
/// (un campo, l'editor) non basta; qui il WKWebView diventa first responder, con la chiamata
/// documentata di AppKit. Le azioni di modifica (copy:, cut:, paste:) il WKWebView le fa da se':
/// gli si mandano direttamente, come farebbe il menu Modifica di un'app Cocoa. Altrove non serve
/// nulla: Give lascia fare al controllo, Edit risponde false e si usa la strada della pagina.
/// </summary>
internal static class NativeFocus
{
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    [DllImport(ObjC, EntryPoint = "sel_registerName")]
    private static extern IntPtr Selector(string name);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern IntPtr Send(IntPtr receiver, IntPtr selector);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool Send(IntPtr receiver, IntPtr selector, IntPtr argument);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void Set(IntPtr receiver, IntPtr selector, double value);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern void Act(IntPtr receiver, IntPtr selector, IntPtr sender);

    /// <summary>
    /// Il contrario di <see cref="Give"/>: la tastiera torna ad Avalonia (la casella di ricerca dei
    /// fogli, aperta da tastiera). Sul Mac la vista di Avalonia ridiventa first responder; con X11
    /// il fuoco d'ingresso torna alla finestra di Avalonia. Senza, il fuoco di Avalonia cambierebbe
    /// ma i tasti continuerebbero ad arrivare all'editor.
    /// </summary>
    public static void Take(TopLevel? top)
    {
        if (top?.TryGetPlatformHandle() is not { } handle)
        {
            return;
        }

        try
        {
            if (OperatingSystem.IsMacOS())
            {
                if (handle is IMacOSTopLevelPlatformHandle mac && mac.NSView != IntPtr.Zero && mac.NSWindow != IntPtr.Zero)
                {
                    Send(mac.NSWindow, Selector("makeFirstResponder:"), mac.NSView);
                }

                return;
            }

            if (OperatingSystem.IsLinux() && handle.HandleDescriptor == "XID" && handle.Handle != IntPtr.Zero)
            {
                X11Focus(handle.Handle);
            }
        }
        catch (Exception problem) when (problem is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            // niente sistema raggiungibile: resta il fuoco di Avalonia, un clic nella casella basta
        }
    }

    [DllImport("libX11.so.6")]
    private static extern IntPtr XOpenDisplay(IntPtr name);

    [DllImport("libX11.so.6")]
    private static extern int XSetInputFocus(IntPtr display, IntPtr window, int revertTo, IntPtr time);

    [DllImport("libX11.so.6")]
    private static extern int XFlush(IntPtr display);

    [DllImport("libX11.so.6")]
    private static extern int XCloseDisplay(IntPtr display);

    private static void X11Focus(IntPtr window)
    {
        IntPtr display = XOpenDisplay(IntPtr.Zero);

        if (display == IntPtr.Zero)
        {
            return;
        }

        try
        {
            // RevertToParent (2), CurrentTime (0)
            XSetInputFocus(display, window, 2, IntPtr.Zero);
            XFlush(display);
        }
        finally
        {
            XCloseDisplay(display);
        }
    }

    /// <summary>Quanto si vede la vista del motore web (alphaValue di NSView); disegna anche a zero. Solo sul Mac.</summary>
    public static void Fade(NativeWebView web, double alpha)
    {
        if (View(web) is not { } view)
        {
            return;
        }

        try
        {
            Set(view, Selector("setAlphaValue:"), alpha);
        }
        catch (Exception problem) when (problem is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            // senza AppKit raggiungibile la pagina compare e basta
        }
    }

    public static void Give(NativeWebView web)
    {
        if (View(web) is not { } view)
        {
            return;
        }

        try
        {
            IntPtr window = Send(view, Selector("window"));

            if (window != IntPtr.Zero)
            {
                Send(window, Selector("makeFirstResponder:"), view);
            }
        }
        catch (Exception problem) when (problem is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            // senza AppKit raggiungibile resta il fuoco di Avalonia: un clic nel foglio basta
        }
    }

    /// <summary>
    /// Un'azione standard di modifica ("copy:", "cut:", "paste:", "selectAll:") mandata al
    /// WKWebView. Falso fuori dal Mac, o se il WKWebView non la conosce.
    /// </summary>
    public static bool Edit(NativeWebView web, string action)
    {
        if (View(web) is not { } view)
        {
            return false;
        }

        try
        {
            IntPtr selector = Selector(action);

            if (!Send(view, Selector("respondsToSelector:"), selector))
            {
                return false;
            }

            Act(view, selector, IntPtr.Zero);
            return true;
        }
        catch (Exception problem) when (problem is DllNotFoundException or EntryPointNotFoundException or MarshalDirectiveException)
        {
            return false;
        }
    }

    private static IntPtr? View(NativeWebView web)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return null;
        }

        return web.TryGetPlatformHandle() is IAppleWKWebViewPlatformHandle { WKWebView: var view } && view != IntPtr.Zero ? view : null;
    }
}
