using System.Security.Cryptography;
using System.Text;

namespace DuckNote.Notes.Library;

/// <summary>
/// Il lucchetto dei libri cifrati. Chiudere e aprire i byte lo sa fare la cassaforte (le chiavi
/// stanno li', vedi DuckNote.Core.Vault.LibraryKeys); qui si aggiunge a cosa appartiene ogni file:
/// davanti al contenuto va il suo legame ("pagina/&lt;id&gt;", "libri"...), che all'apertura deve
/// tornare uguale. Cosi' chi scambia due file cifrati (o rinomina uno al posto di un altro) non
/// fa leggere una pagina al posto di un'altra: il file non si apre.
/// </summary>
public sealed class LibrarySeal(Func<byte[], byte[]> seal, Func<byte[], byte[]?> open)
{
    public byte[] Close(string binding, byte[] plain)
    {
        byte[] head = Encoding.UTF8.GetBytes(binding + "\n");
        byte[] whole = new byte[head.Length + plain.Length];
        head.CopyTo(whole, 0);
        plain.CopyTo(whole, head.Length);

        try
        {
            return seal(whole);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(whole);
        }
    }

    /// <summary>Null se il file non si apre con queste chiavi o se e' di un'altra cosa.</summary>
    public byte[]? Open(string binding, byte[] sealedBytes)
    {
        byte[]? whole;

        try
        {
            whole = open(sealedBytes);
        }
        catch (CryptographicException)
        {
            return null;
        }

        if (whole is null)
        {
            return null;
        }

        try
        {
            byte[] head = Encoding.UTF8.GetBytes(binding + "\n");

            if (whole.Length < head.Length || !whole.AsSpan(0, head.Length).SequenceEqual(head))
            {
                return null;
            }

            return whole[head.Length..];
        }
        finally
        {
            CryptographicOperations.ZeroMemory(whole);
        }
    }
}
