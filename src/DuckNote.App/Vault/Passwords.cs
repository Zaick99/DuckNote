using System.Security;
using System.Security.Cryptography;
using DuckNote.Core.Crypto;
using DuckNote.Notes.Security;

namespace DuckNote.App.Vault;

/// <summary>Le password lette dalle caselle: misurate e confrontate senza lasciarle in giro come stringhe.</summary>
public static class Passwords
{
    public const int Shortest = 8;

    public static int Bits(SecureString? password)
    {
        if (password is null || password.Length == 0)
        {
            return 0;
        }

        byte[] bytes = PasswordBytes.FromSecureString(password);

        try
        {
            return PasswordStrength.Bits(bytes, password.Length);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
        }
    }

    /// <summary>Il giudizio sulla password (bit, colore, parola, consiglio) senza farne una stringa.</summary>
    public static PasswordAdvice Judge(SecureString? password)
    {
        if (password is null || password.Length == 0)
        {
            return PasswordStrength.Judge([]);
        }

        byte[] bytes = PasswordBytes.FromSecureString(password);
        char[] chars = new char[System.Text.Encoding.UTF8.GetMaxCharCount(bytes.Length)];

        try
        {
            int count = System.Text.Encoding.UTF8.GetChars(bytes, chars);
            return PasswordStrength.Judge(chars.AsSpan(0, count));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            Array.Clear(chars);
        }
    }

    public static bool Same(SecureString? first, SecureString? second)
    {
        byte[] a = PasswordBytes.FromSecureString(first);
        byte[] b = PasswordBytes.FromSecureString(second);

        try
        {
            return PasswordBytes.Equal(a, b);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(a);
            CryptographicOperations.ZeroMemory(b);
        }
    }

    public static string Cost(KdfParameters kdf) =>
        (kdf.Algorithm == KdfAlgorithm.LegacyDuck ? L.T("Derivazione storica (formato 2)") : "Argon2id RFC 9106")
        + L.F($" {kdf.MemoryKib / 1024} MiB, {kdf.Passes} passaggi, {kdf.Lanes} corsie, poi PBKDF2-SHA512 con {kdf.Pbkdf2Iterations.ToString("N0", Numbers)} giri");

    /// <summary>I numeri come li scrive la lingua di DuckNote (600.000 o 600,000), qualunque sia quella del sistema.</summary>
    private static System.Globalization.NumberFormatInfo Numbers => new() { NumberGroupSeparator = L.Thousands.ToString(), NumberDecimalSeparator = L.Comma.ToString() };
}
