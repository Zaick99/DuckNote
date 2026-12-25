using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DuckNote.Notes.Maps;

namespace DuckNote.Notes;

/// <summary>
/// La testa delle pagine web dell'app (foglio, mappa, calendario): i colori del tema sono gia'
/// scritti nell'HTML, cosi' il primo disegno e' quello giusto. Prima arrivavano dopo, con uno
/// script: aprendo la mappa o il calendario la prima volta si vedeva la pagina chiara e poi la
/// scura. Lo script della pagina li ritrova in window.duckBoot e ne ricava le tinte morbide.
/// </summary>
public sealed record WebBoot(IReadOnlyDictionary<string, string> Colours, bool Dark)
{
    /// <summary>
    /// Il lasciapassare degli script della pagina, nuovo ogni volta: il motore web esegue solo
    /// quelli che lo portano. Un testo o un disegno fatto apposta (una nota ricevuta, un file messo
    /// nella cartella) che finisse nella pagina come codice resta fermo.
    /// </summary>
    private readonly string _pass = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>Niente rete, niente script senza lasciapassare, niente moduli: solo quello che la pagina ha dentro.</summary>
    private string Policy =>
        $"default-src 'none'; script-src 'nonce-{_pass}'; style-src 'unsafe-inline'; img-src data: blob:; font-src data:; base-uri 'none'; form-action 'none'";

    /// <summary>Uno script della pagina, col suo lasciapassare.</summary>
    public string Script(string code) => $"<script nonce=\"{_pass}\">{code}</script>";

    /// <summary>I colori di un tema dell'app ("light" o "dark").</summary>
    public static WebBoot Theme(string theme) => new(MapPage.ThemeCss(theme), theme == "dark");

    /// <summary>Da "&lt;!doctype" fino a dentro la testa: stile e script li aggiunge la pagina.</summary>
    public string Head()
    {
        StringBuilder style = new();

        foreach ((string token, string value) in Colours)
        {
            style.Append("--c-").Append(token).Append(':').Append(value).Append(';');
        }

        // dentro a uno <script> nessun "<" puo' chiuderlo: JsonSerializer lo scrive gia' \u003C
        string boot = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["theme"] = Colours,
            ["dark"] = Dark,
            // la lingua dei testi, e come si scrivono li' date e numeri (common/words.js)
            ["lang"] = L.Code,
            ["locale"] = CultureInfo.CurrentCulture.Name
        });

        return $"<!doctype html><html lang=\"{L.Code}\" data-theme=\"{(Dark ? "dark" : "light")}\" style=\"{WebUtility.HtmlEncode(style.ToString())}\"><head><meta charset=\"utf-8\">"
               + $"<meta http-equiv=\"Content-Security-Policy\" content=\"{Policy}\">"
               + "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">"
               + Script($"window.duckBoot={boot}");
    }
}
