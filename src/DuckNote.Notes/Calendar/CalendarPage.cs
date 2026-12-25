using System.Reflection;

namespace DuckNote.Notes.Calendar;

/// <summary>
/// La pagina del calendario per il WebView: HTML, stile e script in un file solo (Web/dist/
/// calendar.js e calendar.css, costruiti da Web con "npm run build"). La stessa pagina va nel
/// WKWebView del Mac e nel WebView2 di Windows; i primi colori sono gia' nella pagina
/// (<see cref="WebBoot"/>), i cambi di tema arrivano con dc.theme.
/// </summary>
public static class CalendarPage
{
    private static readonly Lazy<string> Script = new(() => Resource("DuckNote.Notes.calendar.js"));
    private static readonly Lazy<string> Style = new(() => Resource("DuckNote.Notes.calendar.css"));

    public static string Html(WebBoot boot) =>
        boot.Head()
        + "<style>" + Style.Value + "</style></head><body>"
        + boot.Script(Script.Value) + "</body></html>";

    private static string Resource(string name)
    {
        using Stream? stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);
        return stream is null ? string.Empty : new StreamReader(stream).ReadToEnd();
    }
}
