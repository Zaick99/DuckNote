using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography.X509Certificates;

namespace DuckNote.App.Updates;

/// <summary>
/// La firma Authenticode di un eseguibile: se regge (WinVerifyTrust, senza chiedere niente a chi
/// usa il computer) l'impronta del certificato che firma; null se il file non e' firmato o la
/// firma non e' valida. Serve a dire se un aggiornamento arriva dallo stesso editore.
/// </summary>
internal static class Authenticode
{
    private static readonly Guid VerifyV2 = new("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");

    public static string? Thumbprint(string path)
    {
        if (!File.Exists(path) || !Trusted(path))
        {
            return null;
        }

        try
        {
#pragma warning disable SYSLIB0057 // l'unico modo della libreria per leggere il firmatario di un file
            using X509Certificate signer = X509Certificate.CreateFromSignedFile(path);
            using X509Certificate2 certificate = new(signer);
#pragma warning restore SYSLIB0057
            return certificate.Thumbprint;
        }
        catch (Exception problem) when (problem is System.Security.Cryptography.CryptographicException or IOException)
        {
            return null;
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileInfo
    {
        public int Size;
        public string Path;
        public IntPtr Handle;
        public IntPtr KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrustData
    {
        public int Size;
        public IntPtr PolicyCallbackData;
        public IntPtr SipClientData;
        public int UiChoice;
        public int RevocationChecks;
        public int UnionChoice;
        public IntPtr File;
        public int StateAction;
        public IntPtr StateData;
        public IntPtr UrlReference;
        public int ProviderFlags;
        public int UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern int WinVerifyTrust(IntPtr window, [MarshalAs(UnmanagedType.LPStruct)] Guid action, IntPtr data);

    private const int NoUi = 2;
    private const int RevokeNone = 0;
    private const int ChoiceFile = 1;
    private const int Verify = 1;
    private const int Close = 2;
    private const int SaferFlag = 0x100;

    private static bool Trusted(string path)
    {
        FileInfo file = new() { Size = Marshal.SizeOf<FileInfo>(), Path = path };
        IntPtr filePointer = Marshal.AllocHGlobal(Marshal.SizeOf<FileInfo>());
        IntPtr dataPointer = Marshal.AllocHGlobal(Marshal.SizeOf<TrustData>());

        try
        {
            Marshal.StructureToPtr(file, filePointer, false);
            TrustData data = new()
            {
                Size = Marshal.SizeOf<TrustData>(),
                UiChoice = NoUi,
                RevocationChecks = RevokeNone,
                UnionChoice = ChoiceFile,
                File = filePointer,
                StateAction = Verify,
                ProviderFlags = SaferFlag
            };
            Marshal.StructureToPtr(data, dataPointer, false);
            int result = WinVerifyTrust(IntPtr.Zero, VerifyV2, dataPointer);

            // la verifica tiene uno stato: si chiude sempre
            data = Marshal.PtrToStructure<TrustData>(dataPointer);
            data.StateAction = Close;
            Marshal.StructureToPtr(data, dataPointer, true);
            WinVerifyTrust(IntPtr.Zero, VerifyV2, dataPointer);
            return result == 0;
        }
        catch (Exception problem) when (problem is DllNotFoundException or EntryPointNotFoundException)
        {
            return false;
        }
        finally
        {
            Marshal.DestroyStructure<FileInfo>(filePointer);
            Marshal.FreeHGlobal(filePointer);
            Marshal.FreeHGlobal(dataPointer);
        }
    }
}
