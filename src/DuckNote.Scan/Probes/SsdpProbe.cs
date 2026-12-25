using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace DuckNote.Scan.Probes;

public sealed record SsdpFindings(string Server, string Location, string Device, string SearchTarget)
{
    public static readonly SsdpFindings Empty = new("", "", "", "");
}

public static partial class SsdpProbe
{
    private const int Port = 1900;

    /// <summary>Una scheda vera sta in pochi KB: il nome e il modello sono all'inizio.</summary>
    private const int MostDescription = 128 * 1024;

    public static async Task<SsdpFindings> AskAsync(
        string address, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        string search =
            $"M-SEARCH * HTTP/1.1\r\nHOST: {address}:{Port}\r\nMAN: \"ssdp:discover\"\r\nMX: 1\r\nST: ssdp:all\r\n\r\n";

        byte[]? reply = await UdpExchange
            .AskAsync(address, Port, Encoding.ASCII.GetBytes(search), timeout, cancellationToken)
            .ConfigureAwait(false);

        if (reply is null)
        {
            return SsdpFindings.Empty;
        }

        SsdpFindings found = ReadReply(Encoding.ASCII.GetString(reply));

        if (DescriptionOf(found.Location, address) is not { } page)
        {
            return found;
        }

        string device = await ReadDescriptionAsync(page, cancellationToken).ConfigureAwait(false);
        return found with { Device = device };
    }

    /// <summary>
    /// La scheda del dispositivo si legge solo da lui: la risposta la scrive chi risponde, e un
    /// indirizzo di un altro (il router, un servizio di questo computer) farebbe partire da qui
    /// una richiesta che nessuno ha chiesto. Null se non e' una pagina http di quell'host.
    /// </summary>
    public static Uri? DescriptionOf(string location, string address)
    {
        if (!Uri.TryCreate(location, UriKind.Absolute, out Uri? page) || page.Scheme is not ("http" or "https") || page.UserInfo.Length > 0)
        {
            return null;
        }

        return IPAddress.TryParse(page.Host.Trim('[', ']'), out IPAddress? there) && IPAddress.TryParse(address, out IPAddress? asked) && there.Equals(asked) ? page : null;
    }

    public static SsdpFindings ReadReply(string reply) => new(
        Server: Capture(ServerHeader(), reply, 140),
        Location: Capture(LocationHeader(), reply, 200),
        Device: string.Empty,
        SearchTarget: Capture(SearchTargetHeader(), reply, 100));

    public static string ReadDescription(string xml)
    {
        string[] parts =
        [
            Capture(FriendlyName(), xml, 80),
            Capture(Manufacturer(), xml, 60),
            Capture(ModelName(), xml, 60)
        ];

        return string.Join(" / ", parts.Where(part => part.Length > 0));
    }

    internal static async Task<string> ReadDescriptionAsync(Uri page, CancellationToken cancellationToken)
    {
        using CancellationTokenSource deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromMilliseconds(1500));

        try
        {
            // niente rimandi altrove, niente proxy, niente credenziali di questo computer
            using SocketsHttpHandler direct = new() { AllowAutoRedirect = false, UseProxy = false, UseCookies = false, ConnectTimeout = TimeSpan.FromMilliseconds(1000) };
            using HttpClient client = new(direct);
            client.DefaultRequestHeaders.Add("User-Agent", "DuckNote/2.0");
            using HttpResponseMessage reply = await client.GetAsync(page, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);

            if (!reply.IsSuccessStatusCode)
            {
                return string.Empty;
            }

            await using Stream body = await reply.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            byte[] first = new byte[MostDescription];
            int read = await body.ReadAtLeastAsync(first, first.Length, throwOnEndOfStream: false, deadline.Token).ConfigureAwait(false);
            return ReadDescription(Encoding.UTF8.GetString(first, 0, read));
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException
                                      or InvalidOperationException or IOException or UriFormatException)
        {
            return string.Empty;
        }
    }

    private static string Capture(Regex pattern, string text, int limit)
    {
        Match match = pattern.Match(text);
        return match.Success ? TextSanitiser.Clean(match.Groups[1].Value, limit) : string.Empty;
    }

    [GeneratedRegex(@"(?im)^SERVER:\s*(.+?)\s*$")]
    private static partial Regex ServerHeader();

    [GeneratedRegex(@"(?im)^LOCATION:\s*(.+?)\s*$")]
    private static partial Regex LocationHeader();

    [GeneratedRegex(@"(?im)^ST:\s*(.+?)\s*$")]
    private static partial Regex SearchTargetHeader();

    [GeneratedRegex("(?is)<friendlyName>(.*?)</friendlyName>")]
    private static partial Regex FriendlyName();

    [GeneratedRegex("(?is)<manufacturer>(.*?)</manufacturer>")]
    private static partial Regex Manufacturer();

    [GeneratedRegex("(?is)<modelName>(.*?)</modelName>")]
    private static partial Regex ModelName();
}
