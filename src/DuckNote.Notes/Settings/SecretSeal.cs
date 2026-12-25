using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace DuckNote.Notes.Settings;

/// <summary>
/// Chi tiene la chiave dei segreti di settings.json su questo computer: protegge e riapre dei byte.
/// </summary>
public interface ISecretKeeper
{
    /// <summary>Il nome scritto davanti a ogni segreto sigillato ("dpapi", "keychain", "file").</summary>
    string Scheme { get; }

    byte[] Protect(byte[] plain);

    byte[] Unprotect(byte[] sealedBytes);
}

/// <summary>
/// Le password e le chiavi degli accessi (SNMP, API) non stanno in chiaro in settings.json quando
/// la nota non e' cifrata: si sigillano con quello che il sistema offre per l'utente — DPAPI su
/// Windows, una chiave nel Portachiavi sul Mac (con cui si cifra in AES-GCM), su Linux una chiave in
/// un file leggibile solo dall'utente. Un segreto sigillato e' "dn-sealed:v1:schema:base64". Se un
/// segreto non si riapre (settings.json portato su un altro computer, il portachiavi negato), non
/// si perde: resta scritto com'era e si dice che va riscritto.
/// </summary>
public static class SecretSeal
{
    public const string Prefix = "dn-sealed:v1:";

    private static ISecretKeeper? _keeper;

    /// <summary>Chi tiene la chiave; di serie quello del sistema (le prove ne mettono uno loro).</summary>
    public static ISecretKeeper Keeper
    {
        get => _keeper ??= ForThisSystem(AppPaths.Settings);
        set => _keeper = value;
    }

    public static bool IsSealed(string? value) => value is not null && value.StartsWith(Prefix, StringComparison.Ordinal);

    /// <summary>Sigilla un segreto; vuoto resta vuoto. Se il sistema non sigilla, torna il testo com'e' (come prima).</summary>
    public static string Seal(string? plain)
    {
        if (string.IsNullOrEmpty(plain) || IsSealed(plain))
        {
            return plain ?? string.Empty;
        }

        try
        {
            ISecretKeeper keeper = Keeper;
            return Prefix + keeper.Scheme + ":" + Convert.ToBase64String(keeper.Protect(Encoding.UTF8.GetBytes(plain)));
        }
        catch (Exception problem) when (problem is CryptographicException or IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException or System.ComponentModel.Win32Exception or DllNotFoundException or EntryPointNotFoundException)
        {
            return plain;
        }
    }

    /// <summary>Riapre un segreto sigillato (un testo non sigillato torna com'e'); null se non si riapre.</summary>
    public static string? Unseal(string? value)
    {
        if (!IsSealed(value))
        {
            return value ?? string.Empty;
        }

        string rest = value![Prefix.Length..];
        int colon = rest.IndexOf(':', StringComparison.Ordinal);

        if (colon <= 0)
        {
            return null;
        }

        try
        {
            ISecretKeeper keeper = Keeper;

            if (!string.Equals(rest[..colon], keeper.Scheme, StringComparison.Ordinal))
            {
                return null;
            }

            return Encoding.UTF8.GetString(keeper.Unprotect(Convert.FromBase64String(rest[(colon + 1)..])));
        }
        catch (Exception problem) when (problem is CryptographicException or FormatException or IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException or System.ComponentModel.Win32Exception or DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Quello che questo sistema offre: DPAPI, il Portachiavi, o un file chiave accanto a settings.json.</summary>
    public static ISecretKeeper ForThisSystem(string settingsPath)
    {
        if (OperatingSystem.IsWindows())
        {
            return new DpapiKeeper();
        }

        if (OperatingSystem.IsMacOS() && File.Exists(KeychainKeeper.Tool))
        {
            return new KeyedKeeper("keychain", new KeychainKeeper());
        }

        return new KeyedKeeper("file", new FileKeyStore(Path.Combine(Path.GetDirectoryName(settingsPath) ?? ".", "settings.key")));
    }
}

/// <summary>Dove sta la chiave a 32 byte di un <see cref="KeyedKeeper"/>.</summary>
public interface IKeyStore
{
    /// <summary>La chiave; con <paramref name="create"/> la crea se non c'e'. Null se non c'e'.</summary>
    byte[]? Key(bool create);
}

/// <summary>
/// AES-GCM con una chiave tenuta altrove: nonce (12) + cifrato + tag (16). La chiave si legge una
/// volta sola: sul Mac ogni lettura del Portachiavi e' un processo, e un salvataggio con molti
/// segreti teneva ferma la finestra anche mezzo secondo.
/// </summary>
public sealed class KeyedKeeper(string scheme, IKeyStore store) : ISecretKeeper
{
    private readonly Lock _asking = new();
    private byte[]? _key;

    public string Scheme { get; } = scheme;

    /// <summary>Uno alla volta: due scritture insieme, la prima volta, farebbero due chiavi diverse.</summary>
    private byte[]? Key(bool create)
    {
        lock (_asking)
        {
            return _key ??= store.Key(create);
        }
    }

    public byte[] Protect(byte[] plain)
    {
        byte[] key = Key(create: true) ?? throw new InvalidOperationException(L.T("Nessuna chiave per i segreti."));
        byte[] nonce = RandomNumberGenerator.GetBytes(12);
        byte[] cipher = new byte[plain.Length];
        byte[] tag = new byte[16];

        using (AesGcm aes = new(key, 16))
        {
            aes.Encrypt(nonce, plain, cipher, tag, Encoding.ASCII.GetBytes("DuckNote settings"));
        }

        return [.. nonce, .. cipher, .. tag];
    }

    public byte[] Unprotect(byte[] sealedBytes)
    {
        if (sealedBytes.Length < 28)
        {
            throw new CryptographicException(L.T("Segreto troppo corto."));
        }

        byte[] key = Key(create: false) ?? throw new CryptographicException(L.T("La chiave dei segreti non c'e' su questo computer."));
        byte[] plain = new byte[sealedBytes.Length - 28];

        using AesGcm aes = new(key, 16);
        aes.Decrypt(sealedBytes.AsSpan(0, 12), sealedBytes.AsSpan(12, plain.Length), sealedBytes.AsSpan(sealedBytes.Length - 16), plain, Encoding.ASCII.GetBytes("DuckNote settings"));
        return plain;
    }
}

/// <summary>
/// La chiave in un file leggibile solo dall'utente (Linux, o un Mac senza il comando security). Chi
/// la crea tiene il file per se' finche' non e' scritta: due copie dell'app aperte insieme usano la
/// stessa. Un file che non e' una chiave (un'interruzione, un disco pieno) non riapre niente: si
/// rifa', o da li' in poi i segreti resterebbero in chiaro senza che nessuno lo dica.
/// </summary>
public sealed class FileKeyStore(string path) : IKeyStore
{
    private const int Size = 32;

    public byte[]? Key(bool create)
    {
        if (!create && !File.Exists(path))
        {
            return null;
        }

        try
        {
            using FileStream known = Open(new() { Mode = FileMode.Open, Access = FileAccess.Read, Share = FileShare.Read });

            if (Read(known) is { } key)
            {
                return key;
            }
        }
        catch (Exception problem) when (problem is FileNotFoundException or DirectoryNotFoundException)
        {
            // non c'e' ancora
        }

        if (!create)
        {
            return null;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path) ?? ".");
        FileStreamOptions alone = new() { Mode = FileMode.OpenOrCreate, Access = FileAccess.ReadWrite, Share = FileShare.None };

        if (!OperatingSystem.IsWindows())
        {
            alone.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using FileStream file = Open(alone);

        // nel frattempo l'ha fatta un'altra copia dell'app: vale quella
        if (Read(file) is { } theirs)
        {
            return theirs;
        }

        byte[] fresh = RandomNumberGenerator.GetBytes(Size);
        file.SetLength(0);
        file.Write(fresh);
        file.Flush(flushToDisk: true);
        return fresh;
    }

    private static byte[]? Read(FileStream file)
    {
        if (file.Length != Size)
        {
            return null;
        }

        byte[] key = new byte[Size];
        file.ReadExactly(key);
        return key;
    }

    /// <summary>Il file, aspettando fino a un secondo chi lo sta scrivendo (sono 32 byte).</summary>
    private FileStream Open(FileStreamOptions options)
    {
        for (int turn = 0; ; turn++)
        {
            try
            {
                return new FileStream(path, options);
            }
            catch (IOException problem) when (turn < 50 && problem is not (FileNotFoundException or DirectoryNotFoundException))
            {
                Thread.Sleep(20);
            }
        }
    }
}

/// <summary>La chiave nel Portachiavi di accesso del Mac, con il comando di sistema /usr/bin/security.</summary>
public sealed class KeychainKeeper : IKeyStore
{
    public const string Tool = "/usr/bin/security";
    private const string Service = "DuckNote settings";
    private const string Account = "DuckNote";

    public byte[]? Key(bool create)
    {
        (int code, string output) = Run("find-generic-password", "-s", Service, "-a", Account, "-w");

        if (code == 0 && Hex(output.Trim()) is { Length: 32 } found)
        {
            return found;
        }

        if (!create)
        {
            return null;
        }

        byte[] fresh = RandomNumberGenerator.GetBytes(32);
        (int added, _) = Run("add-generic-password", "-U", "-s", Service, "-a", Account, "-l", "DuckNote", "-w", Convert.ToHexString(fresh));
        return added == 0 ? fresh : throw new InvalidOperationException(L.T("Il Portachiavi non ha tenuto la chiave."));
    }

    private static byte[]? Hex(string text)
    {
        try
        {
            return Convert.FromHexString(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    private static (int Code, string Output) Run(params string[] arguments)
    {
        ProcessStartInfo start = new(Tool) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new InvalidOperationException(L.T("security non parte."));
        string output = process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();

        if (!process.WaitForExit(10_000))
        {
            process.Kill();
            return (-1, string.Empty);
        }

        return (process.ExitCode, output);
    }
}

/// <summary>DPAPI di Windows, legata all'utente: un altro utente o un altro computer non la riapre.</summary>
public sealed class DpapiKeeper : ISecretKeeper
{
    private static readonly byte[] Entropy = Encoding.ASCII.GetBytes("DuckNote settings");

    public string Scheme => "dpapi";

    public byte[] Protect(byte[] plain) => Call(plain, protect: true);

    public byte[] Unprotect(byte[] sealedBytes) => Call(sealedBytes, protect: false);

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref Blob input, string? description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref Blob input, IntPtr description, ref Blob entropy, IntPtr reserved, IntPtr prompt, int flags, ref Blob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);

    private const int NoUi = 0x1;

    private static byte[] Call(byte[] bytes, bool protect)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        GCHandle data = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        GCHandle salt = GCHandle.Alloc(Entropy, GCHandleType.Pinned);
        Blob output = default;

        try
        {
            Blob input = new() { Size = bytes.Length, Data = data.AddrOfPinnedObject() };
            Blob entropy = new() { Size = Entropy.Length, Data = salt.AddrOfPinnedObject() };
            bool done = protect
                ? CryptProtectData(ref input, "DuckNote", ref entropy, IntPtr.Zero, IntPtr.Zero, NoUi, ref output)
                : CryptUnprotectData(ref input, IntPtr.Zero, ref entropy, IntPtr.Zero, IntPtr.Zero, NoUi, ref output);

            if (!done)
            {
                throw new CryptographicException(Marshal.GetLastWin32Error());
            }

            byte[] result = new byte[output.Size];
            Marshal.Copy(output.Data, result, 0, output.Size);
            return result;
        }
        finally
        {
            data.Free();
            salt.Free();

            if (output.Data != IntPtr.Zero)
            {
                LocalFree(output.Data);
            }
        }
    }
}
