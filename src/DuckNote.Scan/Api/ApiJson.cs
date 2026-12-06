using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using DuckNote.Scan.Snmp;

namespace DuckNote.Scan.Api;

/// <summary>
/// Le domande alle API degli apparati: una GET che torna lo stato HTTP e il JSON (staccato dal
/// documento, si puo' tenere), o perche' non c'e' risposta coi codici di <see cref="SnmpReport"/>.
/// Conta le richieste. I valori si leggono con indulgenza: RouterOS scrive tutto come testo.
/// </summary>
internal sealed class ApiAsker(HttpClient http, ApiCertificateCheck? check, Action<HttpRequestMessage> sign)
{
    public int Requests { get; private set; }

    public async Task<(int Status, JsonElement? Json, string? Failure)> GetAsync(Uri uri, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(HttpMethod.Get, uri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        sign(request);
        Requests++;
        try
        {
            using HttpResponseMessage response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken).ConfigureAwait(false);
            int status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                return (status, null, null);
            }

            byte[] body = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                using JsonDocument document = JsonDocument.Parse(body);
                return (status, document.RootElement.Clone(), null);
            }
            catch (JsonException)
            {
                // una pagina web qualunque (il login di un altro apparato): non e' l'API
                return (status, null, SnmpReport.ApiMissing);
            }
        }
        catch (HttpRequestException problem)
        {
            if (check?.Changed == true)
            {
                return (0, null, SnmpReport.ApiCertificate);
            }

            return (0, null, problem.HttpRequestError is HttpRequestError.SecureConnectionError or HttpRequestError.InvalidResponse or HttpRequestError.ResponseEnded
                ? SnmpReport.ApiMissing
                : SnmpReport.NoAnswer);
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (0, null, SnmpReport.TooSlow);
        }
    }

    /// <summary>Lo stato HTTP come codice di <see cref="SnmpReport"/>: 401 e 403 la chiave, 404 niente API.</summary>
    public static string Failure(int status) => status switch
    {
        401 or 403 => SnmpReport.ApiKey,
        0 => SnmpReport.NoAnswer,
        _ => SnmpReport.ApiMissing
    };
}

/// <summary>Letture indulgenti di un JSON di API: stringhe, numeri scritti come testo, booleani "true".</summary>
internal static class ApiJson
{
    public static JsonElement? Get(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null ? value : null;

    public static string Text(this JsonElement element, string name)
    {
        if (element.Get(name) is not { } value)
        {
            return string.Empty;
        }

        string text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => string.Empty
        };

        // niente caratteri di controllo e niente testi enormi da un apparato
        text = new string([.. text.Where(ch => !char.IsControl(ch))]).Trim();
        return text.Length > 200 ? text[..200] : text;
    }

    public static long Number(this JsonElement element, string name)
    {
        if (element.Get(name) is not { } value)
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Number)
        {
            return value.TryGetInt64(out long whole) ? whole : value.TryGetDouble(out double real) && double.IsFinite(real) ? (long)real : 0;
        }

        string text = value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty;
        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out long parsed) ? parsed
            : double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double fraction) && double.IsFinite(fraction) ? (long)fraction
            : 0;
    }

    public static double Real(this JsonElement element, string name)
    {
        if (element.Get(name) is not { } value)
        {
            return 0;
        }

        return value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double real) && double.IsFinite(real) ? real
            : double.TryParse(element.Text(name), NumberStyles.Float, CultureInfo.InvariantCulture, out double parsed) && double.IsFinite(parsed) ? parsed
            : 0;
    }

    public static bool Flag(this JsonElement element, string name) =>
        element.Get(name) is { } value && (value.ValueKind == JsonValueKind.True
            || (value.ValueKind == JsonValueKind.String && string.Equals(value.GetString(), "true", StringComparison.OrdinalIgnoreCase))
            || (value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number) && number != 0));

    public static IEnumerable<JsonElement> Items(this JsonElement? element) =>
        element is { ValueKind: JsonValueKind.Array } array ? array.EnumerateArray() : [];

    public static IEnumerable<JsonElement> Items(this JsonElement element, string name) => element.Get(name).Items();

    /// <summary>Un MAC in qualunque forma ("AA-BB-CC...", "aabb.ccdd.eeff") come lo scrive SNMP: "aa:bb:cc:dd:ee:ff". Vuoto se non lo e'.</summary>
    public static string Mac(string? text)
    {
        string hex = new([.. (text ?? string.Empty).Where(Uri.IsHexDigit)]);
        if (hex.Length != 12)
        {
            return string.Empty;
        }

        StringBuilder mac = new(17);
        for (int i = 0; i < 12; i += 2)
        {
            if (i > 0)
            {
                mac.Append(':');
            }

            mac.Append(char.ToLowerInvariant(hex[i])).Append(char.ToLowerInvariant(hex[i + 1]));
        }

        return mac.ToString();
    }

    /// <summary>Un IPv4 o IPv6 scritto bene; vuoto altrimenti.</summary>
    public static string Ip(string? text)
    {
        string value = (text ?? string.Empty).Trim();
        int slash = value.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0)
        {
            value = value[..slash];
        }

        return IPAddress.TryParse(value, out IPAddress? address) && (address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || value.Count(ch => ch == '.') == 3)
            ? address.ToString()
            : string.Empty;
    }
}
