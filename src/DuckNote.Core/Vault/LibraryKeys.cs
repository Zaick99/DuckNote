using System.Security.Cryptography;
using System.Text;
using DuckNote.Core.Crypto;

namespace DuckNote.Core.Vault;

/// <summary>
/// Le chiavi dei libri cifrati, tenute nella cassaforte (<see cref="VaultSectionId.Library"/>):
/// la cartella dei libri ha solo file cifrati, e senza la password non si aprono.
/// <para>
/// Di solito la chiave e' una. Mentre si cambia la password sono due: i file passano dalla
/// vecchia alla nuova uno per uno (ognuno dice con quale chiave e' chiuso), e un'interruzione a
/// meta' lascia una cartella che si apre lo stesso; quando sono passati tutti, la vecchia si toglie.
/// </para>
/// <para>
/// Un file: "DNL1", 8 byte che dicono la chiave, poi il contenuto chiuso come il resto della
/// cassaforte (<see cref="SealedBlob"/>: AES-256 e HMAC-SHA256, con il riempimento che nasconde la
/// misura vera), con chiavi derivate solo per i libri.
/// </para>
/// </summary>
public sealed class LibraryKeys : IDisposable
{
    public const int KeyLength = 32;

    private const int IdLength = 8;

    private const string FileMark = "DNL1";

    private const int HeadLength = 4 + IdLength;

    private const string SectionMark = "DNK1";

    private const string EncryptionLabel = "DuckNote/libri/cifratura/1";

    private const string AuthenticationLabel = "DuckNote/libri/integrita/1";

    private const string IdLabel = "DuckNote/libri/chiave/1";

    private const int MostKeys = 8;

    /// <summary>Le chiavi, dall'ultima (quella con cui si chiude) alla prima.</summary>
    private readonly List<(byte[] Id, SecretKey Key)> _keys = [];

    private bool _disposed;

    private LibraryKeys()
    {
    }

    public int Count => _keys.Count;

    /// <summary>Una chiave nuova, a caso.</summary>
    public static LibraryKeys Fresh()
    {
        LibraryKeys keys = new();
        keys.AddFresh();
        return keys;
    }

    /// <summary>Le chiavi scritte nella sezione della cassaforte; null se non ci sono o non sono chiavi.</summary>
    public static LibraryKeys? Read(byte[]? section)
    {
        if (section is null || section.Length < SectionMark.Length + 1 || Encoding.ASCII.GetString(section, 0, SectionMark.Length) != SectionMark)
        {
            return null;
        }

        int count = section[SectionMark.Length];

        if (count is < 1 or > MostKeys || section.Length != SectionMark.Length + 1 + count * KeyLength)
        {
            return null;
        }

        LibraryKeys keys = new();

        for (int i = 0; i < count; i++)
        {
            keys.Add(section.AsSpan(SectionMark.Length + 1 + i * KeyLength, KeyLength).ToArray());
        }

        return keys;
    }

    /// <summary>Le chiavi per la sezione della cassaforte (in chiaro: la cassaforte le cifra; chi le riceve le cancella).</summary>
    public byte[] Serialise()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        byte[] section = new byte[SectionMark.Length + 1 + _keys.Count * KeyLength];
        Encoding.ASCII.GetBytes(SectionMark).CopyTo(section, 0);
        section[SectionMark.Length] = (byte)_keys.Count;

        for (int i = 0; i < _keys.Count; i++)
        {
            byte[] key = _keys[i].Key.Reveal();
            key.CopyTo(section, SectionMark.Length + 1 + i * KeyLength);
            CryptographicOperations.ZeroMemory(key);
        }

        return section;
    }

    /// <summary>Una chiave nuova diventa quella con cui si chiude; le altre restano per aprire.</summary>
    public void AddFresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_keys.Count >= MostKeys)
        {
            throw new InvalidOperationException(L.T("Troppe chiavi dei libri: prima si finisce di cambiare quella di prima."));
        }

        Add(RandomNumberGenerator.GetBytes(KeyLength));
    }

    /// <summary>Toglie la chiave appena aggiunta (il cambio non e' partito): si torna a chiudere con quella di prima.</summary>
    public void DropNewest()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_keys.Count < 2)
        {
            return;
        }

        _keys[^1].Key.Dispose();
        _keys.RemoveAt(_keys.Count - 1);
    }

    /// <summary>Resta solo la chiave con cui si chiude (i file sono passati tutti a lei).</summary>
    public void KeepOnlyCurrent()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        foreach ((byte[] _, SecretKey key) in _keys.Take(_keys.Count - 1))
        {
            key.Dispose();
        }

        _keys.RemoveRange(0, _keys.Count - 1);
    }

    /// <summary>Chiude dei byte con la chiave di adesso.</summary>
    public byte[] Seal(byte[] plain)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        (byte[] id, SecretKey key) = _keys[^1];
        byte[] encryption = key.Derive(EncryptionLabel);
        byte[] authentication = key.Derive(AuthenticationLabel);

        try
        {
            byte[] blob = SealedBlob.Seal(plain, encryption, authentication, padded: true);
            byte[] file = new byte[FileMark.Length + IdLength + blob.Length];
            Encoding.ASCII.GetBytes(FileMark).CopyTo(file, 0);
            id.CopyTo(file, FileMark.Length);
            blob.CopyTo(file, FileMark.Length + IdLength);
            return file;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(encryption);
            CryptographicOperations.ZeroMemory(authentication);
        }
    }

    /// <summary>Apre un file con la chiave che dice; null se non e' un file dei libri, se la chiave non c'e' o se e' stato toccato.</summary>
    public byte[]? Open(byte[] file)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (file is null || file.Length < FileMark.Length + IdLength || Encoding.ASCII.GetString(file, 0, FileMark.Length) != FileMark)
        {
            return null;
        }

        ReadOnlySpan<byte> id = file.AsSpan(FileMark.Length, IdLength);

        foreach ((byte[] known, SecretKey key) in _keys)
        {
            if (!id.SequenceEqual(known))
            {
                continue;
            }

            byte[] encryption = key.Derive(EncryptionLabel);
            byte[] authentication = key.Derive(AuthenticationLabel);

            try
            {
                return SealedBlob.Open(file[(FileMark.Length + IdLength)..], encryption, authentication);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(encryption);
                CryptographicOperations.ZeroMemory(authentication);
            }
        }

        return null;
    }

    /// <summary>
    /// Il file e' chiuso con una di queste chiavi? No: e' di un'altra cassaforte (un altro computer
    /// sulla stessa cartella). Un file chiuso con una di queste e che non si apre e' rovinato.
    /// </summary>
    public bool Knows(ReadOnlySpan<byte> file)
    {
        if (file.Length < HeadLength || Encoding.ASCII.GetString(file[..FileMark.Length]) != FileMark)
        {
            return false;
        }

        foreach ((byte[] id, SecretKey _) in _keys)
        {
            if (file.Slice(FileMark.Length, IdLength).SequenceEqual(id))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Un file dei libri cifrato (da questa o da un'altra cassaforte).</summary>
    public static bool IsSealedFile(ReadOnlySpan<byte> file) =>
        file.Length >= HeadLength && Encoding.ASCII.GetString(file[..FileMark.Length]) == FileMark;

    /// <summary>Il file e' chiuso con la chiave di adesso (non serve riscriverlo per un cambio di chiave).</summary>
    public bool IsCurrent(byte[] file) =>
        file is { Length: >= HeadLength } && file.AsSpan(FileMark.Length, IdLength).SequenceEqual(_keys[^1].Id);

    private void Add(byte[] material)
    {
        SecretKey key = SecretKey.Adopt(material);
        byte[] derived = key.Derive(IdLabel);
        _keys.Add((derived[..IdLength], key));
        CryptographicOperations.ZeroMemory(derived);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        foreach ((byte[] _, SecretKey key) in _keys)
        {
            key.Dispose();
        }

        _keys.Clear();
        _disposed = true;
    }
}
