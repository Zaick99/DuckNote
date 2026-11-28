using System.Diagnostics.CodeAnalysis;

namespace DuckNote.Desktop.Ui;

/// <summary>
/// I confini delle pagine web dell'app (foglio, mappa, calendario): ognuna e' una pagina caricata
/// da qui, all'indirizzo finto https://ducknote.invalid/. Nessuna navigazione porta altrove (un
/// link cliccato, un file trascinato, uno schema file:), e i messaggi dalla pagina hanno un
/// tetto di misura: un messaggio piu' grosso non e' dell'editor.
/// </summary>
public static class WebGuard
{
    /// <summary>Il tetto dei messaggi dalla pagina (un foglio molto lungo ci sta largo).</summary>
    public const int MaxMessage = 32 * 1024 * 1024;

    /// <summary>La navigazione resta nella pagina dell'app: https://ducknote.invalid/..., about:blank, about:srcdoc.</summary>
    public static bool IsOwnPage(Uri? uri) => uri is null
        || (uri.Scheme == Uri.UriSchemeHttps && uri.Host.Equals("ducknote.invalid", StringComparison.OrdinalIgnoreCase))
        || (uri.Scheme == "about" && uri.AbsolutePath is "blank" or "srcdoc");

    /// <summary>Un messaggio dalla pagina che si puo' leggere: non vuoto, non oltre il tetto.</summary>
    public static bool IsReadable([NotNullWhen(true)] string? body) => !string.IsNullOrEmpty(body) && body.Length <= MaxMessage;
}
